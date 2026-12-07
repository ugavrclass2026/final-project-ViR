using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace ViR.Mini
{
    /// <summary>
    /// SKEE-BALL: grab a ball off the tray (grip or trigger) and roll it up the lane. The hump at the end
    /// launches it at the tilted target board. Like the real thing, the rings are raised walls: the ball bounces
    /// off them, can hop over them, and rolls down inside whichever ring it lands in until it drops through that
    /// ring's hole at the bottom (10-50; the middle hole is 50). The two top corner holes have their own walls
    /// and are worth 100. Anything outside the rings rolls off the bottom into the gutter.
    ///
    /// Things only VR can do: a holographic x2 gate floats in the air between the hump and the board, drifting
    /// side to side, and doubles any ball that flies through it; every ball leaves a neon trail; and your last
    /// ball is a golden comet worth double (x4 through the gate). 9 balls a game, no timer.
    /// Balls work like a real machine: pressing PLAY releases all 9, which roll out of the cabinet down a return
    /// chute along the right of the lane (machine -X) and queue up in a waist-high trough. Scored balls stay in the machine
    /// until the next game; a ball that rolls back down the lane comes back to the trough.
    /// Everything is in machine space: +Z toward the player, the lane runs away along -Z.
    /// </summary>
    public class SkeeBall : MiniGame
    {
        public const int BallsPerGame = 9;
        const float BallR = 0.035f, Gravity = 9.81f;
        // Lane: from the counter's back edge up a gentle incline to the hump
        // Real alleys are low: the ramp tops out at 27" (0.69 m) by the hump and slopes down to the player
        const float LaneY0 = 0.46f, Grade = 0.15f;
        const float CounterTop = LaneY0 - 0.02f, LaneStartZ = -0.35f, HumpZ = -1.85f, HalfLane = 0.3f;
        const float HumpY = LaneY0 + (LaneStartZ - HumpZ) * Grade;        // 0.685
        const float BackZ = -2.95f, RoofY = HumpY + 1.0f, GutterY = HumpY - 0.23f;
        // Target board: tilted back 35° from vertical, facing the player
        static readonly Vector3 BoardC = new Vector3(0, HumpY + 0.30f, -2.55f);   // placed (by simulation) where kicked balls land
        const float Tilt = 35f, BoardHalfW = 0.46f, BoardHalfH = 0.52f;
        static readonly Vector3 BoardN = new Vector3(0, Mathf.Sin(Tilt * Mathf.Deg2Rad), Mathf.Cos(Tilt * Mathf.Deg2Rad));  // toward the player
        static readonly Vector3 BoardU = new Vector3(0, Mathf.Cos(Tilt * Mathf.Deg2Rad), -Mathf.Sin(Tilt * Mathf.Deg2Rad)); // up the board
        const float RingCenterY = -0.06f;                                       // board coords of the bullseye
        static readonly float[] RingR = { 0.06f, 0.15f, 0.24f, 0.33f, 0.42f };   // 50, 40, 30, 20, 10
        static readonly int[] RingPts = { 50, 40, 30, 20, 10 };
        const float WallH = 0.07f, WallT = 0.006f;                              // ring walls: height off the board, half thickness
        static readonly Vector2[] Corner = { new Vector2(-0.34f, 0.40f), new Vector2(0.34f, 0.40f) };
        const float CornerWallR = 0.058f;
        // Soft, padded target: balls settle into a ring instead of bouncing back out (tuned by simulation)
        const float FaceBounce = 0.15f, WallBounce = 0.1f;
        // Real ball physics: a rolling sphere gets 5/7 of gravity along a slope (the rest spins it up), rolling
        // resistance slows it a little, it bounces off the lane when it lands hard, and the hump costs it height.
        const float DeckFrontZ = 0.35f;                          // the flat deck over the counter, in front of the foul line
        const float MuRoll = 0.015f, MuBoard = 0.06f, GroundBounce = 0.45f, HumpH = 0.05f;
        // The hump is a kicker: it boosts the ball up and squeezes launch speeds together, so even a gentle roll
        // flies up onto the rings and a hard one reaches the top (tuned in an offline simulation: ~21 points a ball)
        const float LaunchAngle = 42f * Mathf.Deg2Rad, KickBase = 2.6f, KickScale = 0.2f, KickMax = 4.3f, KickMinSpeed = 0.4f;
        // VR throws come out weaker than they feel (no weight in your hand): measure the last moment of the swing, boosted
        const float ThrowWindow = 0.06f, ThrowBoost = 1.3f;
        // The x2 gate (only possible in VR): floats between the hump and the board
        const float GateZ = -2.08f, GateY = HumpY + 0.2f, GateR = 0.11f, GateSwing = 0.22f;

        enum State { Queued, Held, Moving, Sinking, Away }   // Queued: in the return chute / trough

        class Ball
        {
            public Transform t;
            public Renderer body;
            public TrailRenderer trail;
            public Vector3 pos, vel;
            public State state = State.Away;
            public int hand = -1;
            public float u;                 // distance along the return path (negative: still inside the cabinet)
            public bool counted;            // already rolled once this game
            public float life, sink, mult = 1f;
            public bool rolling, scoring, golden, touched;   // touched: has reached the target
            public bool sliding;                              // left the hand without spin: loses speed spinning up when it lands
            public Vector3 sinkFrom, sinkTo;
            public int sinkPts, sinkRing;
            public readonly List<(Vector3 p, float t)> hist = new List<(Vector3, float)>();
        }

        struct Hole { public Vector2 c; public float r; public int pts, ring; }
        struct Wall { public Vector2 c; public float r; }

        readonly Ball[] balls = new Ball[BallsPerGame];
        readonly bool[] grabWas = new bool[2];
        readonly List<Hole> holes = new List<Hole>();
        readonly List<Wall> walls = new List<Wall>();
        int thrown;
        TextMeshPro boardScore, ballsText, pop;
        float popTime, attractIn = 1.5f;
        Transform[] lips;
        float[] lipFlash;
        Transform gate;
        float gateFlash;
        Material ballMat, goldMat;
        Gradient trailNormal, trailGold;
        AudioClip rollIn, thunk, grabClip, launch, gateClip, clack;

        protected override float Duration => 0f;
        protected override float CounterHeight => CounterTop;
        protected override string HowTo => "Grab a ball from the trough and ROLL it!\nFly it through the x2 gate · last ball is gold";

        static float LaneY(float z) => LaneY0 + (LaneStartZ - z) * Grade;
        // Ball return: a chute from the cabinet down the right side of the lane into a waist-high trough
        const float ReturnX = -0.42f,   /* machine -X = the player's right, like a real alley */ TroughY = 0.88f, TroughFrontZ = 0.3f, ReturnSpeed = 1.3f, Spacing = BallR * 2f + 0.004f;
        static readonly Vector3 ChuteTop = new Vector3(ReturnX, 1.06f, HumpZ - 0.05f);
        static readonly Vector3 ChuteEnd = new Vector3(ReturnX, TroughY + 0.015f, LaneStartZ);
        static readonly Vector3 TroughFront = new Vector3(ReturnX, TroughY, TroughFrontZ);
        static float ChuteLen => Vector3.Distance(ChuteTop, ChuteEnd);
        static float PathLen => ChuteLen + Vector3.Distance(ChuteEnd, TroughFront);
        static Vector3 PathPos(float u) => u <= ChuteLen
            ? Vector3.Lerp(ChuteTop, ChuteEnd, Mathf.Clamp01(u / ChuteLen))
            : Vector3.Lerp(ChuteEnd, TroughFront, Mathf.Clamp01((u - ChuteLen) / (PathLen - ChuteLen)));
        static Vector3 OnBoard(float bx, float by) => BoardC + Vector3.right * bx + BoardU * by;
        int BallsLeft => BallsPerGame - thrown;

        // ---------------------------------------------------------------- build

        protected override void BuildGame(Transform root)
        {
            Color a = cfg.primaryColor, b = cfg.secondaryColor;
            var dark = kit.Surface(Palette.Deep, Color.black, Env, 0.5f, b);
            var body = kit.Surface(Palette.Plum, Color.black, Env, 0.8f, a);
            var laneMat = kit.Surface(new Color(0.55f, 0.32f, 0.2f), new Color(0.2f, 0.1f, 0.05f), Env, 0.9f, a); // wood-ish
            var hole = kit.Neon(new Color(0.01f, 0.005f, 0.02f), Env, 1f);   // flat black: reads as an opening
            rollIn = MiniAudio.Arp(new[] { 76, 83, 88 }, 0.06f);
            thunk = MiniAudio.Bonk();
            grabClip = MiniAudio.Tone(72, 0.1f, 25f);
            launch = MiniAudio.Swish();
            gateClip = MiniAudio.Arp(new[] { 84, 88, 91, 96 }, 0.04f);
            clack = MiniAudio.Tone(88, 0.06f, 40f);

            BuildReturn(root, dark, b);

            // Lane: a tilted plank between two wide black side rails with glowing light bars set into their tops,
            // a lit strip down each inner edge, and oval lights on the front (like a modern Skee-Ball alley)
            float len = LaneStartZ - HumpZ, midZ = (LaneStartZ + HumpZ) * 0.5f;
            var tilt = Quaternion.Euler(Mathf.Atan(Grade) * Mathf.Rad2Deg, 0, 0);
            var railMat = kit.Surface(new Color(0.05f, 0.05f, 0.07f), Color.black, Env, 0.45f, a);
            const float RailW = 0.13f, RailTop = 0.09f, RailDepth = 0.55f;
            VisualKit.Box(root, "Lane", new Vector3(0, LaneY(midZ) - 0.02f, midZ), new Vector3(HalfLane * 2f, 0.04f, len + 0.02f), laneMat, tilt);
            // The deck: the lane surface carries on, flat, over the counter to the front edge
            VisualKit.Box(root, "Deck", new Vector3(0, LaneY0 - 0.02f, (LaneStartZ + DeckFrontZ) * 0.5f), new Vector3(HalfLane * 2f, 0.04f, DeckFrontZ - LaneStartZ), laneMat);
            float baseH = LaneY(LaneStartZ) - 0.04f;
            VisualKit.Box(root, "LaneBase", new Vector3(0, baseH * 0.5f, midZ), new Vector3(HalfLane * 2f, baseH, len), railMat);
            var barMat = kit.Neon(a, Env, 1.6f);
            for (int s = -1; s <= 1; s += 2)
            {
                float x = s * (HalfLane + RailW * 0.5f);
                // The rail follows the slope; a skirt under it reaches the floor
                VisualKit.Box(root, "SideRail", new Vector3(x, LaneY(midZ) + RailTop - RailDepth * 0.5f, midZ), new Vector3(RailW, RailDepth, len + 0.02f), railMat, tilt);
                VisualKit.Box(root, "RailSkirt", new Vector3(x, 0.13f, midZ), new Vector3(RailW, 0.26f, len), railMat);
                // Over the counter the rail runs on flat to the front edge
                float frontLen = 0.35f - LaneStartZ;
                VisualKit.Box(root, "RailFront", new Vector3(x, (CounterTop + LaneY(LaneStartZ) + RailTop) * 0.5f, (LaneStartZ + 0.35f) * 0.5f),
                    new Vector3(RailW, LaneY(LaneStartZ) + RailTop - CounterTop, frontLen), railMat);
                // Long light bars set into the rail top
                float barX = s * (HalfLane + RailW * 0.55f);
                VisualKit.Box(root, "LightBar", new Vector3(barX, LaneY(LaneStartZ) + RailTop + 0.004f, (LaneStartZ + 0.33f) * 0.5f), new Vector3(0.045f, 0.012f, frontLen - 0.06f), barMat);
                for (int k = 0; k < 4; k++)
                {
                    float zc = LaneStartZ - 0.22f - k * 0.37f;
                    VisualKit.Box(root, "LightBar", new Vector3(barX, LaneY(zc) + RailTop + 0.004f, zc), new Vector3(0.045f, 0.012f, 0.3f), barMat, tilt);
                }
                // Lit strip along the inner top edge, and a glowing oval on the front panel
                float ex = s * (HalfLane + 0.01f);
                kit.NeonTube(root, new Vector3(ex, LaneY(LaneStartZ) + RailTop, LaneStartZ), new Vector3(ex, LaneY(HumpZ) + RailTop, HumpZ), s < 0 ? a : b, Env, 0.012f);
                kit.NeonTube(root, new Vector3(ex, LaneY(LaneStartZ) + RailTop, 0.35f), new Vector3(ex, LaneY(LaneStartZ) + RailTop, LaneStartZ), s < 0 ? a : b, Env, 0.012f, halo: false);
                VisualKit.Primitive(PrimitiveType.Cylinder, root, "FrontOval", new Vector3(s * 0.38f, 0.2f, 0.357f), new Vector3(0.07f, 0.004f, 0.15f), barMat, Quaternion.Euler(90, 0, 0));
                kit.Halo(root, new Vector3(s * 0.38f, 0.2f, 0.37f), 0.3f, a, Env, 0.4f);
            }
            kit.NeonTube(root, new Vector3(-HalfLane, LaneY(LaneStartZ) + 0.002f, LaneStartZ - 0.03f), new Vector3(HalfLane, LaneY(LaneStartZ) + 0.002f, LaneStartZ - 0.03f), Palette.Lemon, Env, 0.008f, halo: false);
            VisualKit.Box(root, "Hump", new Vector3(0, LaneY(HumpZ) + 0.035f, HumpZ - 0.06f), new Vector3(HalfLane * 2f, 0.03f, 0.16f), dark, Quaternion.Euler(-32f, 0, 0));
            kit.NeonTube(root, new Vector3(-HalfLane, LaneY(HumpZ) + 0.08f, HumpZ - 0.12f), new Vector3(HalfLane, LaneY(HumpZ) + 0.08f, HumpZ - 0.12f), a, Env, 0.01f, halo: false);

            // Target housing: side walls, back, roof, gutter
            float hx = BoardHalfW + 0.06f;
            for (int s = -1; s <= 1; s += 2)
                VisualKit.Box(root, "Side", new Vector3(s * hx, RoofY * 0.5f, -2.4f), new Vector3(0.04f, RoofY, 1.1f), body);
            VisualKit.Box(root, "Back", new Vector3(0, RoofY * 0.5f, BackZ - 0.02f), new Vector3(hx * 2f, RoofY, 0.04f), body);
            VisualKit.Box(root, "Roof", new Vector3(0, RoofY + 0.02f, -2.4f), new Vector3(hx * 2f + 0.04f, 0.04f, 1.14f), dark);
            VisualKit.Box(root, "Gutter", new Vector3(0, GutterY - 0.02f, -2.2f), new Vector3(hx * 2f, 0.04f, 0.5f), dark);
            kit.NeonTube(root, new Vector3(-hx, RoofY, -1.86f), new Vector3(hx, RoofY, -1.86f), a, Env, 0.012f);
            kit.NeonTube(root, new Vector3(-hx, 0.02f, -1.86f), new Vector3(-hx, RoofY, -1.86f), b, Env, 0.01f, halo: false);
            kit.NeonTube(root, new Vector3(hx, 0.02f, -1.86f), new Vector3(hx, RoofY, -1.86f), b, Env, 0.01f, halo: false);

            BuildBoard(root, body, hole);
            BuildGate(root);

            // Big score above the board (spectators can read it too), balls left under it, and a +points pop
            boardScore = VisualKit.Text(root, "0", new Vector3(0, RoofY + 0.32f, -2.0f), 0.24f, Palette.White, 1f, true, a);
            boardScore.transform.localRotation = Quaternion.Euler(0, 180, 0);
            ballsText = VisualKit.Text(root, "", new Vector3(0, RoofY + 0.12f, -1.98f), 0.07f, b, 1f, true);
            ballsText.transform.localRotation = Quaternion.Euler(0, 180, 0);
            pop = VisualKit.Text(root, "", Vector3.zero, 0.12f, Palette.Lemon, 0.8f, true, Palette.Warm);
            pop.transform.localRotation = Quaternion.Euler(0, 180, 0);
            pop.gameObject.SetActive(false);

            // Balls, each with a neon trail
            ballMat = kit.Neon(Palette.Warm, Env, 1.1f);
            goldMat = kit.Neon(Palette.Lemon, Env, 2.2f);
            var stripe = kit.Neon(Palette.White, Env, 0.8f);
            var trailMat = kit.Additive(Color.white, VisualKit.GlowShape.Trail, Env, 1.3f);
            trailNormal = Fade(Palette.Warm, Palette.Pink);
            trailGold = Fade(Palette.Lemon, Palette.Warm);
            for (int i = 0; i < balls.Length; i++)
            {
                var t = VisualKit.Group(root, "SkeeBall", ChuteTop);
                var sphere = VisualKit.Primitive(PrimitiveType.Sphere, t, "Sphere", Vector3.zero, Vector3.one * BallR * 2f, ballMat);
                VisualKit.Primitive(PrimitiveType.Cylinder, t, "Stripe", Vector3.zero, new Vector3(BallR * 2.03f, 0.002f, BallR * 2.03f), stripe);
                var tr = t.gameObject.AddComponent<TrailRenderer>();
                tr.time = 0.35f;
                tr.minVertexDistance = 0.01f;
                tr.widthMultiplier = BallR * 1.6f;
                tr.sharedMaterial = trailMat;
                tr.colorGradient = trailNormal;
                tr.alignment = LineAlignment.View;
                tr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                tr.emitting = false;
                balls[i] = new Ball { t = t, pos = ChuteTop, body = sphere.GetComponent<Renderer>(), trail = tr };
                t.gameObject.SetActive(false);   // inside the machine until a game releases them
            }
            UpdateBoardText();
        }

        /// <summary>The ball return: chute out of the cabinet, posts, and the trough at waist height.</summary>
        void BuildReturn(Transform root, Material dark, Color col)
        {
            Vector3 under = Vector3.down * (BallR + 0.012f);
            void Channel(Vector3 from, Vector3 to, string name)
            {
                Vector3 mid = (from + to) * 0.5f + under, dir = to - from;
                VisualKit.Box(root, name, mid, new Vector3(BallR * 2f + 0.03f, 0.02f, dir.magnitude), dark, Quaternion.LookRotation(dir));
                for (int s = -1; s <= 1; s += 2)
                {
                    Vector3 side = Vector3.right * s * (BallR + 0.012f) + Vector3.down * BallR * 0.3f;
                    kit.NeonTube(root, from + side, to + side, col, Env, 0.008f, halo: false);
                }
            }
            Channel(ChuteTop, ChuteEnd, "ReturnChute");
            Channel(ChuteEnd, TroughFront, "Trough");
            // End stop, and posts holding it all up
            VisualKit.Box(root, "TroughStop", TroughFront + new Vector3(0, -0.005f, BallR + 0.015f), new Vector3(BallR * 2f + 0.03f, 0.06f, 0.02f), dark);
            kit.NeonTube(root, TroughFront + new Vector3(-BallR - 0.012f, 0.025f, BallR + 0.02f), TroughFront + new Vector3(BallR + 0.012f, 0.025f, BallR + 0.02f), Palette.Lemon, Env, 0.01f, halo: false);
            foreach (float z in new[] { 0.2f, -0.6f, -1.2f })
            {
                Vector3 top = z > LaneStartZ ? Vector3.Lerp(ChuteEnd, TroughFront, Mathf.InverseLerp(LaneStartZ, TroughFrontZ, z))
                                             : Vector3.Lerp(ChuteTop, ChuteEnd, Mathf.InverseLerp(ChuteTop.z, LaneStartZ, z));
                float floorY = z > LaneStartZ ? CounterTop : 0f;
                float hgt = top.y - BallR - 0.02f - floorY;
                VisualKit.Box(root, "ReturnPost", new Vector3(ReturnX, floorY + hgt * 0.5f, z), new Vector3(0.03f, hgt, 0.03f), dark);
            }
            var tag = VisualKit.Text(root, "BALLS", TroughFront + new Vector3(0, 0.06f, 0.06f), 0.03f, Palette.Lemon, 0.3f, true);
            tag.transform.localRotation = Quaternion.Euler(0, 180, 0);
        }

        static Gradient Fade(Color from, Color to)
        {
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(from, 0), new GradientColorKey(to, 1) },
                new[] { new GradientAlphaKey(0.9f, 0), new GradientAlphaKey(0f, 1) });
            return g;
        }

        /// <summary>The target: a face, raised ring walls with neon lips, and a hole at the bottom of each ring.</summary>
        void BuildBoard(Transform root, Material body, Material holeMat)
        {
            // A group whose +Y is the board normal and +Z runs up the board: things built in it lie on the board
            var board = VisualKit.Group(root, "Board", BoardC, Quaternion.LookRotation(BoardU, BoardN));
            VisualKit.Box(board, "Face", new Vector3(0, -0.02f, 0), new Vector3(BoardHalfW * 2f, 0.03f, BoardHalfH * 2f), body);
            var wallMesh = BandMesh();
            Color[] col = { Palette.Lemon, Palette.Pink, Palette.Cyan, Palette.Mint, Palette.Purple };
            lips = new Transform[RingR.Length + 1];
            lipFlash = new float[lips.Length];

            for (int i = 0; i < RingR.Length; i++)
            {
                Vector2 c = new Vector2(0, RingCenterY);
                walls.Add(new Wall { c = c, r = RingR[i] });
                var wallMat = kit.Surface(col[i] * 0.35f, col[i] * 0.3f, Env, 1f, Color.white);
                VisualKit.MeshObject(board, "Wall" + RingPts[i], wallMesh, wallMat, new Vector3(c.x, 0, c.y), Quaternion.identity, new Vector3(RingR[i], WallH, RingR[i]));
                lips[i] = kit.Ring(board, "Lip" + RingPts[i], new Vector3(c.x, WallH, c.y), RingR[i], col[i], Env, 0.01f).transform;

                // The ring's hole: the 50 is the centre, the others sit at the bottom of their ring (where a ball rolls to)
                float mid = i == 0 ? 0f : (RingR[i - 1] + RingR[i]) * 0.5f;
                float hr = i == 0 ? 0.05f : Mathf.Min(0.046f, (RingR[i] - RingR[i - 1]) * 0.5f);
                var hc = new Vector2(c.x, c.y - mid);
                holes.Add(new Hole { c = hc, r = hr, pts = RingPts[i], ring = i });
                HoleVisual(board, hc, hr, holeMat, wallMesh, col[i]);
                // Point label in the top of the band, where you aim
                Label(i == 0 ? new Vector2(0, RingCenterY + 0.0f) : new Vector2(0, RingCenterY + mid), RingPts[i].ToString(), i == 0 ? 0.045f : 0.04f, col[i], i == 0 ? WallH + 0.01f : 0.004f);
            }
            var cornerLips = VisualKit.Group(board, "CornerLips");
            lips[RingR.Length] = cornerLips;
            var cornerMat = kit.Surface(Palette.Warm * 0.35f, Palette.Warm * 0.3f, Env, 1f, Color.white);
            foreach (var c in Corner)
            {
                walls.Add(new Wall { c = c, r = CornerWallR });
                holes.Add(new Hole { c = c, r = CornerWallR - 0.006f, pts = 100, ring = RingR.Length });
                VisualKit.MeshObject(board, "Wall100", wallMesh, cornerMat, new Vector3(c.x, 0, c.y), Quaternion.identity, new Vector3(CornerWallR, WallH, CornerWallR));
                kit.Ring(cornerLips, "Lip100", new Vector3(c.x, WallH, c.y), CornerWallR, Palette.Warm, Env, 0.01f);
                HoleVisual(board, c, CornerWallR - 0.006f, holeMat, wallMesh, Palette.Warm);
                Label(new Vector2(c.x, c.y - CornerWallR - 0.035f), "100", 0.035f, Palette.Warm, 0.004f);
            }
        }

        /// <summary>A hole you can see from the lane: black opening, a dark tube going down, and a glowing rim.</summary>
        void HoleVisual(Transform board, Vector2 c, float r, Material black, Mesh tube, Color rim)
        {
            VisualKit.Primitive(PrimitiveType.Cylinder, board, "Hole", new Vector3(c.x, 0.004f, c.y), new Vector3(r * 2f, 0.002f, r * 2f), black);
            VisualKit.MeshObject(board, "HoleTube", tube, black, new Vector3(c.x, -0.08f, c.y), Quaternion.identity, new Vector3(r, 0.08f, r));
            kit.Ring(board, "HoleRim", new Vector3(c.x, 0.008f, c.y), r, Color.Lerp(rim, Color.white, 0.5f), Env, 0.006f);
        }

        /// <summary>The floating x2 gate: a holographic hoop that drifts across the path of the ball.</summary>
        void BuildGate(Transform root)
        {
            gate = VisualKit.Group(root, "X2Gate", new Vector3(0, GateY, GateZ));
            kit.Ring(gate, "Hoop", Vector3.zero, GateR, Palette.Cyan, Env, 0.012f).transform.localRotation = Quaternion.Euler(90, 0, 0);
            kit.Ring(gate, "Hoop2", Vector3.zero, GateR * 0.82f, Palette.Pink, Env, 0.005f).transform.localRotation = Quaternion.Euler(90, 0, 0);
            kit.Halo(gate, Vector3.zero, GateR * 3.2f, Palette.Cyan, Env, 0.35f);
            var t = VisualKit.Text(gate, "x2", new Vector3(0, GateR + 0.05f, 0), 0.06f, Palette.White, 0.3f, true, Palette.Cyan);
            t.transform.localRotation = Quaternion.Euler(0, 180, 0);
        }

        /// <summary>Open cylinder of radius 1 from y=0 to y=1, double-sided (a ring wall).</summary>
        static Mesh BandMesh()
        {
            const int n = 48;
            var v = new Vector3[(n + 1) * 2];
            var nm = new Vector3[v.Length];
            for (int i = 0; i <= n; i++)
            {
                float a = i * Mathf.PI * 2f / n;
                var d = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
                v[i * 2] = d; v[i * 2 + 1] = d + Vector3.up;
                nm[i * 2] = nm[i * 2 + 1] = d;
            }
            var tri = new List<int>();
            for (int i = 0; i < n; i++)
            {
                int a0 = i * 2, a1 = a0 + 1, b0 = a0 + 2, b1 = a0 + 3;
                tri.AddRange(new[] { a0, a1, b0, b0, a1, b1 });   // outside
                tri.AddRange(new[] { a0, b0, a1, b0, b1, a1 });   // inside
            }
            var m = new Mesh { name = "SkeeWall", vertices = v, normals = nm };
            m.SetTriangles(tri, 0);
            m.RecalculateBounds();
            return m;
        }

        /// <summary>Text lying on the board at board coords (x, y), readable from the lane.</summary>
        void Label(Vector2 at, string s, float size, Color col, float lift)
        {
            var t = VisualKit.Text(transform, s, OnBoard(at.x, at.y) + BoardN * (0.012f + lift), size, col, 0.3f, true);
            t.transform.localRotation = Quaternion.LookRotation(-BoardN, BoardU);
        }

        // ---------------------------------------------------------------- round

        /// <summary>PLAY: collect any balls still out, then release all 9 down the return chute (they arrive during the countdown).</summary>
        protected override void StartCountdown()
        {
            base.StartCountdown();
            thrown = 0;
            for (int i = 0; i < balls.Length; i++)
            {
                var b = balls[i];
                Collect(b);
                b.counted = false;
                b.state = State.Queued;
                b.u = -0.15f - i * Spacing * 1.6f;   // one after another out of the cabinet
            }
            UpdateBoardText();
        }

        protected override void OnRoundStart()
        {
            thrown = 0;
            RefreshGolden();
            UpdateBoardText();
        }

        /// <summary>Balls in the return roll on their own, whatever phase the game is in.</summary>
        protected override void LateUpdate() { base.LateUpdate(); StepReturn(Time.deltaTime); }

        void StepReturn(float dt)
        {
            queue.Clear();
            foreach (var b in balls) if (b.state == State.Queued) queue.Add(b);
            if (queue.Count == 0) return;
            queue.Sort((x, y) => y.u.CompareTo(x.u));   // front of the trough first
            float L = PathLen;
            for (int k = 0; k < queue.Count; k++)
            {
                var b = queue[k];
                float target = L - k * Spacing;
                float before = b.u;
                if (b.u < target) b.u = Mathf.Min(target, b.u + ReturnSpeed * dt);
                bool inside = b.u < 0f;
                if (b.t.gameObject.activeSelf == inside) b.t.gameObject.SetActive(!inside);
                b.pos = PathPos(Mathf.Max(0f, b.u));
                b.t.localPosition = b.pos;
                float moved = b.u - before;
                if (moved > 0f) b.t.Rotate(transform.TransformDirection(Vector3.right), -moved / BallR * Mathf.Rad2Deg, Space.World);
            }
        }

        readonly List<Ball> queue = new List<Ball>();

        /// <summary>Editor previews: all 9 balls lined up in the trough, as after PLAY.</summary>
        public void PreviewBallsInTrough()
        {
            for (int k = 0; k < balls.Length; k++)
            {
                var b = balls[k];
                b.state = State.Queued;
                b.u = PathLen - k * Spacing;
                b.pos = PathPos(b.u);
                b.t.localPosition = b.pos;
                b.t.gameObject.SetActive(true);
            }
        }

        protected override void OnRoundTick(float dt)
        {
            for (int h = 0; h < 2; h++)
            {
                var s = Hand(h);
                bool holding = s.tracked && (s.grip > 0.6f || s.pinch > 0.6f);
                bool released = s.tracked && s.grip < 0.3f && s.pinch < 0.3f;
                var mine = HeldBy(h);
                if (holding && !grabWas[h] && mine == null)
                {
                    var b = NearestGrabbable(Local(s.palm), 0.16f);
                    if (b != null) { b.state = State.Held; b.hand = h; b.hist.Clear(); b.trail.emitting = false; Play(grabClip, 0.3f); }
                }
                if (mine != null)
                {
                    mine.pos = Local(s.palm);
                    mine.hist.Add((mine.pos, Time.time));
                    while (mine.hist.Count > 0 && Time.time - mine.hist[0].t > 0.1f) mine.hist.RemoveAt(0);
                    if (released || !s.tracked) Release(mine);
                }
                if (holding) grabWas[h] = true; else if (released) grabWas[h] = false;
            }

            StepAll(dt);
            if (AllCollected()) GameOver();
        }

        protected override void ShowScore()
        {
            scoreText.text = score.ToString();
            infoText.text = $"BALLS {BallsLeft}   ·   HIGH {HighScore}";
        }

        protected override void OnRoundStop()
        {
            foreach (var b in balls) Collect(b);   // the machine keeps them until the next game
            RefreshGolden();
            for (int h = 0; h < 2; h++) grabWas[h] = false;
            UpdateBoardText();
        }

        /// <summary>A ball rolls itself up the lane every few seconds while nobody is playing.</summary>
        protected override void AttractTick(float dt)
        {
            StepAll(dt);
            attractIn -= dt;
            if (attractIn > 0f || AnyInPlay()) return;
            attractIn = Random.Range(2.5f, 4f);
            var b = balls[Random.Range(0, balls.Length)];
            if (b.state != State.Away) return;
            b.t.gameObject.SetActive(true);
            b.pos = new Vector3(Random.Range(-0.1f, 0.1f), LaneY0 + BallR, 0.15f);
            b.vel = new Vector3(Random.Range(-0.12f, 0.12f), 0, -Random.Range(3.2f, 5.5f));
            b.sliding = false;
            Launch(b, scoring: false);
        }

        // ---------------------------------------------------------------- balls

        Ball HeldBy(int h) { foreach (var b in balls) if (b.state == State.Held && b.hand == h) return b; return null; }

        Ball NearestGrabbable(Vector3 p, float within)
        {
            Ball best = null; float bd = within * within;
            foreach (var b in balls)
            {
                // From the return (anywhere you can reach), or a ball that rolled back to the foul line
                bool ok = (b.state == State.Queued && b.u >= 0f) || (b.state == State.Moving && b.pos.z > LaneStartZ - 0.25f && b.vel.sqrMagnitude < 1f);
                if (!ok) continue;
                float d = (b.pos - p).sqrMagnitude;
                if (d < bd) { bd = d; best = b; }
            }
            return best;
        }

        bool AllCollected() { foreach (var b in balls) if (b.state != State.Away) return false; return true; }

        bool AnyInPlay() { foreach (var b in balls) if (b.state == State.Moving || b.state == State.Sinking || b.state == State.Held) return true; return false; }

        void Release(Ball b)
        {
            b.hand = -1;
            Vector3 v = Vector3.zero;
            if (b.hist.Count >= 2)
            {
                var (p1, t1) = b.hist[b.hist.Count - 1];
                int i0 = b.hist.Count - 2;
                while (i0 > 0 && t1 - b.hist[i0].t < ThrowWindow) i0--;   // the last moment of the swing, not its slow start
                var (p0, t0) = b.hist[i0];
                v = (p1 - p0) / Mathf.Max(0.011f, t1 - t0) * ThrowBoost;
            }
            b.hist.Clear();
            if (v.magnitude > 9f) v = v.normalized * 9f;
            // Set down gently over the counter: back into the trough, doesn't count as a ball
            if (v.magnitude < 0.6f && b.pos.z > LaneStartZ) { Enqueue(b); return; }
            b.vel = v;
            // Let go above the surface (tossed rather than rolled): it has no spin and will skid when it lands
            b.sliding = !Ground(b.pos, out float gyRel, out _) || b.pos.y > gyRel + BallR + 0.03f;
            if (!b.counted && playing)
            {
                b.counted = true;
                thrown++;
                b.golden = thrown == BallsPerGame;   // the last ball of the game
                b.mult = b.golden ? 2f : 1f;
                UpdateBoardText();
            }
            Launch(b, scoring: playing);
        }

        void Launch(Ball b, bool scoring)
        {
            b.state = State.Moving;
            b.scoring = scoring;
            if (!scoring) b.mult = 1f;
            b.life = 0f;
            b.rolling = Ground(b.pos, out float gyL, out _) && b.pos.y <= gyL + BallR + 0.005f;
            b.touched = false;
            b.trail.Clear();
            b.trail.emitting = true;
        }

        void StepAll(float dt)
        {
            for (int l = 0; l < lipFlash.Length; l++)
                if (lipFlash[l] > 0f)
                {
                    lipFlash[l] -= dt;
                    float k = 1f + 0.08f * Mathf.Max(0f, lipFlash[l]);
                    lips[l].localScale = (l < RingR.Length ? Vector3.one * RingR[l] : Vector3.one) * k;
                }
            if (popTime > 0f)
            {
                popTime -= dt;
                pop.transform.localPosition += Vector3.up * dt * 0.25f;
                pop.alpha = Mathf.Clamp01(popTime * 2f);
                if (popTime <= 0f) pop.gameObject.SetActive(false);
            }
            // The gate drifts across the ball's path
            Vector3 gp = gate.localPosition;
            gp.x = Mathf.Sin(Time.time * 0.9f) * GateSwing;
            gate.localPosition = gp;
            if (gateFlash > 0f) gateFlash -= dt;
            gate.localScale = Vector3.one * (1f + 0.3f * Mathf.Max(0f, gateFlash));

            int sub = Mathf.CeilToInt(dt / 0.003f);   // small steps: fast balls must not pass through ring walls
            float h = dt / Mathf.Max(1, sub);
            foreach (var b in balls)
            {
                if (b.state == State.Moving) for (int k = 0; k < sub && b.state == State.Moving; k++) Move(b, h);
                else if (b.state == State.Sinking) Sink(b, dt);
                if (b.state != State.Away) b.t.localPosition = b.pos;
                if (b.state == State.Moving && b.vel.sqrMagnitude > 0.01f)
                {
                    var axis = Vector3.Cross(Vector3.up, b.vel);
                    if (axis.sqrMagnitude > 1e-6f) b.t.Rotate(transform.TransformDirection(axis.normalized), b.vel.magnitude / BallR * Mathf.Rad2Deg * dt, Space.World);
                }
            }
        }

        /// <summary>The deck (flat, over the counter) and the lane (sloping up to the hump) under a ball, if any.</summary>
        static bool Ground(Vector3 p, out float y, out float slope)
        {
            y = 0f; slope = 0f;
            if (Mathf.Abs(p.x) > HalfLane || p.z > DeckFrontZ || p.z < HumpZ) return false;
            if (p.z > LaneStartZ) { y = LaneY0; return true; }
            y = LaneY(p.z); slope = Grade;
            return true;
        }

        static void Resist(ref Vector3 v, float mu, float dt)
        {
            float sp = v.magnitude;
            if (sp > 1e-6f) v -= v / sp * Mathf.Min(sp, mu * Gravity * dt);
        }

        void Move(Ball b, float dt)
        {
            b.life += dt;
            Vector3 prev = b.pos;
            if (b.rolling && Ground(b.pos, out _, out float slope))
            {
                // Rolling: 5/7 of gravity along the surface (the rest goes into spin), plus rolling resistance
                Vector3 n = new Vector3(0f, 1f, slope).normalized;
                Vector3 gAlong = Vector3.down * Gravity;
                gAlong -= n * Vector3.Dot(gAlong, n);
                b.vel += gAlong * (5f / 7f) * dt;
                Resist(ref b.vel, MuRoll, dt);
                b.vel -= n * Vector3.Dot(b.vel, n);
                b.pos += b.vel * dt;
                if (Ground(b.pos, out float gy, out _)) b.pos.y = gy + BallR;
                else
                {
                    b.rolling = false;
                    if (b.pos.z < HumpZ) HitHump(b);
                }
            }
            else
            {
                b.rolling = false;
                b.vel += Vector3.down * Gravity * dt;
                b.pos += b.vel * dt;
                // Hopping over the end of the lane low down still hits the kicker
                if (prev.z >= HumpZ && b.pos.z < HumpZ && b.vel.z < 0f && Mathf.Abs(b.pos.x) <= HalfLane && b.pos.y < HumpY + BallR + 0.08f)
                {
                    HitHump(b);
                    return;
                }
                if (Ground(b.pos, out float gy, out float sl) && b.pos.y <= gy + BallR && b.vel.y <= 0f)
                {
                    Vector3 n = new Vector3(0f, 1f, sl).normalized;
                    b.pos.y = gy + BallR;
                    float vn = Vector3.Dot(b.vel, n);
                    if (vn < -0.6f) { b.vel -= n * vn * (1f + GroundBounce); Play(thunk, Mathf.Clamp01(-vn * 0.1f)); }
                    else
                    {
                        b.vel -= n * vn;
                        if (b.sliding) { b.vel *= 5f / 7f; b.sliding = false; }   // friction spins it up
                        b.rolling = true;
                    }
                }
            }
            // Side rails along the deck and lane
            if (b.pos.z <= DeckFrontZ && b.pos.z >= HumpZ - 0.3f && Mathf.Abs(b.pos.x) > HalfLane - BallR)
            {
                float top = (b.pos.z > LaneStartZ ? LaneY0 : LaneY(Mathf.Max(b.pos.z, HumpZ))) + 0.09f;
                if (b.pos.y < top + BallR * 0.5f)
                {
                    b.pos.x = Mathf.Sign(b.pos.x) * (HalfLane - BallR);
                    b.vel.x = -b.vel.x * 0.5f;
                }
            }
            // Rolled back to you: it drops into the return at the front of the deck, or stops on it
            if (b.pos.z > LaneStartZ && Mathf.Abs(b.pos.x) <= HalfLane && b.pos.y < LaneY0 + BallR + 0.02f && b.vel.z > 0f
                && (b.pos.z > DeckFrontZ - BallR || (b.rolling && b.vel.sqrMagnitude < 0.01f)))
            {
                // A ball you rolled that comes back is used up (the machine keeps it): only 9 balls a game.
                // One that never counted (dropped before a roll) goes back into the trough.
                if (playing && !b.counted) Enqueue(b); else Resolve(b, 0, -1, playSound: true);
                return;
            }
            // Flying through the x2 gate
            if (prev.z > GateZ && b.pos.z <= GateZ)
            {
                Vector2 off = new Vector2(b.pos.x - gate.localPosition.x, b.pos.y - GateY);
                if (off.magnitude < GateR - BallR * 0.5f)
                {
                    if (b.scoring) b.mult *= 2f;
                    gateFlash = 0.6f;
                    Play(gateClip, 0.7f);
                }
            }
            // Target housing: walls, roof, back, then the board
            if (b.pos.z < HumpZ)
            {
                float hx = BoardHalfW + 0.06f - BallR;
                if (Mathf.Abs(b.pos.x) > hx) { b.pos.x = Mathf.Sign(b.pos.x) * hx; b.vel.x = -b.vel.x * 0.5f; }
                if (b.pos.y > RoofY - BallR) { b.pos.y = RoofY - BallR; b.vel.y = -Mathf.Abs(b.vel.y) * 0.3f; }
                if (b.pos.z < BackZ + BallR) { b.pos.z = BackZ + BallR; b.vel.z = Mathf.Abs(b.vel.z) * 0.3f; }
                Board(b, dt);
                if (b.state != State.Moving) return;
                if (b.pos.y < GutterY + BallR)
                {
                    // Reached the board but missed every ring: it drops off the bottom into the 10, like a real
                    // machine. Short balls and ones that flew over the top score nothing.
                    bool inFront = Vector3.Dot(b.pos - BoardC, BoardN) > 0f;
                    if (b.touched && inFront) Resolve(b, 10, RingR.Length - 1, playSound: true);
                    else Resolve(b, 0, -1, playSound: true);
                    return;
                }
            }

            if (b.pos.y < BallR || b.life > 12f || b.pos.z > 2.5f) Resolve(b, 0, -1, playSound: b.pos.y < BallR);
        }

        /// <summary>
        /// The hump is a spring kicker: any ball that reaches it with a little speed is fired up at the board, and
        /// launch speeds are squeezed together so a gentle roll and a hard one both fly up onto the rings.
        /// </summary>
        void HitHump(Ball b)
        {
            float vz = -b.vel.z;
            if (vz < KickMinSpeed)
            {   // barely reached it: rolls back down toward you
                b.pos.z = HumpZ + 0.002f;
                b.pos.y = LaneY(b.pos.z) + BallR;
                b.vel.z = Mathf.Abs(b.vel.z) * 0.4f;
                b.rolling = true;
                return;
            }
            float sp = Mathf.Min(KickBase + KickScale * vz, KickMax);
            b.rolling = false;
            b.vel = new Vector3(b.vel.x, sp * Mathf.Sin(LaunchAngle), -sp * Mathf.Cos(LaunchAngle));
            b.pos.y = HumpY + BallR + HumpH;
            Play(launch, 0.35f);
        }

        /// <summary>
        /// The ball against the target: the face holds it up except over a hole, and the ring walls push it back
        /// (they're short tubes standing on the board, so it can also roll over their tops).
        /// </summary>
        void Board(Ball b, float dt)
        {
            Vector3 d = b.pos - BoardC;
            float h = Vector3.Dot(d, BoardN), bx = d.x, by = Vector3.Dot(d, BoardU);
            if (Mathf.Abs(bx) > BoardHalfW + BallR || Mathf.Abs(by) > BoardHalfH + BallR || h > WallH + BallR * 2f || h < -0.3f) return;

            if (h < BallR * 1.05f) b.touched = true;
            // Fell through a hole: it's in (a ball rolling across one drops in once it dips)
            int over = -1;
            for (int i = 0; i < holes.Count; i++)
                if ((new Vector2(bx, by) - holes[i].c).magnitude < holes[i].r - BallR * 0.25f) { over = i; break; }
            if (over >= 0 && h < BallR * 0.5f)
            {
                var ho = holes[over];
                b.state = State.Sinking;
                b.sink = 0f;
                b.sinkFrom = b.pos;
                b.sinkTo = b.pos - BoardN * 0.1f;
                b.sinkPts = ho.pts;
                b.sinkRing = ho.ring;
                return;
            }

            // The face (with an edge: off the bottom it drops into the gutter)
            bool onFace = Mathf.Abs(bx) <= BoardHalfW && Mathf.Abs(by) <= BoardHalfH;
            if (onFace && over < 0 && h < BallR && h > -BallR)
            {
                b.pos += BoardN * (BallR - h);
                float vn = Vector3.Dot(b.vel, BoardN);
                if (vn < 0f)
                {
                    if (vn < -1.5f) Play(thunk, Mathf.Clamp01(-vn * 0.08f));
                    b.vel -= BoardN * vn * (1f + FaceBounce);
                }
                Vector3 tang = b.vel - BoardN * Vector3.Dot(b.vel, BoardN);
                Vector3 gAlong = Vector3.down * Gravity;
                gAlong -= BoardN * Vector3.Dot(gAlong, BoardN);
                b.vel -= gAlong * (2f / 7f) * dt;               // rolling on the board: 5/7 of gravity
                float tsp = tang.magnitude;
                if (tsp > 1e-6f) b.vel -= tang / tsp * Mathf.Min(tsp, MuBoard * Gravity * dt);
                b.vel.x += Random.Range(-0.03f, 0.03f);     // a real ball never balances on top of a ring
                h = BallR;
            }

            // Ring walls: closest point on the wall (in the plane through the ring's axis) pushes the ball out
            foreach (var w in walls)
            {
                Vector2 rel = new Vector2(bx, by) - w.c;
                float rho = rel.magnitude;
                if (Mathf.Abs(rho - w.r) > BallR + WallT || h > WallH + BallR + WallT || rho < 1e-4f) continue;
                Vector2 diff = new Vector2(rho - w.r, h - Mathf.Clamp(h, 0f, WallH));
                float dist = diff.magnitude;
                if (dist >= BallR + WallT) continue;
                if (dist < 1e-5f) diff = new Vector2(1f, 0f); else diff /= dist;
                Vector3 radial = (Vector3.right * rel.x + BoardU * rel.y) / rho;
                Vector3 nrm = radial * diff.x + BoardN * diff.y;
                b.pos += nrm * (BallR + WallT - dist);
                b.touched = true;
                float vn = Vector3.Dot(b.vel, nrm);
                if (vn < 0f)
                {
                    if (vn < -0.8f) Play(clack, Mathf.Clamp01(-vn * 0.12f));
                    b.vel -= nrm * vn * (1f + WallBounce);
                }
            }
        }

        void Sink(Ball b, float dt)
        {
            b.sink += dt / 0.3f;
            b.pos = Vector3.Lerp(b.sinkFrom, b.sinkTo, b.sink);
            b.t.localScale = Vector3.one * Mathf.Lerp(1f, 0.6f, b.sink);
            if (b.sink >= 1f) Resolve(b, b.sinkPts, b.sinkRing, playSound: true);
        }

        void Resolve(Ball b, int pts, int ring, bool playSound)
        {
            if (pts > 0)
            {
                int got = Mathf.RoundToInt(pts * b.mult);
                if (b.scoring) { score += got; UpdateBoardText(); }
                Play(rollIn, got >= 100 ? 0.9f : 0.6f);
                if (ring >= 0) lipFlash[ring] = 0.6f;
                ShowPop(got, b.mult, b.pos);
            }
            else if (playSound) Play(thunk, 0.2f);
            Collect(b);
        }

        void ShowPop(int pts, float mult, Vector3 at)
        {
            pop.text = (pts >= 100 ? $"+{pts}!" : "+" + pts) + (mult > 1f ? $"\n<size=60%>x{mult:0}</size>" : "");
            pop.transform.localPosition = at + BoardN * 0.15f;
            pop.alpha = 1f;
            pop.gameObject.SetActive(true);
            popTime = 1.0f;
        }

        void ResetBall(Ball b)
        {
            b.hand = -1;
            b.vel = Vector3.zero;
            b.rolling = false;
            b.scoring = false;
            b.golden = false;
            b.mult = 1f;
            b.t.localScale = Vector3.one;
            b.trail.emitting = false;
            b.trail.Clear();
        }

        /// <summary>Into the machine (scored, missed or game over): out of sight until the next game.</summary>
        void Collect(Ball b)
        {
            ResetBall(b);
            b.state = State.Away;
            b.t.gameObject.SetActive(false);
            RefreshGolden();
        }

        /// <summary>Back into the trough (rolled back down the lane, or set down): it can be rolled again.</summary>
        void Enqueue(Ball b)
        {
            bool counted = b.counted;
            ResetBall(b);
            b.counted = counted;
            b.state = State.Queued;
            b.u = ChuteLen;   // drops in at the back of the trough and rolls up to the line
            b.t.gameObject.SetActive(true);
            RefreshGolden();
        }

        /// <summary>Balls waiting in the trough show gold when the next one rolled is the last of the game.</summary>
        void RefreshGolden()
        {
            bool lastUp = playing && BallsLeft == 1;
            foreach (var b in balls)
            {
                bool gold = b.golden || (lastUp && !b.counted && (b.state == State.Queued || b.state == State.Held));
                b.body.sharedMaterial = gold ? goldMat : ballMat;
                b.trail.colorGradient = gold ? trailGold : trailNormal;
                b.trail.widthMultiplier = BallR * (gold ? 2.6f : 1.6f);
            }
        }

        void UpdateBoardText()
        {
            if (boardScore == null) return;
            boardScore.text = score.ToString();
            ballsText.text = playing || IsOver ? (BallsLeft == 1 ? "GOLDEN BALL!" : $"BALLS {BallsLeft}") : "SKEE-BALL";
            RefreshGolden();
        }
    }
}
