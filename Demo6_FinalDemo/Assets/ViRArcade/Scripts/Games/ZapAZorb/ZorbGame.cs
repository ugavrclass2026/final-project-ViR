using System.Collections;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ViR.Zorb
{
    /// <summary>
    /// ZAP-A-ZORB: grab the plasma mallet from a holster (close your hand on the handle), touch START,
    /// and bonk the Zorbs for 60 seconds. The mallet sits in your fist like a hammer (handle along your
    /// knuckles, head over your thumb) and its head can't pass through the saucer. Let go and it floats
    /// back to the nearest holster. Rules live in <see cref="ZorbSim"/>.
    /// </summary>
    public class ZorbGame : MonoBehaviour, IArcadeGame, ISharedGame, IStartable, IHasStartButtons
    {
        /// <summary>The START pad on your saucer's rim (the rival saucer's is wired here directly).</summary>
        public PokeButton[] StartButtons => hostView != null ? new[] { hostView.startButton } : null;
        /// <summary>Which hand the mallet waits for: it rests in the holster on that side (right to start;
        /// pick it up left-handed once and it comes back to your left).</summary>
        int restHand = 1;

        public ZorbTableView view;            // the saucer you play (set per round)
        public ZorbTableView hostView, friendView;
        public float grabRadius = 0.12f;

        static ArcadeSession Session => ArcadeSession.Instance;
        bool Versus => Session != null && Session.Connected && ctx != null && ctx.friendHere();
        ZorbTableView other;                  // the friend's saucer (versus)
        int rivalScore = -1;
        bool hooked;

        enum Phase { Ready, Countdown, Playing, Over }

        Phase phase;
        GameContext ctx;
        ZorbSim sim;
        ZorbAudio sfx;
        int holdHand = -1;
        readonly bool[] closed = new bool[2];
        readonly float[] lostAt = new float[2];
        Vector3 prevHead;
        bool havePrev, wired, paused;
        readonly float[] flash = new float[7];
        readonly float[] popupAge = new float[6];
        int nextPopup;
        float desktopHeight = 0.13f;
        const string HighScoresKey = "ViR.Zorb.HighScores";

        // ---------------------------------------------------------------- friend comes / goes

        public void FriendJoined()
        {
            other.transform.gameObject.SetActive(true);
            other.HideAll(); other.startButton.Show(false); other.exitButton.Show(false);
            other.boardText.text = "YOUR FRIEND";
            SetBoard("VERSUS! Your friend is here. Either of you can touch START");
        }

        public void FriendLeft()
        {
            rivalScore = -1;
            if (other != null) { other.HideAll(); other.boardText.text = ""; }
            if (other == friendView) friendView.transform.gameObject.SetActive(false);
        }

        // ---------------------------------------------------------------- IArcadeGame

        public void Begin(GameContext context)
        {
            ctx = context;
            bool friend = ctx.secondPlayer;           // your friend was here first: you take the rival saucer
            view = friend ? friendView : hostView;
            other = friend ? hostView : friendView;
            friendView.transform.gameObject.SetActive(Versus || friend);
            rivalScore = -1;
            sim = new ZorbSim(view.spec);
            sim.Event += OnEvent;
            Hook();
            if (sfx == null)
            {
                sfx = view.gameObject.AddComponent<ZorbAudio>();
                sfx.Init(view.transform);
            }
            if (!wired)
            {
                foreach (var v in new[] { hostView, friendView })
                {
                    var vv = v;
                    // The host saucer's START goes through the arcade (it also starts the game from the arcade)
                    if (vv == friendView) v.startButton.Pressed += () => { if (ctx != null && vv == view) StartPressed(); };
                }
                wired = true;
            }
            phase = Phase.Ready;
            holdHand = -1;
            havePrev = false;
            view.HideAll();
            view.startButton.Show(true);
            view.exitButton.Show(false);
            view.startButton.label.text = "START";
            view.mallet.position = RestHolster().position + view.transform.up * 0.02f;
            if (view.spare != null) view.spare.position = SpareHolster().position + view.transform.up * 0.02f;
            sink = 0f;
            SetBoard(Versus ? "VERSUS! Grab your mallet. Either of you can touch START" : "Grab the mallet, then touch START");
            if (other != null) { other.HideAll(); other.startButton.Show(false); other.exitButton.Show(false); other.boardText.text = Versus ? "YOUR FRIEND" : ""; }
            UpdateScoreboard();
            HandTracking.suppressMenuPinch = true;
            HandTracking.desktopPlane = new Plane(view.transform.up, view.ToWorld(Vector3.zero));
            if (!DesktopRig.XRActive) PutDesktopCamera();
        }

        public void SetPaused(bool p)
        {
            paused = p;
            HandTracking.suppressMenuPinch = !p;
        }

        public void End()
        {
            StopAllCoroutines();
            if (sfx != null) sfx.Music(false);
            if (sim != null) sim.Event -= OnEvent;
            Unhook();
            HandTracking.desktopPlane = null;
            HandTracking.suppressMenuPinch = false;
            holdHand = -1;
            view.HideAll();
            view.exitButton.Show(false);
            view.startButton.label.text = "START";
            view.startButton.Show(true); // ready for the next player
            ctx = null;
        }

        /// <summary>The holster on the side of your mallet hand (judged from where you're looking).</summary>
        Transform RestHolster()
        {
            var cam = Camera.main;
            if (cam == null) return view.holsters[1];
            Vector3 right = cam.transform.right;
            float d0 = Vector3.Dot(view.holsters[0].position - cam.transform.position, right);
            float d1 = Vector3.Dot(view.holsters[1].position - cam.transform.position, right);
            bool zeroIsRight = d0 > d1;
            return (restHand == 1) == zeroIsRight ? view.holsters[0] : view.holsters[1];
        }

        Transform SpareHolster() => RestHolster() == view.holsters[0] ? view.holsters[1] : view.holsters[0];

        /// <summary>The spare mallet sits on hand h's side (a controller's grip magnet takes the one on its own side).</summary>
        bool SpareIsOnSide(int h)
        {
            var cam = Camera.main;
            if (cam == null || view.spare == null) return false;
            float side = Vector3.Dot(view.spare.position - view.mallet.position, cam.transform.right);
            return h == 1 ? side > 0f : side < 0f;
        }

        // ---------------------------------------------------------------- frame

        public void Tick()
        {
            if (paused) return;
            float dt = Time.deltaTime;
            if (phase == Phase.Playing) sim.Step(dt);

            UpdateMallet(dt);
            Vector3 head = view.ToTable(view.HeadPosition);
            if (havePrev && (holdHand >= 0 || !DesktopRig.XRActive) && phase == Phase.Playing)
                sim.Swing(prevHead, head, dt);
            prevHead = head;
            havePrev = true;

            UpdateCreatures(dt);
            UpdatePopups(dt);
            UpdateScoreboard();
            CheckButtons();
            if (phase == Phase.Playing) sfx.Hurry(sim.TimeLeft);
            SendBoard();
            if (Keyboard.current != null && Keyboard.current.spaceKey.wasPressedThisFrame && phase != Phase.Playing && phase != Phase.Countdown) StartPressed();
        }

        // ---------------------------------------------------------------- mallet

        void UpdateMallet(float dt)
        {
            if (!DesktopRig.XRActive) { DesktopMallet(dt); return; }
            var ht = HandTracking.Instance;
            if (ht == null) return;
            for (int h = 0; h < 2; h++)
            {
                var s = ht.Get((HandSide)h);
                if (!s.tracked)
                {
                    if (holdHand == h && Time.time - lostAt[h] > 0.3f) Release();
                    continue;
                }
                lostAt[h] = Time.time;
                bool nowClosed = closed[h] ? s.GrabStrength > 0.35f : s.GrabStrength > 0.7f;
                bool nearSpare = holdHand < 0 && view.spare != null && Vector3.Distance(s.palm, view.spare.position) < grabRadius
                                 && Vector3.Distance(s.palm, view.spare.position) < Vector3.Distance(s.palm, view.mallet.position);
                bool near = nearSpare || Vector3.Distance(s.palm, view.mallet.position) < grabRadius;
                if (holdHand < 0 && near) HandOutline.Hint((HandSide)h, HandOutline.State.CanGrab);
                if (s.isController && ControllerPointer.OnButton[h]) { closed[h] = nowClosed; continue; } // aiming at a button
                // With a controller you're holding something real: squeeze grip and the mallet flies to your hand.
                bool magnet = s.isController && s.grip > 0.5f;
                if (nowClosed && !closed[h] && holdHand < 0 && (near || magnet))
                {
                    // Took the one from the other holster: it becomes the mallet in play, the other one waits
                    if (nearSpare || (magnet && !near && SpareIsOnSide(h))) (view.mallet, view.spare) = (view.spare, view.mallet);
                    holdHand = h; restHand = h;
                }
                else if (!nowClosed && closed[h] && holdHand == h) Release();
                closed[h] = nowClosed;
            }

            if (holdHand >= 0)
            {
                var s = ht.Get((HandSide)holdHand);
                Vector3 up = s.knuckleAxis.sqrMagnitude > 0.1f ? s.knuckleAxis : Vector3.up;
                Vector3 fwd = Vector3.ProjectOnPlane(s.fingerAxis, up);
                if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.ProjectOnPlane(view.transform.forward, up);
                view.mallet.SetPositionAndRotation(s.palm, Quaternion.LookRotation(fwd.normalized, up));
                KeepHeadAboveDeck();
            }
            else
            {
                // Float back to the holster on your mallet hand's side, handle up
                var hol = RestHolster();
                float k = 1f - Mathf.Exp(-8f * dt);
                view.mallet.position = Vector3.Lerp(view.mallet.position, hol.position + view.transform.up * 0.02f, k);
                view.mallet.rotation = Quaternion.Slerp(view.mallet.rotation, view.transform.rotation, k);
            }
            // The other mallet always waits in the other holster
            if (view.spare != null)
            {
                var sh = SpareHolster();
                float k2 = 1f - Mathf.Exp(-8f * dt);
                view.spare.position = Vector3.Lerp(view.spare.position, sh.position + view.transform.up * 0.02f, k2);
                view.spare.rotation = Quaternion.Slerp(view.spare.rotation, view.transform.rotation, k2);
            }
            // Speed whoosh for big swings
            if (holdHand >= 0 && havePrev)
            {
                float speed = (view.ToTable(view.HeadPosition) - prevHead).magnitude / Mathf.Max(dt, 1e-3f);
                if (speed > 3f && Random.value < 0.08f) sfx.Whoosh(view.HeadPosition, speed);
            }
        }

        /// <summary>The head stops at the saucer's surface: lift the whole mallet so it rests on top.</summary>
        void KeepHeadAboveDeck()
        {
            Vector3 head = view.ToTable(view.HeadPosition);
            bool overDeck = new Vector2(head.x, head.z).magnitude < 0.5f;
            float r = view.spec.headRadius;
            if (overDeck && head.y < r) view.mallet.position += view.transform.up * (r - head.y);
        }

        void Release()
        {
            holdHand = -1;
            havePrev = false;
        }

        /// <summary>Editor: the mallet head follows the mouse over the saucer; click to bonk.</summary>
        void DesktopMallet(float dt)
        {
            var ht = HandTracking.Instance;
            if (ht == null) return;
            var s = ht.Get(HandSide.Right);
            if (!s.tracked) return;
            bool down = Mouse.current != null && Mouse.current.leftButton.isPressed;
            desktopHeight = Mathf.MoveTowards(desktopHeight, down ? view.spec.headRadius : 0.15f, (down ? 3.5f : 1.5f) * dt);
            Vector3 t = view.ToTable(s.palm);
            Vector3 headWorld = view.ToWorld(new Vector3(t.x, desktopHeight, t.z));
            Vector3 away = -view.transform.forward;
            view.mallet.rotation = Quaternion.LookRotation(-view.transform.up, away);
            view.mallet.position = headWorld - away * view.headOffset;
        }

        // ---------------------------------------------------------------- versus link

        void Hook()
        {
            if (hooked || Session == null) return;
            Session.EventReceived += OnSessionEvent;
            if (Session.Net != null) Session.Net.DataReceived += OnData;
            hooked = true;
        }

        void Unhook()
        {
            if (!hooked || Session == null) return;
            Session.EventReceived -= OnSessionEvent;
            if (Session.Net != null) Session.Net.DataReceived -= OnData;
            hooked = false;
        }

        void OnSessionEvent(ViR.AirHockey.AirHockeyNet.EventMsg e)
        {
            if (e.kind != ViR.AirHockey.AirHockeyNet.EventKind.ZorbStart) return;
            if (phase == Phase.Countdown || phase == Phase.Playing) return;
            StartCoroutine(Countdown(e.a, ArcadeSession.UnpackTime(e.b, e.c, CountSteps * Step)));
        }

        const byte BoardChannel = 1;

        /// <summary>Your board for the friend's headset: creatures, mallet, score, time.</summary>
        void SendBoard()
        {
            if (!Versus || Session.Net == null) return;
            using var ms = new System.IO.MemoryStream(96);
            using var w = new System.IO.BinaryWriter(ms);
            for (int i = 0; i < 7; i++)
            {
                var c = sim.creatures[i];
                w.Write((byte)c.kind);
                w.Write((byte)Mathf.RoundToInt(ShownHeight(i) * 255f));
                w.Write((byte)((c.state == CreatureState.Squashed ? 1 : 0) | (c.hitsLeft >= 2 ? 2 : 0)));
            }
            Vector3 p = view.transform.InverseTransformPoint(view.mallet.position);
            Quaternion q = Quaternion.Inverse(view.transform.rotation) * view.mallet.rotation;
            w.Write(p.x); w.Write(p.y); w.Write(p.z);
            w.Write(q.x); w.Write(q.y); w.Write(q.z); w.Write(q.w);
            w.Write(sim.Score);
            w.Write(sim.TimeLeft);
            w.Write((byte)sim.Multiplier);
            Session.Net.SendData(BoardChannel, ms.ToArray());
        }

        void OnData(byte channel, byte[] data)
        {
            if (channel != BoardChannel || other == null) return;
            using var r = new System.IO.BinaryReader(new System.IO.MemoryStream(data));
            try
            {
                for (int i = 0; i < 7; i++)
                {
                    var kind = (CreatureKind)r.ReadByte();
                    float h = r.ReadByte() / 255f;
                    byte flags = r.ReadByte();
                    other.ShowCreature(i, kind, h, (flags & 1) != 0 ? 1f : 0f, Time.time, (flags & 2) != 0);
                }
                var p = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                var q = new Quaternion(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                other.mallet.SetPositionAndRotation(other.transform.TransformPoint(p), other.transform.rotation * q);
                rivalScore = r.ReadInt32();
                float t = r.ReadSingle();
                int mult = r.ReadByte();
                other.scoreText.text = rivalScore.ToString("N0");
                other.timeText.text = Mathf.CeilToInt(t).ToString();
                other.comboText.text = mult > 1 ? $"x{mult} COMBO" : "";
            }
            catch (System.IO.EndOfStreamException) { }
        }

        // ---------------------------------------------------------------- flow

        public void StartPressed()
        {
            if (phase == Phase.Countdown || phase == Phase.Playing) return;
            int seed = Random.Range(1, 256);
            // BONK! at one shared moment, so both headsets count 3-2-1 together (a little lead for the message to arrive)
            float goAt = ArcadeSession.Now + 0.4f + CountSteps * Step;
            ArcadeSession.PackTime(goAt, out byte hi, out byte lo);
            if (Versus) Session.Send(ViR.AirHockey.AirHockeyNet.EventKind.ZorbStart, (byte)seed, hi, lo);
            StartCoroutine(Countdown(seed, goAt));
        }

        const int CountSteps = 3;
        const float Step = 0.7f;

        IEnumerator Countdown(int seed, float goAt)
        {
            sim.Event -= OnEvent;
            sim = new ZorbSim(view.spec, seed); // same seed on both headsets: the same creatures pop up for both of you
            sim.Event += OnEvent;
            rivalScore = -1;
            phase = Phase.Countdown;
            view.startButton.Show(false);
            Vector3 at = view.ToWorld(new Vector3(0, 0.5f, 0.3f));
            for (int n = CountSteps; n >= 1; n--)
            {
                SetBoard($"<size=180%>{n}</size>");
                sfx.Beep(at, false);
                float until = goAt - (n - 1) * Step;   // each number lasts until its moment on the shared clock
                while (ArcadeSession.Now < until) yield return null;
            }
            SetBoard("<size=180%>BONK!</size>");
            sfx.Beep(at, true);
            sim.StartRound();
            phase = Phase.Playing;
            sfx.Music(true);
            yield return new WaitForSeconds(0.7f);
            if (phase == Phase.Playing) SetBoard("");
        }

        void OnEvent(ZorbEvent e)
        {
            Vector3 at = e.portal >= 0 ? view.slots[e.portal].position + view.transform.up * 0.08f : view.ToWorld(new Vector3(0, 0.3f, 0));
            switch (e.type)
            {
                case ZorbEventType.Spawn:
                    sfx.Plop(at);
                    break;
                case ZorbEventType.Hit:
                    sfx.Bonk(at, e.strength);
                    Burst(e.kind == CreatureKind.Golden ? view.sparkle : view.goo, at, 10 + (int)(e.strength * 20));
                    flash[e.portal] = 0.25f;
                    Popup(at, e.multiplier > 1 ? $"+{e.points}\n<size=70%>x{e.multiplier} COMBO</size>" : $"+{e.points}", e.kind == CreatureKind.Golden ? Palette.Warm : Palette.Lemon);
                    if (e.kind == CreatureKind.Golden) sfx.Chime(at);
                    Haptic(0.6f + 0.4f * e.strength);
                    break;
                case ZorbEventType.BubblePop:
                    sfx.BubblePop(at);
                    Burst(view.sparkle, at, 8);
                    Popup(at, "POP!", Palette.Pink);
                    Haptic(0.4f);
                    break;
                case ZorbEventType.Escape:
                    sfx.Giggle(at);
                    break;
                case ZorbEventType.BombHit:
                    sfx.Bomb(at);
                    Burst(view.boom, at, 40);
                    Popup(at, "-300", new Color(1f, 0.3f, 0.2f));
                    Haptic(1f);
                    break;
                case ZorbEventType.ComboBreak:
                    Popup(view.ToWorld(new Vector3(0, 0.35f, 0)), "COMBO BROKEN", Palette.Pink);
                    break;
                case ZorbEventType.TimeBonus:
                    Popup(at + view.transform.up * 0.06f, "+3s", Palette.Cyan);
                    break;
                case ZorbEventType.RoundOver:
                    RoundOver();
                    break;
            }
        }

        void RoundOver()
        {
            phase = Phase.Over;
            sfx.Music(false);
            sfx.Fanfare(view.ToWorld(new Vector3(0, 0.6f, 0.4f)));
            var scores = LoadHighScores();
            bool best = scores.Length == 0 || sim.Score > scores[0];
            scores = scores.Append(sim.Score).OrderByDescending(x => x).Take(5).ToArray();
            PlayerPrefs.SetString(HighScoresKey, string.Join(",", scores));
            PlayerPrefs.Save();
            string list = string.Join("   ", scores.Select((s, i) => $"{i + 1}. {s:N0}"));
            string headline = best ? "NEW HIGH SCORE!  " : "";
            if (Versus && rivalScore >= 0)
                headline = sim.Score > rivalScore ? "YOU WIN!  " : sim.Score < rivalScore ? "YOUR FRIEND WINS!  " : "IT'S A TIE!  ";
            SetBoard($"{headline}Accuracy {sim.Accuracy:P0} · best combo {sim.BestStreak}\n<size=80%>{list}</size>");
            view.startButton.label.text = "PLAY AGAIN";
            view.startButton.Show(true);
        }

        static int[] LoadHighScores()
        {
            var s = PlayerPrefs.GetString(HighScoresKey, "");
            return s.Split(',').Where(x => int.TryParse(x, out _)).Select(int.Parse).OrderByDescending(x => x).ToArray();
        }

        // ---------------------------------------------------------------- visuals

        /// <summary>0 while playing; after the round it climbs to 1 and every Zorb sinks back into its portal.</summary>
        float sink;
        float ShownHeight(int i) => sim.Height(i) * (1f - sink);

        void UpdateCreatures(float dt)
        {
            sink = phase == Phase.Over ? Mathf.MoveTowards(sink, 1f, dt * 2.5f) : 0f;
            for (int i = 0; i < 7; i++)
            {
                var c = sim.creatures[i];
                float squash = c.state == CreatureState.Squashed ? Mathf.Clamp01(c.t / 0.06f) : 0f;
                view.ShowCreature(i, c.kind, ShownHeight(i), squash, Time.time, c.hitsLeft >= 2);
                flash[i] -= dt;
                view.portalRings[i].sharedMaterial = flash[i] > 0 ? view.portalFlash : view.portalIdle;
            }
        }

        void UpdateScoreboard()
        {
            view.scoreText.text = sim.Score.ToString("N0");
            view.timeText.text = Mathf.CeilToInt(sim.TimeLeft).ToString();
            view.timeText.color = sim.TimeLeft < 10f && phase == Phase.Playing && Mathf.Repeat(Time.time, 0.5f) < 0.25f ? Palette.Pink : Palette.Cyan;
            view.comboText.text = sim.Multiplier > 1 ? $"x{sim.Multiplier} COMBO" : "";
        }

        void SetBoard(string text) => view.boardText.text = text;

        void Popup(Vector3 at, string text, Color color)
        {
            var t = view.popups[nextPopup];
            popupAge[nextPopup] = 0;
            nextPopup = (nextPopup + 1) % view.popups.Length;
            t.text = text;
            t.color = color;
            t.transform.position = at;
            t.gameObject.SetActive(true);
        }

        void UpdatePopups(float dt)
        {
            for (int i = 0; i < view.popups.Length; i++)
            {
                var t = view.popups[i];
                if (!t.gameObject.activeSelf) continue;
                popupAge[i] += dt;
                t.transform.position += view.transform.up * 0.18f * dt;
                t.alpha = 1f - Mathf.Clamp01((popupAge[i] - 0.5f) / 0.4f);
                if (popupAge[i] > 0.9f) t.gameObject.SetActive(false);
            }
        }

        static void Burst(ParticleSystem ps, Vector3 at, int count)
        {
            if (ps == null) return;
            ps.transform.position = at;
            ps.Emit(count);
        }

        void Haptic(float strength)
        {
            if (holdHand < 0 || HandTracking.Instance == null) return;
            var s = HandTracking.Instance.Get((HandSide)holdHand);
            if (!s.isController) return;
            var c = holdHand == 0 ? OVRInput.Controller.LTouch : OVRInput.Controller.RTouch;
            OVRInput.SetControllerVibration(0.5f, strength, c);
            Invoke(nameof(StopHaptics), 0.08f);
        }

        void StopHaptics()
        {
            OVRInput.SetControllerVibration(0, 0, OVRInput.Controller.LTouch);
            OVRInput.SetControllerVibration(0, 0, OVRInput.Controller.RTouch);
        }

        void CheckButtons()
        {
            var ht = HandTracking.Instance;
            if (ht == null) return;
            bool click = Mouse.current != null && Mouse.current.rightButton.wasPressedThisFrame; // editor: right-click a pad
            for (int h = 0; h < 2; h++)
            {
                var s = ht.Get((HandSide)h);
                if (!s.tracked) continue;
                Vector3 tip = holdHand == h ? view.HeadPosition : s.indexTip; // you can tap START with the mallet too
                if (!DesktopRig.XRActive && !click) continue;
                foreach (var b in new[] { view.startButton })
                {
                    if (DesktopRig.XRActive) b.Check(tip);
                    else if (Vector3.Distance(s.palm, b.transform.position) < 0.12f) b.Check(b.transform.position);
                }
            }
        }

        void PutDesktopCamera()
        {
            var desk = FindAnyObjectByType<DesktopRig>();
            Vector3 eye = view.ToWorld(new Vector3(0, 0.75f, -0.75f));
            Vector3 look = view.ToWorld(new Vector3(0, 0f, 0.05f));
            if (desk != null) desk.Teleport(eye, Quaternion.LookRotation(look - eye));
        }
    }
}
