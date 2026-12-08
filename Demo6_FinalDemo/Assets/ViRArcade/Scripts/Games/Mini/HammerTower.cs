using TMPro;
using UnityEngine;

namespace ViR.Mini
{
    /// <summary>
    /// HAMMER TOWER: a fairground high striker with a twist. Grab the big mallet anywhere on its handle (grip),
    /// swing it down on the red pad, and the puck shoots up the tower: how high depends on how fast the mallet
    /// head was going when it hit. The goal isn't to hit as hard as you can: each swing a glowing TARGET sits at a
    /// different height, and you score by how close the puck's peak gets to it (a bullseye scores a bonus; the
    /// bell only rings if the target's at the top). The numbers on the tower show what a swing that peaks there
    /// would score for the target that's up. Three swings each; 2 PLAYER takes turns (with a friend on the link
    /// your swings fire the puck on both sides; on one headset you pass the mallet) and the best total wins. The
    /// score card beside the tower keeps every swing. The mallet goes back in its rack after the game.
    /// </summary>
    public class HammerTower : VersusGame
    {
        const float TowerZ = -0.45f, TowerBottom = 0.35f, TowerTop = 3.2f, PadZ = 0.2f, PadTop = 0.16f;
        const float Handle = 0.72f, FullSpeed = 9f, MinSpeed = 1.5f, PuckGravity = 9f;
        const byte EvSwing = 1;
        static readonly Vector3 RackSpot = new Vector3(-0.6f, 0f, 0.35f);

        protected override byte Channel => 10;
        protected override float Duration => 0f;
        protected override string HowTo => "Grab the mallet and hit the pad just hard enough\nto send the puck to the TARGET. Three swings each.";
        /// <summary>Where the target sits for each swing (a fraction of the tower), the same for both players.</summary>
        static readonly float[] Targets = { 0.5f, 0.8f, 0.35f, 1f, 0.65f, 0.25f };
        const float Bullseye = 0.04f, ScoreRange = 0.35f;
        Transform target;
        TextMeshPro targetText;
        float targetY = -1f;
        float gripAt = 0.08f;   // how far up the handle your hand is (metres from the end)
        protected override Vector3[] StartPosts => new[] { new Vector3(0.85f, 0f, 0.5f), new Vector3(-1.05f, 0f, 0.5f) };
        protected override bool UsesPlayerCount => true;   // 1 PLAYER / 2 PLAYER (take turns on the pad)
        /// <summary>Where each of you waits, either side of the pad (step up to the pad on your swing).</summary>
        protected override Vector3[] SeatSpots => new[] { new Vector3(0.6f, 0f, 0.85f), new Vector3(-0.6f, 0f, 0.85f) };

        Transform mallet, malletHead, puck, bell, pad;
        TextMeshPro rankText, turnText;
        readonly TextMeshPro[] bandLabels = new TextMeshPro[10];
        readonly TextMeshPro[,] cardCells = new TextMeshPro[3, 5];   // header + two rows: name, swing 1-3, total
        readonly int[,] swingPts = new int[2, 3];
        readonly int[] swingsBy = new int[2];
        float labelsFor = -9f;
        readonly Renderer[] bands = new Renderer[10];
        readonly Material[] bandOn = new Material[10], bandBase = new Material[10];
        int holdHand = -1;
        Vector3 headPrev, headVel;
        bool hadHead;
        float puckY = TowerBottom, puckV, puckPeak, swingCool, bellRing, rankShow;
        int swing;            // swings taken in this game (both players, in turn order)
        readonly int[] totals = new int[2];
        AudioClip thwack, ding, whoosh, grabClip, clunk;

        bool TwoUp => ctx != null && ctx.twoPlayerMode;
        int Swings => TwoUp ? 6 : 3;
        /// <summary>Whose swing it is (P1 first; with one player always row 0).</summary>
        int Up => TwoUp ? Mathf.Min(swing, Swings - 1) % 2 : 0;
        /// <summary>The mallet's yours to swing (with a friend on the link they swing their own turns).</summary>
        bool MyTurn => playing && swing < Swings && (!TwoUp || !friendHere || swing % 2 == Seat);
        string Name(int p) => TwoUp ? $"P{p + 1}" : "YOU";

        // ---------------------------------------------------------------- build

        protected override void BuildGame(Transform root)
        {
            HideCounter();
            Color a = cfg.primaryColor, b = cfg.secondaryColor;
            thwack = MiniAudio.Make("Thwack", 0.35f, t => 0.5f * Mathf.Sin(2 * Mathf.PI * (120f + 300f * Mathf.Exp(-t * 25f)) * t) * Mathf.Exp(-t * 9f) + 0.25f * (Mathf.PerlinNoise(t * 4000f, 0.3f) - 0.5f) * Mathf.Exp(-t * 30f));
            ding = MiniAudio.Make("Bell", 2.2f, t => 0.3f * (Mathf.Sin(2 * Mathf.PI * 1320f * t) + 0.5f * Mathf.Sin(2 * Mathf.PI * 2640f * t * 1.003f) + 0.3f * Mathf.Sin(2 * Mathf.PI * 3960f * t)) * Mathf.Exp(-t * 1.8f));
            whoosh = MiniAudio.Make("Up", 0.5f, t => 0.2f * Mathf.Sin(2 * Mathf.PI * (300f + 1600f * t) * t) * Mathf.Exp(-t * 4f));
            grabClip = MiniAudio.Tone(60, 0.12f, 18f);
            clunk = MiniAudio.Bonk();

            var red = kit.Surface(new Color(0.85f, 0.12f, 0.15f), new Color(0.15f, 0.01f, 0.02f), Env, 0.6f, Palette.Pink);
            var cream = kit.Surface(new Color(0.96f, 0.9f, 0.78f), new Color(0.08f, 0.07f, 0.05f), Env, 0.4f, Color.white);
            var wood = kit.Surface(new Color(0.5f, 0.3f, 0.15f), Color.black, Env, 0.5f, Palette.Warm);
            var dark = kit.Surface(Palette.Deep, Color.black, Env, 0.5f, b);
            var gold = kit.Surface(new Color(1f, 0.78f, 0.25f), new Color(0.35f, 0.22f, 0.02f), Env, 1.2f, Palette.Lemon);
            var metal = kit.Surface(new Color(0.6f, 0.62f, 0.68f), Color.black, Env, 1.2f, Color.white);

            // The base platform and the pad you hit
            VisualKit.Box(root, "Platform", new Vector3(0, 0.05f, -0.05f), new Vector3(0.9f, 0.1f, 1.0f), wood);
            pad = VisualKit.Group(root, "Pad", new Vector3(0, 0.1f, PadZ));
            VisualKit.Primitive(PrimitiveType.Cylinder, pad, "Rubber", new Vector3(0, 0.03f, 0), new Vector3(0.36f, 0.03f, 0.36f), red);
            kit.Ring(pad, "Target", new Vector3(0, 0.062f, 0), 0.12f, Palette.Lemon, Env, 0.01f);
            kit.Ring(pad, "Target2", new Vector3(0, 0.062f, 0), 0.06f, Palette.White, Env, 0.008f);
            VisualKit.Box(root, "Lever", new Vector3(0, 0.12f, (PadZ + TowerZ) * 0.5f), new Vector3(0.08f, 0.04f, PadZ - TowerZ), metal);

            // The tower: a tall striped board with a height scale, the rail, the puck and the bell
            VisualKit.Box(root, "Board", new Vector3(0, (TowerTop + 0.1f) * 0.5f, TowerZ - 0.06f), new Vector3(0.55f, TowerTop + 0.1f, 0.06f), red);
            for (int i = 0; i < 10; i++)
            {
                float y0 = TowerBottom + (TowerTop - 0.25f - TowerBottom) * i / 10f, h = (TowerTop - 0.25f - TowerBottom) / 10f;
                var band = VisualKit.Box(root, "Band", new Vector3(0, y0 + h * 0.5f, TowerZ - 0.025f), new Vector3(0.5f, h - 0.02f, 0.01f), i % 2 == 0 ? cream : red);
                bands[i] = band.GetComponent<Renderer>();
                bandBase[i] = i % 2 == 0 ? cream : red;
                bandOn[i] = kit.Neon(Color.Lerp(Palette.Mint, Palette.Pink, i / 9f), Env, 1.6f);
                // What a swing peaking here scores (rewritten whenever the target moves)
                var lbl = VisualKit.Text(root, "", new Vector3(0.165f, y0 + h * 0.5f, TowerZ - 0.015f), 0.042f, i % 2 == 0 ? Palette.Deep : Palette.White, 0.15f, true);
                lbl.transform.localRotation = Quaternion.Euler(0, 180, 0);
                lbl.rectTransform.sizeDelta = new Vector2(0.15f, h * 0.9f);
                lbl.enableAutoSizing = true;
                lbl.fontSizeMax = lbl.fontSize;
                lbl.fontSizeMin = lbl.fontSize * 0.5f;
                bandLabels[i] = lbl;
            }
            VisualKit.Box(root, "Rail", new Vector3(0, (TowerTop + TowerBottom) * 0.5f, TowerZ), new Vector3(0.025f, TowerTop - TowerBottom, 0.025f), metal);
            puck = VisualKit.Primitive(PrimitiveType.Cylinder, root, "Puck", new Vector3(0, TowerBottom, TowerZ + 0.03f), new Vector3(0.12f, 0.04f, 0.12f), kit.Neon(Palette.Lemon, Env, 1.8f)).transform;
            kit.Halo(puck, Vector3.zero, 2f, Palette.Lemon, Env, 0.6f);
            bell = VisualKit.Group(root, "Bell", new Vector3(0, TowerTop + 0.05f, TowerZ + 0.02f));
            VisualKit.Primitive(PrimitiveType.Sphere, bell, "Dome", Vector3.zero, new Vector3(0.24f, 0.18f, 0.24f), gold);
            VisualKit.Primitive(PrimitiveType.Cylinder, bell, "Lip", new Vector3(0, -0.06f, 0), new Vector3(0.26f, 0.01f, 0.26f), gold);
            kit.Halo(bell, Vector3.zero, 0.9f, Palette.Lemon, Env, 0.5f);
            ArcadeDecor.MarqueeBulbs(kit, VisualKit.Group(root, "Bulbs", new Vector3(0, (TowerTop + TowerBottom) * 0.5f, TowerZ - 0.02f), Quaternion.Euler(0, 180, 0)), Vector3.zero, 0.62f, TowerTop - TowerBottom + 0.1f, Palette.Lemon, Env, 0.14f);
            var mq = root.Find("Marquee");
            if (mq != null) mq.localPosition = new Vector3(0, TowerTop + 0.45f, TowerZ);

            BuildScoreCard(root, a, b, dark, wood);
            turnText = VisualKit.Text(root, "", new Vector3(0, 0.25f, PadZ + 0.32f), 0.05f, Palette.Lemon, 1f, true, Palette.Deep);
            turnText.transform.localRotation = Quaternion.Euler(70, 180, 0);

            // The target: a bright bar right across the tower (in front of the puck) with arrows pointing in, there
            // from the moment you step up, so you know what you're aiming for before your first swing
            target = VisualKit.Group(root, "Target", new Vector3(0, PuckHeight(Targets[0]), TowerZ + TargetOut));
            var tcol = Palette.Cyan;
            VisualKit.Box(target, "Bar", Vector3.zero, new Vector3(0.86f, 0.07f, 0.02f), kit.Neon(tcol, Env, 2.6f));
            foreach (float sx in new[] { -1f, 1f })
                VisualKit.Box(target, "Arrow", new Vector3(sx * 0.5f, 0, 0), new Vector3(0.09f, 0.09f, 0.02f), kit.Neon(tcol, Env, 2.6f), Quaternion.Euler(0, 0, 45));
            kit.Halo(target, Vector3.zero, 2f, tcol, Env, 0.8f);
            target.gameObject.AddComponent<Pulse>().amount = 0.06f;
            targetText = VisualKit.Text(target, "TARGET", new Vector3(-0.76f, 0.0f, 0.01f), 0.06f, tcol, 0.4f, true, Palette.Deep);
            targetText.transform.localRotation = Quaternion.Euler(0, 180, 0);
            targetText.alignment = TextAlignmentOptions.Left;

            // The mallet, standing in its rack
            VisualKit.Box(root, "Rack", RackSpot + new Vector3(0, 0.3f, 0), new Vector3(0.18f, 0.6f, 0.18f), dark);
            kit.Ring(root, "RackRing", RackSpot + new Vector3(0, 0.61f, 0), 0.08f, b, Env, 0.008f);
            mallet = VisualKit.Group(root, "Mallet");
            VisualKit.Primitive(PrimitiveType.Cylinder, mallet, "Handle", new Vector3(0, 0, Handle * 0.5f), new Vector3(0.035f, Handle * 0.5f, 0.035f), wood, Quaternion.Euler(90, 0, 0));
            malletHead = VisualKit.Group(mallet, "Head", new Vector3(0, 0, Handle));
            VisualKit.Primitive(PrimitiveType.Cylinder, malletHead, "Block", Vector3.zero, new Vector3(0.13f, 0.12f, 0.13f), red);
            foreach (float s in new[] { -1f, 1f })
                VisualKit.Primitive(PrimitiveType.Cylinder, malletHead, "Cap", new Vector3(0, s * 0.12f, 0), new Vector3(0.14f, 0.01f, 0.14f), kit.Neon(a, Env, 1.5f));
            VisualKit.Box(mallet, "Grip", new Vector3(0, 0, 0.08f), new Vector3(0.042f, 0.042f, 0.14f), kit.Surface(new Color(0.1f, 0.1f, 0.12f), Color.black, Env, 0.4f, b));
            RestMallet(true);
            ResetTower();
            LabelTower(Targets[0]);
        }

        /// <summary>
        /// The score card on a post beside the tower (where the plain score screen used to be): your last swing's
        /// verdict, the big score (and the 3-2-1), and every swing for each player.
        /// </summary>
        void BuildScoreCard(Transform root, Color a, Color b, Material dark, Material wood)
        {
            const float W = 0.76f, H = 0.92f;
            var card = VisualKit.Group(root, "ScoreCard", new Vector3(0.78f, 1.6f, TowerZ + 0.05f), Quaternion.Euler(0, -20f, 0));
            VisualKit.Box(card, "Back", new Vector3(0, 0, -0.03f), new Vector3(W + 0.06f, H + 0.06f, 0.03f), wood);
            VisualKit.Box(card, "Face", new Vector3(0, 0, -0.012f), new Vector3(W, H, 0.01f), dark);
            kit.NeonFrame(card, Vector3.zero, W, H, a, Env, 0.008f);
            ArcadeDecor.MarqueeBulbs(kit, VisualKit.Group(card, "Bulbs", new Vector3(0, 0, -0.005f), Quaternion.Euler(0, 180, 0)), Vector3.zero, W + 0.06f, H + 0.06f, Palette.Lemon, Env, 0.1f);
            VisualKit.Box(root, "CardPost", new Vector3(0.78f, 0.57f, TowerZ + 0.02f), new Vector3(0.05f, 1.14f, 0.05f), dark);

            TextMeshPro T(string text, float x, float y, float h, Color c, float w, float boxH)
            {
                var t = VisualKit.Text(card, text, new Vector3(x, y, 0.004f), h, c, w, true);
                t.transform.localRotation = Quaternion.Euler(0, 180, 0);
                t.rectTransform.sizeDelta = new Vector2(w, boxH);
                t.enableAutoSizing = true;
                t.fontSizeMax = h * 10f;
                t.fontSizeMin = h * 4f;
                return t;
            }
            T("SCORE CARD", 0, 0.39f, 0.036f, Palette.Lemon, 0.6f, 0.06f);
            rankText = T("", 0, 0.28f, 0.065f, Palette.White, 0.68f, 0.14f);
            UseOwnScoreboard(card, new Vector3(0, 0.12f, 0.004f), 0.12f, new Vector2(0.6f, 0.15f), new Vector3(0, -0.36f, 0.004f), 0.03f, new Vector2(0.68f, 0.1f));
            float[] colX = { 0.25f, 0.11f, -0.01f, -0.13f, -0.27f };
            float[] colW = { 0.15f, 0.11f, 0.11f, 0.11f, 0.16f };
            float[] rowY = { -0.02f, -0.12f, -0.23f };
            string[] heads = { "", "1", "2", "3", "TOTAL" };
            for (int r = 0; r < 3; r++)
                for (int c = 0; c < 5; c++)
                    cardCells[r, c] = T(r == 0 ? heads[c] : "", colX[c], rowY[r], r == 0 ? 0.03f : 0.05f, r == 0 ? Palette.Lemon : Palette.Cream, colW[c], r == 0 ? 0.05f : 0.1f);
            ShowCard();
        }

        /// <summary>Each player's swings so far (the one who's up in yellow); swings to come show a dash.</summary>
        void ShowCard()
        {
            if (cardCells[1, 0] == null) return;
            for (int p = 0; p < 2; p++)
            {
                bool shown = p == 0 || TwoUp;
                bool up = shown && playing && swing < Swings && p == Up;
                for (int c = 0; c < 5; c++)
                {
                    var t = cardCells[p + 1, c];
                    t.color = up ? Palette.Lemon : Palette.Cream;
                    t.text = !shown ? "" : c == 0 ? Name(p) : c == 4 ? totals[p].ToString() : c - 1 < swingsBy[p] ? swingPts[p, c - 1].ToString() : "–";
                }
            }
        }

        /// <summary>How many points a swing peaking at this fraction of the tower scores against this target.</summary>
        static int PointsFor(float peak, float goal, out bool bull)
        {
            float err = Mathf.Abs(Mathf.Min(1f, peak) - goal);
            bull = err <= Bullseye;
            return Mathf.RoundToInt(1000f * Mathf.Clamp01(1f - Mathf.Max(0f, err - Bullseye) / ScoreRange)) + (bull ? 250 : 0);
        }

        /// <summary>The numbers on the tower: what peaking at each band scores (closer to the target, more points).</summary>
        void LabelTower(float goal)
        {
            if (Mathf.Abs(goal - labelsFor) < 0.004f || bandLabels[0] == null) return;
            labelsFor = goal;
            float span = TowerTop - 0.25f - TowerBottom;
            for (int i = 0; i < 10; i++)
            {
                float y = TowerBottom + span * (i + 0.5f) / 10f;
                float peak = (y - TowerBottom) / (TowerTop - 0.05f - TowerBottom);
                int pts = Mathf.RoundToInt(PointsFor(peak, goal, out _) / 10f) * 10;
                bandLabels[i].text = pts > 0 ? $"{pts}<size=55%> PTS</size>" : "0";
            }
        }

        void RestMallet(bool snap)
        {
            // Head up, standing on its end in the rack
            Vector3 p = RackSpot + new Vector3(0, 0.62f, 0);
            Quaternion r = Quaternion.LookRotation(Vector3.up, Vector3.forward);
            if (snap) mallet.SetLocalPositionAndRotation(p, r);
            else mallet.SetLocalPositionAndRotation(Vector3.Lerp(mallet.localPosition, p, 0.2f), Quaternion.Slerp(mallet.localRotation, r, 0.2f));
        }

        void ResetTower()
        {
            puckY = TowerBottom; puckV = 0f; puckPeak = 0f;
            puck.localPosition = new Vector3(0, puckY, TowerZ + 0.03f);
            LightBands(0f);
            targetY = -1f;
        }

        const float TargetOut = 0.1f;   // the target bar sits this far in front of the tower (clear of the puck)
        /// <summary>This swing's target (before the round starts: the first one, so you can see it as you step up).</summary>
        float TargetFrac => Targets[(playing ? Mathf.Min(swing, Swings - 1) : 0) % Targets.Length];
        float PuckHeight(float frac) => TowerBottom + frac * (TowerTop - 0.05f - TowerBottom);

        /// <summary>Slides the target to this swing's height (and parks it at the bottom between games).</summary>
        void MoveTarget(float dt)
        {
            if (target == null) return;
            // Shown the whole time you're at the game (getting ready, the countdown and every swing), not just once you've swung
            bool show = ctx != null && !IsOver && (!playing || swing < Swings);
            if (target.gameObject.activeSelf != show) target.gameObject.SetActive(show);
            if (!show) { targetY = -1f; return; }
            float want = PuckHeight(TargetFrac);
            // Wait for the puck to come back down before moving it on, so you can see how close you got
            if (puckV != 0f || puckY > TowerBottom + 0.01f) want = targetY < 0f ? want : targetY;
            targetY = targetY < 0f ? want : Mathf.MoveTowards(targetY, want, dt * 2.5f);
            target.localPosition = new Vector3(0, targetY, TowerZ + TargetOut);
            float at = (targetY - TowerBottom) / (TowerTop - 0.05f - TowerBottom);
            targetText.text = at >= 0.99f ? "RING\nTHE BELL" : "TARGET";
            LabelTower(at);
        }

        // ---------------------------------------------------------------- round

        protected override void OnRoundStart()
        {
            swing = 0;
            totals[0] = totals[1] = 0;
            swingsBy[0] = swingsBy[1] = 0;
            System.Array.Clear(swingPts, 0, swingPts.Length);
            rankText.text = "";
            swingCool = 0f;
            ResetTower();
        }

        protected override void OnRoundTick(float dt)
        {
            swingCool -= dt;
            HoldMallet(dt);
            if (swing >= Swings && swingCool <= 0f && puckV == 0f && puckY <= TowerBottom + 0.001f) { GameOver(); return; }
            MoveTarget(dt);
            int n = Mathf.Min(swingsBy[Up] + 1, 3);
            turnText.text = swing >= Swings ? "" : MyTurn ? (swingCool > 0f ? "" : TwoUp ? $"{Name(Up)}: SWING {n} OF 3. HIT THE TARGET!" : $"SWING {n} OF 3: HIT THE TARGET!") : "YOUR FRIEND'S SWING…";
            Tally();
            SendState();
        }

        void HoldMallet(float dt)
        {
            // Pick it up: grip anywhere along the handle, and it stays in your hand right where you took it
            if (holdHand < 0)
            {
                for (int h = 1; h >= 0; h--)
                {
                    if (!Gripping(h) || !PalmLocal(h, out var p)) continue;
                    Vector3 end = mallet.localPosition, axis = mallet.localRotation * Vector3.forward;
                    float along = Mathf.Clamp(Vector3.Dot(p - end, axis), 0.04f, Handle - 0.12f);
                    if ((p - (end + axis * along)).magnitude < 0.15f) { holdHand = h; gripAt = along; hadHead = false; Play(grabClip, 0.4f); break; }
                }
                if (holdHand < 0) { RestMallet(false); return; }
            }
            var s = Hand(holdHand);
            if (!s.tracked || s.GrabStrength < 0.35f) { holdHand = -1; return; }
            Vector3 dir;
            if (s.isController && HandTracking.Instance != null && HandTracking.Instance.TryGetPointer((HandSide)holdHand, out var ray)) dir = transform.InverseTransformDirection(ray.direction);
            else dir = transform.InverseTransformDirection(s.knuckleAxis.sqrMagnitude > 0.01f ? s.knuckleAxis : s.fingerAxis);
            dir.Normalize();
            Vector3 palm = Local(s.palm);
            Vector3 head = palm + dir * (Handle - gripAt);
            if (hadHead && dt > 0f) headVel = Vector3.Lerp(headVel, (head - headPrev) / dt, 0.6f);
            hadHead = true;
            headPrev = head;

            // The head can't go through the pad: a hit when it comes down onto it
            Vector3 padC = pad.localPosition + new Vector3(0, 0.06f, 0);
            bool overPad = new Vector2(head.x - padC.x, head.z - padC.z).magnitude < 0.24f;
            if (overPad && head.y < PadTop + 0.07f)
            {
                if (headVel.y < -MinSpeed && swingCool <= 0f) Strike(-headVel.y);
                head.y = PadTop + 0.07f;
            }
            mallet.localPosition = palm - dir * gripAt;
            mallet.localRotation = Quaternion.LookRotation(head - mallet.localPosition, Vector3.up);
        }

        void Strike(float speed)
        {
            swingCool = 0.8f;
            Play(thwack, 0.9f);
            Buzz(holdHand < 0 ? 1 : holdHand, 1f, 0.15f);
            if (!MyTurn) { turnText.text = "WAIT YOUR TURN!"; return; }
            // Choking up on the handle makes a slower head: scale so a grip anywhere can still reach the top
            float reach = (Handle - gripAt) / (Handle - 0.08f);
            float strength = Mathf.Clamp01((speed / Mathf.Max(0.4f, reach) - MinSpeed) / (FullSpeed - MinSpeed));
            strength = Mathf.Clamp01(strength * 1.04f);
            Fire(Up, strength);
            SendEvent(EvSwing, strength);
        }

        /// <summary>Your score (on one headset with two players, the better total counts for the high score).</summary>
        void Tally() => score = !TwoUp ? totals[0] : friendHere ? totals[Seat] : Mathf.Max(totals[0], totals[1]);

        void Fire(int who, float strength)
        {
            float h = strength * (TowerTop - TowerBottom);
            puckPeak = TowerBottom + h;
            puckV = Mathf.Sqrt(2f * PuckGravity * Mathf.Max(0.01f, h));
            // Score by how close the peak gets to the target (the bell counts as the top)
            float goal = TargetFrac, peak = Mathf.Min(1f, strength / 0.98f), err = Mathf.Abs(peak - goal);
            int pts = PointsFor(peak, goal, out bool bull);
            totals[who] += pts;
            if (swingsBy[who] < 3) swingPts[who, swingsBy[who]++] = pts;
            swing++;
            swingCool = Mathf.Max(swingCool, 1.6f);
            rankShow = 3f;
            string verdict = bull ? "<color=#FFE45C>BULLSEYE!</color>" : err < 0.1f ? "SO CLOSE!" : peak > goal ? "TOO STRONG!" : "TOO SOFT!";
            rankText.text = (TwoUp ? $"{Name(who)}  " : "") + verdict + $"  <size=80%>+{pts}</size>";
            Play(whoosh, 0.5f);
        }

        protected override void OnFriendEvent(int seat, byte code, float value)
        {
            if (code == EvSwing && playing) { Fire(seat, value); Play(thwack, 0.6f); }
        }

        protected override void OnFriendState(int seat, int theirScore, float theirTime, float[] extra) => totals[seat] = Mathf.Max(totals[seat], theirScore);

        void LightBands(float y)
        {
            float span = TowerTop - 0.25f - TowerBottom;
            for (int i = 0; i < 10; i++)
            {
                float top = TowerBottom + span * (i + 0.5f) / 10f;
                var want = y >= top ? bandOn[i] : bandBase[i];
                if (bands[i].sharedMaterial != want) bands[i].sharedMaterial = want;
            }
        }

        protected override void LateUpdate()
        {
            base.LateUpdate();
            float dt = Time.deltaTime;
            // The puck flies up, kisses its peak (rings the bell at the top), and slides back down
            if (puckV != 0f || puckY > TowerBottom)
            {
                puckV -= PuckGravity * dt;
                puckY += puckV * dt;
                if (puckY >= TowerTop - 0.05f && puckV > 0f) { puckY = TowerTop - 0.05f; puckV = -0.5f; bellRing = 1.5f; Play(ding, 0.9f); }
                if (puckY <= TowerBottom) { puckY = TowerBottom; if (puckV < -1f) Play(clunk, 0.3f); puckV = 0f; }
                puck.localPosition = new Vector3(0, puckY, TowerZ + 0.03f);
                LightBands(Mathf.Max(puckY, puckPeak * (puckV <= 0f ? 1f : 0f)));
            }
            if (bellRing > 0f)
            {
                bellRing -= dt;
                bell.localRotation = Quaternion.Euler(0, 0, Mathf.Sin(bellRing * 40f) * 12f * bellRing);
            }
            if (rankShow > 0f) { rankShow -= dt; if (rankShow <= 0f && rankText != null) rankText.text = ""; }
            // Not playing (no one at it, or the game's over): the mallet goes back in its rack
            if (ctx == null || !playing) { holdHand = -1; RestMallet(false); }
            if (!playing && Application.isPlaying) MoveTarget(dt);
        }

        protected override void OnRoundStop()
        {
            holdHand = -1;
            turnText.text = "";
        }

        protected override string FinalText => TwoUp ? $"{totals[0]} – {totals[1]}" : totals[0].ToString();

        protected override string OverLine(bool best)
        {
            ShowCard();
            if (!TwoUp) return base.OverLine(best);
            return totals[0] == totals[1] ? "IT'S A TIE!" : $"<color=#FFE45C>{Name(totals[0] > totals[1] ? 0 : 1)} WINS!</color>";
        }

        protected override void ShowScore()
        {
            Tally();
            scoreText.text = totals[Up].ToString();
            infoText.text = TwoUp ? $"{Name(Up)} UP   ·   SWING {Mathf.Min(swing + 1, Swings)}/{Swings}   ·   HIGH {HighScore}" : $"SWING {Mathf.Min(swingsBy[0] + 1, 3)} OF 3   ·   HIGH {HighScore}";
            ShowCard();
        }

        protected override void ShowAttract()
        {
            base.ShowAttract();
            totals[0] = totals[1] = 0;
            swingsBy[0] = swingsBy[1] = 0;
            ShowCard();
        }

        /// <summary>Editor stills: the mallet up over your shoulder and the puck racing up.</summary>
        public void PreviewPlaying()
        {
            mallet.SetLocalPositionAndRotation(new Vector3(0.1f, 1.35f, 0.62f), Quaternion.LookRotation(new Vector3(-0.05f, 0.6f, -0.8f)));
            puckY = 2.3f; puckPeak = 2.6f;
            puck.localPosition = new Vector3(0, puckY, TowerZ + 0.03f);
            LightBands(puckY);
            rankText.text = "SO CLOSE!  <size=80%>+812</size>";
            turnText.text = "SWING 2 OF 3: HIT THE TARGET!";
            target.gameObject.SetActive(true);
            target.localPosition = new Vector3(0, PuckHeight(0.8f), TowerZ + TargetOut);
            LabelTower(0.8f);
            swingsBy[0] = 2; swingPts[0, 0] = 635; swingPts[0, 1] = 812; totals[0] = 1447;
            ShowCard();
            scoreText.text = "1,447";
            infoText.text = "SWING 2 OF 3   ·   HIGH 2,630";
        }
    }
}
