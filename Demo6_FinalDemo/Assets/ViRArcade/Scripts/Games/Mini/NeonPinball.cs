using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ViR.Mini
{
    /// <summary>
    /// NEON PINBALL: a tall glowing table you lean over. Left trigger flips the left flipper, right trigger the
    /// right one (Shift keys on a keyboard). Three balls. Pop bumpers, slingshots, the N-E-O-N standup targets
    /// and the side ramp each light up; light all four letters (targets or ramp shots) and two more balls
    /// launch: MULTIBALL. Shove the front of the table with a hand to nudge the balls; nudge too often and it
    /// TILTS (the flippers go dead until the ball drains).
    ///
    /// The physics is a 2D table sim (u across, v up the table from the flippers) with substeps: gravity down
    /// the slope, segment walls, moving flipper capsules (their surface speed is what shoots the ball), kicking
    /// bumpers and slings, and ball-to-ball bumps.
    /// </summary>
    public class NeonPinball : MiniGame
    {
        // ---- table geometry (metres, table space)
        const float W = 0.28f, L = 1.1f, R = 0.018f, Tilt = 14f, Gravity = 2.8f;
        const float LaneX = 0.232f, ArcV = 0.82f;
        const float FlipLen = 0.085f, FlipR = 0.011f, FlipRest = -30f, FlipUp = 32f;
        static readonly Vector2[] PivotP = { new Vector2(-0.115f, 0.12f), new Vector2(0.115f, 0.12f) };
        static readonly Vector2[] Bumpers = { new Vector2(-0.08f, 0.76f), new Vector2(0.08f, 0.76f), new Vector2(0f, 0.64f) };
        const float BumperR = 0.032f;
        static readonly Vector2 RampIn = new Vector2(-0.235f, 0.66f), RampOut = new Vector2(-0.248f, 0.31f);
        // The corkscrew: a wire ramp from the right side that spirals up over the top and drops you in the right inlane
        static readonly Vector2 Ramp2In = new Vector2(0.19f, 0.6f), Ramp2Out = new Vector2(0.2f, 0.33f);
        // The scoop: a kickout hole up on the left that swallows the ball, gives a mystery award, and spits it back
        static readonly Vector2 Scoop = new Vector2(-0.19f, 0.9f);
        const float BallSaveTime = 8f;
        const string Word = "NEON";

        class Seg { public Vector2 a, b; public float kick; public bool oneWayUp; public int target = -1; public Transform view; }
        class Ball
        {
            public Vector2 p, v; public Transform t; public bool live, inLane, onRamp, inScoop;
            public float laneWait, rampT, scoopT, scoopCool, still; public int ramp, kicks;
        }

        readonly List<Seg> segs = new List<Seg>();
        readonly List<Ball> balls = new List<Ball>();
        readonly float[] flipAng = { FlipRest, FlipRest }, flipVel = new float[2];
        readonly Transform[] flipView = new Transform[2];
        readonly Transform[] bumperView = new Transform[3];
        readonly float[] bumperFlash = new float[3];
        readonly bool[] lit = new bool[4];
        readonly TextMeshPro[] letterViews = new TextMeshPro[4];
        readonly Transform[] targetViews = new Transform[4];
        Material litMat, unlitMat;
        Transform table;
        Vector3[][] rampPaths = new Vector3[2][];
        Transform scoopGlow;
        float ballSaveUntil, resetBallT;
        string callout = ""; float calloutUntil;
        int scoopsInARow;
        Transform resetBall;
        TextMeshPro backLetters, ballText;
        int ballsLeft, nudges;
        float tiltUntilDrain = -1f, lastNudge, nudgeWindow;
        bool tilted;
        readonly Vector3[] palmPrev = new Vector3[2];
        readonly bool[] palmHad = new bool[2];
        AudioClip flipClip, bumpClip, slingClip, targetClip, rampClip, drainClip, multiClip, tiltClip, launchClip;
        AudioClip corkClip, scoopClip, ejectClip, saveClip, jackpotClip, searchClip, letterClip, rollClip;
        readonly AudioClip[] popClips = new AudioClip[3];

        protected override float Duration => 0f;
        protected override string HowTo => "Triggers flip · shove the table to nudge\nLight N-E-O-N for MULTIBALL";
        protected override string[] HowToSteps => new[]
        {
            "Left trigger flips the left flipper, right trigger the right one",
            "Hit the N-E-O-N targets (or shoot a ramp) to light the letters: all four starts MULTIBALL",
            "The corkscrew ramp on the right and the scoop up on the left score big",
            "During multiball every ramp is a JACKPOT",
            "Shove the front of the table to nudge the ball, but three quick shoves TILTS it",
            "Three balls. A ball that drains in the first few seconds is saved",
        };
        protected override float ResetSeconds => 2.6f;

        // ---------------------------------------------------------------- build

        static Vector3 P(Vector2 q, float h = 0f) => new Vector3(q.x, h, -q.y);
        static Vector3 P(float u, float v, float h = 0f) => new Vector3(u, h, -v);

        protected override void BuildGame(Transform root)
        {
            Color a = cfg.primaryColor, b = cfg.secondaryColor;
            HideCounterParts(root);
            flipClip = MiniAudio.Make("Flip", 0.08f, t => 0.3f * (Mathf.PerlinNoise(t * 4000f, 0.2f) - 0.5f) * Mathf.Exp(-t * 60f) + 0.2f * Mathf.Sin(2 * Mathf.PI * 160f * t) * Mathf.Exp(-t * 50f));
            bumpClip = MiniAudio.Make("Pop", 0.18f, t => 0.35f * Mathf.Sin(2 * Mathf.PI * (900f - 2400f * t) * t) * Mathf.Exp(-t * 22f));
            slingClip = MiniAudio.Make("Sling", 0.1f, t => 0.3f * Mathf.Sin(2 * Mathf.PI * 520f * t) * Mathf.Exp(-t * 40f));
            targetClip = MiniAudio.Tone(84, 0.25f, 10f);
            rampClip = MiniAudio.Arp(new[] { 72, 76, 79, 84, 88 }, 0.06f);
            drainClip = MiniAudio.Arp(new[] { 67, 63, 58 }, 0.15f);
            multiClip = MiniAudio.Arp(new[] { 72, 76, 79, 84, 79, 84, 88, 91 }, 0.07f);
            tiltClip = MiniAudio.Make("Tilt", 0.9f, t => 0.25f * Mathf.Sign(Mathf.Sin(2 * Mathf.PI * 110f * t)) * Mathf.Exp(-t * 2f));
            launchClip = MiniAudio.Make("Launch", 0.25f, t => 0.3f * (Mathf.PerlinNoise(t * 2500f, 0.7f) - 0.5f) * Mathf.Exp(-t * 12f));
            // Each pop bumper rings its own note (they make a chord when the ball rattles between them)
            int[] popNotes = { 72, 76, 79 };
            for (int i = 0; i < 3; i++)
            {
                float f0 = MiniAudio.Midi(popNotes[i]);
                popClips[i] = MiniAudio.Make("Pop" + i, 0.3f, t => 0.3f * Mathf.Sin(2 * Mathf.PI * (f0 * 2f - f0 * 3f * t) * t) * Mathf.Exp(-t * 14f)
                    + 0.18f * Mathf.Sign(Mathf.Sin(2 * Mathf.PI * f0 * t)) * Mathf.Exp(-t * 30f));
            }
            corkClip = MiniAudio.Make("Corkscrew", 0.9f, t => 0.22f * Mathf.Sin(2 * Mathf.PI * (300f + 900f * t) * t + Mathf.Sin(t * 60f) * 2f) * Mathf.Clamp01(t * 8f) * Mathf.Exp(-t * 2f));
            scoopClip = MiniAudio.Make("Gulp", 0.5f, t => 0.3f * Mathf.Sin(2 * Mathf.PI * (500f - 700f * t) * t) * Mathf.Exp(-t * 5f));
            ejectClip = MiniAudio.Make("Kick", 0.15f, t => 0.35f * (Mathf.PerlinNoise(t * 3500f, 0.3f) - 0.5f) * Mathf.Exp(-t * 35f) + 0.3f * Mathf.Sin(2 * Mathf.PI * 90f * t) * Mathf.Exp(-t * 25f));
            saveClip = MiniAudio.Arp(new[] { 79, 84, 79, 84 }, 0.08f);
            jackpotClip = MiniAudio.Arp(new[] { 72, 79, 84, 88, 91, 96, 91, 96 }, 0.06f);
            searchClip = MiniAudio.Make("Search", 0.6f, t => 0.2f * Mathf.Sign(Mathf.Sin(2 * Mathf.PI * (180f + 60f * Mathf.Floor(t * 10f)) * t)) * Mathf.Exp(-t * 3f));
            letterClip = MiniAudio.Arp(new[] { 84, 91 }, 0.05f);
            rollClip = MiniAudio.Make("Roll", 1.2f, t => 0.12f * (Mathf.PerlinNoise(t * 900f, 0.4f) - 0.5f) * Mathf.Clamp01(t * 6f) * Mathf.Clamp01((1.2f - t) * 4f));

            var body = kit.Surface(Palette.Plum, Color.black, Env, 0.8f, a);
            var dark = kit.Surface(Palette.Deep, Color.black, Env, 0.5f, b);
            var field = kit.Surface(new Color(0.06f, 0.02f, 0.14f), new Color(0.03f, 0f, 0.07f), Env, 0.4f, Palette.Purple);
            var chrome = kit.Surface(new Color(0.85f, 0.87f, 0.92f), new Color(0.12f, 0.12f, 0.16f), Env, 1.4f, Color.white);
            litMat = kit.Neon(Palette.Lemon, Env, 2.2f);
            unlitMat = kit.Surface(new Color(0.25f, 0.2f, 0.1f), Color.black, Env, 0.4f, Palette.Lemon);

            // The table, tilted up away from you; its front edge just in front of the cabinet
            table = VisualKit.Group(root, "Table", new Vector3(0, 0.92f, 0.3f), Quaternion.Euler(Tilt, 0, 0));
            VisualKit.Box(table, "Playfield", P(0, L * 0.5f, -0.006f), new Vector3(W * 2f + 0.02f, 0.012f, L + 0.04f), field);
            VisualKit.Box(table, "Body", P(0, L * 0.5f, -0.12f), new Vector3(W * 2f + 0.1f, 0.22f, L + 0.12f), body);
            foreach (float s in new[] { -1f, 1f })
            {
                VisualKit.Box(table, "SideRail", P(s * (W + 0.035f), L * 0.5f, 0.02f), new Vector3(0.05f, 0.06f, L + 0.12f), dark);
                kit.NeonTube(table, P(s * (W + 0.06f), -0.05f, 0.05f), P(s * (W + 0.06f), L + 0.05f, 0.05f), s < 0 ? a : b, Env, 0.008f, halo: false);
            }
            VisualKit.Box(table, "FrontRail", P(0, -0.04f, 0.02f), new Vector3(W * 2f + 0.12f, 0.06f, 0.05f), dark);
            VisualKit.Box(table, "Glass", P(0, L * 0.5f, 0.07f), new Vector3(W * 2f + 0.02f, 0.004f, L + 0.04f),
                kit.Glass(Palette.WithAlpha(new Color(0.6f, 0.7f, 1f), 0.08f), b, Env, 0.25f));
            // Playfield art: neon chevrons pointing up the table and a big star
            for (int i = 0; i < 4; i++)
            {
                float v = 0.3f + i * 0.08f;
                foreach (float s in new[] { -1f, 1f })
                    VisualKit.Box(table, "Chevron", P(s * 0.025f, v, 0.001f), new Vector3(0.05f, 0.002f, 0.008f), kit.Neon(i % 2 == 0 ? a : b, Env, 0.8f), Quaternion.Euler(0, s * 35f, 0));
            }

            // Legs (in machine space, under the tilted body)
            foreach (var (u, v) in new[] { (-W, 0.02f), (W, 0.02f), (-W, L - 0.02f), (W, L - 0.02f) })
            {
                Vector3 under = root.InverseTransformPoint(table.TransformPoint(P(u, v, -0.23f)));
                VisualKit.Box(root, "Leg", new Vector3(under.x, under.y * 0.5f, under.z), new Vector3(0.05f, under.y, 0.05f), dark);
            }

            BuildWalls(a, b, chrome);
            BuildBumpers(a, b, chrome);
            BuildFlippers(chrome);
            BuildTargets();
            BuildRamp(b);
            BuildCorkscrew(a);
            BuildScoop();
            BuildBackbox(root, a, b, dark);

            // Balls
            for (int i = 0; i < 4; i++)
            {
                var t = VisualKit.Primitive(PrimitiveType.Sphere, table, "Ball", Vector3.zero, Vector3.one * R * 2f, chrome).transform;
                t.gameObject.SetActive(false);
                balls.Add(new Ball { t = t });
            }
            ResetTable();
        }

        void HideCounterParts(Transform root)
        {
            foreach (Transform c in root)
                if (c.name == "Counter" || c.name == "NeonTube" || c.name == "CoinDoor" || c.name == "CoinSlot" || (c.name == "Text" && c.localPosition.y < 0.6f))
                    c.gameObject.SetActive(false);
            var post = root.Find("ScorePost");
            if (post != null) post.gameObject.SetActive(false);
            var mq = root.Find("Marquee");
            if (mq != null) mq.localPosition = new Vector3(0, 2.35f, -0.95f);
        }

        Seg Wall(Vector2 a, Vector2 b, Material m, float kick = 0f, float h = 0.035f)
        {
            var s = new Seg { a = a, b = b, kick = kick };
            segs.Add(s);
            if (m != null)
            {
                Vector3 pa = P(a, h * 0.5f), pb = P(b, h * 0.5f), d = pb - pa;
                s.view = VisualKit.Box(table, "Wall", (pa + pb) * 0.5f, new Vector3(0.008f, h, d.magnitude + 0.006f), m, Quaternion.LookRotation(d)).transform;
            }
            return s;
        }

        void BuildWalls(Color a, Color b, Material chrome)
        {
            var wall = kit.Neon(a, Env, 1f);
            var wall2 = kit.Neon(b, Env, 1f);
            // Outer: left side, the top arch, right side (the shooter lane's outer wall)
            Wall(new Vector2(-W, 0.25f), new Vector2(-W, ArcV), wall);
            const int arcN = 14;
            for (int i = 0; i < arcN; i++)
            {
                float a0 = Mathf.PI * (1f - (float)i / arcN), a1 = Mathf.PI * (1f - (float)(i + 1) / arcN);
                Wall(new Vector2(Mathf.Cos(a0) * W, ArcV + Mathf.Sin(a0) * (L - ArcV)), new Vector2(Mathf.Cos(a1) * W, ArcV + Mathf.Sin(a1) * (L - ArcV)), wall);
            }
            Wall(new Vector2(W, ArcV), new Vector2(W, -0.01f), wall);
            // Shooter lane: its inner wall, the plunger floor, and a one-way gate at the top
            Wall(new Vector2(LaneX, -0.01f), new Vector2(LaneX, ArcV - 0.02f), wall2);
            Wall(new Vector2(LaneX, -0.005f), new Vector2(W, -0.005f), chrome);
            segs.Add(new Seg { a = new Vector2(LaneX, ArcV), b = new Vector2(W, ArcV + 0.02f), oneWayUp = true });
            // Lower guides into the flippers
            Wall(new Vector2(-W, 0.26f), PivotP[0] + new Vector2(-0.012f, 0.03f), wall2);
            Wall(new Vector2(LaneX, 0.26f), PivotP[1] + new Vector2(0.012f, 0.03f), wall2);
            // A pitched roof over the N-E-O-N targets, so a ball that drops off the top arch rolls off to the side
            // instead of sitting on top of the targets
            var roof = kit.Neon(Palette.Cyan, Env, 1.1f);
            Wall(new Vector2(-0.14f, 0.966f), new Vector2(0f, 1.0f), roof);
            Wall(new Vector2(0f, 1.0f), new Vector2(0.14f, 0.966f), roof);
            // Slingshots: the inner face kicks
            var slingMat = kit.Neon(Palette.Mint, Env, 1.4f);
            // Raised so the lanes underneath them (between each sling and the guide wall) are wider than the ball:
            // lower, a ball that dropped beside a sling wedged against its corner and the game stalled.
            Sling(new Vector2(-0.215f, 0.40f), new Vector2(-0.145f, 0.26f), new Vector2(-0.215f, 0.26f), slingMat, wall2);
            Sling(new Vector2(0.165f, 0.40f), new Vector2(0.11f, 0.27f), new Vector2(0.165f, 0.27f), slingMat, wall2);
        }

        void Sling(Vector2 top, Vector2 tip, Vector2 corner, Material kicker, Material wall)
        {
            Wall(top, tip, kicker, 1.3f, 0.04f);
            Wall(tip, corner, wall);
            Wall(corner, top, wall);
            Vector3 c = P((top + tip + corner) / 3f, 0.002f);
            VisualKit.Box(table, "SlingFill", c, new Vector3(0.03f, 0.003f, 0.06f), kit.Neon(Palette.Mint, Env, 0.5f));
        }

        void BuildBumpers(Color a, Color b, Material chrome)
        {
            for (int i = 0; i < Bumpers.Length; i++)
            {
                var g = VisualKit.Group(table, "Bumper", P(Bumpers[i]));
                VisualKit.Primitive(PrimitiveType.Cylinder, g, "Base", new Vector3(0, 0.012f, 0), new Vector3(BumperR * 2f, 0.012f, BumperR * 2f), chrome);
                VisualKit.Primitive(PrimitiveType.Cylinder, g, "Cap", new Vector3(0, 0.034f, 0), new Vector3(BumperR * 2.2f, 0.008f, BumperR * 2.2f), kit.Neon(i == 2 ? Palette.Lemon : i == 0 ? a : b, Env, 1.6f));
                kit.Ring(g, "Skirt", new Vector3(0, 0.022f, 0), BumperR + 0.004f, Palette.White, Env, 0.004f);
                bumperView[i] = g;
            }
        }

        void BuildFlippers(Material chrome)
        {
            var paddle = kit.Neon(Palette.White, Env, 1.2f);
            for (int i = 0; i < 2; i++)
            {
                var pivot = VisualKit.Group(table, "Flipper", P(PivotP[i], 0.012f));
                // Built pointing along +u; the pivot group turns it
                VisualKit.Box(pivot, "Paddle", new Vector3(FlipLen * 0.5f, 0, 0), new Vector3(FlipLen, 0.022f, FlipR * 2f), paddle);
                VisualKit.Primitive(PrimitiveType.Cylinder, pivot, "Hub", Vector3.zero, new Vector3(0.026f, 0.014f, 0.026f), chrome);
                VisualKit.Box(pivot, "Rubber", new Vector3(FlipLen * 0.5f, 0, 0), new Vector3(FlipLen, 0.012f, FlipR * 2f + 0.004f), kit.Neon(i == 0 ? cfg.primaryColor : cfg.secondaryColor, Env, 1f));
                flipView[i] = pivot;
            }
            PoseFlippers();
        }

        void BuildTargets()
        {
            for (int i = 0; i < 4; i++)
            {
                float u = -0.105f + i * 0.07f;
                var s = Wall(new Vector2(u - 0.022f, 0.95f), new Vector2(u + 0.022f, 0.95f), null);
                s.target = i;
                var tv = VisualKit.Box(table, "Target", P(u, 0.95f, 0.02f), new Vector3(0.044f, 0.04f, 0.008f), unlitMat).transform;
                targetViews[i] = tv;
                var l = VisualKit.Text(table, Word[i].ToString(), P(u, 0.9f, 0.002f), 0.035f, Palette.White, 0.06f, true, Palette.Pink);
                l.transform.localRotation = Quaternion.Euler(90, 180, 0);
                letterViews[i] = l;
            }
        }

        void BuildRamp(Color col)
        {
            // A neon ramp that leaves the playfield on the left, loops up over the side rail and drops you back in the left inlane
            var pts = new List<Vector3>();
            for (int i = 0; i <= 20; i++)
            {
                float k = i / 20f;
                float v = Mathf.Lerp(RampIn.y, RampOut.y, k) + Mathf.Sin(k * Mathf.PI) * 0.18f;
                float u = Mathf.Lerp(RampIn.x, RampOut.x, k) - Mathf.Sin(k * Mathf.PI) * 0.06f;
                float h = Mathf.Sin(k * Mathf.PI) * 0.12f + R;
                pts.Add(P(u, v, h));
            }
            rampPaths[0] = pts.ToArray();
            DrawRails(rampPaths[0], col);
            kit.Ring(table, "RampMouth", P(RampIn, 0.004f), 0.03f, Palette.Lemon, Env, 0.004f).AddComponent<Pulse>().amount = 0.15f;
        }

        void DrawRails(Vector3[] path, Color col)
        {
            for (int i = 0; i < path.Length - 1; i++)
            {
                Vector3 side = Vector3.Cross(path[i + 1] - path[i], Vector3.up).normalized * 0.022f;
                kit.NeonTube(table, path[i] + side, path[i + 1] + side, col, Env, 0.004f, halo: false);
                kit.NeonTube(table, path[i] - side, path[i + 1] - side, col, Env, 0.004f, halo: false);
            }
        }

        /// <summary>The corkscrew: up the right side, a full spiral above the top of the table, and down into the right inlane.</summary>
        void BuildCorkscrew(Color col)
        {
            var pts = new List<Vector3>();
            const int N = 48;
            for (int i = 0; i <= N; i++)
            {
                float k = i / (float)N;
                float rise = Mathf.Sin(k * Mathf.PI);
                float v = Mathf.Lerp(Ramp2In.y, Ramp2Out.y, k) + rise * 0.38f;
                float u = Mathf.Lerp(Ramp2In.x, Ramp2Out.x, k) - rise * 0.05f;
                // The spiral: a loop round the path in the middle third
                float loop = Mathf.Clamp01((k - 0.3f) / 0.4f);
                float ang = loop * Mathf.PI * 2f, r = Mathf.Sin(loop * Mathf.PI) * 0.06f;
                u += Mathf.Sin(ang) * r;
                float h = rise * 0.15f + R + (1f - Mathf.Cos(ang)) * r * 0.8f;
                pts.Add(P(u, v, h));
            }
            rampPaths[1] = pts.ToArray();
            DrawRails(rampPaths[1], col);
            // Support posts under the high part
            var post = kit.Surface(new Color(0.85f, 0.87f, 0.92f), Color.black, Env, 1f, Color.white);
            foreach (int i in new[] { 12, 24, 36 })
            {
                Vector3 top = rampPaths[1][i], foot = new Vector3(top.x, 0f, top.z);
                VisualKit.Box(table, "RampPost", (top + foot) * 0.5f, new Vector3(0.006f, top.y, 0.006f), post);
            }
            kit.Ring(table, "CorkMouth", P(Ramp2In, 0.004f), 0.03f, Palette.Pink, Env, 0.004f).AddComponent<Pulse>().amount = 0.15f;
            var lbl = VisualKit.Text(table, "CORKSCREW", P(Ramp2In.x - 0.01f, Ramp2In.y - 0.06f, 0.002f), 0.018f, Palette.Pink, 0.12f, true, Palette.Pink);
            lbl.transform.localRotation = Quaternion.Euler(90, 180, 0);
        }

        /// <summary>The scoop: a glowing hole that swallows the ball and kicks it back out.</summary>
        void BuildScoop()
        {
            var g = VisualKit.Group(table, "Scoop", P(Scoop));
            VisualKit.Primitive(PrimitiveType.Cylinder, g, "Hole", new Vector3(0, 0.0005f, 0), new Vector3(0.04f, 0.001f, 0.04f), kit.Surface(Color.black, Color.black, Env, 0f, Color.black));
            kit.Ring(g, "Rim", new Vector3(0, 0.002f, 0), 0.024f, Palette.Lemon, Env, 0.004f);
            scoopGlow = kit.Ring(g, "Glow", new Vector3(0, 0.003f, 0), 0.034f, Palette.Warm, Env, 0.003f).transform;
            scoopGlow.gameObject.AddComponent<Pulse>().amount = 0.2f;
            var lbl = VisualKit.Text(table, "SCOOP", P(Scoop.x, Scoop.y - 0.05f, 0.002f), 0.018f, Palette.Lemon, 0.1f, true, Palette.Warm);
            lbl.transform.localRotation = Quaternion.Euler(90, 180, 0);
        }

        void BuildBackbox(Transform root, Color a, Color b, Material dark)
        {
            // Standing at the far end of the table: the score, the ball count and the N-E-O-N lights
            var box = VisualKit.Group(root, "Backbox", new Vector3(0, 1.55f, -0.85f), Quaternion.Euler(-8f, 0, 0));
            VisualKit.Box(box, "Case", Vector3.zero, new Vector3(0.72f, 0.56f, 0.12f), dark);
            VisualKit.Primitive(PrimitiveType.Quad, box, "Screen", new Vector3(0, 0, 0.065f), new Vector3(0.64f, 0.48f, 1), kit.Screen(CabinetStyle.Dance, Palette.Deep, a, Env), Quaternion.Euler(0, 180, 0));
            kit.NeonFrame(box, new Vector3(0, 0, 0.07f), 0.68f, 0.52f, b, Env, 0.01f);
            Text(box, ref scoreText, "", new Vector3(0, 0.08f, 0.075f), 0.1f, Palette.White, a);
            backLetters = null;
            Text(box, ref backLetters, "", new Vector3(0, -0.07f, 0.075f), 0.07f, Palette.Lemon, Palette.Pink);
            Text(box, ref ballText, "", new Vector3(0, 0.2f, 0.075f), 0.035f, b, null);
            Text(box, ref infoText, "", new Vector3(0, -0.18f, 0.075f), 0.03f, Palette.Cream, null);
            VisualKit.Box(root, "BackboxStand", new Vector3(0, 1.05f, -0.92f), new Vector3(0.12f, 0.5f, 0.08f), dark);
        }

        void Text(Transform parent, ref TextMeshPro field, string s, Vector3 pos, float h, Color c, Color? glow)
        {
            field = VisualKit.Text(parent, s, pos, h, c, 0.62f, true, glow);
            field.transform.localRotation = Quaternion.Euler(0, 180, 0);
        }

        // ---------------------------------------------------------------- round

        void ResetTable()
        {
            for (int i = 0; i < 4; i++) lit[i] = false;
            foreach (var b in balls) { b.live = false; b.t.gameObject.SetActive(false); }
            tilted = false;
            nudges = 0;
            ShowLetters();
        }

        protected override void OnRoundStart()
        {
            ResetTable();
            ballsLeft = 3;
            scoopsInARow = 0;
            if (resetBall != null) resetBall.gameObject.SetActive(false);
            ServeBall();
        }

        void ServeBall()
        {
            var b = balls.Find(x => !x.live);
            if (b == null) return;
            b.live = true;
            b.inLane = true;
            b.onRamp = false;
            b.inScoop = false;
            b.still = 0f;
            b.kicks = 0;
            ballSaveUntil = Time.time + BallSaveTime;
            b.laneWait = 0.9f;
            b.p = new Vector2((LaneX + W) * 0.5f, R + 0.002f);
            b.v = Vector2.zero;
            b.t.gameObject.SetActive(true);
            Place(b);
        }

        protected override void OnRoundTick(float dt)
        {
            dt = Mathf.Min(dt, 0.04f);
            bool[] held = { FlipHeld(0), FlipHeld(1) };
            for (int i = 0; i < 2; i++)
            {
                if (held[i] && flipAng[i] < FlipUp - 1f && flipVel[i] <= 0f) Play(flipClip, 0.35f);
            }
            CheckNudge(dt);

            const int Sub = 10;
            float h = dt / Sub;
            for (int k = 0; k < Sub; k++)
            {
                for (int i = 0; i < 2; i++)
                {
                    float target = held[i] && !tilted ? FlipUp : FlipRest;
                    float speed = target > flipAng[i] ? 1700f : 900f; // deg/s
                    float before = flipAng[i];
                    flipAng[i] = Mathf.MoveTowards(flipAng[i], target, speed * h);
                    flipVel[i] = (flipAng[i] - before) / h * Mathf.Deg2Rad; // rad/s, + = up
                }
                foreach (var b in balls) if (b.live && !b.onRamp && !b.inScoop) Step(b, h);
                BallBalls();
            }

            foreach (var b in balls)
            {
                if (!b.live) continue;
                b.scoopCool -= dt;
                if (b.onRamp)
                {
                    b.rampT += dt / (b.ramp == 0 ? 0.75f : 1.3f);
                    if (b.rampT >= 1f)
                    {
                        b.onRamp = false;
                        b.p = b.ramp == 0 ? RampOut : Ramp2Out;
                        b.v = new Vector2(b.ramp == 0 ? 0.05f : -0.05f, -0.6f);
                        Play(ejectClip, 0.25f);
                    }
                }
                else if (b.inScoop)
                {
                    b.scoopT += dt;
                    if (b.scoopT > 1.4f)
                    {
                        // Kicked back out, down toward the flippers
                        b.inScoop = false;
                        b.scoopCool = 0.8f;
                        b.p = Scoop + new Vector2(0.03f, -0.03f);
                        b.v = new Vector2(Random.Range(0.35f, 0.65f), Random.Range(-1.1f, -0.8f));
                        Play(ejectClip, 0.6f);
                    }
                }
                else if (b.inLane && b.p.x > LaneX && b.p.y < 0.06f && b.v.sqrMagnitude < 0.01f)
                {
                    b.laneWait -= dt;
                    if (b.laneWait <= 0f) { b.v = new Vector2(0, Random.Range(2.35f, 2.6f)); b.inLane = false; Play(launchClip, 0.5f); }
                }
                if (b.p.y < -0.04f) Drain(b);
                else Unstick(b, dt);
                Place(b);
            }
            if (scoopGlow != null) scoopGlow.localScale = Vector3.one * (balls.Exists(x => x.live && x.inScoop) ? 1.5f + Mathf.Sin(Time.time * 30f) * 0.3f : 1f);
            PoseFlippers();
            for (int i = 0; i < 3; i++)
            {
                bumperFlash[i] = Mathf.Max(0, bumperFlash[i] - dt * 6f);
                bumperView[i].localScale = Vector3.one * (1f + bumperFlash[i] * 0.25f);
            }
        }

        /// <summary>
        /// Flipper i is held. Flipper 0 sits at table -x, which is on YOUR RIGHT (you face the table's -Z), so the
        /// right hand / right trigger works it and the left hand works flipper 1 (on your left).
        /// </summary>
        bool FlipHeld(int i)
        {
            var kb = Keyboard.current;
            if (kb != null && (i == 1 ? kb.leftShiftKey.isPressed || kb.zKey.isPressed : kb.rightShiftKey.isPressed || kb.slashKey.isPressed)) return true;
            var s = Hand(1 - i);
            return s.tracked && s.pinch > 0.55f;
        }

        void Drain(Ball b)
        {
            b.live = false;
            b.t.gameObject.SetActive(false);
            if (Time.time < ballSaveUntil && !tilted)
            {
                // Ball save: straight back to the plunger
                ServeBall();
                ballSaveUntil = Time.time + 2f;
                Play(saveClip, 0.6f);
                Callout("BALL SAVED!");
                return;
            }
            if (balls.Exists(x => x.live)) return; // multiball: play on while one's left
            tilted = false;
            nudges = 0;
            ballsLeft--;
            Play(drainClip, 0.6f);
            if (ballsLeft <= 0) { GameOver(); return; }
            ServeBall();
        }

        // ---------------------------------------------------------------- physics

        void Step(Ball b, float h)
        {
            b.v += new Vector2(0, -Gravity) * h;
            if (b.v.sqrMagnitude > 16f) b.v = b.v.normalized * 4f;
            b.p += b.v * h;

            // Walls
            foreach (var s in segs)
            {
                Vector2 q = Closest(s.a, s.b, b.p), d = b.p - q;
                float dist = d.magnitude;
                if (dist >= R || dist < 1e-6f) continue;
                Vector2 n = d / dist;
                if (s.oneWayUp && (b.v.y > 0f || n.y < 0.2f)) continue; // the lane gate lets the ball up, not back down
                b.p = q + n * R;
                float vn = Vector2.Dot(b.v, n);
                if (vn < 0f) b.v -= (1f + 0.45f) * vn * n;
                if (s.kick > 0f && vn < -0.15f)
                {
                    b.v += n * s.kick;
                    score += 10;
                    Play(slingClip, 0.4f);
                }
                if (s.target >= 0 && vn < -0.1f) HitTarget(s.target);
            }
            // Bumpers
            for (int i = 0; i < Bumpers.Length; i++)
            {
                Vector2 d = b.p - Bumpers[i];
                float min = R + BumperR, dist = d.magnitude;
                if (dist >= min || dist < 1e-6f) continue;
                Vector2 n = d / dist;
                b.p = Bumpers[i] + n * min;
                float vn = Vector2.Dot(b.v, n);
                b.v -= vn * n;
                b.v += n * 1.6f;
                bumperFlash[i] = 1f;
                score += 100;
                Play(popClips[i] != null ? popClips[i] : bumpClip, 0.5f);
            }
            // Flippers: capsules from the pivot; the surface moves at ω × r
            for (int i = 0; i < 2; i++)
            {
                Vector2 piv = PivotP[i], dir = FlipDir(i), tip = piv + dir * FlipLen;
                Vector2 q = Closest(piv, tip, b.p), d = b.p - q;
                float min = R + FlipR, dist = d.magnitude;
                if (dist >= min || dist < 1e-6f) continue;
                Vector2 n = d / dist;
                b.p = q + n * min;
                Vector2 r = q - piv;
                float w = flipVel[i] * (i == 0 ? 1f : -1f);      // the right flipper is mirrored
                Vector2 surf = w * new Vector2(-r.y, r.x);
                Vector2 rel = b.v - surf;
                float vn = Vector2.Dot(rel, n);
                if (vn < 0f) b.v -= (1f + 0.25f) * vn * n;
            }
            // Ramp mouth: going up the left side fast enough
            if (b.v.y > 0.6f && (b.p - RampIn).sqrMagnitude < 0.03f * 0.03f) EnterRamp(b, 0);
            else if (b.v.y > 0.6f && (b.p - Ramp2In).sqrMagnitude < 0.03f * 0.03f) EnterRamp(b, 1);
            // The scoop catches a ball that rolls over it (not one going flat out)
            if (b.scoopCool <= 0f && (b.p - Scoop).sqrMagnitude < 0.022f * 0.022f && b.v.magnitude < 2.4f) EnterScoop(b);
            if (b.inLane && b.p.x < LaneX - 0.01f) b.inLane = false;
        }

        bool Multiball => balls.FindAll(x => x.live).Count > 1;

        void EnterRamp(Ball b, int which)
        {
            b.onRamp = true;
            b.ramp = which;
            b.rampT = 0f;
            b.still = 0f;
            if (Multiball) { score += 10000; Play(jackpotClip, 0.8f); Callout("JACKPOT!"); }
            else { score += which == 0 ? 1000 : 2500; Callout(which == 0 ? "RAMP!" : "CORKSCREW!"); }
            Play(which == 0 ? rampClip : corkClip, 0.6f);
            LightNext();
        }

        void EnterScoop(Ball b)
        {
            b.inScoop = true;
            b.scoopT = 0f;
            b.v = Vector2.zero;
            b.p = Scoop;
            b.still = 0f;
            Play(scoopClip, 0.6f);
            scoopsInARow++;
            // A mystery award
            switch (Random.Range(0, 4))
            {
                case 0: score += 5000; Callout("MYSTERY: 5,000!"); break;
                case 1: LightNext(); score += 2000; Callout("MYSTERY: LIGHT A LETTER!"); break;
                case 2: ballSaveUntil = Time.time + 10f; score += 1000; Callout("MYSTERY: BALL SAVE!"); Play(saveClip, 0.5f); break;
                default: score += 2500 * scoopsInARow; Callout($"SCOOP x{scoopsInARow}!"); break;
            }
        }

        void Callout(string text, float seconds = 1.8f) { callout = text; calloutUntil = Time.time + seconds; }

        /// <summary>
        /// A ball that's stopped somewhere it shouldn't (wedged or balanced on a post) gets the machine's "ball
        /// search": every kicker fires and it's knocked loose. If that doesn't free it, it's served again (free).
        /// </summary>
        void Unstick(Ball b, float dt)
        {
            bool cradled = b.p.y < 0.26f && (FlipHeld(0) || FlipHeld(1)); // you're holding it on a flipper: that's on purpose
            if (b.onRamp || b.inScoop || cradled || (b.inLane && b.p.x > LaneX && b.p.y < 0.06f)) { b.still = 0f; return; }
            if (b.v.sqrMagnitude > 0.06f * 0.06f) { b.still = 0f; if (b.v.sqrMagnitude > 0.5f) b.kicks = 0; return; }
            b.still += dt;
            if (b.still < 1.2f) return;
            b.still = 0f;
            b.kicks++;
            if (b.kicks > 3)
            {
                // Still stuck: back to the plunger, no ball lost
                b.live = false;
                b.t.gameObject.SetActive(false);
                ServeBall();
                Callout("BALL RETURNED");
                return;
            }
            b.v = new Vector2(Random.Range(-0.7f, 0.7f), Random.Range(-0.5f, 0.4f));
            b.p += b.v.normalized * 0.004f;
            for (int i = 0; i < 3; i++) bumperFlash[i] = 1f;
            Play(searchClip, 0.5f);
            Play(ejectClip, 0.5f);
            Callout("BALL SEARCH!", 1f);
        }

        void BallBalls()
        {
            for (int i = 0; i < balls.Count; i++)
            {
                var a = balls[i];
                if (!a.live || a.onRamp || a.inScoop) continue;
                for (int j = i + 1; j < balls.Count; j++)
                {
                    var c = balls[j];
                    if (!c.live || c.onRamp || c.inScoop) continue;
                    Vector2 d = c.p - a.p;
                    float dist = d.magnitude;
                    if (dist >= R * 2f || dist < 1e-6f) continue;
                    Vector2 n = d / dist;
                    float push = (R * 2f - dist) * 0.5f;
                    a.p -= n * push; c.p += n * push;
                    float vn = Vector2.Dot(c.v - a.v, n);
                    if (vn < 0f) { a.v += vn * n; c.v -= vn * n; }
                }
            }
        }

        static Vector2 Closest(Vector2 a, Vector2 b, Vector2 p)
        {
            Vector2 ab = b - a;
            float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(1e-8f, ab.sqrMagnitude));
            return a + ab * t;
        }

        Vector2 FlipDir(int i)
        {
            float ang = flipAng[i] * Mathf.Deg2Rad;
            var d = new Vector2(Mathf.Cos(ang), Mathf.Sin(ang));
            if (i == 1) d.x = -d.x;
            return d;
        }

        void PoseFlippers()
        {
            for (int i = 0; i < 2; i++)
            {
                if (flipView[i] == null) continue;
                Vector2 d = FlipDir(i);
                // Table space: u → +x, v → -z; yaw so the paddle's +x runs along d
                flipView[i].localRotation = Quaternion.Euler(0, Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg, 0);
            }
        }

        void Place(Ball b)
        {
            if (b.onRamp)
            {
                var path = rampPaths[b.ramp];
                float f = Mathf.Clamp01(b.rampT) * (path.Length - 1);
                int i = Mathf.Min(path.Length - 2, (int)f);
                b.t.localPosition = Vector3.Lerp(path[i], path[i + 1], f - i);
            }
            else if (b.inScoop) b.t.localPosition = P(b.p, R - Mathf.Min(0.014f, b.scoopT * 0.05f)); // sinks into the hole
            else b.t.localPosition = P(b.p, R);
        }

        // ---------------------------------------------------------------- scoring

        void HitTarget(int i)
        {
            score += 250;
            Play(targetClip, 0.5f);
            if (!lit[i]) { lit[i] = true; Play(letterClip, 0.4f); Callout(Word.Substring(0, LitCount()) + "…"); CheckWord(); }
            ShowLetters();
        }

        int LitCount() { int n = 0; foreach (bool l in lit) if (l) n++; return n; }

        void LightNext()
        {
            for (int i = 0; i < 4; i++) if (!lit[i]) { lit[i] = true; break; }
            CheckWord();
            ShowLetters();
        }

        void CheckWord()
        {
            foreach (bool l in lit) if (!l) return;
            // MULTIBALL: two more balls, a jackpot, and the letters reset
            score += 5000;
            Play(multiClip, 0.8f);
            Callout("MULTIBALL!", 2.5f);
            for (int i = 0; i < 4; i++) lit[i] = false;
            ServeBall();
            ServeBall();
            foreach (var b in balls) if (b.live && b.inLane) b.laneWait = 0.3f;
            multiFlash = 2.5f;
        }
        float multiFlash;

        void ShowLetters()
        {
            string s = "";
            for (int i = 0; i < 4; i++)
            {
                s += lit[i] ? $"<color=#FFE45C>{Word[i]}</color>" : $"<color=#55406A>{Word[i]}</color>";
                if (letterViews[i] != null) letterViews[i].color = lit[i] ? Palette.Lemon : new Color(0.4f, 0.3f, 0.5f);
                if (targetViews[i] != null) targetViews[i].GetComponent<MeshRenderer>().sharedMaterial = lit[i] ? litMat : unlitMat;
            }
            if (backLetters != null) backLetters.text = s;
        }

        void CheckNudge(float dt)
        {
            for (int h = 0; h < 2; h++)
            {
                var s = Hand(h);
                if (!s.tracked) { palmHad[h] = false; continue; }
                Vector3 p = Local(s.palm);
                if (palmHad[h] && dt > 0f)
                {
                    Vector3 v = (p - palmPrev[h]) / dt;
                    bool atFront = Mathf.Abs(p.x) < W + 0.15f && p.z > 0.15f && p.z < 0.5f && p.y > 0.75f && p.y < 1.1f;
                    if (atFront && v.magnitude > 1.2f && Time.time - lastNudge > 0.35f && !tilted)
                    {
                        lastNudge = Time.time;
                        // Push the balls the way you shoved (in table space: x across, -z up the table)
                        Vector2 push = new Vector2(v.x, -v.z) * 0.12f;
                        foreach (var b in balls) if (b.live && !b.onRamp && !b.inScoop) { b.v += push; b.still = 0f; }
                        nudges++;
                        nudgeWindow = 4f;
                        Buzz(h);
                        if (nudges >= 3) { tilted = true; Play(tiltClip, 0.8f); }
                        foreach (var b in balls) if (b.live && b.inScoop) b.scoopT = 2f; // a shove knocks it out of the scoop
                    }
                }
                palmPrev[h] = p;
                palmHad[h] = true;
            }
            nudgeWindow -= dt;
            if (nudgeWindow <= 0f && !tilted) nudges = 0;
        }

        void Buzz(int h)
        {
            if (!Hand(h).isController) return;
            OVRInput.SetControllerVibration(0.5f, 0.5f, h == 0 ? OVRInput.Controller.LTouch : OVRInput.Controller.RTouch);
            Invoke(h == 0 ? nameof(StopL) : nameof(StopR), 0.08f);
        }
        void StopL() => OVRInput.SetControllerVibration(0, 0, OVRInput.Controller.LTouch);
        void StopR() => OVRInput.SetControllerVibration(0, 0, OVRInput.Controller.RTouch);

        protected override void OnRoundStop()
        {
            foreach (var b in balls) { b.live = false; b.t.gameObject.SetActive(false); }
            flipAng[0] = flipAng[1] = FlipRest;
            PoseFlippers();
        }

        /// <summary>
        /// Game over, the table resets: the flippers twitch, the N-E-O-N lights chase, and a ball rolls back under the
        /// apron from the drain to the plunger, ready for the next game.
        /// </summary>
        protected override void ResetTick(float t)
        {
            if (resetBall == null)
            {
                resetBall = VisualKit.Primitive(PrimitiveType.Sphere, table, "ReturnBall", Vector3.zero, Vector3.one * R * 2f,
                    kit.Surface(new Color(0.85f, 0.87f, 0.92f), new Color(0.12f, 0.12f, 0.16f), Env, 1.4f, Color.white)).transform;
            }
            if (t <= 0f) { resetBall.gameObject.SetActive(true); Play(rollClip, 0.5f); }
            // Flippers twitch twice (the machine testing its coils)
            float flap = t < 0.25f ? Mathf.Sin(t / 0.25f * Mathf.PI * 2f) : 0f;
            flipAng[0] = flipAng[1] = Mathf.Lerp(FlipRest, FlipUp, Mathf.Abs(flap));
            PoseFlippers();
            // The lights chase across the letters
            int chase = Mathf.FloorToInt(t * 16f) % 5;
            for (int i = 0; i < 4; i++)
                if (targetViews[i] != null) targetViews[i].GetComponent<MeshRenderer>().sharedMaterial = (i == chase && t < 0.9f) ? litMat : unlitMat;
            // The ball: out of the drain, along under the front of the table, up into the plunger lane
            Vector2 drain = new Vector2(0f, -0.03f), corner = new Vector2((LaneX + W) * 0.5f, -0.03f), plunger = new Vector2((LaneX + W) * 0.5f, R + 0.002f);
            float u = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t / 0.85f));
            Vector2 q = u < 0.75f ? Vector2.Lerp(drain, corner, u / 0.75f) : Vector2.Lerp(corner, plunger, (u - 0.75f) / 0.25f);
            resetBall.localPosition = P(q, R);
            resetBall.localRotation = Quaternion.Euler(0, 0, -u * 1400f);
            if (t >= 1f) { resetBall.gameObject.SetActive(false); flipAng[0] = flipAng[1] = FlipRest; PoseFlippers(); ShowLetters(); }
            if (infoText != null) infoText.text = t < 1f ? "Resetting the table…" : "";
        }

        protected override void ShowScore()
        {
            scoreText.text = score.ToString("N0");
            ballText.text = tilted ? "<color=#FF5050>TILT!</color>" : Time.time < calloutUntil ? $"<color=#FFE45C>{callout}</color>"
                : multiFlash > 0f ? "<color=#FFE45C>MULTIBALL!</color>"
                : $"BALL {Mathf.Clamp(4 - ballsLeft, 1, 3)} OF 3" + (Time.time < ballSaveUntil ? "  <color=#7CFFB2>BALL SAVE</color>" : "");
            multiFlash -= Time.deltaTime;
            infoText.text = nudges == 2 && !tilted ? "<color=#FF8FB1>DANGER: one more shove tilts it</color>" : $"HIGH {HighScore:N0}";
        }

        protected override void ShowAttract()
        {
            base.ShowAttract();
            if (ballText != null) ballText.text = "INSERT COIN";
            ShowLetters();
        }

        /// <summary>Editor stills: multiball on, two letters lit.</summary>
        public void PreviewPlaying()
        {
            lit[0] = lit[1] = true;
            ShowLetters();
            var spots = new[] { new Vector2(-0.05f, 0.5f), new Vector2(0.12f, 0.7f), new Vector2(-0.12f, 0.2f) };
            for (int i = 0; i < 3; i++) { balls[i].live = true; balls[i].p = spots[i]; balls[i].t.gameObject.SetActive(true); Place(balls[i]); }
            flipAng[0] = FlipUp;
            PoseFlippers();
            bumperFlash[1] = 1f;
            scoreText.text = "48,250";
            ballText.text = "<color=#FFE45C>MULTIBALL!</color>";
            infoText.text = "HIGH 61,900";
        }
    }
}
