using System.Collections;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ViR.AirHockey
{
    /// <summary>
    /// Two-player air hockey (two Quests in one room), with a practice bot while you wait.
    ///
    /// Hands: close your hand around your mallet's knob to pick it up; it follows your hand on the
    /// table until you open your hand. You can also pick the puck up off your own half (serving, or
    /// fishing it out of a corner) and set it down or throw it.
    ///
    /// Networking: each headset runs the puck physics while the puck is on ITS player's half, so your
    /// own hits are computed locally with no lag. When the puck crosses the centre line, the other
    /// headset takes over from the latest state. Mallets are streamed every frame; goals, serves and
    /// game over are reliable events.
    /// </summary>
    public class AirHockeyGame : MonoBehaviour, IArcadeGame, ISharedGame, IStartable, IHasStartButtons
    {
        /// <summary>The START button on each end of the table (seat 0 = cyan end, seat 1 = pink end).</summary>
        public PokeButton[] StartButtons => view != null ? view.practiceButtons : null;

        public AirHockeyTableView view;
        public int winningScore = 7;
        public float grabRadius = 0.12f;

        enum Phase { Lobby, Countdown, Playing, Goal, Over }

        Phase phase = Phase.Lobby;
        GameContext ctx;
        AirHockeySim sim;
        AirHockeyAudio sfx;
        static ArcadeSession Session => ArcadeSession.Instance;
        static AirHockeyNet Net => Session?.Net;
        bool hooked, remoteReady;
        AirHockeyBot bot;
        bool versus;                              // a real opponent is connected
        Side mySide = Side.A;
        readonly bool[] isLocal = { true, false };
        readonly int[] score = new int[2];
        bool paused, buttonsWired;

        // Puck authority (see class summary)
        bool authority = true, handingOff;
        ushort puckSeq;
        AirHockeyNet.StateMsg remote;
        bool haveRemotePuck;
        float remoteAt;
        Vector2 shownPuck;
        byte lastRemoteContact, myContactSeq;
        Contact lastContact;

        // Grabbing
        int malletHand = -1, puckHand = -1;
        readonly bool[] handClosed = new bool[2];
        readonly float[] handLostAt = new float[2];
        Vector2 heldPuckVel, lastHeldPuck;
        float heldPuckLift;
        float goalFlashA, goalFlashB;

        static readonly int PuckId = Shader.PropertyToID("_Puck");
        static readonly int MalletAId = Shader.PropertyToID("_MalletA");
        static readonly int MalletBId = Shader.PropertyToID("_MalletB");
        static readonly int AirId = Shader.PropertyToID("_Air");
        static readonly int FlashId = Shader.PropertyToID("_GoalFlash");

        int Me => (int)mySide;
        int Them => 1 - (int)mySide;

        // ---------------------------------------------------------------- IArcadeGame

        public void Begin(GameContext context)
        {
            ctx = context;
            sim = new AirHockeySim(view.spec);
            sim.ContactHappened += OnContact;
            sim.GoalScored += OnSimGoal;
            if (sfx == null)
            {
                sfx = view.gameObject.AddComponent<AirHockeyAudio>();
                sfx.Init(view);
            }
            // Only START buttons now (the arcade routes their presses here); no rematch / exit.
            foreach (var arr in new[] { view.rematchButtons, view.exitButtons })
                foreach (var b in arr) b.Show(false);
            buttonsWired = true;

            score[0] = score[1] = 0;
            versus = false;
            bot = null;
            mySide = Side.A;
            isLocal[0] = true; isLocal[1] = false;
            authority = true;
            phase = Phase.Lobby;
            sim.airOn = false;
            ServeSpot(Side.A, announce: false);
            UpdateScoreboards();

            HandTracking.suppressMenuPinch = true;
            HandTracking.desktopPlane = view.SurfacePlane;
            if (!DesktopRig.XRActive) PutDesktopCameraAtEnd(Side.A);

            remoteReady = false;
            HookSession();
            if (Session != null && Session.Connected && ctx.friendHere())
            {
                // Your friend is already at this table: you take the far (pink) end.
                if (ctx.secondPlayer) BecomeSideB();
                OnPeerJoined();
            }
            else
            {
                SetStatus(mySide, "Press START to play the bot.\nA friend can press START at the far end.");
                view.practiceButtons[Me].Show(true);
            }
        }

        public void SetPaused(bool p)
        {
            paused = p;
            HandTracking.suppressMenuPinch = !p; // menus need pinch while the return panel is up
        }

        public void End()
        {
            StopAllCoroutines();
            UnhookSession();
            HandTracking.desktopPlane = null;
            HandTracking.suppressMenuPinch = false;
            if (sfx != null) sfx.SetAir(false);
            for (int s = 0; s < 2; s++) SetStatus((Side)s, "");
            for (int s = 0; s < 2; s++) view.practiceButtons[s].Show(true); // ready for the next player
            if (view.trail != null) view.trail.emitting = false;
            if (sim != null) { sim.ContactHappened -= OnContact; sim.GoalScored -= OnSimGoal; }
        }

        // ---------------------------------------------------------------- frame

        public void Tick()
        {
            float dt = Time.deltaTime;
            HandTracking.desktopPlane = view.SurfacePlane; // the arcade may have moved to line up with the other player
            if (paused) return;

            UpdateHandsAndMallet(dt);
            UpdateOpponentMallet(dt);

            bool simulatePuck = authority && puckHand < 0 && (phase == Phase.Playing || phase == Phase.Goal || phase == Phase.Over);
            sim.puckHeld = !simulatePuck;
            sim.Step(dt);

            if (authority) CheckHandOff();
            else ShowRemotePuck(dt);

            SendState();
            UpdateVisuals(dt);
            CheckButtons();
            KeyboardShortcuts();
        }

        // ---------------------------------------------------------------- session / roles

        void HookSession()
        {
            if (hooked || Session == null) return;
            Session.PeerJoined += OnSessionJoined;
            Session.PeerLeft += OnPeerLeft;
            Session.EventReceived += OnRemoteEvent;
            if (Net != null) Net.StateReceived += OnRemoteState;
            hooked = true;
        }

        void UnhookSession()
        {
            if (!hooked || Session == null) return;
            Session.PeerJoined -= OnSessionJoined;
            Session.PeerLeft -= OnPeerLeft;
            Session.EventReceived -= OnRemoteEvent;
            if (Net != null) Net.StateReceived -= OnRemoteState;
            hooked = false;
        }

        void OnSessionJoined()
        {
            // The link (re)connected; the friend only plays here once they press PLAY at this table (FriendJoined).
            if (Net != null) { Net.StateReceived -= OnRemoteState; Net.StateReceived += OnRemoteState; }
        }

        public void FriendJoined()
        {
            if (versus) return;
            if (Net != null) { Net.StateReceived -= OnRemoteState; Net.StateReceived += OnRemoteState; }
            OnPeerJoined(); // you were here first: you keep the cyan end
        }

        public void FriendLeft()
        {
            if (versus) OnPeerLeft();
        }

        void BecomeSideB()
        {
            mySide = Side.B;
            isLocal[0] = false; isLocal[1] = true;
            authority = false;
            if (!DesktopRig.XRActive) PutDesktopCameraAtEnd(Side.B);
            view.practiceButtons[0].Show(false);
        }

        void OnPeerJoined()
        {
            versus = true;
            bot = null;
            isLocal[0] = mySide == Side.A;
            isLocal[1] = mySide == Side.B;
            view.practiceButtons[Me].Show(false);
            SetStatus(mySide, mySide == Side.A ? "Your friend is here! You're cyan." : "Walk to the far (pink) end of the table!");
            // Ready handshake: both headsets take a few seconds to transform; start once both are at the table.
            Net?.SendEvent(AirHockeyNet.EventKind.Countdown, 1);
            if (mySide == Side.A && remoteReady) StartMatch(sendEvent: true);
        }

        void OnPeerLeft()
        {
            versus = false;
            phase = Phase.Lobby;
            authority = true;
            sim.airOn = false;
            sfx.SetAir(false);
            SetStatus(mySide, "The other player left.");
            if (mySide == Side.A) view.practiceButtons[Me].Show(true);
        }

        /// <summary>START on the table: practice against the bot, or start the match with your friend.</summary>
        public void StartPressed()
        {
            if (phase != Phase.Lobby && phase != Phase.Over) return;
            if (!versus) StartPractice();
            else if (mySide == Side.A) StartMatch(sendEvent: true);
            else Net?.SendEvent(AirHockeyNet.EventKind.Countdown, 1);
        }

        void StartPractice()
        {
            if (versus) return;
            bot = new AirHockeyBot();
            isLocal[0] = isLocal[1] = true;
            mySide = Side.A;
            view.practiceButtons[Me].Show(false);
            StartMatch(sendEvent: false);
        }

        void RequestRematch()
        {
            if (phase != Phase.Over) return;
            float goAt = ArcadeSession.Now + Lead + CountSteps * Step;
            ArcadeSession.PackTime(goAt, out byte hi, out byte lo);
            if (versus) Net.SendEvent(AirHockeyNet.EventKind.Rematch, 0, hi, lo);
            StartMatch(sendEvent: false, goAt);
        }

        const int CountSteps = 3;
        const float Step = 0.8f, Lead = 0.4f;   // GO! at one shared moment, a little after the message leaves

        void StartMatch(bool sendEvent, float goAt = -1f)
        {
            if (goAt < 0f) goAt = ArcadeSession.Now + (sendEvent ? Lead : 0f) + CountSteps * Step;
            score[0] = score[1] = 0;
            UpdateScoreboards();
            view.rematchButtons[0].Show(false);
            view.rematchButtons[1].Show(false);
            if (sendEvent)
            {
                ArcadeSession.PackTime(goAt, out byte hi, out byte lo);
                Net.SendEvent(AirHockeyNet.EventKind.Countdown, 0, hi, lo);
            }
            StopAllCoroutines();
            StartCoroutine(Countdown(goAt));
        }

        IEnumerator Countdown(float goAt)
        {
            phase = Phase.Countdown;
            ServeSpot(Side.A, announce: false);
            sim.airOn = true;
            sfx.SetAir(true);
            for (int n = CountSteps; n >= 1; n--)
            {
                SetStatus(mySide, $"<size=200%>{n}</size>");
                sfx.Beep(false);
                float until = goAt - (n - 1) * Step;   // each number lasts until its moment on the shared clock
                while (ArcadeSession.Now < until) yield return null;
            }
            SetStatus(mySide, "<size=200%>GO!</size>");
            sfx.Beep(true);
            phase = Phase.Playing;
            yield return new WaitForSeconds(0.8f);
            if (phase == Phase.Playing) SetStatus(mySide, "");
        }

        // ---------------------------------------------------------------- hands

        void UpdateHandsAndMallet(float dt)
        {
            var ht = HandTracking.Instance;
            Vector2 malletTarget = sim.mallets[Me].position;
            if (ht != null)
            {
                for (int h = 0; h < 2; h++)
                {
                    var s = ht.Get((HandSide)h);
                    if (!s.tracked)
                    {
                        if (Time.time - handLostAt[h] > 0.25f) ReleaseHand(h, s);
                        continue;
                    }
                    handLostAt[h] = Time.time;
                    HintReach(h, s);
                    float strength = s.GrabStrength;
                    bool closed = handClosed[h] ? strength > 0.35f : strength > 0.7f;
                    if (closed && !handClosed[h]) TryGrab(h, s);
                    else if (!closed && handClosed[h]) ReleaseHand(h, s);
                    handClosed[h] = closed;

                    if (malletHand == h)
                    {
                        if (!s.isController && view.HeightAboveSurface(s.palm) > 0.35f) { ReleaseHand(h, s); continue; } // lifted off the table (hands only)
                        Vector2 raw = view.ToTable(s.palm);
                        malletTarget = Vector2.Lerp(sim.mallets[Me].position, raw, 1f - Mathf.Exp(-60f * dt)); // tame tracking jitter
                    }
                    if (puckHand == h) HoldPuck(s, dt);
                }
            }
            sim.SetMalletTarget(Me, malletTarget);
        }

        /// <summary>Turns the hand outline yellow when the mallet knob, the puck or a button is within reach.</summary>
        void HintReach(int h, HandSample s)
        {
            if (malletHand == h || puckHand == h) return;
            Vector3 knob = view.mallets[Me].position + view.transform.up * 0.08f;
            bool reach = malletHand < 0 && (s.isController || Vector3.Distance(s.palm, knob) < grabRadius);
            reach |= puckHand < 0 && authority && sim.HalfOf(sim.puck.position) == mySide
                     && Vector3.Distance(s.pinchPoint, view.puck.position) < grabRadius * 0.8f;
            foreach (var b in new[] { view.practiceButtons[Me], view.rematchButtons[Me], view.exitButtons[Me] })
                reach |= b.isActiveAndEnabled && Vector3.Distance(s.indexTip, b.transform.position) < b.radius * 2.5f;
            if (reach) HandOutline.Hint((HandSide)h, HandOutline.State.CanGrab);
        }

        void TryGrab(int h, HandSample s)
        {
            Vector3 knob = view.mallets[Me].position + view.transform.up * 0.08f;
            Vector3 puckWorld = view.puck.position;
            bool malletFree = malletHand < 0;
            bool puckGrabbable = puckHand < 0 && authority && (phase == Phase.Playing || phase == Phase.Countdown || phase == Phase.Lobby)
                                 && sim.HalfOf(sim.puck.position) == mySide;
            float dMallet = Vector3.Distance(s.palm, knob);
            float dPuck = Mathf.Min(Vector3.Distance(s.pinchPoint, puckWorld), Vector3.Distance(s.palm, puckWorld));
            if (s.isController && ControllerPointer.OnButton[h]) return; // aiming at a button, not grabbing
            // With a controller you're holding something real: squeeze grip anywhere and the mallet comes to your hand.
            if (malletFree && s.isController && s.grip > 0.5f && !(puckGrabbable && dPuck < grabRadius * 0.8f)) { malletHand = h; sfx.Grab(knob, true); return; }
            if (malletFree && dMallet < grabRadius && (!puckGrabbable || dMallet <= dPuck))
            {
                malletHand = h;
                sfx.Grab(knob, true);
            }
            else if (puckGrabbable && dPuck < grabRadius * 0.8f)
            {
                puckHand = h;
                lastHeldPuck = sim.puck.position;
                heldPuckVel = Vector2.zero;
                sfx.Grab(puckWorld, true);
                if (view.trail != null) view.trail.Clear();
            }
        }

        void HoldPuck(HandSample s, float dt)
        {
            var spec = sim.spec;
            Vector2 p = view.ToTable(s.isController ? s.palm : s.pinchPoint);
            float r = spec.puckRadius;
            p.x = Mathf.Clamp(p.x, -spec.HalfWidth + r, spec.HalfWidth - r);
            p.y = mySide == Side.A ? Mathf.Clamp(p.y, -spec.HalfLength + r, -r) : Mathf.Clamp(p.y, r, spec.HalfLength - r);
            heldPuckVel = Vector2.Lerp(heldPuckVel, (p - lastHeldPuck) / Mathf.Max(dt, 1e-3f), 0.35f);
            lastHeldPuck = p;
            heldPuckLift = Mathf.Max(0f, view.HeightAboveSurface(s.pinchPoint) - 0.01f);
            sim.puck.position = p;
            sim.puck.velocity = Vector2.zero;
            sim.puck.spin = 0;
        }

        void ReleaseHand(int h, HandSample s)
        {
            handClosed[h] = false;
            if (malletHand == h)
            {
                malletHand = -1;
                sfx.Grab(view.mallets[Me].position, false);
            }
            if (puckHand == h)
            {
                puckHand = -1;
                // Set down gently, or thrown: keep the hand's speed (capped at a hard throw).
                float keep = heldPuckLift < 0.2f ? 1f : 0.4f;
                sim.puck.velocity = Vector2.ClampMagnitude(heldPuckVel * keep, 5f);
                heldPuckLift = 0;
                sfx.Grab(view.puck.position, false);
            }
        }

        // ---------------------------------------------------------------- opponent

        Vector2 remoteMallet;
        Vector2 remoteMalletVel;

        void UpdateOpponentMallet(float dt)
        {
            if (bot != null && isLocal[Them])
            {
                sim.SetMalletTarget(Them, bot.NextTarget(sim, (Side)Them, dt));
                return;
            }
            if (!versus) { sim.SetMalletTarget(Them, sim.mallets[Them].position); return; }
            // Network mallet: dead-reckon from the last packet (at most 100 ms ahead).
            float age = Mathf.Min(Time.realtimeSinceStartup - remoteAt + Net.RoundTrip * 0.5f, 0.1f);
            sim.SetMalletTarget(Them, remoteMallet + remoteMalletVel * age);
        }

        // ---------------------------------------------------------------- puck authority

        void CheckHandOff()
        {
            if (!versus || phase != Phase.Playing || puckHand >= 0) return;
            float y = sim.puck.position.y;
            Side half = y < -0.03f ? Side.A : y > 0.03f ? Side.B : mySide;
            if (half != mySide && !handingOff)
            {
                handingOff = true; // keep simulating + sending until the other headset confirms it took over
            }
        }

        void ShowRemotePuck(float dt)
        {
            if (!haveRemotePuck) return;
            float age = Time.realtimeSinceStartup - remoteAt + Net.RoundTrip * 0.5f;
            var target = Extrapolate(remote.puck, Mathf.Min(age, 0.15f));
            if ((target - shownPuck).sqrMagnitude > 0.04f) shownPuck = target;
            else shownPuck = Vector2.Lerp(shownPuck, target, 1f - Mathf.Exp(-30f * dt));
            sim.puck.position = shownPuck;
            sim.puck.velocity = remote.puck.velocity;
        }

        Vector2 Extrapolate(PuckState p, float t)
        {
            var spec = sim.spec;
            Vector2 x = p.position + p.velocity * t;
            float r = spec.puckRadius;
            x.x = Mathf.Clamp(x.x, -spec.HalfWidth + r, spec.HalfWidth - r);
            x.y = Mathf.Clamp(x.y, -spec.HalfLength - r, spec.HalfLength + r);
            return x;
        }

        void OnRemoteState(AirHockeyNet.StateMsg s)
        {
            remoteMallet = s.malletPos;
            remoteMalletVel = s.malletVel;
            remoteAt = Time.realtimeSinceStartup;
            sim.mallets[Them].onTable = s.malletOnTable;
            if (!s.hasPuck) return;

            if (s.contactSeq != lastRemoteContact)
            {
                lastRemoteContact = s.contactSeq;
                PlayContact(new Contact { kind = s.contactKind, impactSpeed = s.contactSpeed, point = s.contactPoint });
            }

            if (authority)
            {
                // They've taken the puck over (it crossed into their half).
                if (handingOff && (short)(s.puckSeq - puckSeq) > 0)
                {
                    authority = false;
                    handingOff = false;
                    remote = s;
                    haveRemotePuck = true;
                    shownPuck = sim.puck.position;
                }
                return;
            }

            remote = s;
            haveRemotePuck = true;
            puckSeq = s.puckSeq;
            if (phase == Phase.Playing && !s.puckHeld && s.puck.position.y * (mySide == Side.A ? -1f : 1f) > 0.03f)
            {
                // The puck is now on my half: I simulate it from here.
                float lead = Mathf.Min(Net.RoundTrip * 0.5f, 0.1f);
                sim.puck = new PuckState { position = Extrapolate(s.puck, lead), velocity = s.puck.velocity, spin = s.puck.spin };
                puckSeq = (ushort)(s.puckSeq + 1);
                authority = true;
                handingOff = false;
            }
        }

        void SendState()
        {
            if (!versus || Net == null) return;
            var m = sim.mallets[Me];
            Net.SendState(new AirHockeyNet.StateMsg
            {
                time = Time.realtimeSinceStartup,
                malletPos = m.position, malletVel = m.velocity, malletOnTable = m.onTable,
                hasPuck = authority, puck = sim.puck, puckHeld = puckHand >= 0, puckSeq = puckSeq,
                contactSeq = myContactSeq, contactKind = lastContact.kind, contactSpeed = lastContact.impactSpeed, contactPoint = lastContact.point,
            });
        }

        // ---------------------------------------------------------------- contacts & goals

        void OnContact(Contact c)
        {
            if (c.impactSpeed < 0.08f) return;
            lastContact = c;
            myContactSeq++;
            PlayContact(c);
        }

        void PlayContact(Contact c)
        {
            if (c.kind == ContactKind.Mallet && c.mallet == Me && malletHand >= 0) Rumble(Mathf.Clamp01(c.impactSpeed / 5f));
            Vector3 world = view.ToWorld(c.point, 0.01f);
            sfx.Contact(c, world);
            if (c.impactSpeed > 1.2f && view.sparks != null)
            {
                view.sparks.transform.position = world;
                view.sparks.Emit((int)Mathf.Lerp(4, 18, Mathf.InverseLerp(1.2f, 8f, c.impactSpeed)));
            }
        }

        void OnSimGoal(Side conceded)
        {
            if (phase != Phase.Playing) return;
            int scorer = 1 - (int)conceded;
            score[scorer]++;
            if (versus) Net.SendEvent(AirHockeyNet.EventKind.Goal, (byte)conceded, (byte)score[0], (byte)score[1]);
            StartCoroutine(GoalSequence(conceded));
        }

        void OnRemoteEvent(AirHockeyNet.EventMsg e)
        {
            switch (e.kind)
            {
                case AirHockeyNet.EventKind.Countdown when e.a == 1: // "I'm at the table"
                    remoteReady = true;
                    if (!versus) break;
                    if (mySide == Side.A) { if (phase == Phase.Lobby) StartMatch(sendEvent: true); }
                    else if (phase == Phase.Lobby) Net?.SendEvent(AirHockeyNet.EventKind.Countdown, 1);
                    break;
                case AirHockeyNet.EventKind.Countdown:
                    StartMatch(sendEvent: false, ArcadeSession.UnpackTime(e.b, e.c, CountSteps * Step));
                    break;
                case AirHockeyNet.EventKind.Rematch:
                    if (phase == Phase.Over) StartMatch(sendEvent: false, ArcadeSession.UnpackTime(e.b, e.c, CountSteps * Step));
                    break;
                case AirHockeyNet.EventKind.Goal:
                    score[0] = e.b;
                    score[1] = e.c;
                    StartCoroutine(GoalSequence((Side)e.a));
                    break;
            }
        }

        IEnumerator GoalSequence(Side conceded)
        {
            phase = Phase.Goal;
            UpdateScoreboards();
            Vector3 goalPos = view.ToWorld(new Vector2(0, (conceded == Side.A ? -1 : 1) * sim.spec.HalfLength), 0.02f);
            sfx.Goal(goalPos);
            view.goalBursts[(int)conceded].Play();
            if (conceded == Side.A) goalFlashA = 1f; else goalFlashB = 1f;
            sim.airOn = false;
            sfx.SetAir(false);
            bool iScored = (int)conceded != Me;
            SetStatus(mySide, iScored ? "<size=160%>GOAL!</size>" : "<size=140%>They scored</size>");
            for (int i = 0; i < 6; i++)
            {
                view.SetGoalLight(conceded, i % 2 == 0);
                yield return new WaitForSeconds(0.22f);
            }
            view.SetGoalLight(conceded, false);

            int winner = score[0] >= winningScore ? 0 : score[1] >= winningScore ? 1 : -1;
            if (winner >= 0)
            {
                phase = Phase.Over;
                bool won = winner == Me;
                SetStatus(mySide, won ? "<size=170%>YOU WIN!</size>" : "<size=150%>YOU LOSE</size>\nGood game.");
                sfx.Win(won);
                view.practiceButtons[Me].Show(true); // START plays again
                yield break;
            }

            // The player who was scored on serves from their half.
            ServeSpot(conceded, announce: true);
            yield return new WaitForSeconds(0.6f);
            sim.airOn = true;
            sfx.SetAir(true);
            phase = Phase.Playing;
            SetStatus(mySide, "");
        }

        void ServeSpot(Side side, bool announce)
        {
            float y = (side == Side.A ? -1 : 1) * sim.spec.HalfLength * 0.45f;
            sim.ResetPuck(new Vector2(0, y));
            shownPuck = sim.puck.position;
            bool mine = isLocal[(int)side];
            if (versus) { authority = mine; handingOff = false; if (mine) puckSeq++; }
            else authority = true;
            if (view.trail != null) view.trail.Clear();
            if (announce && mine && phase != Phase.Over) SetStatus(mySide, "Your serve");
        }

        // ---------------------------------------------------------------- visuals & UI

        void UpdateVisuals(float dt)
        {
            float lift = puckHand >= 0 ? heldPuckLift : 0f;
            view.ShowPuck(sim.puck.position, lift);
            for (int i = 0; i < 2; i++)
            {
                bool held = i == Me && malletHand >= 0;
                view.ShowMallet(i, sim.mallets[i].position, held ? 0.004f : 0f);
            }
            float speed = sim.puck.velocity.magnitude;
            if (view.trail != null) view.trail.emitting = speed > 2.2f && puckHand < 0;
            sfx.Tick(speed, puckHand < 0 && phase != Phase.Goal);

            goalFlashA = Mathf.MoveTowards(goalFlashA, 0, dt * 0.8f);
            goalFlashB = Mathf.MoveTowards(goalFlashB, 0, dt * 0.8f);
            var mat = view.surface;
            mat.SetVector(PuckId, new Vector4(sim.puck.position.x, sim.puck.position.y, lift > 0.05f ? 0.3f : 1f, speed));
            mat.SetVector(MalletAId, sim.mallets[0].position);
            mat.SetVector(MalletBId, sim.mallets[1].position);
            mat.SetFloat(AirId, sim.airOn ? 1f : 0f);
            mat.SetVector(FlashId, new Vector4(goalFlashA, goalFlashB, 0, 0));
        }

        void Rumble(float strength)
        {
            var ht = HandTracking.Instance;
            if (ht == null || malletHand < 0 || !ht.Get((HandSide)malletHand).isController) return;
            var c = malletHand == 0 ? OVRInput.Controller.LTouch : OVRInput.Controller.RTouch;
            OVRInput.SetControllerVibration(0.6f, 0.3f + 0.7f * strength, c);
            CancelInvoke(nameof(StopRumble));
            Invoke(nameof(StopRumble), 0.06f + 0.06f * strength);
        }

        void StopRumble()
        {
            OVRInput.SetControllerVibration(0, 0, OVRInput.Controller.LTouch);
            OVRInput.SetControllerVibration(0, 0, OVRInput.Controller.RTouch);
        }

        void UpdateScoreboards()
        {
            string a = ColorUtility.ToHtmlStringRGB(AirHockeyTableBuilder.ColorA), b = ColorUtility.ToHtmlStringRGB(AirHockeyTableBuilder.ColorB);
            if (view.scoreBoards[0] != null) view.scoreBoards[0].text = $"<color=#{a}>{score[0]}</color> : <color=#{b}>{score[1]}</color>";
            if (view.scoreBoards[1] != null) view.scoreBoards[1].text = $"<color=#{b}>{score[1]}</color> : <color=#{a}>{score[0]}</color>";
        }

        void SetStatus(Side side, string text)
        {
            if (view.status[(int)side] != null) view.status[(int)side].text = text;
        }

        void CheckButtons()
        {
            var ht = HandTracking.Instance;
            if (ht == null) return;
            for (int h = 0; h < 2; h++)
            {
                var s = ht.Get((HandSide)h);
                if (!s.tracked) continue;
                bool desktopClick = !DesktopRig.XRActive && Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame;
                if (DesktopRig.XRActive || desktopClick)
                {
                    Vector3 tip = DesktopRig.XRActive ? s.indexTip : s.palm;
                    foreach (var b in new[] { view.practiceButtons[Me], view.rematchButtons[Me], view.exitButtons[Me] })
                        if (b.Check(tip)) sfx.Click(b.transform.position);
                }
            }
        }

        void KeyboardShortcuts()
        {
            var kb = Keyboard.current;
            if (kb == null) return;
            if (kb.pKey.wasPressedThisFrame) StartPractice();
            if (kb.rKey.wasPressedThisFrame) RequestRematch();
        }

        void PutDesktopCameraAtEnd(Side side)
        {
            var cam = Camera.main;
            if (cam == null) return;
            var rig = cam.transform.root;
            float s = side == Side.A ? -1f : 1f;
            Vector3 eye = view.ToWorld(new Vector2(0, s * (sim.spec.HalfLength + 0.55f)), 0.62f);
            Vector3 look = view.ToWorld(new Vector2(0, -s * 0.2f));
            var desk = FindAnyObjectByType<DesktopRig>();
            if (desk != null) desk.Teleport(eye, Quaternion.LookRotation(look - eye));
            else rig.SetPositionAndRotation(eye, Quaternion.LookRotation(look - eye));
        }
    }
}
