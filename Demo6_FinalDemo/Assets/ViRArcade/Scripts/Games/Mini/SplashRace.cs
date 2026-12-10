using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace ViR.Mini
{
    /// <summary>
    /// SPLASH RACE: a carnival water-gun race. Hold the trigger to squirt; the jet arcs (it drops, so aim a little
    /// high). Keep your water on your lane's bullseye as it slides along its rail, and the water you land is piped into
    /// your tall glass tube beside the board: you watch it rise, bubble and slosh. The first full tube launches its
    /// rocket and wins. Solo, you race a computer turret on the other lane; with a friend, you each take a lane
    /// (their jet and tube come over the link). 60 seconds: if nobody's full, the fuller tube wins.
    /// </summary>
    public class SplashRace : VersusGame
    {
        static readonly float[] LaneX = { -0.48f, 0.48f };
        static readonly float[] TubeX = { -0.98f, 0.98f };
        const float BoardZ = -1.4f, TargetY = 1.3f, Swing = 0.24f, Lift = 0.15f, HitR = 0.11f;
        const float RailY = TargetY - Lift - 0.15f;   // the rail the target's carriage runs along, under its lowest point
        const float Speed = 6.2f, Grav = 4f, FillPerHit = 0.0013f;
        const float TubeBottom = 0.62f, TubeH = 1.05f, TubeR = 0.075f, TubeZ = BoardZ + 0.16f;
        const int Bubbles = 7;

        class Drop { public Transform t; public Vector3 p, v; public bool live, spray; public float age; }

        protected override byte Channel => 9;
        protected override float Duration => 60f;
        protected override string HowTo => "Hold the trigger to squirt your bullseye.\nFill your tube first!";
        protected override string[] HowToSteps => new[]
        {
            "Point a hand (or controller) at your bullseye and hold the trigger to squirt",
            "Every drop that lands on the bullseye fills your tube",
            "The target darts about (side to side, up and down, and it stops dead): keep your stream on it",
            "Fill your tube to the top first and your rocket blasts off!",
        };
        protected override Vector3[] StartPosts => new[] { new Vector3(-0.78f, 0f, 0.45f), new Vector3(0.78f, 0f, 0.45f) };
        protected override bool UsesPlayerCount => true;   // 1 PLAYER (vs the CPU) / 2 PLAYER (vs your friend)
        protected override Vector3[] SeatSpots => StandSpots;
        protected override bool OwnSeatCircles => true;

        // Where each player stands: a circle in front of their own lane, by their START post
        static readonly Vector3[] StandSpots = { new Vector3(-0.68f, 0f, 0.9f), new Vector3(0.68f, 0f, 0.9f) };

        readonly Transform[] sliders = new Transform[2], posts = new Transform[2];
        readonly Transform[] targets = new Transform[2], water = new Transform[2], surface = new Transform[2], rockets = new Transform[2], flames = new Transform[2], turrets = new Transform[2];
        readonly Transform[][] bubbles = { new Transform[Bubbles], new Transform[Bubbles] };
        readonly LineRenderer[] pour = new LineRenderer[2];
        readonly TextMeshPro[] laneText = new TextMeshPro[2];
        readonly float[] fill = new float[2], shown = new float[2], targetPhase = new float[2], launchT = { -1f, -1f }, slosh = new float[2], pouring = new float[2];
        readonly List<Drop> drops = new List<Drop>();
        readonly Transform[] guns = new Transform[2];
        LineRenderer myJet, rivalJet;
        Vector3 rivalHit;
        bool rivalShooting;
        float cpuAim, cpuWobble, emitAcc, splashCool;
        int Me => Seat;
        int Other => 1 - Seat;
        readonly Transform[] wetSpots = new Transform[2];
        readonly float[] wetT = new float[2];
        AudioSource squirtSrc;
        AudioClip squirt, slurp, blast;
        int winner = -1;
        Material waterMat;

        // ---------------------------------------------------------------- build

        protected override void BuildGame(Transform root)
        {
            Color a = cfg.primaryColor, b = cfg.secondaryColor;
            var post = root.Find("ScorePost");
            if (post != null) post.gameObject.SetActive(false);
            var mq = root.Find("Marquee");
            if (mq != null) mq.localPosition = new Vector3(0, 3.15f, BoardZ + 0.05f);
            squirt = MiniAudio.Make("Squirt", 0.5f, t => 0.18f * (Mathf.PerlinNoise(t * 3500f, 0.1f) - 0.5f) * (0.7f + 0.3f * Mathf.Sin(2 * Mathf.PI * 9f * t)));
            slurp = MiniAudio.Make("Plip", 0.12f, t => 0.25f * Mathf.Sin(2 * Mathf.PI * (500f + 1400f * t) * t) * Mathf.Exp(-t * 30f));
            blast = MiniAudio.Make("Blast", 2.2f, t => 0.4f * (Mathf.PerlinNoise(t * 900f, 0.3f) - 0.5f) * Mathf.Clamp01(t * 8f) * Mathf.Exp(-t * 1.2f));
            squirtSrc = root.gameObject.AddComponent<AudioSource>();
            squirtSrc.clip = squirt; squirtSrc.loop = true; squirtSrc.playOnAwake = false; squirtSrc.spatialBlend = 0.6f; squirtSrc.volume = 0f;

            var board = kit.Surface(new Color(0.12f, 0.32f, 0.52f), new Color(0.01f, 0.04f, 0.08f), Env, 0.6f, Palette.Cyan);
            var dark = kit.Surface(Palette.Deep, Color.black, Env, 0.5f, b);
            var white = kit.Surface(Color.white, Color.black, Env, 0.4f, Color.white);
            var chrome = kit.Surface(new Color(0.8f, 0.82f, 0.88f), new Color(0.1f, 0.1f, 0.14f), Env, 1.3f, Color.white);
            var glass = kit.Glass(Palette.WithAlpha(new Color(0.8f, 0.95f, 1f), 0.1f), Palette.White, Env, 0.9f);
            waterMat = kit.Glass(Palette.WithAlpha(new Color(0.25f, 0.6f, 1f), 0.62f), new Color(0.75f, 0.95f, 1f), Env, 1.4f);
            var foam = kit.Glass(Palette.WithAlpha(new Color(0.85f, 0.97f, 1f), 0.8f), Palette.White, Env, 1.2f);

            // The backboard, with waves along the bottom
            VisualKit.Box(root, "Board", new Vector3(0, 1.45f, BoardZ - 0.03f), new Vector3(2.4f, 2.9f, 0.05f), board);
            for (int i = 0; i < 6; i++)
            {
                Vector3 prev = default;
                for (int j = 0; j <= 12; j++)
                {
                    float x = -1.15f + j * 2.3f / 12f;
                    var p = new Vector3(x, 0.3f + i * 0.07f + Mathf.Sin(x * 7f + i) * 0.02f, BoardZ);
                    if (j > 0) kit.NeonTube(root, prev, p, i % 2 == 0 ? Palette.Cyan : Palette.Blue, Env, 0.005f, halo: false);
                    prev = p;
                }
            }
            VisualKit.Box(root, "Floor", new Vector3(0, 0.01f, (BoardZ + 0.35f) * 0.5f), new Vector3(2.4f, 0.02f, 0.35f - BoardZ), dark);
            foreach (float s in new[] { -1f, 1f })
            {
                VisualKit.Box(root, "Wing", new Vector3(s * 1.2f, 0.9f, (BoardZ + 0.35f) * 0.5f), new Vector3(0.05f, 1.8f, 0.35f - BoardZ), dark);
                kit.NeonTube(root, new Vector3(s * 1.2f, 1.8f, 0.35f), new Vector3(s * 1.2f, 1.8f, BoardZ), Palette.Cyan, Env, 0.008f, halo: false);
                kit.NeonTube(root, new Vector3(s * 1.2f, 0.02f, 0.35f), new Vector3(s * 1.2f, 1.8f, 0.35f), Palette.Cyan, Env, 0.008f, halo: false);
            }
            // The race clock up top, between the lanes
            var mid = VisualKit.Group(root, "Scoreboard", new Vector3(0, 2.05f, BoardZ + 0.01f));
            VisualKit.Box(mid, "Panel", Vector3.zero, new Vector3(0.44f, 0.4f, 0.03f), dark);
            kit.NeonFrame(mid, new Vector3(0, 0, 0.02f), 0.44f, 0.4f, Palette.Lemon, Env, 0.006f);
            scoreText = Fit(Label(mid, new Vector3(0, 0.08f, 0.025f), 0.1f, Palette.White), 0.4f, 0.16f);
            infoText = Fit(Label(mid, new Vector3(0, -0.1f, 0.025f), 0.032f, Palette.Cream), 0.4f, 0.16f);

            for (int lane = 0; lane < 2; lane++)
            {
                Color col = lane == 0 ? a : b;
                float x = LaneX[lane], tx = TubeX[lane];

                // A chrome rail the bullseye slides along (a real target, not a picture of one)
                // The carriage runs along the rail (side to side) and its telescoping post pumps up and down
                kit.NeonTube(root, new Vector3(x - Swing - 0.16f, RailY, BoardZ + 0.04f), new Vector3(x + Swing + 0.16f, RailY, BoardZ + 0.04f), Palette.White, Env, 0.012f, halo: false);
                foreach (float e in new[] { -1f, 1f })
                    VisualKit.Box(root, "RailEnd", new Vector3(x + e * (Swing + 0.17f), RailY, BoardZ + 0.02f), new Vector3(0.03f, 0.06f, 0.05f), chrome);
                var t = VisualKit.Group(root, "Target", new Vector3(x, TargetY, BoardZ + 0.06f));
                sliders[lane] = VisualKit.Box(t, "Slider", new Vector3(0, RailY - TargetY, -0.01f), new Vector3(0.06f, 0.04f, 0.05f), chrome).transform;
                posts[lane] = VisualKit.Box(t, "Post", new Vector3(0, (RailY - TargetY) * 0.5f, -0.01f), new Vector3(0.015f, TargetY - RailY, 0.015f), chrome).transform;
                VisualKit.Primitive(PrimitiveType.Cylinder, t, "Plate", new Vector3(0, 0, -0.012f), new Vector3(HitR * 2.15f, 0.012f, HitR * 2.15f), white, Quaternion.Euler(90, 0, 0));
                for (int k = 0; k < 4; k++)
                {
                    float d = HitR * 2f * (1f - k * 0.23f);
                    VisualKit.Primitive(PrimitiveType.Cylinder, t, "Ring", new Vector3(0, 0, k * 0.003f), new Vector3(d, 0.003f, d), k % 2 == 0 ? kit.Neon(col, Env, 1.3f) : white, Quaternion.Euler(90, 0, 0));
                }
                wetSpots[lane] = VisualKit.Primitive(PrimitiveType.Cylinder, t, "Wet", new Vector3(0, 0, 0.014f), new Vector3(0.1f, 0.002f, 0.1f), waterMat, Quaternion.Euler(90, 0, 0)).transform;
                wetSpots[lane].gameObject.SetActive(false);
                targets[lane] = t;

                // The tall glass tube on its stand, filling with real-looking water
                VisualKit.Box(root, "TubeStand", new Vector3(tx, TubeBottom * 0.5f, TubeZ), new Vector3(0.22f, TubeBottom, 0.22f), dark);
                kit.NeonTube(root, new Vector3(tx - 0.11f, TubeBottom, TubeZ + 0.111f), new Vector3(tx + 0.11f, TubeBottom, TubeZ + 0.111f), col, Env, 0.008f, halo: false);
                VisualKit.Primitive(PrimitiveType.Cylinder, root, "Base", new Vector3(tx, TubeBottom + 0.02f, TubeZ), new Vector3(TubeR * 2.5f, 0.02f, TubeR * 2.5f), chrome);
                VisualKit.Primitive(PrimitiveType.Cylinder, root, "Cap", new Vector3(tx, TubeBottom + TubeH + 0.02f, TubeZ), new Vector3(TubeR * 2.5f, 0.02f, TubeR * 2.5f), chrome);
                VisualKit.Primitive(PrimitiveType.Cylinder, root, "Glass", new Vector3(tx, TubeBottom + 0.04f + TubeH * 0.5f, TubeZ), new Vector3(TubeR * 2f, TubeH * 0.5f, TubeR * 2f), glass);
                kit.Ring(root, "RimTop", new Vector3(tx, TubeBottom + TubeH + 0.035f, TubeZ), TubeR * 1.2f, col, Env, 0.006f);
                kit.Ring(root, "RimBottom", new Vector3(tx, TubeBottom + 0.045f, TubeZ), TubeR * 1.2f, col, Env, 0.006f);
                for (int q = 1; q <= 4; q++)
                {
                    float y = TubeBottom + 0.04f + TubeH * q * 0.25f;
                    VisualKit.Box(root, "Tick", new Vector3(tx, y, TubeZ + TubeR + 0.002f), new Vector3(q == 4 ? 0.06f : 0.035f, 0.005f, 0.002f), white);
                    // printed just under its tick, in front of the glass and its caps (so nothing hides it)
                    var lbl = VisualKit.Text(root, q == 4 ? "FULL" : $"{q * 25}%", new Vector3(tx, y - 0.026f, TubeZ + 0.105f), 0.024f, Palette.White, 0.12f, true, Palette.Deep);
                    lbl.transform.localRotation = Quaternion.Euler(0, 180, 0);
                }
                water[lane] = VisualKit.Primitive(PrimitiveType.Cylinder, root, "Water", new Vector3(tx, TubeBottom + 0.04f, TubeZ), new Vector3(TubeR * 1.86f, 0.001f, TubeR * 1.86f), waterMat).transform;
                surface[lane] = VisualKit.Primitive(PrimitiveType.Cylinder, root, "Surface", new Vector3(tx, TubeBottom + 0.04f, TubeZ), new Vector3(TubeR * 1.84f, 0.004f, TubeR * 1.84f), foam).transform;
                for (int k = 0; k < Bubbles; k++)
                {
                    bubbles[lane][k] = VisualKit.Primitive(PrimitiveType.Sphere, root, "Bubble", Vector3.zero, Vector3.one * 0.012f, foam).transform;
                    bubbles[lane][k].gameObject.SetActive(false);
                }
                // The pipe from the board into the top of the tube, and the water pouring out of it
                Vector3 spout = new Vector3(tx, TubeBottom + TubeH + 0.13f, TubeZ);
                Vector3 bend = new Vector3(tx, spout.y, BoardZ + 0.01f);
                kit.NeonTube(root, bend, spout, new Color(0.75f, 0.78f, 0.85f), Env, 0.022f, halo: false);
                VisualKit.Primitive(PrimitiveType.Cylinder, root, "Spout", spout + new Vector3(0, -0.03f, 0), new Vector3(0.03f, 0.03f, 0.03f), chrome);
                var lr = new GameObject("Pour").AddComponent<LineRenderer>();
                lr.transform.SetParent(root, false);
                lr.useWorldSpace = false;
                lr.positionCount = 2;
                lr.widthMultiplier = 0.014f;
                lr.sharedMaterial = kit.Additive(new Color(0.55f, 0.8f, 1f), VisualKit.GlowShape.Strip, Env, 0.9f);
                lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                lr.enabled = false;
                pour[lane] = lr;

                rockets[lane] = BuildRocket(root, RocketRest(lane), col, lane);
                laneText[lane] = Fit(Label(root, new Vector3(tx, TubeBottom - 0.12f, TubeZ + 0.112f), 0.045f, col), 0.2f, 0.07f);
                turrets[lane] = BuildTurret(root, lane, col, chrome, dark);
            }

            // The water: drops from your gun, the jets, splashes
            var dropMat = kit.Glass(Palette.WithAlpha(new Color(0.55f, 0.85f, 1f), 0.75f), Palette.White, Env, 1.3f);
            for (int i = 0; i < 90; i++)
            {
                var t = VisualKit.Primitive(PrimitiveType.Sphere, root, "Drop", Vector3.zero, Vector3.one * 0.016f, dropMat).transform;
                t.gameObject.SetActive(false);
                drops.Add(new Drop { t = t });
            }
            myJet = Jet(root, "Jet");
            rivalJet = Jet(root, "RivalJet");
            for (int h = 0; h < 2; h++) guns[h] = BuildGun(root, h == 0 ? a : b);
            BuildStandSpots(root, a, b);
            ResetRace();
        }

        /// <summary>The two standing circles (P1 / P2, in front of their lanes).</summary>
        void BuildStandSpots(Transform root, Color a, Color b)
        {
            for (int i = 0; i < 2; i++)
            {
                Color col = i == 0 ? a : b;
                Vector3 c = StandSpots[i];
                kit.Ring(root, "StandRing" + (i + 1), c + Vector3.up * 0.016f, 0.22f, col, Env, 0.012f);
                var lbl = VisualKit.Text(root, i == 0 ? "P1" : "P2", c + new Vector3(0, 0.018f, 0.06f), 0.12f, col, 0.3f, true, col);
                lbl.transform.localRotation = Quaternion.Euler(90, 180, 0); // flat on the floor, reads from where you stand
                var hint = VisualKit.Text(root, "STAND HERE", c + new Vector3(0, 0.018f, -0.1f), 0.035f, Palette.White, 0.4f, true);
                hint.transform.localRotation = Quaternion.Euler(90, 180, 0);
            }
        }

        LineRenderer Jet(Transform root, string name)
        {
            var lr = new GameObject(name).AddComponent<LineRenderer>();
            lr.transform.SetParent(root, false);
            lr.useWorldSpace = false;
            lr.positionCount = 18;
            lr.widthCurve = new AnimationCurve(new Keyframe(0, 0.012f), new Keyframe(0.7f, 0.016f), new Keyframe(1f, 0.006f));
            lr.sharedMaterial = kit.Additive(new Color(0.55f, 0.82f, 1f), VisualKit.GlowShape.Strip, Env, 0.85f);
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            lr.enabled = false;
            return lr;
        }

        TextMeshPro Label(Transform parent, Vector3 pos, float h, Color c)
        {
            var t = VisualKit.Text(parent, "", pos, h, c, 0.6f, true, Palette.Deep);
            t.transform.localRotation = Quaternion.Euler(0, 180, 0);
            return t;
        }

        /// <summary>Keeps a sign's words inside it: the text shrinks to fit its box instead of spilling out.</summary>
        static TextMeshPro Fit(TextMeshPro t, float w, float h)
        {
            t.rectTransform.sizeDelta = new Vector2(w, h);
            t.enableAutoSizing = true;
            t.fontSizeMax = t.fontSize;
            t.fontSizeMin = t.fontSize * 0.25f;
            t.overflowMode = TextOverflowModes.Truncate;
            return t;
        }

        static Vector3 RocketRest(int lane) => new Vector3(TubeX[lane], TubeBottom + TubeH + 0.2f, TubeZ);

        Transform BuildRocket(Transform root, Vector3 at, Color col, int lane)
        {
            var g = VisualKit.Group(root, "Rocket", at);
            var hull = kit.Surface(new Color(0.92f, 0.92f, 0.96f), new Color(0.1f, 0.1f, 0.12f), Env, 1f, col);
            VisualKit.Primitive(PrimitiveType.Cylinder, g, "Hull", new Vector3(0, 0.12f, 0), new Vector3(0.09f, 0.1f, 0.09f), hull);
            VisualKit.MeshObject(g, "Nose", MeshFactory.Cone(1f, 1f), kit.Neon(col, Env, 1.3f), new Vector3(0, 0.3f, 0), Quaternion.identity, new Vector3(0.045f, 0.08f, 0.045f)); // apex up, base on the hull's top (0.22)
            foreach (float s in new[] { -1f, 1f })
                VisualKit.Box(g, "Fin", new Vector3(s * 0.055f, 0.05f, 0), new Vector3(0.035f, 0.07f, 0.01f), kit.Neon(col, Env, 1f));
            VisualKit.Primitive(PrimitiveType.Sphere, g, "Window", new Vector3(0, 0.16f, 0.044f), Vector3.one * 0.032f, kit.Neon(Palette.Cyan, Env, 1.5f));
            var flame = VisualKit.MeshObject(g, "Flame", MeshFactory.Cone(1f, 1f), kit.Additive(Palette.Warm, VisualKit.GlowShape.Beam, Env, 2f), new Vector3(0, 0.02f, 0), Quaternion.identity, new Vector3(0.05f, 0.25f, 0.05f)).transform;
            flame.gameObject.SetActive(false);
            flames[lane] = flame;
            return g;
        }

        Transform BuildGun(Transform root, Color col)
        {
            var g = VisualKit.Group(root, "WaterGun");
            var body = kit.Surface(new Color(0.15f, 0.65f, 0.95f), new Color(0.02f, 0.08f, 0.12f), Env, 0.9f, col);
            VisualKit.Box(g, "Body", new Vector3(0, 0, 0.03f), new Vector3(0.05f, 0.06f, 0.16f), body);
            VisualKit.Primitive(PrimitiveType.Cylinder, g, "Nozzle", new Vector3(0, 0.01f, 0.14f), new Vector3(0.02f, 0.04f, 0.02f), kit.Neon(col, Env, 1.4f), Quaternion.Euler(90, 0, 0));
            VisualKit.Primitive(PrimitiveType.Sphere, g, "Tank", new Vector3(0, 0.06f, 0.0f), new Vector3(0.07f, 0.06f, 0.09f), waterMat);
            VisualKit.Box(g, "Grip", new Vector3(0, -0.06f, -0.03f), new Vector3(0.035f, 0.08f, 0.04f), body, Quaternion.Euler(-15, 0, 0));
            g.gameObject.SetActive(false);
            return g;
        }

        static Vector3 TurretMuzzle(int lane) => new Vector3(LaneX[lane] * 0.75f, 1.18f, 0.1f);

        /// <summary>The computer's water cannon: a gun on a pole at the front of its lane (only when there's no friend).</summary>
        Transform BuildTurret(Transform root, int lane, Color col, Material chrome, Material dark)
        {
            Vector3 m = TurretMuzzle(lane);
            var g = VisualKit.Group(root, "Turret", new Vector3(m.x, 0, m.z + 0.12f));
            VisualKit.Box(g, "Pole", new Vector3(0, 0.55f, 0), new Vector3(0.04f, 1.1f, 0.04f), chrome);
            VisualKit.Box(g, "Foot", new Vector3(0, 0.02f, 0), new Vector3(0.24f, 0.04f, 0.24f), dark);
            // A swivel yoke on the pole, holding a big water blaster (its barrel points along -Z, at the target)
            VisualKit.Box(g, "Arm", new Vector3(0, 1.1f, -0.06f), new Vector3(0.03f, 0.02f, 0.15f), chrome);
            VisualKit.Primitive(PrimitiveType.Cylinder, g, "Swivel", new Vector3(0, m.y - 0.07f, -0.12f), new Vector3(0.07f, 0.015f, 0.07f), chrome);
            var head = VisualKit.Group(g, "Head", new Vector3(0, m.y, -0.12f));
            var body = kit.Surface(new Color(0.15f, 0.65f, 0.95f), new Color(0.02f, 0.08f, 0.12f), Env, 0.9f, col);
            var trim = kit.Neon(col, Env, 1.4f);
            var x90 = Quaternion.Euler(90, 0, 0);
            VisualKit.Primitive(PrimitiveType.Cylinder, head, "Barrel", new Vector3(0, 0, -0.01f), new Vector3(0.05f, 0.08f, 0.05f), body, x90);        // z -0.09..0.07
            VisualKit.Primitive(PrimitiveType.Cylinder, head, "Muzzle", new Vector3(0, 0, -0.095f), new Vector3(0.03f, 0.012f, 0.03f), trim, x90);
            VisualKit.Primitive(PrimitiveType.Cylinder, head, "Tip", new Vector3(0, 0, -0.11f), new Vector3(0.016f, 0.01f, 0.016f), chrome, x90);
            VisualKit.Primitive(PrimitiveType.Cylinder, head, "Band", new Vector3(0, 0, -0.06f), new Vector3(0.056f, 0.006f, 0.056f), trim, x90);
            VisualKit.Box(head, "Receiver", new Vector3(0, -0.005f, 0.07f), new Vector3(0.06f, 0.07f, 0.1f), body);
            VisualKit.Primitive(PrimitiveType.Sphere, head, "Tank", new Vector3(0, 0.065f, 0.05f), new Vector3(0.07f, 0.06f, 0.11f), waterMat);
            VisualKit.Box(head, "TankNeck", new Vector3(0, 0.035f, 0.05f), new Vector3(0.02f, 0.02f, 0.02f), chrome);
            VisualKit.Box(head, "Pump", new Vector3(0, -0.035f, -0.04f), new Vector3(0.035f, 0.025f, 0.08f), trim);
            VisualKit.Box(head, "Grip", new Vector3(0, -0.075f, 0.1f), new Vector3(0.035f, 0.09f, 0.04f), body, Quaternion.Euler(-18, 0, 0));
            VisualKit.Box(head, "TriggerGuard", new Vector3(0, -0.055f, 0.06f), new Vector3(0.012f, 0.008f, 0.05f), chrome);
            VisualKit.Box(head, "Trigger", new Vector3(0, -0.05f, 0.065f), new Vector3(0.01f, 0.03f, 0.01f), trim, Quaternion.Euler(-15, 0, 0));
            VisualKit.Box(head, "Stock", new Vector3(0, -0.01f, 0.16f), new Vector3(0.045f, 0.06f, 0.07f), body);
            var cpu = VisualKit.Text(g, "CPU", new Vector3(0, 0.9f, 0.025f), 0.04f, col, 0.2f, true);
            cpu.transform.localRotation = Quaternion.Euler(0, 180, 0);
            g.gameObject.SetActive(false);
            return g;
        }

        // ---------------------------------------------------------------- round

        void ResetRace()
        {
            fill[0] = fill[1] = 0f;
            shown[0] = shown[1] = 0f;
            launchT[0] = launchT[1] = -1f;
            winner = -1;
            for (int i = 0; i < 2; i++) { rockets[i].localPosition = RocketRest(i); PlaceTarget(i, 0f); }
            foreach (var d in drops) { d.live = false; d.t.gameObject.SetActive(false); }
            PoseTanks(0f);
        }

        protected override void OnRoundStart()
        {
            ResetRace();
            cpuAim = 0.5f;
            targetPhase[0] = 0f; targetPhase[1] = 0f;
        }

        protected override void OnRoundTick(float dt)
        {
            float progress = 1f - timeLeft / Duration;
            for (int lane = 0; lane < 2; lane++) PlaceTarget(lane, Duration - timeLeft);
            for (int lane = 0; lane < 2; lane++) turrets[lane].gameObject.SetActive(!Versus && lane == Other);

            // Your squirt
            bool shooting = false;
            Vector3 muzzle = default, dir = default;
            for (int h = 1; h >= 0; h--)
            {
                var s = Hand(h);
                if (!s.tracked || s.pinch < 0.5f || HandTracking.Instance == null || !HandTracking.Instance.TryGetAimRay((HandSide)h, out var ray)) continue;   // a controller, a pointing hand, or the mouse
                shooting = true;
                muzzle = Local(ray.origin + ray.direction * 0.15f);
                dir = transform.InverseTransformDirection(ray.direction).normalized;
                if ((Time.frameCount & 7) == 0) Buzz(h, 0.25f, 0.05f);
                break;
            }
            if (shooting && winner < 0)
            {
                emitAcc += dt * 32f;
                while (emitAcc >= 1f) { emitAcc -= 1f; Emit(muzzle, dir); }
            }
            DrawJet(myJet, shooting && winner < 0, muzzle, dir * Speed);
            squirtSrc.volume = Mathf.MoveTowards(squirtSrc.volume, shooting ? 0.55f : 0f, dt * 6f);
            if (shooting && !squirtSrc.isPlaying) squirtSrc.Play();
            StepDrops(dt);

            // The other lane: the computer, or your friend over the link
            if (!Versus) CpuTick(dt, progress);
            DrawRival();
            PoseTanks(dt);
            score = Mathf.RoundToInt(fill[Me] * 1000f) + (winner == Me ? 1000 : 0);
            SendState(false, fill[Me], rivalShootingOut ? 1f : 0f, lastAim.x, lastAim.y);
            rivalShootingOut = shooting;
            if (shooting) lastAim = PredictHit(muzzle, dir);

            if (winner < 0)
            {
                if (fill[Me] >= 1f) Win(Me);
                else if (fill[Other] >= 1f) Win(Other);
            }
        }

        // ---------------------------------------------------------------- the moving targets

        static float Hash(int lane, int i, int salt)
        {
            uint h = (uint)(lane * 73856093) ^ (uint)(i * 19349663) ^ (uint)(salt * 83492791);
            h ^= h >> 13; h *= 0x5bd1e995; h ^= h >> 15;
            return (h & 0xFFFFFF) / 16777216f;
        }

        /// <summary>
        /// Where a lane's target is, t seconds into the race. It darts between random spots (side to side, up and
        /// down, diagonally), sometimes stops dead, sometimes doubles back, quicker as the race goes on. It's worked
        /// out from the race clock alone, so both headsets see the same target in the same place.
        /// </summary>
        Vector2 TargetOffset(int lane, float t)
        {
            float start = 0f;
            Vector2 from = Vector2.zero, to = Spot(lane, 0);
            for (int i = 0; i < 600; i++)
            {
                float late = Mathf.Clamp01(start / Mathf.Max(1f, Duration));
                float dur = Mathf.Lerp(0.45f, 1.5f, Hash(lane, i, 1)) * Mathf.Lerp(1f, 0.6f, late);
                if (t < start + dur)
                {
                    float u = (t - start) / dur, style = Hash(lane, i, 2);
                    float e = style < 0.35f ? 1f - Mathf.Pow(1f - u, 3f)        // a quick dart that slows into place
                            : style < 0.7f ? Mathf.SmoothStep(0f, 1f, u)          // a smooth glide
                            : u * u * (3f - 2f * u) * (1f + 0.25f * Mathf.Sin(u * Mathf.PI)); // overshoots a little
                    return Vector2.LerpUnclamped(from, to, e);
                }
                start += dur;
                from = to;
                to = Hash(lane, i + 1, 3) < 0.15f ? from : Spot(lane, i + 1);   // now and then it just stops
            }
            return from;
        }

        Vector2 Spot(int lane, int i)
        {
            // A new spot well away from the last one, anywhere in its window
            float x = Hash(lane, i, 4) * 2f - 1f, y = Hash(lane, i, 5) * 2f - 1f;
            if (Mathf.Abs(x) < 0.3f) x = Mathf.Sign(x + 1e-3f) * (0.3f + Mathf.Abs(x));
            return new Vector2(Mathf.Clamp(x, -1f, 1f) * Swing, y * Lift);
        }

        void PlaceTarget(int lane, float t)
        {
            Vector2 o = TargetOffset(lane, t);
            o.y += Mathf.Sin(t * 6.3f + lane) * 0.008f; // a slight wobble on its post
            PlaceTargetAt(lane, o);
        }

        void PlaceTargetAt(int lane, Vector2 o)
        {
            float y = TargetY + o.y;
            targets[lane].localPosition = new Vector3(LaneX[lane] + o.x, y, BoardZ + 0.06f);
            // The carriage stays on the rail; the post stretches up to the target
            if (sliders[lane] != null) sliders[lane].localPosition = new Vector3(0, RailY - y, -0.01f);
            if (posts[lane] != null)
            {
                posts[lane].localPosition = new Vector3(0, (RailY - y) * 0.5f, -0.01f);
                posts[lane].localScale = new Vector3(0.015f, y - RailY, 0.015f);
            }
        }

        bool rivalShootingOut;
        Vector3 lastAim;

        void Emit(Vector3 from, Vector3 dir)
        {
            var d = drops.Find(x => !x.live);
            if (d == null) return;
            d.live = true; d.spray = false; d.age = 0f;
            d.p = from;
            d.v = dir * Speed + Random.insideUnitSphere * 0.12f;
            d.t.localPosition = from;
            d.t.gameObject.SetActive(true);
        }

        void StepDrops(float dt)
        {
            foreach (var d in drops)
            {
                if (!d.live) continue;
                d.age += dt;
                d.v += Vector3.down * Grav * dt;
                d.p += d.v * dt;
                d.t.localPosition = d.p;
                // Stretched along its flight, like a falling drop
                if (d.v.sqrMagnitude > 0.01f) d.t.localRotation = Quaternion.LookRotation(d.v);
                float stretch = Mathf.Clamp(d.v.magnitude * 0.006f, 0.016f, 0.04f);
                d.t.localScale = d.spray ? Vector3.one * 0.011f : new Vector3(0.016f, 0.016f, stretch);
                if (d.spray)
                {
                    if (d.age > 0.6f || d.p.y < 0.02f) { d.live = false; d.t.gameObject.SetActive(false); }
                    continue;
                }
                if (d.p.z <= BoardZ + 0.07f)
                {
                    d.live = false;
                    d.t.gameObject.SetActive(false);
                    Vector3 c = targets[Me].localPosition;
                    bool hit = new Vector2(d.p.x - c.x, d.p.y - c.y).sqrMagnitude < HitR * HitR;
                    if (hit && winner < 0)
                    {
                        fill[Me] = Mathf.Min(1f, fill[Me] + FillPerHit);
                        pouring[Me] = 0.2f;
                        if (splashCool <= 0f) { Play(slurp, 0.25f); splashCool = 0.12f; }
                        wetT[Me] = 0.4f;
                    }
                    if (Random.value < 0.35f) Spray(new Vector3(d.p.x, d.p.y, BoardZ + 0.08f));
                }
                else if (d.p.y < 0f || d.p.z > 2f) { d.live = false; d.t.gameObject.SetActive(false); }
            }
            splashCool -= dt;
        }

        /// <summary>Droplets bouncing back off the board.</summary>
        void Spray(Vector3 at)
        {
            for (int k = 0; k < 2; k++)
            {
                var d = drops.Find(x => !x.live);
                if (d == null) return;
                d.live = true; d.spray = true; d.age = 0f;
                d.p = at;
                d.v = new Vector3(Random.Range(-0.6f, 0.6f), Random.Range(0.3f, 1.1f), Random.Range(0.3f, 0.9f));
                d.t.gameObject.SetActive(true);
            }
        }

        void DrawJet(LineRenderer lr, bool on, Vector3 from, Vector3 v)
        {
            lr.enabled = on;
            if (!on) return;
            // The solid part of the jet: the first ~0.25 s of flight, before it breaks into drops
            int n = lr.positionCount;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)(n - 1) * 0.25f;
                Vector3 p = from + v * t + 0.5f * Grav * t * t * Vector3.down;
                if (p.z < BoardZ + 0.07f) p.z = BoardZ + 0.07f;
                lr.SetPosition(i, p + Random.insideUnitSphere * 0.002f * i / n);
            }
        }

        static Vector3 PredictHit(Vector3 from, Vector3 dir)
        {
            Vector3 v = dir * Speed;
            if (v.z > -0.05f) return from + dir;
            float t = (BoardZ - from.z) / v.z;
            return from + v * t + 0.5f * Grav * t * t * Vector3.down;
        }

        void CpuTick(float dt, float progress)
        {
            // The computer squirts in bursts and its aim wanders; it gets steadier as the race goes on
            cpuWobble += dt;
            rivalShooting = Mathf.Sin(cpuWobble * 1.3f) > -0.55f;
            float skill = Mathf.Lerp(0.55f, 0.8f, progress);
            Vector3 c = targets[Other].localPosition;
            cpuAim = Mathf.MoveTowards(cpuAim, Mathf.PerlinNoise(cpuWobble * 0.8f, 3f) < skill ? 1f : 0f, dt * 2f);
            float off = (1f - cpuAim) * 0.25f * Mathf.Sin(cpuWobble * 2.3f);
            rivalHit = new Vector3(c.x + off, c.y + off * 0.4f, BoardZ);
            if (rivalShooting && winner < 0 && Mathf.Abs(off) < HitR) { fill[Other] = Mathf.Min(1f, fill[Other] + FillPerHit * 32f * dt * 0.9f); pouring[Other] = 0.2f; wetT[Other] = 0.4f; }
        }

        /// <summary>The other lane's jet: from the computer's cannon, or from your friend's side of the booth.</summary>
        void DrawRival()
        {
            bool on = rivalShooting && playing && winner < 0;
            Vector3 from = Versus ? new Vector3(LaneX[Other] * 0.6f, 1.3f, 0.6f) : TurretMuzzle(Other) + new Vector3(0, 0, -0.08f);
            // Launch velocity that lands on rivalHit in a fixed flight time
            const float T = 0.32f;
            Vector3 v = (rivalHit + new Vector3(0, 0, 0.07f) - from) / T + 0.5f * Grav * T * Vector3.up;
            DrawJet(rivalJet, on, from, v);
            if (!on) return;
            if (!Versus) turrets[Other].Find("Head").localRotation = Quaternion.LookRotation(-(rivalHit - from).normalized, Vector3.up);
            if (Random.value < 0.5f) RivalDrop(from, v, T);
        }

        void RivalDrop(Vector3 from, Vector3 v, float T)
        {
            var d = drops.Find(x => !x.live);
            if (d == null) return;
            float t = Random.Range(0.25f, T);
            d.live = true; d.spray = true; d.age = 0.6f - (T - t);
            d.p = from + v * t + 0.5f * Grav * t * t * Vector3.down;
            d.v = v + Vector3.down * Grav * t;
            d.t.gameObject.SetActive(true);
        }

        protected override void OnFriendState(int seat, int theirScore, float theirTime, float[] extra)
        {
            if (extra.Length < 4 || !Versus) return;   // set to 1 PLAYER: the computer holds the other lane
            if (extra[0] > fill[Other]) pouring[Other] = 0.2f;
            fill[Other] = Mathf.Max(fill[Other], extra[0]);
            rivalShooting = extra[1] > 0.5f;
            rivalHit = new Vector3(extra[2], extra[3], BoardZ);
        }

        // ---------------------------------------------------------------- the cool-down

        protected override float ResetSeconds => 6f;
        readonly float[] drainFrom = new float[2];
        AudioClip gurgle;

        /// <summary>
        /// After the race: the winner's rocket finishes its flight, then the tubes drain (glugging out through the
        /// stands), the rocket floats back down onto its tube, and the targets glide home to the middle.
        /// </summary>
        protected override void ResetTick(float t)
        {
            if (rockets[0] == null) return;
            if (t <= 0f) { drainFrom[0] = shown[0]; drainFrom[1] = shown[1]; }
            if (t < 0.6f) return;
            float u = Mathf.Clamp01((t - 0.6f) / 0.4f);
            if (gurgle == null)
            {
                gurgle = MiniAudio.Make("Gurgle", 2.2f, x => 0.22f * Mathf.Sin(2 * Mathf.PI * (120f + 60f * Mathf.PerlinNoise(x * 14f, 0.3f)) * x)
                    * (0.5f + 0.5f * Mathf.Sin(x * 40f)) * Mathf.Clamp01(x * 5f) * Mathf.Clamp01((2.2f - x) * 2f));
                Play(gurgle, 0.6f);
            }
            for (int lane = 0; lane < 2; lane++)
            {
                fill[lane] = drainFrom[lane] * (1f - Mathf.SmoothStep(0f, 1f, u));
                launchT[lane] = -1f;
                if (flames[lane] != null) flames[lane].gameObject.SetActive(false);
                Vector3 rest = RocketRest(lane);
                Vector3 now = rockets[lane].localPosition;
                rockets[lane].localPosition = Vector3.Lerp(now, rest, Mathf.Clamp01(u * 1.5f));
                if (u >= 1f) rockets[lane].localPosition = rest;
                // targets home to the middle
                Vector3 tp = targets[lane].localPosition;
                PlaceTargetAt(lane, new Vector2(tp.x - LaneX[lane], tp.y - TargetY) * (u < 1f ? 1f - u * 0.5f : 0f));
            }
            pouring[0] = pouring[1] = 0f;
            PoseTanks(0f);
            if (u >= 1f) gurgle = null;
        }

        void Win(int lane)
        {
            winner = lane;
            launchT[lane] = 0f;
            Play(blast, 0.8f);
            score = Mathf.RoundToInt(fill[Me] * 1000f) + (winner == Me ? 1000 : 0);
            SendState(true, fill[Me], 0f, 0f, 0f);
            GameOver();
        }

        /// <summary>The water in each tube: rises smoothly, sloshes when it's poured into, bubbles while filling.</summary>
        void PoseTanks(float dt)
        {
            for (int lane = 0; lane < 2; lane++)
            {
                float target = Mathf.Clamp01(fill[lane]);
                float before = shown[lane];
                shown[lane] = dt > 0f ? Mathf.MoveTowards(shown[lane], target, dt * 0.25f) : target;
                if (shown[lane] > before) slosh[lane] = Mathf.Min(1f, slosh[lane] + dt * 4f);
                slosh[lane] = Mathf.Max(0f, slosh[lane] - dt * 0.8f);
                pouring[lane] = Mathf.Max(0f, pouring[lane] - dt);
                float h = Mathf.Max(0.002f, TubeH * shown[lane]);
                float x = TubeX[lane], y0 = TubeBottom + 0.04f;
                water[lane].localScale = new Vector3(TubeR * 1.86f, h * 0.5f, TubeR * 1.86f);
                water[lane].localPosition = new Vector3(x, y0 + h * 0.5f, TubeZ);
                float tt = Time.time;
                float amp = 3f + slosh[lane] * 9f;
                surface[lane].localPosition = new Vector3(x, y0 + h + Mathf.Sin(tt * 9f) * 0.002f * slosh[lane], TubeZ);
                surface[lane].localRotation = Quaternion.Euler(Mathf.Sin(tt * 6.3f + lane) * amp, 0, Mathf.Cos(tt * 5.1f + lane) * amp);
                surface[lane].gameObject.SetActive(shown[lane] > 0.01f);
                // bubbles rise from the bottom while water's coming in
                bool bubbling = pouring[lane] > 0f || slosh[lane] > 0.3f;
                for (int k = 0; k < Bubbles; k++)
                {
                    var bt = bubbles[lane][k];
                    float phase = Mathf.Repeat(tt * 0.9f + k / (float)Bubbles, 1f);
                    float by = y0 + phase * h;
                    bool show = bubbling && h > 0.05f && by < y0 + h - 0.01f;
                    if (bt.gameObject.activeSelf != show) bt.gameObject.SetActive(show);
                    if (show) bt.localPosition = new Vector3(x + Mathf.Sin(k * 2.1f + tt * 3f) * TubeR * 0.55f, by, TubeZ + Mathf.Cos(k * 1.7f) * TubeR * 0.5f);
                }
                // the stream from the spout
                var lr = pour[lane];
                lr.enabled = pouring[lane] > 0f && launchT[lane] < 0f;
                if (lr.enabled)
                {
                    lr.SetPosition(0, new Vector3(x, TubeBottom + TubeH + 0.08f, TubeZ));
                    lr.SetPosition(1, new Vector3(x + Mathf.Sin(tt * 40f) * 0.002f, y0 + h, TubeZ));
                }
                laneText[lane].text = $"{(lane == Other && !Versus ? "CPU" : lane == 0 ? "P1" : "P2")}  {Mathf.RoundToInt(target * 100f)}%";
            }
        }

        protected override void OnRoundStop()
        {
            foreach (var d in drops) { d.live = false; d.t.gameObject.SetActive(false); }
            myJet.enabled = rivalJet.enabled = false;
            squirtSrc.volume = 0f;
            squirtSrc.Stop();
            if (winner < 0 && IsOverNow()) winner = fill[Me] >= fill[Other] ? Me : Other;
        }

        bool IsOverNow() => timeLeft <= 0.01f;

        /// <summary>The result line goes by who actually filled their tank first (or fuller at the buzzer), the same
        /// call as the big text, not by scores that may be a moment out of date over the link.</summary>
        protected override string OverLine(bool best)
        {
            if (!Versus) return base.OverLine(best);
            if (!FriendFinal) return "<color=#7FE8FF>Waiting for your friend's final score…</color>";
            int me = Mathf.RoundToInt(fill[Me] * 100f), them = Mathf.Min(100, Mathf.RoundToInt((friendScore % 1000 == 0 && friendScore >= 1000 ? 1000 : friendScore % 1000) / 10f));
            string result = score > friendScore ? "<color=#FFE45C>YOU WIN!</color>" : score < friendScore ? "YOUR FRIEND WINS" : "IT'S A TIE!";
            return $"{result}   {me}% – {them}%";
        }

        // Two players: once both final scores are in (fill ×1000, +1000 for the rocket), both headsets compare the same
        // two numbers, so they always agree on the winner.
        protected override string FinalText => Versus && FriendFinal
            ? (score > friendScore ? "YOU WIN!" : score < friendScore ? "THEY WIN" : "TIE!")
            : winner == Me ? "YOU WIN!" : winner >= 0 ? (Versus ? "THEY WIN" : "CPU WINS") : $"{Mathf.RoundToInt(fill[Me] * 100f)}%";

        protected override void ShowScore()
        {
            scoreText.text = $"{Mathf.CeilToInt(timeLeft)}";
            infoText.text = $"YOU {Mathf.RoundToInt(fill[Me] * 100f)}%\n{(Versus ? "FRIEND" : "CPU")} {Mathf.RoundToInt(fill[Other] * 100f)}%";
        }

        protected override void LateUpdate()
        {
            base.LateUpdate();
            float dt = Time.deltaTime;
            bool here = ctx != null;
            for (int h = 0; h < 2; h++)
            {
                Ray r = default;
                bool show = here && Hand(h).isController && HandTracking.Instance != null && HandTracking.Instance.TryGetPointer((HandSide)h, out r);
                if (show) { guns[h].position = r.origin; guns[h].rotation = Quaternion.LookRotation(r.direction, transform.up); }
                if (guns[h].gameObject.activeSelf != show) guns[h].gameObject.SetActive(show);
            }
            for (int lane = 0; lane < 2; lane++)
            {
                if (wetT[lane] > 0f) wetT[lane] -= dt;
                bool wet = wetT[lane] > 0f;
                if (wetSpots[lane].gameObject.activeSelf != wet) wetSpots[lane].gameObject.SetActive(wet);
                if (wet) wetSpots[lane].localScale = new Vector3(0.08f + wetT[lane] * 0.1f, 0.002f, 0.08f + wetT[lane] * 0.1f);
            }
            if (!playing) PoseTanks(dt);
            // Blast-off
            for (int lane = 0; lane < 2; lane++)
            {
                if (launchT[lane] < 0f) { if (flames[lane] != null) flames[lane].gameObject.SetActive(false); continue; }
                launchT[lane] += dt;
                float t = launchT[lane];
                Vector3 rest = RocketRest(lane);
                rockets[lane].localPosition = rest + new Vector3(Mathf.Sin(t * 30f) * 0.004f, 0.5f * 3f * t * t, 0);
                if (flames[lane] != null)
                {
                    flames[lane].gameObject.SetActive(t < 4f);
                    flames[lane].localScale = new Vector3(0.05f, 0.2f + Mathf.PerlinNoise(t * 20f, lane) * 0.15f, 0.05f);
                }
                if (t > 4f) { launchT[lane] = -1f; }
            }
        }

        protected override void ShowAttract()
        {
            base.ShowAttract();
            if (rockets[0] != null) ResetRace();
        }

        /// <summary>Editor stills: both of you squirting, you're ahead.</summary>
        public void PreviewPlaying()
        {
            fill[0] = 0.72f; fill[1] = 0.55f;
            PoseTanks(0f);
            pouring[0] = 0.2f; slosh[0] = 0.6f;
            PoseTanks(0.001f);
            targets[0].localPosition = new Vector3(LaneX[0] + 0.12f, TargetY, BoardZ + 0.06f);
            Vector3 from = new Vector3(-0.2f, 1.35f, 0.7f), dir = (targets[0].localPosition + Vector3.up * 0.12f - from).normalized;
            DrawJet(myJet, true, from, dir * Speed);
            for (int i = 0; i < 12; i++)
            {
                var d = drops[i];
                float t = 0.27f + i * 0.02f;
                d.p = from + dir * Speed * t + 0.5f * Grav * t * t * Vector3.down;
                d.v = dir * Speed + Vector3.down * Grav * t;
                d.t.localPosition = d.p;
                d.t.localRotation = Quaternion.LookRotation(d.v);
                d.t.localScale = new Vector3(0.016f, 0.016f, 0.035f);
                d.t.gameObject.SetActive(true);
            }
            wetSpots[0].gameObject.SetActive(true);
            turrets[1].gameObject.SetActive(true);
            rivalShooting = true;
            rivalHit = targets[1].localPosition;
            Vector3 rf = TurretMuzzle(1) + new Vector3(0, 0, -0.08f);
            const float T = 0.32f;
            DrawJet(rivalJet, true, rf, (rivalHit + new Vector3(0, 0, 0.07f) - rf) / T + 0.5f * Grav * T * Vector3.up);
            scoreText.text = "34";
            infoText.text = "YOU 72%\nCPU 55%";
        }
    }
}
