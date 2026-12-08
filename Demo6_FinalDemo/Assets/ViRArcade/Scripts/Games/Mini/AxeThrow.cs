using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace ViR.Mini
{
    /// <summary>
    /// AXE THROW: an axe-throwing lane. Five axes hang on the rack at your right hand. Grab one (grip), bring it up
    /// over your shoulder and throw it overhand at the wooden target: let go as your arm comes forward. The axe
    /// flips once through the air and sticks if it hits hard enough (a soft toss bounces off). Rings score 1–4,
    /// the red bullseye 6, and the two small blue KILL SHOT dots up in the corners 8.
    ///
    /// Two frames of five axes. Between frames (and after the game) the axe return runs: a magnet carriage on
    /// the overhead rail rolls out to the target, pulls each axe out of the wood (and up off the floor), rides
    /// back and hangs them on your rack again.
    ///
    /// 1 PLAYER / 2 PLAYER: two players take turns, a frame each (five axes, the axe return, then the other
    /// thrower). With a friend on the link each throws on their own headset and the other side sees the axes land;
    /// on one headset you pass it over. The scoreboard under the target keeps everyone's frames.
    /// </summary>
    public class AxeThrow : VersusGame
    {
        const int Axes = 5, Frames = 2;
        const byte EvStick = 1, EvMiss = 2;
        const float BoardZ = -1.95f, BoardY = 1.5f, ThrowLineZ = 0.42f, Gravity = 5.5f, StickSpeed = 3f;
        const float Handle = 0.42f, RetrieveDur = 6.5f;
        static readonly float[] RingR = { 0.065f, 0.14f, 0.21f, 0.28f, 0.35f };
        static readonly int[] RingPts = { 6, 4, 3, 2, 1 };
        static readonly Vector2[] KillShots = { new Vector2(0.42f, 0.56f), new Vector2(-0.42f, 0.56f) };
        static readonly Vector3 RackAt = new Vector3(-0.62f, 0f, 0.62f);
        static readonly Vector3 RailHome = new Vector3(-0.62f, 2.35f, 0.62f), RailFar = new Vector3(0f, 2.35f, BoardZ + 0.35f);

        enum AxeState { Rack, Held, Flying, Stuck, Floor, Returning }
        class Axe
        {
            public Transform t;
            public AxeState state;
            public int hand = -1, slot;
            public float gripAt = 0.06f;       // where on the handle you're holding it (metres from the end)
            public Vector3 head, vel;          // the head's centre (machine space) and velocity, while flying
            public float phi0, phiEnd, flightT, flightDur;
            public Vector3 from; public Quaternion fromRot;   // for the return animation
        }

        protected override float Duration => 0f;
        protected override string HowTo => "Grab an axe from the rack, throw it overhand!\nBullseye 6 · KILL SHOT 8";
        protected override string[] HowToSteps => new[]
        {
            "Grab an axe from the rack at your right (grip it anywhere on the handle).",
            "Bring it back over your shoulder, then throw overhand: let go as your arm comes forward.",
            "Throw it firmly! A soft toss bounces off the wood.",
            "Rings score 1-4, the red bullseye 6, the small blue KILL SHOT dots 8.",
            "Two frames of five axes. The magnet carriage brings your axes back.",
            "2 PLAYER: take turns, one frame each. Wait in your P1 / P2 circle while the other throws.",
        };
        protected override byte Channel => 16;
        protected override Vector3[] StartPosts => new[] { new Vector3(0.62f, 0f, 0.55f), new Vector3(0.9f, 0f, 0.55f) };
        protected override bool UsesPlayerCount => true;   // 1 PLAYER / 2 PLAYER (take turns, a frame each)
        /// <summary>Where each player waits, behind the throw line (clear of the rack).</summary>
        protected override Vector3[] SeatSpots => new[] { new Vector3(0.34f, 0f, 1.1f), new Vector3(-0.34f, 0f, 1.1f) };
        protected override float ResetSeconds => RetrieveDur;

        readonly Axe[] axes = new Axe[Axes];
        readonly Queue<(Vector3 p, float t)>[] trail = { new Queue<(Vector3, float)>(), new Queue<(Vector3, float)>() };
        readonly bool[] gripWas = new bool[2];
        Transform carriage, magnet, cable, popup;
        TextMeshPro popupText, frameText;
        AudioClip thunk, clank, whoosh, hum, cheer;
        int turn, thrown;        // turn: whose five axes are up (frame by frame; two players alternate)
        float settleAt = -1f, retrieveT = -1f, popupT, lagSince = -1f;
        int friendTurn, friendThrown;
        bool previewTwo;
        readonly int[,] frameScore = new int[2, Frames];
        readonly int[] totals = new int[2];
        readonly TextMeshPro[,] cells = new TextMeshPro[3, 4];   // header + two rows: name, frame 1, frame 2, total

        bool TwoUp => previewTwo || (ctx != null && ctx.twoPlayerMode);
        int Turns => TwoUp ? Frames * 2 : Frames;
        int Thrower => TwoUp ? turn % 2 : 0;
        int FrameNo => TwoUp ? turn / 2 : turn;
        /// <summary>The axes are yours to throw this turn (with a friend on the link, they throw their own turns).</summary>
        bool LocalTurn => !TwoUp || !friendHere || Thrower == Seat;
        string Name(int p) => TwoUp ? $"P{p + 1}" : "YOU";

        // ---------------------------------------------------------------- build

        protected override void BuildGame(Transform root)
        {
            HideCounter();
            Color a = cfg.primaryColor, b = cfg.secondaryColor;
            thunk = MiniAudio.Make("Thunk", 0.35f, t => (0.5f * Mathf.Sin(2 * Mathf.PI * (95f + 60f * Mathf.Exp(-t * 30f)) * t) + 0.3f * (Mathf.PerlinNoise(t * 3000f, 0.2f) - 0.5f)) * Mathf.Exp(-t * 14f));
            clank = MiniAudio.Make("Clank", 0.4f, t => 0.2f * (Mathf.Sin(2 * Mathf.PI * 1250f * t) + 0.7f * Mathf.Sin(2 * Mathf.PI * 1870f * t) + 0.4f * Mathf.Sin(2 * Mathf.PI * 3100f * t)) * Mathf.Exp(-t * 11f));
            whoosh = MiniAudio.Make("Whoosh", 0.35f, t => 0.18f * (Mathf.PerlinNoise(t * 1600f, 0.7f) - 0.5f) * Mathf.Sin(Mathf.PI * t / 0.35f));
            hum = MiniAudio.Make("Motor", 0.6f, t => 0.06f * Mathf.Sign(Mathf.Sin(2 * Mathf.PI * 70f * t)) * Mathf.Sin(Mathf.PI * t / 0.6f));
            cheer = MiniAudio.Arp(new[] { 67, 72, 76, 79, 84 }, 0.06f);

            var wood = kit.Surface(new Color(0.55f, 0.36f, 0.2f), new Color(0.04f, 0.02f, 0.0f), Env, 0.4f, new Color(1f, 0.8f, 0.5f));
            var woodDark = kit.Surface(new Color(0.42f, 0.26f, 0.14f), new Color(0.03f, 0.015f, 0.0f), Env, 0.4f, new Color(1f, 0.8f, 0.5f));
            var steel = kit.Surface(new Color(0.55f, 0.57f, 0.62f), new Color(0.04f, 0.04f, 0.05f), Env, 1.2f, Color.white);
            var dark = kit.Surface(Palette.Deep, Color.black, Env, 0.5f, b);

            // The lane: a dark floor, the throw line, chain-link cage walls
            VisualKit.Box(root, "LaneFloor", new Vector3(0, 0.004f, (BoardZ + ThrowLineZ) * 0.5f - 0.1f), new Vector3(1.9f, 0.008f, ThrowLineZ - BoardZ + 0.4f), dark);
            kit.NeonTube(root, new Vector3(-0.9f, 0.012f, ThrowLineZ), new Vector3(0.9f, 0.012f, ThrowLineZ), Palette.Lemon, Env, 0.012f, halo: false);
            var tl = VisualKit.Text(root, "THROW LINE", new Vector3(0, 0.015f, ThrowLineZ - 0.08f), 0.06f, Palette.Lemon, 0.8f, true);
            tl.transform.localRotation = Quaternion.Euler(90, 180, 0);
            var mesh = kit.Glass(Palette.WithAlpha(new Color(0.6f, 0.65f, 0.7f), 0.08f), new Color(0.7f, 0.75f, 0.8f), Env, 0.5f);
            foreach (float s in new[] { -1f, 1f })
            {
                float zMid = (BoardZ + 0.2f) * 0.5f;
                VisualKit.Box(root, "Cage", new Vector3(s * 0.95f, 1.2f, zMid), new Vector3(0.02f, 2.4f, -BoardZ + 0.3f), mesh);
                for (int i = 0; i <= 6; i++)
                {
                    float z = 0.1f + (BoardZ - 0.1f) * i / 6f;
                    VisualKit.Box(root, "CagePost", new Vector3(s * 0.95f, 1.2f, z), new Vector3(0.03f, 2.4f, 0.03f), steel);
                }
                VisualKit.Box(root, "CageTop", new Vector3(s * 0.95f, 2.4f, zMid), new Vector3(0.04f, 0.04f, -BoardZ + 0.3f), steel);
                kit.NeonTube(root, new Vector3(s * 0.93f, 0.05f, 0.1f), new Vector3(s * 0.93f, 0.05f, BoardZ), s < 0 ? a : b, Env, 0.008f, halo: false);
            }

            // The target: a wall of planks with the rings painted on, kill shots up in the corners
            var board = VisualKit.Group(root, "Target", new Vector3(0, BoardY, BoardZ));
            for (int i = 0; i < 6; i++)
                VisualKit.Box(board, "Plank", new Vector3(-0.625f + i * 0.25f, 0, -0.04f), new Vector3(0.245f, 1.7f, 0.08f), i % 2 == 0 ? wood : woodDark);
            VisualKit.Box(root, "Backstop", new Vector3(0, 1.2f, BoardZ - 0.12f), new Vector3(1.9f, 2.4f, 0.1f), dark);
            Color[] ringCols = { new Color(0.85f, 0.1f, 0.12f), new Color(0.95f, 0.92f, 0.85f), new Color(0.12f, 0.12f, 0.16f), new Color(0.95f, 0.92f, 0.85f), new Color(0.12f, 0.12f, 0.16f) };
            for (int r = RingR.Length - 1; r >= 0; r--)
            {
                var disc = VisualKit.Primitive(PrimitiveType.Cylinder, board, "Ring", new Vector3(0, 0, 0.002f + (RingR.Length - r) * 0.0015f), new Vector3(RingR[r] * 2f, 0.001f, RingR[r] * 2f),
                    r == 0 ? kit.Neon(ringCols[0], Env, 1.1f) : kit.Surface(ringCols[r], Color.black, Env, 0.2f, ringCols[r]), Quaternion.Euler(90, 0, 0));
                if (r > 0)
                {
                    var n = VisualKit.Text(board, RingPts[r].ToString(), new Vector3(0, RingR[r] - 0.035f, 0.012f), 0.045f, r % 2 == 1 ? Palette.Deep : Palette.White, 0.1f, true);
                    n.transform.localRotation = Quaternion.Euler(0, 180, 0);
                }
            }
            foreach (var k in KillShots)
            {
                VisualKit.Primitive(PrimitiveType.Cylinder, board, "KillShot", new Vector3(k.x, k.y, 0.004f), new Vector3(0.07f, 0.001f, 0.07f), kit.Neon(Palette.Blue, Env, 1.4f), Quaternion.Euler(90, 0, 0));
                var kt = VisualKit.Text(board, "8", new Vector3(k.x, k.y - 0.07f, 0.012f), 0.035f, Palette.Cyan, 0.1f, true);
                kt.transform.localRotation = Quaternion.Euler(0, 180, 0);
            }
            // The sign: up above the cage on two posts, clear of the axe return's rail and magnet
            var signBoard = VisualKit.Group(root, "Sign", new Vector3(0, 2.72f, BoardZ + 0.02f));
            VisualKit.Box(signBoard, "Plaque", new Vector3(0, 0, -0.03f), new Vector3(1.75f, 0.2f, 0.04f), dark);
            kit.NeonFrame(signBoard, Vector3.zero, 1.75f, 0.2f, b, Env, 0.008f);
            foreach (float sx in new[] { -0.8f, 0.8f })
                VisualKit.Box(root, "SignPost", new Vector3(sx, 2.51f, BoardZ - 0.04f), new Vector3(0.04f, 0.22f, 0.04f), steel);
            var sign = VisualKit.Text(signBoard, "BULLSEYE 6  ·  KILL SHOT 8", new Vector3(0, 0, 0.006f), 0.06f, Palette.Lemon, 1.6f, true, Palette.Warm);
            sign.transform.localRotation = Quaternion.Euler(0, 180, 0);

            BuildScoreboard(root, a, b, dark);

            // The axe rack at your right hand
            var rack = VisualKit.Group(root, "Rack", RackAt);
            VisualKit.Box(rack, "Base", new Vector3(0, 0.02f, 0), new Vector3(0.3f, 0.04f, 0.5f), woodDark);
            foreach (float z in new[] { -0.22f, 0.22f })
                VisualKit.Box(rack, "Upright", new Vector3(0, 0.55f, z), new Vector3(0.05f, 1.1f, 0.05f), woodDark);
            VisualKit.Box(rack, "Bar", new Vector3(0, 1.08f, 0), new Vector3(0.06f, 0.05f, 0.5f), steel);
            kit.NeonTube(rack, new Vector3(0.035f, 1.08f, -0.25f), new Vector3(0.035f, 1.08f, 0.25f), a, Env, 0.006f, halo: false);

            // The axe return: a rail overhead from the rack to the target, a carriage with a magnet on a cable
            Vector3 railDir = RailFar - RailHome;
            VisualKit.Box(root, "Rail", (RailHome + RailFar) * 0.5f + Vector3.up * 0.08f, new Vector3(0.05f, 0.04f, railDir.magnitude + 0.3f), steel, Quaternion.LookRotation(railDir));
            carriage = VisualKit.Group(root, "Carriage", RailHome);
            VisualKit.Box(carriage, "Trolley", new Vector3(0, 0.03f, 0), new Vector3(0.12f, 0.08f, 0.18f), kit.Surface(new Color(0.9f, 0.6f, 0.1f), Color.black, Env, 0.8f, Palette.Lemon));
            cable = VisualKit.Box(carriage, "Cable", new Vector3(0, -0.2f, 0), new Vector3(0.008f, 0.4f, 0.008f), dark).transform;
            magnet = VisualKit.Group(carriage, "Magnet", new Vector3(0, -0.4f, 0));
            VisualKit.Primitive(PrimitiveType.Cylinder, magnet, "Disc", Vector3.zero, new Vector3(0.16f, 0.03f, 0.16f), kit.Surface(new Color(0.75f, 0.1f, 0.12f), Color.black, Env, 0.8f, Palette.Pink));
            VisualKit.Primitive(PrimitiveType.Cylinder, magnet, "Glow", new Vector3(0, -0.032f, 0), new Vector3(0.12f, 0.004f, 0.12f), kit.Neon(Palette.Cyan, Env, 1.6f));
            var ct = VisualKit.Text(carriage, "AXE RETURN", new Vector3(0, 0.1f, 0.095f), 0.022f, Palette.Lemon, 0.2f, true);
            ct.transform.localRotation = Quaternion.Euler(0, 180, 0);

            // The axes
            var handleMat = kit.Surface(new Color(0.75f, 0.55f, 0.32f), Color.black, Env, 0.4f, new Color(1f, 0.85f, 0.6f));
            var gripMat = kit.Surface(new Color(0.1f, 0.1f, 0.12f), Color.black, Env, 0.4f, a);
            var headMat = kit.Surface(new Color(0.7f, 0.72f, 0.78f), new Color(0.05f, 0.05f, 0.06f), Env, 1.4f, Color.white);
            var edgeMat = kit.Neon(a, Env, 1.2f);
            for (int i = 0; i < Axes; i++)
            {
                // Axe space: the grip at the origin, the handle along +Z to the head; the blade's edge points -Y
                var g = VisualKit.Group(root, "Axe");
                VisualKit.Primitive(PrimitiveType.Cylinder, g, "Handle", new Vector3(0, 0, Handle * 0.5f), new Vector3(0.03f, Handle * 0.5f, 0.03f), handleMat, Quaternion.Euler(90, 0, 0));
                VisualKit.Box(g, "Grip", new Vector3(0, 0, 0.06f), new Vector3(0.036f, 0.036f, 0.12f), gripMat);
                VisualKit.Box(g, "Head", new Vector3(0, -0.02f, Handle), new Vector3(0.02f, 0.1f, 0.06f), headMat);
                VisualKit.Box(g, "Blade", new Vector3(0, -0.085f, Handle), new Vector3(0.012f, 0.05f, 0.1f), headMat);
                VisualKit.Box(g, "Edge", new Vector3(0, -0.112f, Handle), new Vector3(0.014f, 0.006f, 0.104f), edgeMat);
                axes[i] = new Axe { t = g, slot = i, state = AxeState.Rack };
            }
            popup = VisualKit.Group(root, "Popup", new Vector3(0, BoardY + 0.2f, BoardZ + 0.3f));
            popupText = VisualKit.Text(popup, "", Vector3.zero, 0.14f, Palette.Lemon, 0.8f, true, Palette.Warm);
            popupText.transform.localRotation = Quaternion.Euler(0, 180, 0);
            frameText = VisualKit.Text(root, "", new Vector3(-0.62f, 1.3f, 0.62f), 0.04f, Palette.Cream, 0.5f, true, Palette.Deep);
            frameText.transform.localRotation = Quaternion.Euler(0, 140, 0);
            RackAll();
        }

        /// <summary>
        /// The scoreboard: under the target, the big score (and the 3-2-1) on one side and everyone's frames on
        /// the other. An axe thrown that low clanks off it.
        /// </summary>
        void BuildScoreboard(Transform root, Color a, Color b, Material dark)
        {
            const float W = 1.5f, H = 0.54f;
            var sb = VisualKit.Group(root, "Scoreboard", new Vector3(0, 0.36f, BoardZ + 0.03f));
            VisualKit.Box(sb, "Panel", new Vector3(0, 0, -0.015f), new Vector3(W, H, 0.03f), dark);
            kit.NeonFrame(sb, Vector3.zero, W, H, a, Env, 0.01f);
            kit.NeonTube(sb, new Vector3(0.3f, -0.24f, 0.004f), new Vector3(0.3f, 0.24f, 0.004f), b, Env, 0.005f, halo: false);
            foreach (float y in new[] { 0.115f, -0.05f })
                kit.NeonTube(sb, new Vector3(0.27f, y, 0.004f), new Vector3(-0.72f, y, 0.004f), Palette.WithAlpha(b, 0.6f), Env, 0.003f, halo: false);

            // Left (as you look at it): the score, the countdown and what's happening
            var head = VisualKit.Text(sb, "SCORE", new Vector3(0.52f, 0.2f, 0.006f), 0.035f, Palette.Lemon, 0.4f, true);
            head.transform.localRotation = Quaternion.Euler(0, 180, 0);
            UseOwnScoreboard(sb, new Vector3(0.52f, 0.04f, 0.006f), 0.16f, new Vector2(0.4f, 0.2f), new Vector3(0.52f, -0.17f, 0.006f), 0.036f, new Vector2(0.42f, 0.13f));

            // Right: frames
            float[] colX = { 0.165f, -0.06f, -0.29f, -0.54f };
            float[] colW = { 0.2f, 0.2f, 0.2f, 0.32f };
            float[] rowY = { 0.18f, 0.035f, -0.135f };
            string[] heads = { "", "FRAME 1", "FRAME 2", "TOTAL" };
            for (int r = 0; r < 3; r++)
                for (int c = 0; c < 4; c++)
                {
                    float h = r == 0 ? 0.034f : 0.085f;
                    var t = VisualKit.Text(sb, r == 0 ? heads[c] : "", new Vector3(colX[c], rowY[r], 0.006f), h, r == 0 ? Palette.Lemon : Palette.Cream, colW[c], true);
                    t.transform.localRotation = Quaternion.Euler(0, 180, 0);
                    t.rectTransform.sizeDelta = new Vector2(colW[c], r == 0 ? 0.06f : 0.14f);
                    t.enableAutoSizing = true;
                    t.fontSizeMax = h * 10f;
                    t.fontSizeMin = h * 4f;
                    cells[r, c] = t;
                }
            ShowBoard();
        }

        /// <summary>Fill in the frames: the thrower who's up glows yellow; frames not thrown yet show a dash.</summary>
        void ShowBoard()
        {
            if (cells[1, 0] == null) return;
            int rows = TwoUp ? 2 : 1;
            for (int p = 0; p < 2; p++)
            {
                bool shown = p < rows;
                bool up = shown && (playing || previewTwo) && p == Thrower;
                for (int c = 0; c < 4; c++)
                {
                    var t = cells[p + 1, c];
                    t.color = up ? Palette.Lemon : Palette.Cream;
                    if (!shown) { t.text = ""; continue; }
                    if (c == 0) { t.text = Name(p); continue; }
                    if (c == 3) { t.text = totals[p].ToString(); continue; }
                    int f = c - 1, turnOf = TwoUp ? f * 2 + p : f;
                    t.text = turnOf < turn || (turnOf == turn && (playing || previewTwo || IsOver)) ? frameScore[p, f].ToString() : "–";
                }
            }
        }

        // ---------------------------------------------------------------- poses

        /// <summary>The axe's rotation for a handle pointing along dir (machine space): the blade leads, the handle trails.</summary>
        static Quaternion AxeRot(Vector3 dir)
        {
            dir.Normalize();
            Vector3 blade = Vector3.Cross(dir, Vector3.right);
            if (blade.sqrMagnitude < 1e-4f) blade = Vector3.down;
            return Quaternion.LookRotation(dir, -blade.normalized);
        }

        static Vector3 PhiDir(float phi) => new Vector3(0, Mathf.Sin(phi * Mathf.Deg2Rad), -Mathf.Cos(phi * Mathf.Deg2Rad));
        static float DirPhi(Vector3 d) => Mathf.Atan2(d.y, -d.z) * Mathf.Rad2Deg;

        static Vector3 SlotHead(int slot) => RackAt + new Vector3(0.03f, 1.14f, -0.2f + slot * 0.1f);

        void PlaceOnRack(Axe ax)
        {
            // Hanging from the bar by the head, the handle straight down
            Quaternion r = Quaternion.LookRotation(Vector3.up, Vector3.left);
            ax.t.localRotation = r;
            ax.t.localPosition = SlotHead(ax.slot) - r * new Vector3(0, 0, Handle);
        }

        void RackAll()
        {
            foreach (var ax in axes) { ax.state = AxeState.Rack; ax.hand = -1; PlaceOnRack(ax); }
        }

        Vector3 HeadOf(Axe ax) => ax.t.localPosition + ax.t.localRotation * new Vector3(0, 0, Handle);
        Vector3 GripOf(Axe ax) => ax.t.localPosition + ax.t.localRotation * new Vector3(0, 0, 0.06f);

        // ---------------------------------------------------------------- round

        protected override void OnRoundStart()
        {
            turn = 0; thrown = 0; settleAt = -1f; retrieveT = -1f; lagSince = -1f;
            friendTurn = friendThrown = 0;
            System.Array.Clear(frameScore, 0, frameScore.Length);
            totals[0] = totals[1] = 0;
            RackAll();
            popupText.text = "";
            if (TwoUp) Popup("P1 IS UP!", Palette.Mint);
        }

        protected override void OnRoundTick(float dt)
        {
            if (retrieveT >= 0f)
            {
                // Between frames: the carriage is out fetching the axes
                retrieveT += dt;
                RetrieveTick(retrieveT);
                if (retrieveT >= RetrieveDur)
                {
                    retrieveT = -1f; turn++; thrown = 0; lagSince = -1f; RackAll();
                    if (TwoUp) Popup($"P{Thrower + 1} IS UP!", Palette.Mint);
                }
                ShowScore();
                SendState(false, turn, thrown);
                return;
            }
            if (LocalTurn) for (int h = 0; h < 2; h++) HandTick(h, dt);
            foreach (var ax in axes) if (ax.state == AxeState.Flying) Fly(ax, dt);
            CatchUp();
            SendState(false, turn, thrown);   // only where each axe ENDS UP goes over the link (EvStick / EvMiss)
            // All five thrown and landed: next frame (or the end)
            if (thrown >= Axes && System.Array.TrueForAll(axes, x => x.state == AxeState.Stuck || x.state == AxeState.Floor))
            {
                if (settleAt < 0f) settleAt = Time.time + 1.2f;
                if (Time.time >= settleAt)
                {
                    settleAt = -1f;
                    if (turn + 1 >= Turns) { ShowScore(); GameOver(); return; }
                    retrieveT = 0f;
                    RetrieveTick(0f);
                }
            }
        }

        void HandTick(int h, float dt)
        {
            var s = Hand(h);
            if (!s.tracked) { if (Held(h) is Axe lost) Release(lost, Vector3.zero); return; }
            Vector3 p = Local(s.palm);
            var q = trail[h];
            q.Enqueue((p, Time.time));
            while (q.Count > 0 && Time.time - q.Peek().t > 0.1f) q.Dequeue();
            var held = Held(h);
            bool grip = s.GrabStrength > 0.6f;
            if (held == null && grip && !gripWas[h])
            {
                // Anywhere along the handle: it stays in your hand exactly where you took hold of it
                Axe best = null; float bd = 0.14f, bestAt = 0.06f;
                foreach (var ax in axes)
                {
                    if (ax.state != AxeState.Rack) continue;
                    Vector3 axis = ax.t.localRotation * Vector3.forward;
                    float along = Mathf.Clamp(Vector3.Dot(p - ax.t.localPosition, axis), 0.03f, Handle - 0.07f);
                    float d = (ax.t.localPosition + axis * along - p).magnitude;
                    if (d < bd) { bd = d; best = ax; bestAt = along; }
                }
                if (best != null) { best.state = AxeState.Held; best.hand = h; best.gripAt = bestAt; held = best; Buzz(h, 0.4f, 0.05f); }
            }
            gripWas[h] = grip;
            if (held == null) return;
            if (s.GrabStrength < 0.35f)
            {
                Vector3 v = Vector3.zero;
                if (q.Count >= 2) { var first = q.Peek(); v = (p - first.p) / Mathf.Max(0.02f, Time.time - first.t); }
                Release(held, v * 1.3f);
                return;
            }
            // In your hand: the handle runs the way your fist points
            Vector3 dir;
            if (s.isController && HandTracking.Instance != null && HandTracking.Instance.TryGetPointer((HandSide)h, out var ray)) dir = transform.InverseTransformDirection(ray.direction);
            else dir = transform.InverseTransformDirection(s.knuckleAxis.sqrMagnitude > 0.01f ? s.knuckleAxis : s.fingerAxis);
            var rot = AxeRot(dir);
            held.t.localRotation = rot;
            held.t.localPosition = p - rot * new Vector3(0, 0, held.gripAt);
        }

        Axe Held(int h) { foreach (var ax in axes) if (ax.state == AxeState.Held && ax.hand == h) return ax; return null; }

        /// <summary>Let go: it flies (a gentle arcade gravity) and flips once on the way to the wood.</summary>
        void Release(Axe ax, Vector3 v)
        {
            ax.hand = -1;
            if (v.z > -1.2f || v.magnitude < 1.5f)
            {
                // Dropped, not thrown: back on the rack
                ax.state = AxeState.Rack;
                PlaceOnRack(ax);
                return;
            }
            thrown++;
            ax.state = AxeState.Flying;
            ax.head = HeadOf(ax);
            ax.vel = v;
            ax.flightT = 0f;
            ax.flightDur = Mathf.Max(0.15f, (ax.head.z - BoardZ) / Mathf.Max(0.5f, -v.z));
            ax.phi0 = DirPhi(ax.t.localRotation * Vector3.forward);
            // One full flip, landing with the handle hanging down toward you
            float end = DirPhi(new Vector3(0, 0.85f, -0.5f)) - 360f;
            while (ax.phi0 - end > 450f) end += 360f;
            while (ax.phi0 - end < 250f) end -= 360f;
            ax.phiEnd = end;
            Play(whoosh, 0.5f);
        }

        void Fly(Axe ax, float dt)
        {
            ax.flightT += dt;
            ax.vel.y -= Gravity * dt;
            ax.head += ax.vel * dt;
            float u = Mathf.Clamp01(ax.flightT / ax.flightDur);
            var rot = AxeRot(PhiDir(Mathf.Lerp(ax.phi0, ax.phiEnd, u)));
            ax.t.localRotation = rot;
            ax.t.localPosition = ax.head - rot * new Vector3(0, 0, Handle);

            // The cage walls: knocked back in, it drops
            if (Mathf.Abs(ax.head.x) > 0.9f) { Play(clank, 0.5f); ax.vel = new Vector3(-ax.vel.x * 0.3f, 0, ax.vel.z * 0.3f); ax.head.x = Mathf.Sign(ax.head.x) * 0.88f; }
            if (ax.head.y < 0.06f) { Land(ax); return; }
            if (ax.head.z > BoardZ + 0.02f) return;

            // At the wood
            Vector2 at = new Vector2(ax.head.x, ax.head.y - BoardY);
            bool onBoard = Mathf.Abs(at.x) < 0.75f && Mathf.Abs(at.y) < 0.85f;
            if (onBoard && ax.vel.magnitude >= StickSpeed)
            {
                Stick(ax, at, Thrower);
                SendEvent(EvStick, Pack(at));
                Buzz(1, 0.7f, 0.1f);
                return;
            }
            // Too soft, or off the wood: it bounces off and drops
            Play(onBoard ? thunk : clank, 0.5f);
            Popup(onBoard ? "TOO SOFT!" : "MISS", Palette.Pink);
            ax.head.z = BoardZ + 0.05f;
            ax.vel = new Vector3(ax.vel.x * 0.2f, Mathf.Min(0f, ax.vel.y) * 0.2f, 0.3f);
        }

        /// <summary>An axe in the wood at this spot on the target (yours, or one your friend threw).</summary>
        void Stick(Axe ax, Vector2 at, int who)
        {
            ax.state = AxeState.Stuck;
            var stuck = AxeRot(new Vector3(Random.Range(-0.08f, 0.08f), 0.85f, -0.5f));
            ax.head = new Vector3(at.x, BoardY + at.y, BoardZ + 0.035f);
            ax.t.localRotation = stuck;
            ax.t.localPosition = ax.head - stuck * new Vector3(0, 0, Handle);
            Play(thunk, 0.9f);
            int pts = Points(at);
            totals[who] += pts;
            frameScore[who, Mathf.Min(FrameNo, Frames - 1)] += pts;
            Tally();
            string line = pts == 8 ? "KILL SHOT! 8" : pts == 6 ? "BULLSEYE! 6" : pts > 0 ? $"+{pts}" : "MISS";
            if (TwoUp) line += $"\n<size=45%>{Name(who)}</size>";
            Popup(line, pts >= 6 ? Palette.Lemon : pts > 0 ? Palette.Mint : Palette.Pink);
            if (pts >= 6) Play(cheer, 0.6f);
        }

        /// <summary>Your score is your own total (on one headset with two players, the better one counts for the high score).</summary>
        void Tally() => score = !TwoUp ? totals[0] : friendHere ? totals[Seat] : Mathf.Max(totals[0], totals[1]);

        // Where an axe stuck, packed into one number for the link (x and y to the millimetre)
        static float Pack(Vector2 at) => Mathf.RoundToInt((Mathf.Clamp(at.x, -1f, 1f) + 1f) * 1000f) * 2001 + Mathf.RoundToInt((Mathf.Clamp(at.y, -1f, 1f) + 1f) * 1000f);
        static Vector2 Unpack(float v) { int n = Mathf.RoundToInt(v); return new Vector2(n / 2001 / 1000f - 1f, n % 2001 / 1000f - 1f); }

        /// <summary>turn, thrown, then (on your turn) the axe in your hand or in the air: present flag, position, rotation.</summary>
        float[] LivePose()
        {
            Axe live = null;
            if (LocalTurn) foreach (var ax in axes) if (ax.state == AxeState.Held || ax.state == AxeState.Flying) { live = ax; break; }
            if (live == null) return new float[] { turn, thrown, -1f };
            Vector3 p = live.t.localPosition; Quaternion q = live.t.localRotation;
            return new float[] { turn, thrown, 1f, p.x, p.y, p.z, q.x, q.y, q.z, q.w };
        }

        /// <summary>Your friend's axe while they hold or throw it: the next axe on your rack follows it.</summary>
        void ShowFriendAxe(float[] extra)
        {
            if (!playing || LocalTurn || retrieveT >= 0f) return;
            var ghost = System.Array.Find(axes, x => x.state == AxeState.Rack);
            if (ghost == null) return;
            if (extra.Length >= 10 && extra[2] > 0f)
            {
                ghost.t.localPosition = Vector3.Lerp(ghost.t.localPosition, new Vector3(extra[3], extra[4], extra[5]), 0.7f);
                ghost.t.localRotation = Quaternion.Slerp(ghost.t.localRotation, new Quaternion(extra[6], extra[7], extra[8], extra[9]), 0.7f);
                ghostOut = ghost;
            }
            else if (ghostOut != null)
            {
                if (ghostOut.state == AxeState.Rack) PlaceOnRack(ghostOut);
                ghostOut = null;
            }
        }
        Axe ghostOut;

        /// <summary>Your friend's throw landed on their side: the same axe shows up on yours.</summary>
        protected override void OnFriendEvent(int seat, byte code, float value)
        {
            if (!playing || LocalTurn || retrieveT >= 0f || thrown >= Axes) return;
            var ax = System.Array.Find(axes, x => x.state == AxeState.Rack);
            if (ax == null) return;
            thrown++;
            lagSince = -1f;
            Play(whoosh, 0.3f);
            if (code == EvStick) Stick(ax, Unpack(value), Thrower);
            else FloorAxe(ax);
        }

        protected override void OnFriendState(int seat, int theirScore, float theirTime, float[] extra)
        {
            totals[seat] = Mathf.Max(totals[seat], theirScore);
            if (extra.Length >= 2) { friendTurn = Mathf.RoundToInt(extra[0]); friendThrown = Mathf.RoundToInt(extra[1]); }
        }

        /// <summary>A throw of theirs we never heard about (their side has more axes down for a while): count it as a miss.</summary>
        void CatchUp()
        {
            int theirs = friendTurn > turn ? Axes : friendTurn == turn ? friendThrown : 0;
            if (LocalTurn || !friendHere || theirs <= thrown) { lagSince = -1f; return; }
            if (lagSince < 0f) { lagSince = Time.time; return; }
            if (Time.time - lagSince < 2f) return;
            lagSince = -1f;
            var ax = System.Array.Find(axes, x => x.state == AxeState.Rack);
            if (ax == null) return;
            thrown++;
            FloorAxe(ax);
        }

        /// <summary>One of your friend's axes that missed: down on the floor in front of the target.</summary>
        void FloorAxe(Axe ax)
        {
            ax.head = new Vector3(Random.Range(-0.6f, 0.6f), 0.05f, BoardZ + 0.2f);
            ax.vel = new Vector3(Random.Range(-0.3f, 0.3f), 0f, -1f);
            Land(ax);
            Popup(TwoUp ? $"MISS\n<size=45%>{Name(Thrower)}</size>" : "MISS", Palette.Pink);
        }

        void Land(Axe ax)
        {
            if (playing && LocalTurn && ax.state == AxeState.Flying) SendEvent(EvMiss);
            ax.state = AxeState.Floor;
            Play(clank, 0.4f);
            // flat on the floor, where it came down
            var rot = Quaternion.LookRotation(new Vector3(ax.vel.x, 0, ax.vel.z).sqrMagnitude > 0.01f ? new Vector3(ax.vel.x, 0, ax.vel.z) : Vector3.back, Vector3.up) * Quaternion.Euler(0, 0, 90);
            Vector3 head = new Vector3(ax.head.x, 0.03f, ax.head.z);
            ax.t.localRotation = rot;
            ax.t.localPosition = head - rot * new Vector3(0, 0, Handle);
            if (ax.head.z > BoardZ + 0.3f) Popup("TOO SHORT", Palette.Pink);
        }

        static int Points(Vector2 at)
        {
            foreach (var k in KillShots) if ((at - k).magnitude < 0.045f) return 8;
            float r = at.magnitude;
            for (int i = 0; i < RingR.Length; i++) if (r <= RingR[i]) return RingPts[i];
            return 0;
        }

        void Popup(string text, Color c)
        {
            popupText.text = text;
            popupText.color = c;
            popupT = 1.4f;
        }

        // ---------------------------------------------------------------- the axe return

        /// <summary>
        /// e seconds into a retrieval: the carriage rolls out along the rail, the magnet pulls each axe out of the
        /// wood (or up off the floor) one by one, rides back, and the axes drop onto the rack hooks.
        /// </summary>
        void RetrieveTick(float e)
        {
            const float Out = 1.3f, Each = 0.45f, Back = 1.3f;
            float pickEnd = Out + Axes * Each;
            if (e <= 0f)
            {
                foreach (var ax in axes) { ax.from = ax.t.localPosition; ax.fromRot = ax.t.localRotation; if (ax.state == AxeState.Held) ax.state = AxeState.Floor; }
                Play(hum, 0.5f);
            }
            float c;   // carriage: 0 home .. 1 at the target
            if (e < Out) c = Mathf.SmoothStep(0, 1, e / Out);
            else if (e < pickEnd) c = 1f;
            else c = 1f - Mathf.SmoothStep(0, 1, (e - pickEnd) / Back);
            Vector3 cpos = Vector3.Lerp(RailHome, RailFar, c);
            carriage.localPosition = cpos;
            // the cable lowers to reach whatever it's picking up
            float drop = e > Out && e < pickEnd ? 0.8f : 0.4f;
            cable.localScale = new Vector3(0.008f, drop, 0.008f);
            cable.localPosition = new Vector3(0, -drop * 0.5f, 0);
            magnet.localPosition = new Vector3(0, -drop, 0);
            Vector3 mag = cpos + Vector3.down * (drop + 0.04f);

            for (int i = 0; i < Axes; i++)
            {
                var ax = axes[i];
                if (ax.state == AxeState.Rack && e <= 0f) continue;
                float pick = Out + i * Each;
                if (ax.state != AxeState.Rack && ax.state != AxeState.Returning && e >= pick) { ax.state = AxeState.Returning; ax.from = ax.t.localPosition; ax.fromRot = ax.t.localRotation; Play(clank, 0.25f); }
                if (ax.state != AxeState.Returning) continue;
                // hanging off the magnet by its head, handle down
                Quaternion hang = Quaternion.LookRotation(Vector3.up, Vector3.left);
                Vector3 hangPos = mag - hang * new Vector3(0, 0, Handle) + new Vector3((i - 2) * 0.012f, 0, 0);
                if (e < pick + Each)
                {
                    // pulled out of the wood: straight back first, then up to the magnet
                    float u = Mathf.Clamp01((e - pick) / Each);
                    Vector3 back = ax.from + Vector3.forward * 0.12f;
                    ax.t.localPosition = u < 0.3f ? Vector3.Lerp(ax.from, back, u / 0.3f) : Vector3.Lerp(back, hangPos, Mathf.SmoothStep(0, 1, (u - 0.3f) / 0.7f));
                    ax.t.localRotation = Quaternion.Slerp(ax.fromRot, hang, Mathf.SmoothStep(0, 1, u));
                }
                else if (e < pickEnd + Back)
                {
                    ax.t.SetLocalPositionAndRotation(hangPos, hang);
                }
                else
                {
                    // home: down onto the rack hooks one after another
                    float u = Mathf.Clamp01((e - pickEnd - Back - i * 0.12f) / 0.35f);
                    Quaternion r = Quaternion.LookRotation(Vector3.up, Vector3.left);
                    Vector3 slot = SlotHead(ax.slot) - r * new Vector3(0, 0, Handle);
                    ax.t.localPosition = Vector3.Lerp(hangPos, slot, Mathf.SmoothStep(0, 1, u));
                    ax.t.localRotation = r;
                    if (u >= 1f) ax.state = AxeState.Rack;
                }
            }
            if (e >= RetrieveDur) { carriage.localPosition = RailHome; foreach (var ax in axes) if (ax.state != AxeState.Rack) { ax.state = AxeState.Rack; PlaceOnRack(ax); } }
        }

        protected override void ResetTick(float t01) => RetrieveTick(t01 * RetrieveDur);

        protected override void OnRoundStop()
        {
            foreach (var ax in axes) if (ax.state == AxeState.Held) { ax.state = AxeState.Floor; ax.hand = -1; }
            foreach (var ax in axes) if (ax.state == AxeState.Flying) Land(ax);
            retrieveT = -1f;
        }

        protected override void LateUpdate()
        {
            base.LateUpdate();
            if (popupT > 0f)
            {
                popupT -= Time.deltaTime;
                popup.localScale = Vector3.one * (1f + Mathf.Max(0f, popupT - 1.1f) * 1.5f);
                if (popupT <= 0f) popupText.text = "";
            }
        }

        protected override void ShowScore()
        {
            Tally();
            scoreText.text = totals[Thrower].ToString();
            int left = Axes - thrown;
            string who = TwoUp ? $"{Name(Thrower)} THROWING  ·  " : "";
            string fr = retrieveT >= 0f ? "AXE RETURN…" : $"{who}FRAME {FrameNo + 1}/{Frames}\n{left} AXE{(left == 1 ? "" : "S")} LEFT";
            infoText.text = retrieveT >= 0f ? $"{fr}\nHIGH {HighScore}" : $"{fr}  ·  HIGH {HighScore}";
            frameText.text = retrieveT >= 0f ? "fetching the axes…" : !LocalTurn ? "your friend\nis throwing…" : $"{(TwoUp ? Name(Thrower) + ": " : "")}FRAME {FrameNo + 1}\n{left} left";
            ShowBoard();
        }

        protected override string FinalText => TwoUp ? $"{totals[0]} – {totals[1]}" : totals[0].ToString();

        protected override string OverLine(bool best)
        {
            if (!TwoUp) return base.OverLine(best);
            ShowBoard();
            return totals[0] == totals[1] ? "IT'S A TIE!" : $"<color=#FFE45C>{Name(totals[0] > totals[1] ? 0 : 1)} WINS!</color>";
        }

        protected override void ShowAttract()
        {
            base.ShowAttract();
            if (frameText != null) frameText.text = "";
            turn = 0;
            totals[0] = totals[1] = 0;
            System.Array.Clear(frameScore, 0, frameScore.Length);
            ShowBoard();
        }

        /// <summary>Editor stills: two axes in the wood (one in the bull), one in the air.</summary>
        public void PreviewPlaying()
        {
            var s1 = AxeRot(new Vector3(0.05f, 0.85f, -0.5f));
            axes[0].state = AxeState.Stuck;
            axes[0].t.SetLocalPositionAndRotation(new Vector3(0.02f, BoardY + 0.03f, BoardZ + 0.035f) - s1 * new Vector3(0, 0, Handle), s1);
            var s2 = AxeRot(new Vector3(-0.06f, 0.85f, -0.5f));
            axes[1].state = AxeState.Stuck;
            axes[1].t.SetLocalPositionAndRotation(new Vector3(0.4f, BoardY + 0.55f, BoardZ + 0.035f) - s2 * new Vector3(0, 0, Handle), s2);
            var f = AxeRot(PhiDir(-80f));
            axes[2].t.SetLocalPositionAndRotation(new Vector3(-0.1f, 1.7f, -0.7f) - f * new Vector3(0, 0, Handle), f);
            // Two players, P2 throwing their first frame
            previewTwo = true;
            turn = 1;
            frameScore[0, 0] = 17; totals[0] = 17;
            frameScore[1, 0] = 14; totals[1] = 14;
            ShowBoard();
            scoreText.text = "14";
            infoText.text = "P2 THROWING  ·  FRAME 1/2\n2 AXES LEFT  ·  HIGH 41";
            Popup("KILL SHOT! 8\n<size=45%>P2</size>", Palette.Lemon);
            carriage.localPosition = Vector3.Lerp(RailHome, RailFar, 0.15f);
        }
    }
}
