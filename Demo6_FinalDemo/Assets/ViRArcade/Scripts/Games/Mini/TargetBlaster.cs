using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace ViR.Mini
{
    /// <summary>
    /// TARGET BLASTER: a carnival shooting gallery. Aim the toy blaster in your hand and pull the trigger to
    /// knock down the tin targets: ducks gliding along the bottom rail (1 point), bullseye plates that flip up
    /// on the middle shelf (2) and soda cans racing along the top rail the other way (3). Hit ones ping and
    /// fall back on their hinges; ducks and cans stand up again when they come round. 45 seconds.
    /// The score and clock are lit up in the gallery's header.
    /// </summary>
    public class TargetBlaster : MiniGame
    {
        const float GalleryFront = -0.55f, BackZ = -1.95f, HalfW = 1.3f, TopY = 2.45f;
        const float RailEnd = 1.2f;    // targets ride the rails between -RailEnd and +RailEnd, round the back past that
        const float HoleX = 0.98f;     // the black tunnel holes at each end of the duck and can rails start here

        enum Kind { Duck, Plate, Can }

        class Target
        {
            public Kind kind;
            public Transform hinge;     // rotates to knock the target down (around its base, falling away from you)
            public float x, y, z, radius, centreUp;
            public float angle;         // 0 = standing, -90 = knocked flat
            public float angVel;        // falling: a hinged tin target slaps down and bounces a little
            public bool down = true, wantUp;
            public float upFor;         // plates: how long it stays up
            public int points;
        }

        readonly List<Target> targets = new List<Target>();
        readonly Transform[] blaster = new Transform[2];
        readonly LineRenderer[] beams = new LineRenderer[2];
        readonly float[] beamFade = new float[2];
        Transform spark;
        float sparkT;
        AudioClip pew, ping, clank, miss;
        float plateIn;
        const float DuckSpeed = 0.32f, CanSpeed = 0.55f;
        const float DuckY = 0.98f, PlateY = 1.4f, CanY = 1.86f;
        const float DuckZ = -1.45f, PlateZ = -1.6f, CanZ = -1.75f;

        protected override string HowTo => "Aim your blaster and pull the trigger!\nDucks 1 · plates 2 · cans 3";

        protected override void BuildGame(Transform root)
        {
            Color a = cfg.primaryColor, b = cfg.secondaryColor;
            var dark = kit.Surface(Palette.Deep, Color.black, Env, 0.5f, b);
            var wood = kit.Surface(new Color(0.45f, 0.24f, 0.14f), Color.black, Env, 0.4f, Palette.Warm);
            var red = kit.Surface(new Color(0.78f, 0.1f, 0.14f), new Color(0.12f, 0.01f, 0.02f), Env, 0.4f, Palette.Pink);
            var cream = kit.Surface(new Color(0.96f, 0.9f, 0.78f), new Color(0.08f, 0.07f, 0.05f), Env, 0.4f, Color.white);
            var metal = kit.Surface(new Color(0.55f, 0.56f, 0.6f), Color.black, Env, 1f, Color.white);
            pew = MiniAudio.Make("Pew", 0.16f, t => 0.35f * Mathf.Sin(2 * Mathf.PI * (1400f - 5000f * t) * t) * Mathf.Exp(-t * 18f));
            ping = MiniAudio.Make("Ping", 0.5f, t => (0.3f * Mathf.Sin(2 * Mathf.PI * 1850f * t) + 0.18f * Mathf.Sin(2 * Mathf.PI * 2790f * t)) * Mathf.Exp(-t * 9f));
            clank = MiniAudio.Make("Clank", 0.18f, t => 0.25f * (Mathf.PerlinNoise(t * 3000f, 0.5f) - 0.5f) * Mathf.Exp(-t * 30f) + 0.15f * Mathf.Sin(2 * Mathf.PI * 420f * t) * Mathf.Exp(-t * 25f));
            miss = MiniAudio.Make("Thud", 0.12f, t => 0.25f * Mathf.Sin(2 * Mathf.PI * 140f * t) * Mathf.Exp(-t * 35f));

            // The booth's floating score post goes: the score is lit up in the gallery's header instead
            var post = root.Find("ScorePost");
            if (post != null) post.gameObject.SetActive(false);
            var mq = root.Find("Marquee");
            if (mq != null) mq.localPosition = new Vector3(0, TopY + 0.2f, GalleryFront + 0.02f);

            // ---- The gallery: a striped back wall, wooden side flats, a ledge and a lit header
            float backH = TopY - 0.55f, backC = 0.55f + backH * 0.5f;
            const int stripes = 13;
            for (int i = 0; i < stripes; i++)
            {
                float w = HalfW * 2f / stripes;
                VisualKit.Box(root, "Stripe", new Vector3(-HalfW + w * (i + 0.5f), backC, BackZ), new Vector3(w, backH, 0.04f), i % 2 == 0 ? red : cream);
            }
            VisualKit.Box(root, "BackBase", new Vector3(0, 0.275f, BackZ), new Vector3(HalfW * 2f, 0.55f, 0.04f), wood);
            foreach (float s in new[] { -1f, 1f })
            {
                VisualKit.Box(root, "SideFlat", new Vector3(s * HalfW, TopY * 0.5f, (GalleryFront + BackZ) * 0.5f), new Vector3(0.06f, TopY, GalleryFront - BackZ), wood);
                // Front flats hide where the rails turn round
                VisualKit.Box(root, "FrontFlat", new Vector3(s * (HalfW - 0.09f), (TopY + 0.55f) * 0.5f, GalleryFront), new Vector3(0.2f, TopY - 0.55f, 0.05f), red);
                kit.NeonTube(root, new Vector3(s * (HalfW - 0.19f), 0.6f, GalleryFront + 0.03f), new Vector3(s * (HalfW - 0.19f), TopY - 0.3f, GalleryFront + 0.03f), Palette.Lemon, Env, 0.008f, halo: false);
            }
            // Ledge across the front (the targets stand behind it)
            VisualKit.Box(root, "Ledge", new Vector3(0, 0.36f, GalleryFront), new Vector3(HalfW * 2f, 0.72f, 0.08f), wood);
            VisualKit.Box(root, "LedgeTop", new Vector3(0, 0.735f, GalleryFront + 0.02f), new Vector3(HalfW * 2f + 0.04f, 0.03f, 0.14f), red);
            VisualKit.Box(root, "GalleryFloor", new Vector3(0, 0.01f, (GalleryFront + BackZ) * 0.5f), new Vector3(HalfW * 2f, 0.02f, GalleryFront - BackZ), dark);

            // Header: a painted sign board with light bulbs and the score built in
            var header = VisualKit.Group(root, "Header", new Vector3(0, TopY - 0.15f, GalleryFront));
            VisualKit.Box(header, "Board", Vector3.zero, new Vector3(HalfW * 2f, 0.3f, 0.06f), red);
            VisualKit.Box(header, "Display", new Vector3(0, 0, 0.032f), new Vector3(1.3f, 0.22f, 0.01f), dark);
            kit.NeonFrame(header, new Vector3(0, 0, 0.038f), 1.3f, 0.22f, b, Env, 0.008f);
            ArcadeDecor.MarqueeBulbs(kit, VisualKit.Group(header, "Bulbs", new Vector3(0, 0, 0.035f), Quaternion.Euler(0, 180, 0)), Vector3.zero, HalfW * 2f - 0.04f, 0.28f, Palette.Lemon, Env, 0.1f);
            var scoreLbl = VisualKit.Text(header, "SCORE", new Vector3(0.42f, 0.0f, 0.04f), 0.05f, Palette.Cream, 0.4f, true);
            scoreLbl.transform.localRotation = Quaternion.Euler(0, 180, 0);
            scoreText = VisualKit.Text(header, "", new Vector3(0.12f, 0f, 0.04f), 0.13f, Palette.Lemon, 0.4f, true, a);
            scoreText.transform.localRotation = Quaternion.Euler(0, 180, 0);
            infoText = VisualKit.Text(header, "", new Vector3(-0.35f, 0f, 0.04f), 0.04f, b, 0.56f, false);
            infoText.transform.localRotation = Quaternion.Euler(0, 180, 0);

            // ---- Rails: metal tracks with little chain teeth, one per row
            foreach (var (y, z) in new[] { (DuckY - 0.02f, DuckZ), (CanY - 0.02f, CanZ) })
            {
                VisualKit.Box(root, "Rail", new Vector3(0, y, z), new Vector3(HalfW * 2f - 0.1f, 0.035f, 0.08f), metal);
                VisualKit.Box(root, "RailSkirt", new Vector3(0, y - 0.07f, z + 0.035f), new Vector3(HalfW * 2f - 0.1f, 0.12f, 0.015f), wood);
            }
            VisualKit.Box(root, "Shelf", new Vector3(0, PlateY - 0.02f, PlateZ), new Vector3(HalfW * 2f - 0.1f, 0.035f, 0.16f), wood);
            VisualKit.Box(root, "ShelfSkirt", new Vector3(0, PlateY - 0.09f, PlateZ + 0.075f), new Vector3(HalfW * 2f - 0.1f, 0.12f, 0.015f), red);

            // ---- A painted wave board in front of the duck row (hit ducks flip back and drop out of sight behind it),
            // and a painted fence in front of the cans
            var waveMat = kit.Surface(new Color(0.12f, 0.35f, 0.85f), new Color(0.01f, 0.03f, 0.08f), Env, 0.6f, Palette.Cyan);
            var foamMat = kit.Surface(new Color(0.85f, 0.95f, 1f), Color.black, Env, 0.4f, Color.white);
            VisualKit.Box(root, "WaveBoard", new Vector3(0, DuckY - 0.03f, DuckZ + 0.07f), new Vector3(HalfW * 2f - 0.1f, 0.14f, 0.015f), waveMat);
            for (float x = -HalfW + 0.12f; x < HalfW - 0.08f; x += 0.16f)
            {
                VisualKit.Primitive(PrimitiveType.Sphere, root, "Wave", new Vector3(x, DuckY + 0.04f, DuckZ + 0.07f), new Vector3(0.17f, 0.075f, 0.014f), waveMat);
                VisualKit.Primitive(PrimitiveType.Sphere, root, "Foam", new Vector3(x + 0.03f, DuckY + 0.065f, DuckZ + 0.072f), new Vector3(0.06f, 0.02f, 0.012f), foamMat);
            }
            VisualKit.Box(root, "Fence", new Vector3(0, CanY - 0.05f, CanZ + 0.07f), new Vector3(HalfW * 2f - 0.1f, 0.08f, 0.015f), cream);
            // ---- Painted scenery flats at both ends of the moving rows: targets glide behind them, go round, and come back
            foreach (float s in new[] { -1f, 1f })
            {
                BuildFlat(root, s, DuckY - 0.12f, DuckY + 0.42f, DuckZ, wood, Palette.Lemon, reeds: true);
                BuildFlat(root, s, CanY - 0.12f, CanY + 0.26f, CanZ, wood, Palette.Cyan, reeds: false);
            }
            // ---- Targets
            // ---- Close the gallery in: back corner posts, a roof, and a top header behind the sign
            foreach (float s in new[] { -1f, 1f })
                VisualKit.Box(root, "CornerPost", new Vector3(s * (HalfW - 0.03f), TopY * 0.5f, BackZ + 0.03f), new Vector3(0.12f, TopY, 0.12f), wood);
            VisualKit.Box(root, "Roof", new Vector3(0, TopY + 0.01f, (GalleryFront + BackZ) * 0.5f), new Vector3(HalfW * 2f + 0.06f, 0.04f, GalleryFront - BackZ + 0.04f), wood);
            VisualKit.Box(root, "Valance", new Vector3(0, TopY - 0.35f, BackZ + 0.04f), new Vector3(HalfW * 2f, 0.1f, 0.03f), red);

            for (int i = 0; i < 6; i++) targets.Add(BuildDuck(root, -RailEnd + i * (RailEnd * 2f / 6f), i));
            float[] plateX = { -0.9f, -0.45f, 0f, 0.45f, 0.9f };
            foreach (var x in plateX) targets.Add(BuildPlate(root, x, red, cream, metal));
            for (int i = 0; i < 5; i++) targets.Add(BuildCan(root, RailEnd - i * (RailEnd * 2f / 5f), i, metal));
            foreach (var t in targets) { t.down = t.kind == Kind.Plate; t.angle = t.down ? -90f : 0f; Pose(t); }

            // ---- The toy blasters (one per hand, shown while you're at the booth) and the laser flash
            for (int h = 0; h < 2; h++) blaster[h] = BuildBlaster(root, h == 0 ? a : b);
            var beamMat = kit.Additive(Palette.Lemon, VisualKit.GlowShape.Trail, Env, 2f);
            for (int h = 0; h < 2; h++)
            {
                var lr = new GameObject("Laser").AddComponent<LineRenderer>();
                lr.transform.SetParent(root, false);
                lr.sharedMaterial = beamMat;
                lr.positionCount = 2;
                lr.useWorldSpace = true;
                lr.widthMultiplier = 0.006f;
                lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                lr.enabled = false;
                beams[h] = lr;
            }
            spark = VisualKit.Primitive(PrimitiveType.Sphere, root, "Spark", Vector3.zero, Vector3.one * 0.06f, kit.Neon(Palette.Lemon, Env, 3f)).transform;
            kit.Halo(spark, Vector3.zero, 4f, Palette.Lemon, Env, 0.8f);
            spark.gameObject.SetActive(false);
        }


        /// <summary>A painted plywood flat at one end of a moving row (side = -1 left, +1 right): targets slide behind it
        /// to go round, so they never just vanish. Reeds and cattails for the pond, stripes for the cans.</summary>
        void BuildFlat(Transform root, float side, float y0, float y1, float z, Material wood, Color trim, bool reeds)
        {
            float w = HalfW - RailEnd + 0.16f, cx = side * (HalfW - w * 0.5f), h = y1 - y0;
            var g = VisualKit.Group(root, reeds ? "PondFlat" : "FenceFlat", new Vector3(cx, y0, z + 0.09f));
            VisualKit.Box(g, "Board", new Vector3(0, h * 0.5f, 0), new Vector3(w, h, 0.02f), wood);
            kit.NeonTube(g, new Vector3(-w * 0.5f, h + 0.004f, 0.012f), new Vector3(w * 0.5f, h + 0.004f, 0.012f), trim, Env, 0.006f, halo: false);
            if (reeds)
            {
                var green = kit.Surface(new Color(0.2f, 0.55f, 0.2f), new Color(0.02f, 0.06f, 0.02f), Env, 0.5f, Palette.Mint);
                var brown = kit.Surface(new Color(0.42f, 0.22f, 0.1f), Color.black, Env, 0.4f, Palette.Warm);
                for (int i = 0; i < 6; i++)
                {
                    float x = -w * 0.42f + i * (w * 0.84f / 5f), tall = h * (0.75f + 0.25f * Mathf.Sin(i * 2.3f + side));
                    VisualKit.Box(g, "Reed", new Vector3(x, tall * 0.5f, 0.013f), new Vector3(0.012f, tall, 0.006f), green, Quaternion.Euler(0, 0, (i % 2 == 0 ? 6f : -5f)));
                    if (i % 2 == 1)
                        VisualKit.Primitive(PrimitiveType.Capsule, g, "Cattail", new Vector3(x, tall + 0.02f, 0.014f), new Vector3(0.022f, 0.035f, 0.012f), brown);
                }
                var water = kit.Surface(new Color(0.12f, 0.35f, 0.85f), new Color(0.01f, 0.03f, 0.08f), Env, 0.6f, Palette.Cyan);
                VisualKit.Box(g, "Water", new Vector3(0, 0.06f, 0.016f), new Vector3(w, 0.12f, 0.006f), water);
            }
            else
            {
                var red = kit.Surface(new Color(0.78f, 0.1f, 0.14f), new Color(0.12f, 0.01f, 0.02f), Env, 0.4f, Palette.Pink);
                for (int i = 0; i < 4; i++)
                    VisualKit.Box(g, "Stripe", new Vector3(0, h * (0.15f + i * 0.22f), 0.012f), new Vector3(w, h * 0.1f, 0.004f), red);
                var star = VisualKit.Text(g, "★", new Vector3(0, h * 0.55f, 0.016f), 0.09f, Palette.Lemon, w, true, trim);
                star.transform.localRotation = Quaternion.Euler(0, 180, 0);
            }
        }

        // ---------------------------------------------------------------- target models (tin cut-outs)

        Target BuildDuck(Transform root, float x, int i)
        {
            var hinge = VisualKit.Group(root, "Duck", new Vector3(x, DuckY, DuckZ));
            var yellow = kit.Surface(new Color(1f, 0.82f, 0.15f), new Color(0.15f, 0.1f, 0f), Env, 0.6f, Color.white);
            var orange = kit.Surface(new Color(1f, 0.45f, 0.1f), Color.black, Env, 0.5f, Color.white);
            var ink = kit.Surface(new Color(0.05f, 0.05f, 0.08f), Color.black, Env, 0.2f, Color.white);
            VisualKit.Box(hinge, "Stem", new Vector3(0, 0.04f, 0), new Vector3(0.02f, 0.08f, 0.012f), kit.Surface(new Color(0.5f, 0.5f, 0.55f), Color.black, Env, 0.8f, Color.white));
            // Beak points the way it travels (+X)
            VisualKit.Primitive(PrimitiveType.Sphere, hinge, "Body", new Vector3(0, 0.15f, 0), new Vector3(0.22f, 0.13f, 0.025f), yellow);
            VisualKit.Box(hinge, "Tail", new Vector3(-0.115f, 0.18f, 0), new Vector3(0.05f, 0.04f, 0.022f), yellow, Quaternion.Euler(0, 0, 35));
            VisualKit.Primitive(PrimitiveType.Sphere, hinge, "Head", new Vector3(0.08f, 0.25f, 0), new Vector3(0.1f, 0.1f, 0.026f), yellow);
            VisualKit.Box(hinge, "Beak", new Vector3(0.14f, 0.24f, 0), new Vector3(0.06f, 0.025f, 0.02f), orange);
            VisualKit.Primitive(PrimitiveType.Sphere, hinge, "Eye", new Vector3(0.095f, 0.265f, 0.014f), Vector3.one * 0.018f, ink);
            Bullseye(hinge, new Vector3(-0.01f, 0.15f, 0.014f), 0.075f, kit.Surface(new Color(0.8f, 0.1f, 0.12f), Color.black, Env, 0.4f, Color.white), kit.Surface(Color.white, Color.black, Env, 0.4f, Color.white));
            return new Target { kind = Kind.Duck, hinge = hinge, x = x, y = DuckY, z = DuckZ, radius = 0.11f, centreUp = 0.17f, points = 1 };
        }

        Target BuildPlate(Transform root, float x, Material red, Material cream, Material metal)
        {
            var hinge = VisualKit.Group(root, "Plate", new Vector3(x, PlateY, PlateZ));
            VisualKit.Box(hinge, "Post", new Vector3(0, 0.06f, 0), new Vector3(0.025f, 0.12f, 0.015f), metal);
            Bullseye(hinge, new Vector3(0, 0.2f, 0.008f), 0.19f, red, cream);
            VisualKit.Primitive(PrimitiveType.Cylinder, hinge, "Back", new Vector3(0, 0.2f, 0), new Vector3(0.2f, 0.006f, 0.2f), metal, Quaternion.Euler(90, 0, 0));
            return new Target { kind = Kind.Plate, hinge = hinge, x = x, y = PlateY, z = PlateZ, radius = 0.1f, centreUp = 0.2f, points = 2 };
        }

        Target BuildCan(Transform root, float x, int i, Material metal)
        {
            var hinge = VisualKit.Group(root, "Can", new Vector3(x, CanY, CanZ));
            Color[] labels = { new Color(0.85f, 0.1f, 0.15f), new Color(0.1f, 0.45f, 0.9f), new Color(0.1f, 0.7f, 0.35f), new Color(0.95f, 0.55f, 0.1f), new Color(0.6f, 0.2f, 0.8f) };
            var label = kit.Surface(labels[i % labels.Length], labels[i % labels.Length] * 0.15f, Env, 0.6f, Color.white);
            VisualKit.Primitive(PrimitiveType.Cylinder, hinge, "Can", new Vector3(0, 0.065f, 0), new Vector3(0.075f, 0.065f, 0.075f), metal);
            VisualKit.Primitive(PrimitiveType.Cylinder, hinge, "Label", new Vector3(0, 0.06f, 0), new Vector3(0.078f, 0.04f, 0.078f), label);
            VisualKit.Primitive(PrimitiveType.Sphere, hinge, "Star", new Vector3(0, 0.06f, 0.04f), new Vector3(0.03f, 0.03f, 0.005f), kit.Surface(Color.white, Color.white * 0.3f, Env, 0.4f, Color.white));
            return new Target { kind = Kind.Can, hinge = hinge, x = x, y = CanY, z = CanZ, radius = 0.06f, centreUp = 0.065f, points = 3 };
        }

        void Bullseye(Transform parent, Vector3 at, float d, Material red, Material white)
        {
            for (int k = 0; k < 4; k++)
            {
                float s = d * (1f - k * 0.24f);
                VisualKit.Primitive(PrimitiveType.Cylinder, parent, "Ring", at + new Vector3(0, 0, k * 0.0015f), new Vector3(s, 0.002f, s), k % 2 == 0 ? red : white, Quaternion.Euler(90, 0, 0));
            }
        }

        Transform BuildBlaster(Transform root, Color col)
        {
            var g = VisualKit.Group(root, "Blaster");
            var body = kit.Surface(new Color(0.15f, 0.12f, 0.25f), Color.black, Env, 0.8f, col);
            var trim = kit.Neon(col, Env, 1.4f);
            VisualKit.Box(g, "Body", new Vector3(0, 0.0f, 0.02f), new Vector3(0.045f, 0.06f, 0.14f), body);
            VisualKit.Primitive(PrimitiveType.Cylinder, g, "Barrel", new Vector3(0, 0.01f, 0.13f), new Vector3(0.028f, 0.05f, 0.028f), body, Quaternion.Euler(90, 0, 0));
            VisualKit.Primitive(PrimitiveType.Cylinder, g, "Muzzle", new Vector3(0, 0.01f, 0.18f), new Vector3(0.034f, 0.006f, 0.034f), trim, Quaternion.Euler(90, 0, 0));
            VisualKit.Box(g, "Grip", new Vector3(0, -0.06f, -0.03f), new Vector3(0.035f, 0.08f, 0.04f), body, Quaternion.Euler(-15, 0, 0));
            VisualKit.Box(g, "Stripe", new Vector3(0, 0.031f, 0.02f), new Vector3(0.012f, 0.004f, 0.12f), trim);
            g.gameObject.SetActive(false);
            return g;
        }

        // ---------------------------------------------------------------- round

        protected override void OnRoundStart()
        {
            plateIn = 0.4f;
            foreach (var t in targets) if (t.kind != Kind.Plate) t.wantUp = true;
        }

        protected override void OnRoundTick(float dt)
        {
            float progress = 1f - timeLeft / Duration;
            Run(dt, progress);
            for (int h = 0; h < 2; h++)
            {
                if (!TriggerDown(h) || HandTracking.Instance == null) continue;
                if (!HandTracking.Instance.TryGetPointer((HandSide)h, out var ray)) continue;
                Shoot(h, ray);
            }
        }

        /// <summary>The gallery runs: rails glide, plates pop up, knocked targets fall and come back.</summary>
        void Run(float dt, float progress)
        {
            plateIn -= dt;
            if (plateIn <= 0f)
            {
                var downPlates = targets.FindAll(t => t.kind == Kind.Plate && t.down && !t.wantUp);
                if (downPlates.Count > 0)
                {
                    var p = downPlates[Random.Range(0, downPlates.Count)];
                    p.wantUp = true;
                    p.upFor = Mathf.Lerp(2.4f, 1.3f, progress);
                }
                plateIn = Mathf.Lerp(1.0f, 0.5f, progress);
            }
            float speedUp = 1f + progress * 0.6f;
            foreach (var t in targets)
            {
                if (t.kind == Kind.Duck || t.kind == Kind.Can)
                {
                    float v = (t.kind == Kind.Duck ? DuckSpeed : -CanSpeed) * speedUp;
                    t.x += v * dt;
                    // Round the end of the rail (out of sight behind the flats): stand back up
                    if (t.x > RailEnd) { t.x -= RailEnd * 2f; t.wantUp = true; }
                    else if (t.x < -RailEnd) { t.x += RailEnd * 2f; t.wantUp = true; }
                }
                else if (!t.down)
                {
                    t.upFor -= dt;
                    if (t.upFor <= 0f) t.wantUp = false;
                }
                Swing(t, dt);
                Pose(t);
            }
        }

        /// <summary>
        /// The hinge: knocked, a target slaps back flat (gravity: slow to start, fast at the end) and bounces
        /// once off its stop; standing back up is a steady push from the conveyor's cam.
        /// </summary>
        void Swing(Target t, float dt)
        {
            if (t.wantUp)
            {
                t.angVel = 0f;
                t.angle = Mathf.MoveTowards(t.angle, 0f, 300f * dt);
            }
            else
            {
                // falls like a hinged plate: torque grows as it tips
                t.angVel -= (300f + 2400f * Mathf.Sin(Mathf.Clamp(-t.angle, 2f, 90f) * Mathf.Deg2Rad)) * dt;
                t.angle += t.angVel * dt;
                if (t.angle < -90f) { t.angle = -90f; t.angVel = -t.angVel * 0.3f; if (t.angVel < 40f) t.angVel = 0f; }
            }
            t.down = t.angle < -60f;
        }

        void Pose(Target t)
        {
            // Lying flat, a duck or a can sinks behind the board in front of its rail (out of sight, like the real thing)
            float sink = t.kind == Kind.Plate ? 0f : Mathf.Clamp01(-t.angle / 90f) * (t.kind == Kind.Duck ? 0.085f : 0.06f);
            t.hinge.localPosition = new Vector3(t.x, t.y - sink, t.z);
            t.hinge.localRotation = Quaternion.Euler(t.angle, 0, 0); // negative: falls back, away from you
            // Fully inside a hole: hide it while it goes round the back
            bool seen = t.kind == Kind.Plate || Mathf.Abs(t.x) < HoleX + 0.15f;
            if (t.hinge.gameObject.activeSelf != seen) t.hinge.gameObject.SetActive(seen);
        }

        void Shoot(int h, Ray ray)
        {
            Play(pew, 0.35f);
            Vector3 o = Local(ray.origin), d = transform.InverseTransformDirection(ray.direction).normalized;
            float bestT = 8f; Target best = null;
            foreach (var t in targets)
            {
                if (t.down || !t.wantUp || t.angle < -20f || !t.hinge.gameObject.activeSelf) continue;
                if (t.kind != Kind.Plate && Mathf.Abs(t.x) > HoleX - 0.04f) continue; // in the dark: out of reach
                Vector3 c = new Vector3(t.x, t.y + t.centreUp, t.z);
                float along = Vector3.Dot(c - o, d);
                if (along <= 0) continue;
                float miss2 = (o + d * along - c).sqrMagnitude;
                float r = t.radius + 0.025f; // a little forgiveness
                if (miss2 < r * r && along < bestT) { bestT = along; best = t; }
            }
            Vector3 end = o + d * (best != null ? bestT : Mathf.Max(0.5f, (BackZ - o.z) / Mathf.Min(-0.05f, d.z)));
            var lr = beams[h];
            lr.SetPosition(0, blaster[h].gameObject.activeSelf ? blaster[h].TransformPoint(new Vector3(0, 0.01f, 0.19f)) : ray.origin);
            lr.SetPosition(1, World(end));
            lr.enabled = true;
            beamFade[h] = 0.06f;
            Rumble(h, best != null ? 0.7f : 0.3f);
            if (best != null)
            {
                score += best.points;
                best.wantUp = false;
                best.angVel = -60f;   // the hit knocks it back
                Play(ping, 0.7f);
                Play(clank, 0.4f);
                spark.localPosition = end;
                spark.gameObject.SetActive(true);
                sparkT = 0.15f;
            }
            else Play(miss, 0.25f);
        }

        void Rumble(int h, float amp)
        {
            if (!Hand(h).isController) return;
            OVRInput.SetControllerVibration(0.5f, amp, h == 0 ? OVRInput.Controller.LTouch : OVRInput.Controller.RTouch);
            rumbleOff[h] = Time.time + 0.06f;
        }
        readonly float[] rumbleOff = new float[2];

        protected override float ResetSeconds => 4f;

        /// <summary>After the round the conveyors keep turning: knocked ducks and cans ride round behind the flats and come back standing.</summary>
        protected override void ResetTick(float t01)
        {
            float dt = Time.deltaTime;
            foreach (var t in targets)
            {
                if (t.kind != Kind.Plate)
                {
                    t.x += (t.kind == Kind.Duck ? DuckSpeed : -CanSpeed) * 1.6f * dt;
                    if (t.x > RailEnd) { t.x -= RailEnd * 2f; t.wantUp = true; }
                    else if (t.x < -RailEnd) { t.x += RailEnd * 2f; t.wantUp = true; }
                    // the last stragglers: the reset bar lifts them as it passes
                    if (t01 > 0.75f) t.wantUp = true;
                }
                else t.wantUp = false;
                Swing(t, dt);
                Pose(t);
            }
        }

        protected override void OnRoundStop()
        {
            foreach (var t in targets) if (t.kind == Kind.Plate) t.wantUp = false;
            foreach (var b in beams) b.enabled = false;
        }

        /// <summary>The blasters ride in your hands while you're at the booth; flashes fade; the rails keep running.</summary>
        protected override void LateUpdate()
        {
            base.LateUpdate();
            float dt = Time.deltaTime;
            bool here = ctx != null;
            for (int h = 0; h < 2; h++)
            {
                Ray r = default;
                bool show = here && Hand(h).isController && HandTracking.Instance != null && HandTracking.Instance.TryGetPointer((HandSide)h, out r);
                if (show)
                {
                    blaster[h].position = r.origin;
                    blaster[h].rotation = Quaternion.LookRotation(r.direction, transform.up);
                }
                if (blaster[h].gameObject.activeSelf != show) blaster[h].gameObject.SetActive(show);
                if (beamFade[h] > 0) { beamFade[h] -= dt; if (beamFade[h] <= 0) beams[h].enabled = false; }
                if (rumbleOff[h] > 0 && Time.time > rumbleOff[h])
                {
                    rumbleOff[h] = 0;
                    OVRInput.SetControllerVibration(0, 0, h == 0 ? OVRInput.Controller.LTouch : OVRInput.Controller.RTouch);
                }
            }
            if (sparkT > 0f)
            {
                sparkT -= dt;
                spark.localScale = Vector3.one * (0.06f + (0.15f - sparkT) * 0.6f);
                if (sparkT <= 0f) spark.gameObject.SetActive(false);
            }
            // Between rounds (and between players) the gallery keeps running, with everything standing
            if (!playing) Run(dt, 0f);
        }

        protected override void AttractTick(float dt) { }

        protected override void ShowAttract()
        {
            base.ShowAttract();
            if (targets.Count == 0) return;
            if (!Resetting) foreach (var t in targets) t.wantUp = t.kind != Kind.Plate;
        }

        protected override void ShowScore()
        {
            scoreText.text = score.ToString();
            infoText.text = $"TIME {Mathf.CeilToInt(timeLeft)}\n<size=80%>HIGH {HighScore}</size>";
        }

        /// <summary>Editor stills: mid-game, two plates up and a duck just hit.</summary>
        public void PreviewPlaying()
        {
            foreach (var t in targets)
            {
                t.wantUp = t.kind != Kind.Plate;
                t.angle = t.wantUp ? 0f : -90f;
            }
            var plates = targets.FindAll(t => t.kind == Kind.Plate);
            plates[1].wantUp = plates[3].wantUp = true;
            plates[1].angle = plates[3].angle = 0f;
            var ducks = targets.FindAll(t => t.kind == Kind.Duck);
            ducks[2].wantUp = false; ducks[2].angle = -55f; Pose(ducks[2]);
            foreach (var t in targets) { t.down = t.angle < -60f; Pose(t); }
            scoreText.text = "27";
            infoText.text = "TIME 31\n<size=80%>HIGH 64</size>";
        }
    }
}
