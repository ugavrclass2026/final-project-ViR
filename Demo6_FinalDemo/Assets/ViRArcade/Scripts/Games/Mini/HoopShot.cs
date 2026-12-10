using System.Collections.Generic;
using UnityEngine;

namespace ViR.Mini
{
    /// <summary>
    /// HOOP SHOT, 1-2 players: two hoops side by side. Grab a ball off your rack (grip or trigger) and throw
    /// it through your hoop: 2 points, 3 from behind the line. 45 seconds. When your friend presses PLAY here
    /// they take the second hoop, both rounds restart together, and each of you sees the other's balls and
    /// score live (channel 5). Highest score wins.
    /// </summary>
    /// <summary>
    /// HOOP SHOT, 1-2 players, in an arcade cage: a net all around and over each hoop, and a ramp that rolls
    /// every ball back down to the tray in front of you. A stopper gate holds the balls back; START drops it
    /// and they roll to you, time up raises it again. Baskets are 2 points, 3 in the last 10 seconds. When
    /// your friend presses PLAY here they take the second cage, both rounds start together, and each of you
    /// sees the other's balls and score live (channel 5). Highest score wins.
    /// </summary>
    public class HoopShot : MiniGame, ISharedGame
    {
        /// <summary>Machine-local x of the second hoop (player two stands in front of it).</summary>
        public const float LaneTwoX = -1.3f;
        static readonly float[] LaneX = { 0f, LaneTwoX };
        const int PerLane = 4;
        const float BallR = 0.1f, RimR = 0.21f, Gravity = 9.81f, RimY = 2.0f, RimZ = -1.25f;
        const float BoardZ = -1.52f, HalfLane = 0.65f, FarZ = -1.92f, RoofY = 3.1f, RoofFrontZ = -0.55f;
        // The ramp runs from high at the back down to the tray at the front; the gate sits at its foot.
        const float RampTopZ = -1.92f, RampTopY = 1.25f, RampLowZ = -0.25f, TrayY = 0.86f, TrayLip = 0.3f;
        const float GateZ = -0.3f, GateHeight = 0.22f, BonusTime = 10f, SpotZ = 0.85f;
        // Ball feel: a hollow ball's spin pulls it sideways in the air (Magnus), and contacts trade spin for
        // speed. Tuned to look like a real basketball, not to be exact.
        const float MagnusK = 0.006f, SpinDrag = 0.15f, RimTube = 0.012f;
        const byte Channel = 5;
        const byte MsgState = 0, MsgRestart = 1;

        class Ball
        {
            public Transform t;
            public Vector3 pos, vel;
            public int held = -1;          // hand holding it, or -1
            public bool live, scored;      // thrown this round / already counted
            public int lane, slot;
            public Vector3 spin;           // angular velocity, rad/s (machine space)
            public Quaternion rot = Quaternion.identity;
            public readonly List<(Vector3 p, Vector3 f, float t)> trail = new List<(Vector3, Vector3, float)>();
        }

        readonly Ball[] balls = new Ball[PerLane * 2];
        readonly bool[] grabWas = new bool[2];
        readonly Transform[] nets = new Transform[2];
        readonly Transform[] gates = new Transform[2];
        readonly float[] gateH = { GateHeight, GateHeight };
        readonly bool[] released = new bool[2];
        readonly float[] netFlash = new float[2];
        readonly TMPro.TextMeshPro[] boardScore = new TMPro.TextMeshPro[2];
        AudioClip swish, bounce, grab, gateClip;
        int myLane;
        int friendScore;
        float friendTime;
        bool friendHere;
        float sendIn;
        bool hadCtx;

        static ArcadeSession Session => ArcadeSession.Instance;
        bool Versus => Session != null && Session.Connected && ctx != null && ctx.twoPlayerMode && ctx.friendHere();

        protected override string HowTo => "Grab a ball from the tray and shoot!  3 points in the last 10 s";
        protected override string FinalText => "0:00";

        /// <summary>1 PLAYER and 2 PLAYER side by side in the middle, between the two cages.</summary>
        protected override Vector3[] StartPosts => new[] { new Vector3(LaneTwoX * 0.5f + 0.14f, 0f, 0.45f), new Vector3(LaneTwoX * 0.5f - 0.14f, 0f, 0.45f) };
        protected override bool UsesPlayerCount => true;
        protected override Vector3[] SeatSpots => new[] { new Vector3(LaneX[0], 0f, SpotZ), new Vector3(LaneX[1], 0f, SpotZ) };
        protected override bool OwnSeatCircles => true;   // the pulsing P1 / P2 circles in front of each cage

        TMPro.TextMeshPro clockText, periodText;

        /// <summary>
        /// A real arcade scoreboard on a pole between the two cages, standing on the inner tray railings in
        /// front of the nets so nothing is in the way: the clock on top, P1 and P2 underneath, and a message
        /// strip. The booth's score and info lines are routed here.
        /// </summary>
        void BuildScoreboard(Transform root, Material dark)
        {
            const float W = 0.5f, H = 0.5f;
            float cx = (LaneX[0] + LaneX[1]) * 0.5f, cz = (RampLowZ + TrayLip) * 0.5f, bottom = TrayY + 0.3f, cy = bottom + H * 0.5f;
            var sb = VisualKit.Group(root, "Scoreboard", new Vector3(cx, cy, cz));
            sb.localRotation = Quaternion.Euler(-8f, 0, 0); // tipped back a little, toward your eyes
            var face = kit.Surface(new Color(0.03f, 0.02f, 0.05f), Color.black, Env, 0.4f, Palette.Purple);
            VisualKit.Box(sb, "Case", new Vector3(0, 0, -0.03f), new Vector3(W, H, 0.05f), dark);
            VisualKit.Box(sb, "Face", new Vector3(0, 0, 0.001f), new Vector3(W - 0.04f, H - 0.04f, 0.004f), face);
            kit.NeonFrame(sb, new Vector3(0, 0, 0.006f), W - 0.01f, H - 0.01f, Palette.Lemon, Env, 0.008f);
            TMPro.TextMeshPro T(string t, float x, float y, float h, Color c, float w)
            {
                var tm = VisualKit.Text(sb, t, new Vector3(x, y, 0.01f), h, c, w, true, c);
                tm.transform.localRotation = Quaternion.Euler(0, 180, 0);
                return tm;
            }
            // You face -Z, so +x is your left: P1 (the left cage) on the left.
            T("TIME", 0f, 0.19f, 0.035f, Palette.White, 0.3f);
            clockText = T("0:45", 0f, 0.105f, 0.1f, Palette.Lemon, 0.44f);
            T("P1", 0.115f, 0.005f, 0.035f, cfg.primaryColor, 0.2f);
            T("P2", -0.115f, 0.005f, 0.035f, cfg.secondaryColor, 0.2f);
            boardScore[0] = T("0", 0.115f, -0.085f, 0.1f, Palette.Warm, 0.22f);
            boardScore[1] = T("0", -0.115f, -0.085f, 0.1f, Palette.Warm, 0.22f);
            VisualKit.Box(sb, "Divider", new Vector3(0, -0.04f, 0.006f), new Vector3(0.006f, 0.17f, 0.004f), kit.Neon(Palette.Lemon, Env, 0.6f));
            periodText = T("", 0f, -0.19f, 0.026f, Palette.Cyan, W - 0.06f);
            periodText.enableAutoSizing = true;
            periodText.fontSizeMax = 0.26f;
            periodText.fontSizeMin = 0.1f;
            periodText.textWrappingMode = TMPro.TextWrappingModes.NoWrap;
            scoreText = clockText;   // countdown / READY / time
            infoText = periodText;   // messages
            // The pole it stands on, between the two railings
            VisualKit.Primitive(PrimitiveType.Cylinder, root, "ScorePole", new Vector3(cx, (TrayY + bottom) * 0.5f, cz - 0.03f), new Vector3(0.035f, (bottom - TrayY) * 0.5f, 0.035f), dark);
            VisualKit.Box(root, "ScoreFoot", new Vector3(cx, TrayY + 0.01f, cz - 0.03f), new Vector3(0.06f, 0.02f, TrayLip - RampLowZ), dark);
        }

        protected override void ShowAttract()
        {
            if (clockText == null) return;
            clockText.text = "0:45";
            boardScore[0].text = boardScore[1].text = "0";
            periodText.text = HighScore > 0 ? $"HIGH SCORE {HighScore}  ·  PRESS START" : "PRESS START";
        }

        static Vector3 Rim(int lane) => new Vector3(LaneX[lane], RimY, RimZ);

        /// <summary>Height of the ramp / tray surface at machine-local z.</summary>
        static float Ground(float z) =>
            z >= RampLowZ ? TrayY : Mathf.Lerp(RampTopY, TrayY, Mathf.InverseLerp(RampTopZ, RampLowZ, z));

        static readonly Vector3 RampNormal = new Vector3(0, RampTopZ - RampLowZ, -(RampTopY - TrayY)).normalized * -1f;

        /// <summary>Where a ball waits behind the closed gate.</summary>
        static Vector3 RestPos(int lane, int slot) =>
            new Vector3(LaneX[lane] + (slot - (PerLane - 1) * 0.5f) * 0.25f, Ground(GateZ - BallR) + BallR + 0.01f, GateZ - BallR - 0.01f);

        protected override void BuildGame(Transform root)
        {
            Color a = cfg.primaryColor, b = cfg.secondaryColor;
            var dark = kit.Surface(Palette.Deep, Color.black, Env, 0.5f, b);
            var body = kit.Surface(Palette.Plum, Color.black, Env, 0.8f, b);
            var rampMat = kit.Surface(Palette.Deep, Palette.Glow(Palette.Plum, 0.25f), Env, 0.6f, a);
            swish = MiniAudio.Swish();
            bounce = MiniAudio.Bonk();
            grab = MiniAudio.Tone(72, 0.1f, 25f);
            gateClip = MiniAudio.Arp(new[] { 60, 67 }, 0.07f);
            var ballMat = new[] { kit.Neon(Palette.Warm, Env, 1.2f), kit.Neon(Palette.Cyan, Env, 1.2f) };
            var seam = kit.Neon(Palette.Deep, Env, 0.3f);

            // The booth's marquee would sit right in your shot: lift it onto the cage roof.
            var mq = root.Find("Marquee");
            if (mq != null) mq.localPosition = new Vector3(LaneTwoX * 0.5f, RoofY + 0.32f, RoofFrontZ);
            // The booth's own score screen is replaced by a real scoreboard between the hoops
            var post = root.Find("ScorePost");
            if (post != null) post.gameObject.SetActive(false);
            BuildScoreboard(root, dark);

            // Where each player stands: a glowing circle on the floor in front of each cage
            for (int lane = 0; lane < 2; lane++)
            {
                Color c = lane == 0 ? a : b;
                var spot = kit.Ring(root, "PlayerSpot", new Vector3(LaneX[lane], 0.014f, SpotZ), 0.28f, c, Env, 0.012f);
                spot.AddComponent<Pulse>().amount = 0.05f;
                var lbl = VisualKit.Text(root, lane == 0 ? "P1" : "P2", new Vector3(LaneX[lane], 0.016f, SpotZ), 0.16f, c, 0.4f, true, c);
                lbl.transform.localRotation = Quaternion.Euler(90, 180, 0);
            }

            float rampLen = new Vector2(RampLowZ - RampTopZ, RampTopY - TrayY).magnitude;
            float rampTilt = Mathf.Atan2(RampTopY - TrayY, RampLowZ - RampTopZ) * Mathf.Rad2Deg;
            float netH = RoofY - TrayY;

            for (int lane = 0; lane < 2; lane++)
            {
                float x = LaneX[lane];
                Color col = lane == 0 ? a : b;
                var netMat = kit.Neon(Color.Lerp(col, Palette.White, 0.35f), Env, 0.45f);
                // Lane two gets its own counter (lane one uses the booth's)
                if (lane == 1)
                {
                    VisualKit.Box(root, "Counter2", new Vector3(x, 0.42f, 0), new Vector3(1.2f, 0.84f, 0.7f), body);
                    kit.NeonTube(root, new Vector3(x - 0.6f, 0.845f, 0.355f), new Vector3(x + 0.6f, 0.845f, 0.355f), b, Env, 0.012f, halo: false);
                    ArcadeDecor.CoinDoor(kit, root, new Vector3(x, 0.35f, 0.356f), Env);
                }

                // ---- the cage: a base under the ramp, the ramp, the tray, side panels and nets
                VisualKit.Box(root, "CageBase", new Vector3(x, 0.42f, (FarZ - 0.35f) * 0.5f), new Vector3(1.3f, 0.84f, -FarZ - 0.35f), body);
                VisualKit.Box(root, "Ramp", new Vector3(x, (RampTopY + TrayY) * 0.5f - 0.016f, (RampTopZ + RampLowZ) * 0.5f),
                    new Vector3(1.3f, 0.03f, rampLen), rampMat, Quaternion.Euler(rampTilt, 0, 0));
                VisualKit.Box(root, "Tray", new Vector3(x, TrayY - 0.016f, (RampLowZ + TrayLip) * 0.5f), new Vector3(1.3f, 0.03f, TrayLip - RampLowZ), rampMat);
                VisualKit.Box(root, "TrayLip", new Vector3(x, TrayY + 0.04f, TrayLip + 0.01f), new Vector3(1.3f, 0.08f, 0.02f), dark);
                kit.NeonTube(root, new Vector3(x - 0.65f, TrayY + 0.085f, TrayLip + 0.01f), new Vector3(x + 0.65f, TrayY + 0.085f, TrayLip + 0.01f), col, Env, 0.014f, halo: false);
                // Railings down both sides of the tray, where the balls come out to you
                var railMat = kit.Surface(new Color(0.75f, 0.75f, 0.8f), Color.black, Env, 1.1f, Color.white);
                for (int side = -1; side <= 1; side += 2)
                {
                    float rx = x + side * (HalfLane - 0.02f);
                    foreach (float rz in new[] { RampLowZ, TrayLip })
                        VisualKit.Primitive(PrimitiveType.Cylinder, root, "RailPost", new Vector3(rx, TrayY + 0.13f, rz), new Vector3(0.022f, 0.13f, 0.022f), railMat);
                    foreach (float ry in new[] { TrayY + 0.13f, TrayY + 0.26f })
                        VisualKit.Primitive(PrimitiveType.Cylinder, root, "Rail", new Vector3(rx, ry, (RampLowZ + TrayLip) * 0.5f), new Vector3(0.02f, (TrayLip - RampLowZ) * 0.5f, 0.02f), railMat, Quaternion.Euler(90, 0, 0));
                }
                for (int side = -1; side <= 1; side += 2)
                {
                    float wx = x + side * HalfLane;
                    // Solid lower panel (hides the wedge under the ramp), then net up to the roof
                    VisualKit.Box(root, "SidePanel", new Vector3(wx, (RampTopY + 0.05f) * 0.5f, (FarZ + RampLowZ) * 0.5f),
                        new Vector3(0.03f, RampTopY + 0.05f, RampLowZ - FarZ), body);
                    VisualKit.MeshObject(root, "SideNet", MeshFactory.Net(RampLowZ - FarZ, netH), netMat,
                        new Vector3(wx, TrayY + netH * 0.5f, (FarZ + RampLowZ) * 0.5f), Quaternion.Euler(0, 90, 0), Vector3.one);
                    // Frame: front post, roof rail
                    kit.NeonTube(root, new Vector3(wx, TrayY, RampLowZ), new Vector3(wx, RoofY, RampLowZ), col, Env, 0.022f, halo: false);
                    kit.NeonTube(root, new Vector3(wx, RoofY, FarZ), new Vector3(wx, RoofY, RampLowZ), col, Env, 0.022f, halo: false);
                    kit.NeonTube(root, new Vector3(wx, 0, FarZ), new Vector3(wx, RoofY, FarZ), col, Env, 0.022f, halo: false);
                }
                VisualKit.MeshObject(root, "BackNet", MeshFactory.Net(HalfLane * 2f, RoofY - RampTopY), netMat,
                    new Vector3(x, (RoofY + RampTopY) * 0.5f, FarZ), Quaternion.identity, Vector3.one);
                VisualKit.MeshObject(root, "RoofNet", MeshFactory.Net(HalfLane * 2f, RoofFrontZ - FarZ), netMat,
                    new Vector3(x, RoofY, (FarZ + RoofFrontZ) * 0.5f), Quaternion.Euler(90, 0, 0), Vector3.one);
                kit.NeonTube(root, new Vector3(x - HalfLane, RoofY, RoofFrontZ), new Vector3(x + HalfLane, RoofY, RoofFrontZ), col, Env, 0.022f, halo: false);
                kit.NeonTube(root, new Vector3(x - HalfLane, RoofY, FarZ), new Vector3(x + HalfLane, RoofY, FarZ), col, Env, 0.022f, halo: false);

                // ---- the stopper gate at the foot of the ramp
                gates[lane] = VisualKit.Group(root, "Gate", new Vector3(x, Ground(GateZ), GateZ));
                VisualKit.Box(gates[lane], "Bar", new Vector3(0, -GateHeight * 0.5f, 0), new Vector3(HalfLane * 2f - 0.04f, GateHeight, 0.035f), dark);
                for (int k = 0; k < 6; k++)
                    VisualKit.Box(gates[lane], "Stripe", new Vector3(-0.5f + k * 0.2f, -GateHeight * 0.5f, 0.019f), new Vector3(0.08f, GateHeight * 0.9f, 0.004f),
                        kit.Neon(Palette.Lemon, Env, 0.9f), Quaternion.Euler(0, 0, 30));
                kit.NeonTube(gates[lane], new Vector3(-HalfLane + 0.02f, -0.005f, 0), new Vector3(HalfLane - 0.02f, -0.005f, 0), Palette.Warm, Env, 0.016f, halo: false);
                gates[lane].localPosition = new Vector3(x, Ground(GateZ) + GateHeight, GateZ);

                // ---- backboard, mounted to the back net
                VisualKit.Box(root, "Bracket", new Vector3(x, 2.25f, (BoardZ + FarZ) * 0.5f), new Vector3(0.12f, 0.12f, BoardZ - FarZ), dark);
                VisualKit.Box(root, "Board", new Vector3(x, 2.25f, BoardZ - 0.02f), new Vector3(1.1f, 0.75f, 0.03f), kit.Glass(Palette.WithAlpha(Palette.Deep, 0.5f), col, Env));
                kit.NeonFrame(root, new Vector3(x, 2.25f, BoardZ), 1.1f, 0.75f, col, Env, 0.015f);
                kit.NeonFrame(root, new Vector3(x, 2.13f, BoardZ + 0.005f), 0.4f, 0.3f, Palette.White, Env, 0.008f);
                var tag = VisualKit.Text(root, lane == 0 ? "P1" : "P2", new Vector3(x - 0.42f, 2.52f, BoardZ + 0.01f), 0.07f, col, 0.3f, true);
                tag.transform.localRotation = Quaternion.Euler(0, 180, 0);
                // Rim + net
                kit.Ring(root, "Rim", Rim(lane), RimR, Palette.Warm, Env, 0.012f);
                VisualKit.Box(root, "RimArm", new Vector3(x, RimY, (RimZ + BoardZ) * 0.5f), new Vector3(0.04f, 0.02f, Mathf.Abs(BoardZ - RimZ) - RimR), dark);
                nets[lane] = VisualKit.Group(root, "Net", Rim(lane));
                for (int k = 0; k < 10; k++)
                {
                    float ang = k * 36f * Mathf.Deg2Rad;
                    Vector3 top = new Vector3(Mathf.Sin(ang), 0, Mathf.Cos(ang)) * RimR;
                    Vector3 bottom = new Vector3(Mathf.Sin(ang + 0.5f), 0, Mathf.Cos(ang + 0.5f)) * RimR * 0.6f + Vector3.down * 0.3f;
                    kit.NeonTube(nets[lane], top, bottom, Palette.White, Env, 0.005f, halo: false);
                }

                // ---- balls, waiting behind the gate
                for (int i = 0; i < PerLane; i++)
                {
                    var t = VisualKit.Group(root, "Ball", RestPos(lane, i));
                    VisualKit.Primitive(PrimitiveType.Sphere, t, "Sphere", Vector3.zero, Vector3.one * BallR * 2f, ballMat[lane]);
                    VisualKit.Primitive(PrimitiveType.Cylinder, t, "Seam", Vector3.zero, new Vector3(BallR * 2.02f, 0.002f, BallR * 2.02f), seam);
                    VisualKit.Primitive(PrimitiveType.Cylinder, t, "Seam2", Vector3.zero, new Vector3(BallR * 2.02f, 0.002f, BallR * 2.02f), seam, Quaternion.Euler(90, 0, 0));
                    balls[lane * PerLane + i] = new Ball { t = t, pos = RestPos(lane, i), lane = lane, slot = i };
                }
            }
        }

        // ---------------------------------------------------------------- round

        protected override void OnRoundStart()
        {
            myLane = ctx != null && ctx.secondPlayer ? 1 : 0;
            friendScore = 0;
            Hook();
        }

        protected override void OnRoundTick(float dt)
        {
            for (int h = 0; h < 2; h++)
            {
                var s = Hand(h);
                bool holding = s.tracked && (s.grip > 0.6f || s.pinch > 0.6f);
                bool letGo = s.tracked && s.grip < 0.3f && s.pinch < 0.3f;
                var mine = Held(h);
                if (holding && !grabWas[h] && mine == null)
                {
                    var b = Nearest(Local(s.palm), 0.25f);
                    if (b != null) { b.held = h; b.trail.Clear(); b.spin = Vector3.zero; Play(grab, 0.3f); }
                }
                if (mine != null)
                {
                    mine.pos = Local(s.palm);
                    mine.vel = Vector3.zero;
                    mine.trail.Add((mine.pos, transform.InverseTransformDirection(s.fingerAxis), Time.time));
                    while (mine.trail.Count > 0 && Time.time - mine.trail[0].t > 0.1f) mine.trail.RemoveAt(0);
                    if (letGo || !s.tracked) Throw(mine);
                }
                if (holding) grabWas[h] = true; else if (letGo) grabWas[h] = false;
            }

            boardScore[myLane].text = score.ToString();
            sendIn -= dt;
            if (sendIn <= 0f) { sendIn = 0.05f; SendState(); }
        }

        /// <summary>Balls roll, the gates move and the nets swish all the time, not only during a round.</summary>
        protected override void LateUpdate()
        {
            base.LateUpdate();
            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            if (ctx == null && hadCtx)
            {
                // Left mid-round (EXIT during the countdown): close up and send the loose balls back up the ramp
                released[0] = released[1] = false;
                int order = 0;
                foreach (var b in balls) if (b.held >= 0 || b.pos.z > GateZ - BallR * 0.5f) Return(b, order++ % PerLane);
            }
            hadCtx = ctx != null;
            for (int l = 0; l < 2; l++)
            {
                float target = released[l] ? 0f : GateHeight;
                float before = gateH[l];
                gateH[l] = Mathf.MoveTowards(gateH[l], target, dt * 0.9f);
                if (gates[l] != null) gates[l].localPosition = new Vector3(LaneX[l], Ground(GateZ) + gateH[l], GateZ);
                if (before == GateHeight && gateH[l] < GateHeight && l == myLane) Play(gateClip, 0.5f);
                if (netFlash[l] > 0) { netFlash[l] -= dt; nets[l].localScale = new Vector3(1f, 1f + Mathf.Max(0, netFlash[l]), 1f); }
            }
            const int steps = 3;
            for (int k = 0; k < steps; k++)
                for (int l = 0; l < 2; l++)
                {
                    if (l != myLane && friendHere && Versus) continue; // the friend's balls come over the network
                    for (int i = 0; i < PerLane; i++) Step(balls[l * PerLane + i], dt / steps);
                    Separate(l);
                }
            foreach (var b in balls) { b.t.localPosition = b.pos; b.t.localRotation = b.rot; }
        }

        protected override void ShowScore()
        {
            bool bonus = timeLeft <= BonusTime;
            int secs = Mathf.CeilToInt(timeLeft);
            scoreText.text = $"{secs / 60}:{secs % 60:00}";
            infoText.text = bonus ? "<color=#FFE45C>3-POINT TIME!</color>" : friendHere ? "VERSUS" : $"HIGH SCORE {HighScore}";
        }

        protected override string OverLine(bool best)
        {
            if (!friendHere) return base.OverLine(best);
            string result = score > friendScore ? "<color=#FFE45C>YOU WIN!</color>" : score < friendScore ? "YOUR FRIEND WINS" : "IT'S A TIE!";
            return $"{result}   {score} – {friendScore}";
        }

        Ball Held(int h) { foreach (var b in balls) if (b.held == h) return b; return null; }

        Ball Nearest(Vector3 p, float within)
        {
            Ball best = null; float bd = within * within;
            foreach (var b in balls)
            {
                if (b.held >= 0 || b.lane != myLane) continue;
                float d = (b.pos - p).sqrMagnitude;
                if (d < bd) { bd = d; best = b; }
            }
            return best;
        }

        void Throw(Ball b)
        {
            b.held = -1;
            b.live = true;
            b.scored = false;
            b.spin = Vector3.zero;
            if (b.trail.Count >= 2)
            {
                var (p0, f0, t0) = b.trail[0];
                var (p1, f1, t1) = b.trail[b.trail.Count - 1];
                float span = Mathf.Max(0.016f, t1 - t0);
                b.vel = (p1 - p0) / span * 1.15f;
                // The wrist flick spins it: how far your fingers turned over the last moment
                if (f0.sqrMagnitude > 0.1f && f1.sqrMagnitude > 0.1f)
                {
                    Vector3 axis = Vector3.Cross(f0.normalized, f1.normalized);
                    float ang = Vector3.Angle(f0, f1) * Mathf.Deg2Rad;
                    if (axis.sqrMagnitude > 1e-6f) b.spin = axis.normalized * ang / span * 1.5f;
                }
            }
            else b.vel = Vector3.zero;
            if (b.vel.magnitude > 10f) b.vel = b.vel.normalized * 10f;
            // No real flick (or a push shot): a shooter's natural backspin, about two turns a second
            Vector3 flat = new Vector3(b.vel.x, 0f, b.vel.z);
            if (b.spin.magnitude < 4f && flat.sqrMagnitude > 0.25f) b.spin = Vector3.Cross(flat, Vector3.up) * 3f;
            if (b.spin.magnitude > 35f) b.spin = b.spin.normalized * 35f;
            b.trail.Clear();
        }

        /// <summary>
        /// The ball touches a surface with outward normal n: it bounces (restitution e) and the surface grips
        /// it (friction 0..1), which trades spin for speed: backspin kicks it back off the board, topspin
        /// rolls it on, and on the ramp it ends up rolling instead of sliding.
        /// </summary>
        static float Contact(Ball b, Vector3 n, float e, float friction)
        {
            float vn = Vector3.Dot(b.vel, n);
            if (vn < 0f) b.vel -= (1f + e) * vn * n;
            Vector3 r = -n * BallR;                                // centre → contact point
            Vector3 slip = b.vel + Vector3.Cross(b.spin, r);
            slip -= Vector3.Dot(slip, n) * n;
            Vector3 dv = -0.4f * friction * slip;                  // 0.4 = 1 / (1 + mR²/I) for a hollow ball
            b.vel += dv;
            b.spin += Vector3.Cross(r, dv) * (1.5f / (BallR * BallR));
            return -vn;
        }

        /// <summary>One physics step for a ball: gravity, spin, the hoop, the cage, the ramp, the gate.</summary>
        void Step(Ball b, float dt)
        {
            if (b.held >= 0) return;
            Vector3 prev = b.pos;
            b.vel += Vector3.down * Gravity * dt;
            b.vel += MagnusK * Vector3.Cross(b.spin, b.vel) * dt;  // backspin lifts, sidespin curves
            b.spin *= 1f - SpinDrag * dt;
            b.pos += b.vel * dt;
            Vector3 rim = Rim(b.lane);
            float lx = LaneX[b.lane];

            // Basket: the ball's centre drops through the rim's circle
            if (b.live && !b.scored && prev.y >= RimY && b.pos.y < RimY && b.vel.y < 0)
            {
                Vector2 off = new Vector2(b.pos.x - rim.x, b.pos.z - rim.z);
                if (off.magnitude < RimR - BallR * 0.4f)
                {
                    b.scored = true;
                    netFlash[b.lane] = 0.6f;
                    b.vel *= 0.3f;
                    b.spin *= 0.4f;
                    if (b.lane == myLane && playing)
                    {
                        score += timeLeft <= BonusTime ? 3 : 2;
                        Play(swish, 0.8f);
                    }
                }
            }
            // The rim is a ring of steel: bounce off the nearest point of it, from any side
            {
                Vector3 d = b.pos - rim;
                Vector3 flat = new Vector3(d.x, 0f, d.z);
                if (flat.sqrMagnitude > 1e-6f && Mathf.Abs(d.y) < BallR + RimTube + 0.01f)
                {
                    Vector3 cp = rim + flat.normalized * RimR;
                    Vector3 to = b.pos - cp;
                    float dist = to.magnitude;
                    if (dist < BallR + RimTube && dist > 1e-5f)
                    {
                        Vector3 n = to / dist;
                        b.pos = cp + n * (BallR + RimTube);
                        float hit = Contact(b, n, 0.55f, 0.6f);
                        if (hit > 0.4f) Play(bounce, Mathf.Clamp01(hit * 0.1f));
                    }
                }
            }
            // Backboard
            if (b.pos.z < BoardZ + BallR && prev.z >= BoardZ + BallR - 0.02f && Mathf.Abs(b.pos.x - lx) < 0.55f && Mathf.Abs(b.pos.y - 2.25f) < 0.38f)
            {
                b.pos.z = BoardZ + BallR;
                float hit = Contact(b, Vector3.forward, 0.6f, 0.5f);
                if (hit > 0.4f) Play(bounce, 0.25f);
            }

            bool inCage = b.pos.z < TrayLip + BallR && b.pos.y < RoofY + 0.2f;
            if (inCage)
            {
                // Side nets, back net and roof: soft, they give a little and barely grip
                float half = HalfLane - BallR - 0.02f;
                if (Mathf.Abs(b.pos.x - lx) > half)
                {
                    float sx = Mathf.Sign(b.pos.x - lx);
                    b.pos.x = lx + sx * half;
                    Contact(b, new Vector3(-sx, 0, 0), 0.4f, 0.15f);
                }
                if (b.pos.z < FarZ + BallR) { b.pos.z = FarZ + BallR; Contact(b, Vector3.forward, 0.35f, 0.15f); }
                if (b.pos.z < RoofFrontZ && b.pos.y > RoofY - BallR) { b.pos.y = RoofY - BallR; Contact(b, Vector3.down, 0.3f, 0.15f); }

                // Ramp and tray: the ball rolls (not slides) down toward the player
                float g = Ground(b.pos.z) + BallR;
                if (b.pos.y < g + 0.002f)
                {
                    bool onTray = b.pos.z >= RampLowZ;
                    b.pos.y = Mathf.Max(b.pos.y, g);
                    Vector3 n = onTray ? Vector3.up : RampNormal;
                    float vn = -Vector3.Dot(b.vel, n);
                    float e = vn > 1.2f ? 0.35f : 0f; // bounce off hard drops, settle on soft ones
                    if (vn > 1.2f) Play(bounce, Mathf.Clamp01(vn * 0.06f));
                    Contact(b, n, e, 1f);
                    // Rolling resistance, and much more sideways so balls run straight down the ramp
                    float roll = onTray ? 2.2f : 0.3f;
                    b.vel.x *= 1f - 3f * dt;
                    b.vel.z *= 1f - roll * dt;
                    b.spin *= 1f - roll * dt;
                    // Come to rest in the tray instead of creeping about
                    if (onTray && b.vel.sqrMagnitude < 0.0025f) { b.vel = Vector3.zero; b.spin = Vector3.zero; }
                }

                // The stopper gate
                float gateTop = Ground(GateZ) + gateH[b.lane];
                if (gateH[b.lane] > 0.02f && prev.z <= GateZ - BallR + 0.005f && b.pos.z > GateZ - BallR && b.pos.y - BallR < gateTop)
                {
                    b.pos.z = GateZ - BallR;
                    Contact(b, Vector3.back, 0.1f, 0.3f);
                }
                // The tray's front lip
                if (b.pos.z > TrayLip - BallR && prev.z <= TrayLip - BallR + 0.005f && b.pos.y - BallR < TrayY + 0.08f)
                {
                    b.pos.z = TrayLip - BallR;
                    Contact(b, Vector3.back, 0.15f, 0.3f);
                }
            }

            // Turn the ball by its spin
            float w = b.spin.magnitude;
            if (w > 1e-3f) b.rot = Quaternion.AngleAxis(w * dt * Mathf.Rad2Deg, b.spin / w) * b.rot;

            // Thrown out of the cage (over your shoulder, off the side): it comes back down the ramp
            if (b.pos.y < 0.3f || b.pos.z > 2.5f || Mathf.Abs(b.pos.x - lx) > 2.5f || b.pos.y > 6f) Return(b, b.slot);
        }

        /// <summary>Ball-to-ball pushes so they queue up instead of overlapping.</summary>
        void Separate(int lane)
        {
            for (int i = 0; i < PerLane; i++)
                for (int j = i + 1; j < PerLane; j++)
                {
                    var p = balls[lane * PerLane + i];
                    var q = balls[lane * PerLane + j];
                    Vector3 d = p.pos - q.pos;
                    float dist = d.magnitude;
                    if (dist >= BallR * 2f || dist < 1e-5f) continue;
                    Vector3 n = d / dist;
                    float push = BallR * 2f - dist;
                    if (p.held >= 0 && q.held >= 0) continue;
                    if (p.held >= 0) q.pos -= n * push;
                    else if (q.held >= 0) p.pos += n * push;
                    else { p.pos += n * push * 0.5f; q.pos -= n * push * 0.5f; }
                    float rel = Vector3.Dot(p.vel - q.vel, n);
                    if (rel < 0f)
                    {
                        Vector3 imp = n * rel * 0.6f;
                        if (p.held < 0) p.vel -= imp;
                        if (q.held < 0) q.vel += imp;
                    }
                }
        }

        /// <summary>Drop a ball back in at the top of the ramp (it rolls down to the gate, or to you).</summary>
        void Return(Ball b, int order)
        {
            b.held = -1;
            b.live = false;
            b.trail.Clear();
            b.pos = new Vector3(LaneX[b.lane] + (order - (PerLane - 1) * 0.5f) * 0.24f, RampTopY + 0.15f + order * 0.22f, FarZ + BallR + 0.05f);
            b.vel = Vector3.zero;
            b.spin = Vector3.zero;
        }

        void Release(int lane, bool on) { released[lane] = on; }

        protected override void OnRoundStop()
        {
            // Time's up: the gate comes back up and the balls left in front of it are collected up the back.
            Release(myLane, false);
            if (!friendHere) Release(1 - myLane, false);
            int order = 0;
            foreach (var b in balls)
            {
                if (b.lane != myLane) continue;
                if (b.held >= 0 || b.pos.z > GateZ - BallR * 0.5f) Return(b, order++);
                b.live = false;
            }
            for (int h = 0; h < 2; h++) grabWas[h] = false;
            foreach (var n in nets) n.localScale = Vector3.one;
            SendState();
        }

        void OnDisable() => Unhook();

        protected override void OnEnter()
        {
            myLane = ctx != null && ctx.secondPlayer ? 1 : 0;
            Hook(); // hear your friend's START even before yours
        }

        // ---------------------------------------------------------------- two players

        public void FriendJoined()
        {
            if (ctx == null || !ctx.twoPlayerMode) return;   // playing 1 PLAYER: your friend doesn't join this round
            friendHere = true;
            Hook();
            // Never knock a round back to READY: their START (or ours, once we see them) may already be counting down.
            // Waiting for them? The lobby sees them now and starts both rounds by itself.
            if (IsOver) EnterReady();
        }

        public void FriendLeft()
        {
            friendHere = false;
            int other = 1 - myLane;
            Release(other, false);
            for (int i = 0; i < PerLane; i++) Return(balls[other * PerLane + i], i);
            boardScore[other].text = "0";
        }

        protected override void StartCountdown()
        {
            if (ctx != null) myLane = ctx.secondPlayer ? 1 : 0;
            base.StartCountdown();
            score = 0;
            Release(myLane, true); // the stopper drops: the balls roll down to you during the countdown
            if (Versus)
            {
                Release(1 - myLane, true);
                var go = System.BitConverter.GetBytes(ShareGo());   // one shared GO! (sent so it can't be lost)
                Session.SendReliable(Channel, new[] { MsgRestart, go[0], go[1], go[2], go[3] });
            }
        }

        bool hooked;
        void Hook()
        {
            if (hooked || Session == null) return;
            Session.DataReceived += OnData;
            hooked = true;
            friendHere = Versus;
        }

        void Unhook()
        {
            if (!hooked || Session == null) return;
            Session.DataReceived -= OnData;
            hooked = false;
        }

        void SendState()
        {
            if (!Versus) return;
            using var ms = new System.IO.MemoryStream(64);
            using var w = new System.IO.BinaryWriter(ms);
            w.Write(MsgState);
            w.Write((byte)myLane);
            w.Write(score);
            w.Write(timeLeft);
            for (int i = 0; i < PerLane; i++)
            {
                var p = balls[myLane * PerLane + i].pos;
                w.Write(p.x); w.Write(p.y); w.Write(p.z);
            }
            Session.SendData(Channel, ms.ToArray());
        }

        void OnData(byte channel, byte[] data)
        {
            if (channel != Channel || data.Length < 1 || ctx == null || !ctx.twoPlayerMode) return; // 1 PLAYER: just you
            friendHere = true;
            if (data[0] == MsgRestart)
            {
                Release(1 - myLane, true);
                if (IsOver || IsReady || playing) { base.StartCountdown(); score = 0; Release(myLane, true); } // they pressed START: so do we (no echo back)
                if (data.Length >= 5 && IsCountingDown) AdoptGo(System.BitConverter.ToSingle(data, 1));
                return;
            }
            if (data[0] != MsgState || data.Length < 1 + 1 + 4 + 4 + 12 * PerLane) return;
            using var r = new System.IO.BinaryReader(new System.IO.MemoryStream(data, 1, data.Length - 1));
            int lane = r.ReadByte();
            if (lane == myLane) lane = 1 - myLane; // both think they're P1 (joined at once): show them on the other hoop
            int s = r.ReadInt32();
            friendTime = r.ReadSingle();
            if (friendTime <= 0f) Release(lane, false);
            if (s > friendScore) netFlash[lane] = 0.6f;
            friendScore = s;
            boardScore[lane].text = s.ToString();
            for (int i = 0; i < PerLane; i++)
            {
                var b = balls[lane * PerLane + i];
                Vector3 p = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                if (lane != (p.x < LaneTwoX * 0.5f ? 1 : 0)) p.x += LaneX[lane] - LaneX[1 - lane]; // mirrored lanes
                b.pos = p;
                b.t.localPosition = p;
            }
        }
    }
}
