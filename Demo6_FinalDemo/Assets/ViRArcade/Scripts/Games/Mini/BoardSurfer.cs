using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using ViR.Tower;

namespace ViR.Mini
{
    /// <summary>
    /// BOARD SURFER: a little surfer rides a neon wave in a long tank behind the counter. Stand on the Wii board and
    /// surf with your body: lean left/right to carve, lean onto your toes to speed up and your heels to slow down,
    /// hop to jump. Dodge buoys and rocks, jump the logs, hit ramps for big air, grab the coins. Wipe out and you
    /// lose your speed. 60 seconds; score = metres ridden + coins.
    ///
    /// No board? The left stick carves and sets speed, A jumps (or lean your head and pop up a little).
    /// Two players (two boards) race side by side: each surfs their own half of the tank, and your friend's surfer
    /// sits ahead of or behind yours by how far they've gone.
    /// </summary>
    public class BoardSurfer : VersusGame
    {
        const float Top = 0.9f, SurferZ = -0.55f, FarZ = -2.35f, Scale = 0.1f;   // tank metres per game metre
        const float HalfW = 0.56f, MinSpeed = 4f, MaxSpeed = 15f, Cruise = 8f;
        const int WaveLines = 22, WavePts = 18;

        enum Kind { Buoy, Rock, Log, Ramp, Coin }
        class Thing { public Kind kind; public float d, u, w; public Transform t; public bool done; }

        protected override byte Channel => 13;
        protected override float Duration => 60f;
        protected override string HowTo => "Lean to carve, toes = faster,\nhop to jump. Dodge & collect!";
        protected override bool NeedsBoard => true;
        protected override string[] HowToSteps => new[]
        {
            "Stand on the Wii board (it calibrates to you the first time).",
            "Lean LEFT to carve left, lean RIGHT to carve right. Stand straight to ride straight.",
            "Lean onto your toes to go faster, back on your heels to slow down.",
            "Hop to jump over logs and ramps. Grab the coins, dodge buoys and rocks!",
            "No board? Left stick steers, A jumps.",
        };
        protected override Vector3[] StartPosts => new[] { new Vector3(-0.82f, 0f, 0.5f), new Vector3(0.82f, 0f, 0.5f) };
        protected override bool UsesPlayerCount => true;   // 1 PLAYER / 2 PLAYER
        /// <summary>P1 rides the lane on your right, P2 the one on your left.</summary>
        protected override Vector3[] SeatSpots => new[] { new Vector3(-0.45f, 0f, 0.85f), new Vector3(0.45f, 0f, 0.85f) };

        TowerMini surfer, rival;
        Transform board, rivalBoard, wake;
        readonly LineRenderer[] waves = new LineRenderer[WaveLines];
        readonly List<Thing> things = new List<Thing>();
        readonly Stack<Transform>[] pool = new Stack<Transform>[5];
        Material buoyMat, rockMat, logMat, rampMat, coinMat;
        Transform thingRoot;
        TextMeshPro callout;
        AudioClip splash, coinClip, jumpClip, wipeClip;

        float dist, speed, u, uVel, air, airH, wipe, nextSpawn, headX0, headZ0, headY0 = -1f, calloutT;
        int coins, hopsSeen;
        float friendU, friendDist, friendAir;
        System.Random rng = new System.Random(7);

        // lane: u in -1..1 maps to my strip of the tank (the whole tank solo, my half in a race)
        float LaneX(float lu, int seat) => !Versus ? lu * HalfW : (seat == 0 ? -1f : 1f) * HalfW * 0.5f + lu * HalfW * 0.47f;
        float Z(float d) => SurferZ - (d - dist) * Scale;

        // ---------------------------------------------------------------- build

        protected override void BuildGame(Transform root)
        {
            Color a = cfg.primaryColor, b = cfg.secondaryColor;
            MoveScorePost(new Vector3(1.05f, 0, -0.9f), -30f);
            splash = MiniAudio.Make("Splash", 0.6f, t => 0.3f * (Mathf.PerlinNoise(t * 3000f, 0.3f) - 0.5f) * Mathf.Exp(-t * 6f));
            coinClip = MiniAudio.Arp(new[] { 88, 93 }, 0.05f);
            jumpClip = MiniAudio.Make("Boing", 0.3f, t => 0.25f * Mathf.Sin(2 * Mathf.PI * (300f + 900f * t) * t) * (1f - t / 0.3f));
            wipeClip = MiniAudio.Buzz();

            var shell = kit.Surface(Palette.Midnight, Color.black, Env, 0.7f, a);
            float len = -FarZ + 0.35f;
            VisualKit.Box(root, "Tank", new Vector3(0, Top * 0.5f - 0.02f, (0.35f + FarZ) * 0.5f - 0.05f), new Vector3(HalfW * 2f + 0.14f, Top - 0.04f, len), shell);
            var water = kit.Glass(Palette.WithAlpha(new Color(0.05f, 0.25f, 0.6f), 0.85f), Palette.Cyan, Env, 0.8f);
            VisualKit.Box(root, "Water", new Vector3(0, Top - 0.03f, (SurferZ + 0.2f + FarZ) * 0.5f), new Vector3(HalfW * 2f + 0.04f, 0.02f, -FarZ + SurferZ + 0.2f + 0.02f), water);
            foreach (float s in new[] { -1f, 1f })
                kit.NeonTube(root, new Vector3(s * (HalfW + 0.06f), Top + 0.01f, -0.36f), new Vector3(s * (HalfW + 0.06f), Top + 0.01f, FarZ), b, Env, 0.01f, halo: false);
            // The neon wave lines that scroll past: they're what makes it feel fast
            var lineMat = kit.Additive(Palette.Cyan, VisualKit.GlowShape.Strip, Env, 1.4f);
            for (int i = 0; i < WaveLines; i++)
            {
                var lr = new GameObject("Wave").AddComponent<LineRenderer>();
                lr.transform.SetParent(root, false);
                lr.useWorldSpace = false;
                lr.positionCount = WavePts;
                lr.widthMultiplier = 0.006f;
                lr.sharedMaterial = lineMat;
                lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                waves[i] = lr;
            }
            // The big breaking wave at the far end
            var back = VisualKit.Group(root, "Curl", new Vector3(0, Top, FarZ - 0.05f));
            VisualKit.Box(back, "Panel", new Vector3(0, 0.45f, -0.03f), new Vector3(HalfW * 2f + 0.14f, 0.9f, 0.03f), kit.Surface(Palette.Deep, Color.black, Env, 0.5f, b));
            for (int k = 0; k < 4; k++)
            {
                Color c = k % 2 == 0 ? Palette.Cyan : a;
                float baseY = 0.12f + k * 0.18f;
                Vector3 prev = default;
                for (int j = 0; j <= 16; j++)
                {
                    float x = -HalfW - 0.04f + j * (HalfW * 2f + 0.08f) / 16f;
                    var p = new Vector3(x, baseY + Mathf.Sin(x * 6f + k) * 0.05f, 0f);
                    if (j > 0) kit.NeonTube(back, prev, p, c, Env, 0.008f, halo: false);
                    prev = p;
                }
            }
            kit.Sparkles(back, new Vector3(0, 0.5f, 0.05f), new Vector3(1.1f, 0.8f, 0.1f), Palette.Cyan, Palette.White, Env, 40);

            // Surfers and boards
            surfer = new TowerMini(kit, root, "Surfer", 0.17f, Env);
            board = VisualKit.Primitive(PrimitiveType.Capsule, root, "Board", Vector3.zero, new Vector3(0.035f, 0.075f, 0.006f), kit.Neon(a, Env, 1.4f), Quaternion.Euler(90, 0, 0)).transform;
            rival = new TowerMini(kit, root, "Rival", 0.17f, Env);
            rivalBoard = VisualKit.Primitive(PrimitiveType.Capsule, root, "RivalBoard", Vector3.zero, new Vector3(0.035f, 0.075f, 0.006f), kit.Neon(b, Env, 1.4f), Quaternion.Euler(90, 0, 0)).transform;
            rival.root.gameObject.SetActive(false);
            rivalBoard.gameObject.SetActive(false);
            wake = kit.Halo(root, Vector3.zero, 0.12f, Palette.White, Env, 0.6f).transform;

            thingRoot = VisualKit.Group(root, "Things");
            buoyMat = kit.Neon(Palette.Warm, Env, 1.4f);
            rockMat = kit.Surface(new Color(0.22f, 0.2f, 0.3f), Color.black, Env, 0.8f, Palette.Purple);
            logMat = kit.Surface(new Color(0.45f, 0.25f, 0.12f), Color.black, Env, 0.6f, Palette.Warm);
            rampMat = kit.Neon(Palette.Mint, Env, 1.2f);
            coinMat = kit.Neon(Palette.Lemon, Env, 1.8f);
            for (int i = 0; i < pool.Length; i++) pool[i] = new Stack<Transform>();

            callout = VisualKit.Text(root, "", new Vector3(0, Top + 0.45f, -1.2f), 0.09f, Palette.White, 1.2f, true, a);
            callout.transform.localRotation = Quaternion.Euler(0, 180, 0);

            dist = 0f; speed = Cruise; u = 0f;
            Waves(0f);
            PoseSurfers(0f);
        }

        Transform Make(Kind k)
        {
            if (pool[(int)k].Count > 0) { var p = pool[(int)k].Pop(); p.gameObject.SetActive(true); return p; }
            var g = VisualKit.Group(thingRoot, k.ToString());
            switch (k)
            {
                case Kind.Buoy:
                    VisualKit.Primitive(PrimitiveType.Sphere, g, "Ball", new Vector3(0, 0.02f, 0), new Vector3(0.05f, 0.06f, 0.05f), buoyMat);
                    VisualKit.Primitive(PrimitiveType.Cylinder, g, "Pole", new Vector3(0, 0.07f, 0), new Vector3(0.006f, 0.03f, 0.006f), coinMat);
                    break;
                case Kind.Rock:
                    VisualKit.Primitive(PrimitiveType.Sphere, g, "Rock", new Vector3(0, 0.01f, 0), new Vector3(0.09f, 0.06f, 0.07f), rockMat, Quaternion.Euler(0, 30, 10));
                    VisualKit.Primitive(PrimitiveType.Sphere, g, "Rock2", new Vector3(0.03f, 0.005f, 0.02f), new Vector3(0.05f, 0.04f, 0.05f), rockMat);
                    break;
                case Kind.Log:
                    VisualKit.Primitive(PrimitiveType.Cylinder, g, "Log", new Vector3(0, 0.012f, 0), new Vector3(0.03f, 0.5f, 0.03f), logMat, Quaternion.Euler(0, 0, 90));
                    break;
                case Kind.Ramp:
                    VisualKit.Box(g, "Ramp", new Vector3(0, 0.015f, 0), new Vector3(0.12f, 0.005f, 0.11f), rampMat, Quaternion.Euler(-16f, 0, 0));
                    break;
                case Kind.Coin:
                    VisualKit.MeshObject(g, "Coin", MeshFactory.Torus(1f, 0.3f, 20, 6), coinMat, new Vector3(0, 0.05f, 0), Quaternion.Euler(0, 0, 90), Vector3.one * 0.018f);
                    break;
            }
            return g;
        }

        void Spawn(Kind k, float d, float lu, float w = 0f)
        {
            var t = Make(k);
            if (k == Kind.Log) t.GetChild(0).localScale = new Vector3(0.03f, w * HalfW * (Versus ? 0.47f : 1f), 0.03f);
            things.Add(new Thing { kind = k, d = d, u = lu, w = w, t = t });
        }

        /// <summary>Lay out the next stretch of water: a pattern every ~6 m, harder as you go.</summary>
        void Generate()
        {
            while (nextSpawn < dist + 19f)
            {
                float d = nextSpawn;
                float hard = Mathf.Clamp01(dist / 350f);
                int pick = rng.Next(100);
                float r(float lo, float hi) => lo + (float)rng.NextDouble() * (hi - lo);
                if (pick < 30)
                {
                    // A slalom of buoys
                    int n = 2 + (hard > 0.4f ? 1 : 0);
                    for (int i = 0; i < n; i++) Spawn(Kind.Buoy, d + i * 2.4f, (i % 2 == 0 ? -1f : 1f) * r(0.2f, 0.7f));
                    Spawn(Kind.Coin, d + 1.2f, 0f);
                    nextSpawn += n * 2.4f + 3f;
                }
                else if (pick < 50)
                {
                    // Rocks with a gap (coins in the gap)
                    float gap = r(-0.6f, 0.6f);
                    for (float x = -0.9f; x <= 0.9f; x += 0.3f) if (Mathf.Abs(x - gap) > 0.35f - hard * 0.08f) Spawn(Kind.Rock, d + r(-0.3f, 0.3f), x);
                    Spawn(Kind.Coin, d, gap); Spawn(Kind.Coin, d + 1f, gap);
                    nextSpawn += 7f;
                }
                else if (pick < 68)
                {
                    // A log right across: hop!
                    Spawn(Kind.Log, d, 0f, 0.95f);
                    for (int i = 0; i < 3; i++) Spawn(Kind.Coin, d - 0.6f + i * 0.6f, 0f);
                    nextSpawn += 6f;
                }
                else if (pick < 82)
                {
                    // A ramp with an arc of coins after it
                    float x = r(-0.5f, 0.5f);
                    Spawn(Kind.Ramp, d, x);
                    for (int i = 1; i <= 4; i++) Spawn(Kind.Coin, d + i * 1.1f, x);
                    nextSpawn += 8f;
                }
                else
                {
                    // A coin snake
                    float x = r(-0.6f, 0.6f);
                    for (int i = 0; i < 6; i++) Spawn(Kind.Coin, d + i * 1f, Mathf.Clamp(x + Mathf.Sin(i * 0.9f) * 0.4f, -0.9f, 0.9f));
                    if (hard > 0.3f) Spawn(Kind.Buoy, d + 3f, -x);
                    nextSpawn += 7f;
                }
            }
        }

        // ---------------------------------------------------------------- round

        protected override void OnRoundStart()
        {
            foreach (var t in things) { t.t.gameObject.SetActive(false); pool[(int)t.kind].Push(t.t); }
            things.Clear();
            rng = new System.Random(Versus ? 1234 : System.Environment.TickCount);   // both of you get the same sea
            dist = 0f; speed = Cruise; u = 0f; uVel = 0f; air = 0f; wipe = 0f; coins = 0; nextSpawn = 12f;
            friendDist = 0f; friendU = 0f;
            var bb = BalanceBoard.Instance;
            hopsSeen = bb != null ? bb.Motion.Hops : 0;
            Vector3 h = HeadLocal; headX0 = h.x; headZ0 = h.z; headY0 = h.y;
            rival.root.gameObject.SetActive(Versus);
            rivalBoard.gameObject.SetActive(Versus);
            Generate();
        }

        protected override void OnRoundTick(float dt)
        {
            // ---- input: board first, then stick, then head
            float steer = 0f, push = 0f; bool jump = false;
            var bb = BalanceBoard.Instance;
            bool onBoard = BoardInUse && bb.Motion.OnBoard;
            Vector3 head = HeadLocal;
            if (onBoard)
            {
                // Your lean (calibrated to you, with a dead zone in the middle) carves: lean right and you go right.
                // The lane's +x is your LEFT, hence the minus.
                steer = -bb.Motion.Tilt.x * 1.4f;
                push = Mathf.Clamp(bb.Motion.Tilt.y * 1.6f, -1f, 1f);
            }
            else
            {
                Vector2 stick = OVRInput.Get(OVRInput.Axis2D.PrimaryThumbstick, OVRInput.Controller.LTouch);
                var kb = Keyboard.current;
                if (kb != null)
                {
                    if (kb.leftArrowKey.isPressed || kb.aKey.isPressed) stick.x -= 1f;
                    if (kb.rightArrowKey.isPressed || kb.dKey.isPressed) stick.x += 1f;
                    if (kb.upArrowKey.isPressed || kb.wKey.isPressed) stick.y += 1f;
                    if (kb.downArrowKey.isPressed || kb.sKey.isPressed) stick.y -= 1f;
                }
                if (stick.sqrMagnitude > 0.02f) { steer = stick.x; push = stick.y; }
                else if (Cam != null)
                {
                    // Lean your head: sideways carves, forward goes faster
                    steer = Mathf.Clamp((head.x - headX0) * 7f, -1f, 1f);
                    push = Mathf.Clamp((headZ0 - head.z) * 6f, -1f, 1f);
                }
            }
            if (bb != null && bb.Motion.Hops != hopsSeen) { hopsSeen = bb.Motion.Hops; jump = true; }
            var k2 = Keyboard.current;
            if ((k2 != null && k2.spaceKey.wasPressedThisFrame) || OVRInput.GetDown(OVRInput.Button.One) || OVRInput.GetDown(OVRInput.Button.Three)) jump = true;
            if (!onBoard && Cam != null && head.y > headY0 + 0.06f && air <= 0f) jump = true;
            if (!onBoard && Cam != null) headY0 = Mathf.Lerp(headY0, head.y, Mathf.Clamp01(dt * (head.y < headY0 ? 2f : 0.1f)));

            // ---- move
            if (wipe > 0f)
            {
                wipe -= dt;
                speed = Mathf.MoveTowards(speed, MinSpeed, dt * 10f);
                steer = 0f; jump = false;
            }
            else speed = Mathf.MoveTowards(speed, Mathf.Clamp(Cruise + push * 6f, MinSpeed, MaxSpeed), dt * 5f);
            uVel = Mathf.Lerp(uVel, steer * 1.6f, Mathf.Clamp01(dt * 6f));
            u = Mathf.Clamp(u + uVel * dt, -1f, 1f);
            dist += speed * dt;
            if (jump && air <= 0f) Jump(0.7f, 0.07f);
            if (air > 0f) air -= dt;

            // ---- the sea
            Generate();
            for (int i = things.Count - 1; i >= 0; i--)
            {
                var th = things[i];
                float z = Z(th.d);
                if (th.d < dist - 3f) { th.t.gameObject.SetActive(false); pool[(int)th.kind].Push(th.t); things.RemoveAt(i); continue; }
                float bob = th.kind == Kind.Buoy ? Mathf.Sin(Time.time * 3f + th.d) * 0.006f : 0f;
                th.t.localPosition = new Vector3(LaneX(th.u, Seat), Top + bob, z);
                th.t.gameObject.SetActive(z > FarZ + 0.05f && z < SurferZ + 0.25f);
                if (th.kind == Kind.Coin) th.t.localRotation = Quaternion.Euler(0, Time.time * 200f + th.d * 40f, 0);
                if (th.done) continue;
                float dz = Mathf.Abs(th.d - dist), du = Mathf.Abs(th.u - u);
                bool low = air <= 0f;
                switch (th.kind)
                {
                    case Kind.Coin when dz < 0.45f && du < 0.2f:
                        th.done = true; coins++; Play(coinClip, 0.5f); th.t.gameObject.SetActive(false);
                        break;
                    case Kind.Buoy when dz < 0.35f && du < 0.13f && low:
                    case Kind.Rock when dz < 0.4f && du < 0.17f && low:
                    case Kind.Log when dz < 0.3f && du < th.w && low:
                        th.done = true; WipeOut();
                        break;
                    case Kind.Ramp when dz < 0.4f && du < 0.2f && low && wipe <= 0f:
                        th.done = true; Jump(1.3f, 0.14f); Say("BIG AIR! +100"); coins += 2;
                        break;
                }
            }
            score = Mathf.FloorToInt(dist) + coins * 50;
            Waves(Time.time);
            PoseSurfers(dt);
            if (calloutT > 0f) { calloutT -= dt; if (calloutT <= 0f) callout.text = ""; }
            if (Versus) SendState(false, u, dist, air > 0f ? 1f : 0f);
        }

        void Jump(float seconds, float height)
        {
            air = seconds; airMax = seconds; airH = height;
            Play(jumpClip, 0.6f);
        }
        float airMax = 1f;

        void WipeOut()
        {
            wipe = 1.2f;
            speed = MinSpeed;
            Play(wipeClip, 0.5f); Play(splash, 0.8f);
            Buzz(0, 0.8f, 0.3f); Buzz(1, 0.8f, 0.3f);
            Say("WIPEOUT!");
        }

        void Say(string s) { callout.text = s; calloutT = 1.2f; }

        // ---------------------------------------------------------------- drawing

        void Waves(float t)
        {
            float span = SurferZ + 0.25f - FarZ;
            for (int i = 0; i < WaveLines; i++)
            {
                // each line rides the water toward you as you go, wrapping at the far end
                float f = Mathf.Repeat(i / (float)WaveLines + dist * Scale / span, 1f);
                float z = FarZ + f * span;
                var lr = waves[i];
                for (int j = 0; j < WavePts; j++)
                {
                    float x = -HalfW + j * (HalfW * 2f) / (WavePts - 1);
                    float y = Top + 0.004f + Mathf.Sin(x * 9f + i * 1.7f + t * 2f) * 0.006f;
                    lr.SetPosition(j, new Vector3(x, y, z));
                }
                lr.widthMultiplier = 0.004f + 0.004f * Mathf.Sin(f * Mathf.PI);
            }
        }

        void PoseSurfers(float dt)
        {
            float lift = air > 0f ? Mathf.Sin(Mathf.PI * (1f - air / airMax)) * airH : 0f;
            Vector3 p = new Vector3(LaneX(u, Seat), Top + 0.012f + lift, SurferZ);
            float lean = -uVel * 18f;
            board.SetLocalPositionAndRotation(p, Quaternion.Euler(90f - lift * 120f, 180f, lean));
            var pose = wipe > 0f ? MiniPose.Tumble : air > 0f ? MiniPose.Jump : MiniPose.Hold;
            surfer.Pose(p + Vector3.up * 0.006f, 180f + uVel * 10f, pose, Time.time * 2f, Time.time);
            surfer.root.localRotation = Quaternion.Euler(0, 180f + uVel * 10f, lean * 0.6f) * Quaternion.Euler(0, 70f, 0);
            wake.localPosition = p + new Vector3(0, -0.006f, 0.05f);
            wake.localScale = Vector3.one * (0.05f + speed * 0.008f) * (lift > 0.01f ? 0.3f : 1f);

            if (Versus)
            {
                float rz = Mathf.Clamp(SurferZ - (friendDist - dist) * Scale, FarZ + 0.1f, SurferZ + 0.2f);
                Vector3 rp = new Vector3(LaneX(friendU, 1 - Seat), Top + 0.012f + friendAir * 0.05f, rz);
                rivalBoard.SetLocalPositionAndRotation(rp, Quaternion.Euler(90f, 180f, 0));
                rival.Pose(rp + Vector3.up * 0.006f, 180f, friendAir > 0f ? MiniPose.Jump : MiniPose.Hold, Time.time * 2f, Time.time);
                rival.root.localRotation = Quaternion.Euler(0, 250f, 0);
            }
        }

        // ---------------------------------------------------------------- the link

        protected override void OnFriendState(int seat, int theirScore, float theirTime, float[] extra)
        {
            if (extra.Length < 3) return;
            friendU = extra[0]; friendDist = extra[1]; friendAir = extra[2];
        }

        protected override void OnFriendJoined() { rival.root.gameObject.SetActive(true); rivalBoard.gameObject.SetActive(true); }
        protected override void OnFriendLeft() { rival.root.gameObject.SetActive(false); rivalBoard.gameObject.SetActive(false); }

        protected override void OnRoundStop() { callout.text = ""; }

        // ---------------------------------------------------------------- the cool-down

        protected override float ResetSeconds => 3f;
        float coastFrom;

        /// <summary>
        /// Round over: you don't just freeze mid-wave. The board coasts to a stop and drifts back to the middle,
        /// the sea slows down under you, and the leftover buoys and coins float off before the next ride.
        /// </summary>
        protected override void ResetTick(float t)
        {
            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            if (t <= 0f) { coastFrom = speed; Say("NICE RIDE!"); }
            speed = coastFrom * (1f - Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t * 1.4f)));
            dist += speed * dt;
            u = Mathf.MoveTowards(u, 0f, dt * 0.6f);
            uVel = Mathf.MoveTowards(uVel, 0f, dt * 3f);
            air = Mathf.Max(0f, air - dt);
            wipe = 0f;
            for (int i = things.Count - 1; i >= 0; i--)
            {
                var th = things[i];
                float z = Z(th.d);
                bool keep = t < 0.8f && z > FarZ + 0.05f && z < SurferZ + 0.25f;
                th.t.localPosition = new Vector3(LaneX(th.u, Seat), Top - Mathf.Clamp01((t - 0.55f) * 4f) * 0.03f, z); // sink away at the end
                if (t >= 1f) { th.t.gameObject.SetActive(false); pool[(int)th.kind].Push(th.t); things.RemoveAt(i); continue; }
                th.t.gameObject.SetActive(keep);
            }
            if (calloutT > 0f) calloutT -= dt; else if (callout != null) callout.text = "";
            Waves(Time.time);
            PoseSurfers(dt);
        }

        protected override void ShowScore()
        {
            scoreText.text = score.ToString();
            infoText.text = $"TIME {Mathf.CeilToInt(timeLeft)}   ·   {Mathf.FloorToInt(dist)} m   ·   {coins} COINS" +
                            (Versus ? $"\nFRIEND {friendScore}" : $"\nHIGH {HighScore}");
        }

        protected override void AttractTick(float dt)
        {
            if (surfer == null) return;
            // The surfer cruises on their own while nobody's playing
            dist += 6f * dt;
            u = Mathf.Sin(Time.time * 0.6f) * 0.6f;
            uVel = Mathf.Cos(Time.time * 0.6f) * 0.36f;
            Waves(Time.time);
            PoseSurfers(dt);
        }

        /// <summary>Editor stills: mid-race with some of the sea in view.</summary>
        public void PreviewPlaying()
        {
            rng = new System.Random(3);
            dist = 40f; nextSpawn = 43f; u = -0.25f; uVel = -0.3f; speed = 10f;
            Generate();
            foreach (var th in things)
            {
                th.t.localPosition = new Vector3(LaneX(th.u, 0), Top, Z(th.d));
                th.t.gameObject.SetActive(Z(th.d) > FarZ + 0.05f);
            }
            air = 0.35f; airMax = 0.7f; airH = 0.07f;
            Waves(1f);
            PoseSurfers(0f);
            scoreText.text = "1,240";
            infoText.text = "TIME 27   ·   590 m   ·   13 COINS\nHIGH 2,050";
            callout.text = "BIG AIR! +100";
        }
    }
}
