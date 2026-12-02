using System.Collections.Generic;
using UnityEngine;

namespace ViR
{
    /// <summary>
    /// The things that make it feel like a real arcade: background cabinets with attract screens,
    /// marquee chaser bulbs, a token machine, a prize counter, a high-score board, coin doors.
    /// All original names and designs.
    /// </summary>
    public static class ArcadeDecor
    {
        static readonly string[] CabinetTitles =
        {
            "STAR BLASTER", "NEON RACER", "GALAXY PONG", "ROBO RUMBLE", "PIXEL QUEST", "TURBO TRON", "COSMIC BOWL", "LASER LANES",
            "ASTRO DRIFT", "BLOCK DROP", "MEGA PUNCH", "SYNTH SURFER", "GHOST MAZE", "DRAGON DASH", "VOLT RUNNER", "ROCKET ROYALE",
            "CRYSTAL CAVES", "NINJA NIGHT", "HYPER KART", "ZAP ZONE", "MOON BUGGY", "CYBER SLAM", "TIDE RIDERS", "BIT BRAWL",
        };

        /// <summary>A row of playable-looking cabinets along an arc around <paramref name="center"/>, all facing it.</summary>
        public static void BackgroundCabinets(VisualKit kit, Transform root, EnvironmentId env, Vector3 center, float radius, float fromDeg, float toDeg, int count, int seed)
        {
            var rng = new System.Random(seed);
            Color[] bodies = { new Color(0.22f, 0.07f, 0.3f), new Color(0.05f, 0.15f, 0.25f), new Color(0.28f, 0.06f, 0.12f), new Color(0.08f, 0.08f, 0.22f) };
            Color[] neons = { Palette.Cyan, Palette.Pink, Palette.Lemon, Palette.Mint, Palette.Purple, Palette.Warm };
            for (int i = 0; i < count; i++)
            {
                float ang = Mathf.Lerp(fromDeg, toDeg, count == 1 ? 0.5f : i / (float)(count - 1)) * Mathf.Deg2Rad;
                Vector3 pos = center + new Vector3(Mathf.Sin(ang), 0, Mathf.Cos(ang)) * radius;
                var cab = VisualKit.Group(root, "BgCabinet", pos, Quaternion.LookRotation(center - pos)); // +Z faces the centre
                Color a = neons[rng.Next(neons.Length)], b = neons[rng.Next(neons.Length)];
                var body = kit.Surface(bodies[rng.Next(bodies.Length)], Color.black, env, 0.8f, a);
                float h = 1.75f + (float)rng.NextDouble() * 0.2f;
                VisualKit.Box(cab, "Body", new Vector3(0, h * 0.5f, -0.3f), new Vector3(0.72f, h, 0.6f), body);
                // Side art: two diagonal neon stripes
                foreach (float x in new[] { -0.365f, 0.365f })
                {
                    kit.NeonTube(cab, new Vector3(x, 0.25f, -0.55f), new Vector3(x, h - 0.4f, -0.08f), a, env, 0.012f, halo: false);
                    kit.NeonTube(cab, new Vector3(x, 0.15f, -0.4f), new Vector3(x, 0.9f, -0.02f), b, env, 0.01f, halo: false);
                }
                // Screen
                var screen = VisualKit.Primitive(PrimitiveType.Quad, cab, "Screen", new Vector3(0, h - 0.62f, 0.005f), new Vector3(0.56f, 0.44f, 1),
                    kit.Screen((CabinetStyle)(rng.Next(2)), a, b, env), Quaternion.Euler(0, 180, 0));
                kit.NeonFrame(cab, new Vector3(0, h - 0.62f, 0.012f), 0.6f, 0.48f, a, env, 0.008f);
                // Lit marquee + title
                VisualKit.Box(cab, "Marquee", new Vector3(0, h - 0.12f, -0.12f), new Vector3(0.74f, 0.22f, 0.3f), kit.Neon(a, env, 0.7f));
                var t = VisualKit.Text(cab, CabinetTitles[(i + seed) % CabinetTitles.Length], new Vector3(0, h - 0.12f, 0.035f), 0.06f, Palette.White, 0.7f, true, b);
                t.transform.localRotation = Quaternion.Euler(0, 180, 0);
                // Control panel: joystick + buttons
                var panel = VisualKit.Group(cab, "Controls", new Vector3(0, 0.98f, 0.1f), Quaternion.Euler(-20, 0, 0));
                VisualKit.Box(panel, "Deck", Vector3.zero, new Vector3(0.72f, 0.05f, 0.24f), body);
                VisualKit.Primitive(PrimitiveType.Sphere, panel, "Stick", new Vector3(-0.15f, 0.07f, 0), Vector3.one * 0.05f, kit.Neon(Palette.Pink, env, 1f));
                for (int k = 0; k < 3; k++)
                    VisualKit.Primitive(PrimitiveType.Cylinder, panel, "Button", new Vector3(0.05f + k * 0.08f, 0.03f, 0), new Vector3(0.045f, 0.01f, 0.045f), kit.Neon(neons[(i + k) % neons.Length], env, 1.1f));
                CoinDoor(kit, cab, new Vector3(0, 0.45f, 0.005f), env);
            }
        }

        /// <summary>Two glowing coin slots with a price tag, on a dark door.</summary>
        public static void CoinDoor(VisualKit kit, Transform parent, Vector3 pos, EnvironmentId env)
        {
            VisualKit.Box(parent, "CoinDoor", pos, new Vector3(0.24f, 0.26f, 0.01f), kit.Surface(new Color(0.15f, 0.15f, 0.18f), Color.black, env, 0.6f, Color.white));
            foreach (float x in new[] { -0.05f, 0.05f })
                VisualKit.Box(parent, "CoinSlot", pos + new Vector3(x, 0.05f, 0.007f), new Vector3(0.02f, 0.05f, 0.004f), kit.Neon(Palette.Warm, env, 1.4f));
            var label = VisualKit.Text(parent, "25¢", pos + new Vector3(0, -0.06f, 0.008f), 0.03f, Palette.Lemon, 0.2f);
            label.transform.localRotation = Quaternion.Euler(0, 180, 0);
        }

        /// <summary>A rectangle of bulbs that chase around (classic marquee lights), in the local XY plane facing +Z.</summary>
        public static Chaser MarqueeBulbs(VisualKit kit, Transform parent, Vector3 center, float width, float height, Color color, EnvironmentId env, float spacing = 0.07f)
        {
            var bulbs = new List<Renderer>();
            void Edge(Vector3 a, Vector3 b)
            {
                int n = Mathf.Max(1, Mathf.RoundToInt(Vector3.Distance(a, b) / spacing));
                for (int i = 0; i < n; i++)
                {
                    var p = Vector3.Lerp(a, b, i / (float)n);
                    bulbs.Add(VisualKit.Primitive(PrimitiveType.Sphere, parent, "Bulb", p, Vector3.one * 0.028f, kit.Neon(color, env, 1.6f)).GetComponent<Renderer>());
                }
            }
            float w = width * 0.5f, h = height * 0.5f;
            Edge(center + new Vector3(-w, -h), center + new Vector3(w, -h));
            Edge(center + new Vector3(w, -h), center + new Vector3(w, h));
            Edge(center + new Vector3(w, h), center + new Vector3(-w, h));
            Edge(center + new Vector3(-w, h), center + new Vector3(-w, -h));
            var chaser = parent.gameObject.AddComponent<Chaser>();
            chaser.bulbs = bulbs.ToArray();
            chaser.on = kit.Neon(color, env, 1.8f);
            chaser.off = kit.Surface(color * 0.2f, color * 0.12f, env, 0.2f, color);
            return chaser;
        }

        /// <summary>Change machine: "TOKENS" sign, bill slot, glowing coin cup. +Z faces the player.</summary>
        public static void TokenMachine(VisualKit kit, Transform root, Vector3 pos, Quaternion rot, EnvironmentId env)
        {
            var t = VisualKit.Group(root, "TokenMachine", pos, rot);
            var body = kit.Surface(new Color(0.12f, 0.12f, 0.16f), Color.black, env, 1.0f, Palette.Lemon);
            VisualKit.Box(t, "Body", new Vector3(0, 0.8f, -0.2f), new Vector3(0.55f, 1.6f, 0.4f), body);
            VisualKit.Box(t, "Sign", new Vector3(0, 1.7f, -0.15f), new Vector3(0.6f, 0.22f, 0.2f), kit.Neon(Palette.Lemon, env, 0.9f));
            var label = VisualKit.Text(t, "TOKENS", new Vector3(0, 1.7f, -0.04f), 0.09f, new Color(0.25f, 0.1f, 0.02f), 0.6f, true);
            label.transform.localRotation = Quaternion.Euler(0, 180, 0);
            MarqueeBulbs(kit, VisualKit.Group(t, "Bulbs", new Vector3(0, 1.7f, -0.03f)), Vector3.zero, 0.64f, 0.26f, Palette.Warm, env, 0.06f);
            VisualKit.Box(t, "BillSlot", new Vector3(0, 1.15f, 0.003f), new Vector3(0.2f, 0.03f, 0.01f), kit.Neon(Palette.Mint, env, 1.2f));
            var hint = VisualKit.Text(t, "$1 = 4 TOKENS", new Vector3(0, 1.3f, 0.01f), 0.035f, Palette.Mint, 0.5f);
            hint.transform.localRotation = Quaternion.Euler(0, 180, 0);
            VisualKit.Box(t, "Cup", new Vector3(0, 0.55f, 0.02f), new Vector3(0.22f, 0.12f, 0.1f), kit.Surface(new Color(0.6f, 0.6f, 0.65f), Color.black, env, 1.2f, Color.white));
            for (int i = 0; i < 6; i++)
                VisualKit.Primitive(PrimitiveType.Cylinder, t, "Token", new Vector3(-0.06f + i * 0.025f, 0.6f + (i % 2) * 0.006f, 0.03f), new Vector3(0.03f, 0.003f, 0.03f), kit.Neon(Palette.Lemon, env, 1.1f), Quaternion.Euler(10 * i, 0, 15));
        }

        /// <summary>Glass prize counter with toys inside and a wall of bigger prizes behind it. +Z faces the player.</summary>
        public static void PrizeCounter(VisualKit kit, Transform root, Vector3 pos, Quaternion rot, EnvironmentId env)
        {
            var c = VisualKit.Group(root, "PrizeCounter", pos, rot);
            var dark = kit.Surface(Palette.Deep, Color.black, env, 0.7f, Palette.Pink);
            // Counter: dark base + glass case with neon edges
            VisualKit.Box(c, "Base", new Vector3(0, 0.35f, 0), new Vector3(1.6f, 0.7f, 0.5f), dark);
            VisualKit.Box(c, "Case", new Vector3(0, 0.88f, 0), new Vector3(1.56f, 0.36f, 0.46f), kit.Glass(Palette.WithAlpha(Palette.Cyan, 0.05f), Palette.Cyan, env, 0.7f));
            kit.NeonTube(c, new Vector3(-0.8f, 1.07f, 0.24f), new Vector3(0.8f, 1.07f, 0.24f), Palette.Cyan, env, 0.012f);
            kit.NeonTube(c, new Vector3(-0.8f, 0.7f, 0.26f), new Vector3(0.8f, 0.7f, 0.26f), Palette.Pink, env, 0.012f);
            for (int i = 0; i < 7; i++)
            {
                var prize = kit.Prize(c, "CasePrize", i, new Vector3(-0.66f + i * 0.22f, 0.71f, (i % 2) * 0.08f - 0.04f), Quaternion.Euler(0, -20 + (i % 3) * 20, 0), 0.85f, env);
                var tag = VisualKit.Text(c, $"{(i + 2) * 250}", new Vector3(-0.66f + i * 0.22f, 0.74f, 0.235f), 0.022f, Palette.Lemon, 0.2f);
                tag.transform.localRotation = Quaternion.Euler(0, 180, 0);
            }
            // Back wall of shelves with the big prizes
            var wall = VisualKit.Group(c, "PrizeWall", new Vector3(0, 0, -0.75f));
            VisualKit.Box(wall, "Back", new Vector3(0, 1.25f, -0.05f), new Vector3(1.9f, 2.5f, 0.06f), dark);
            for (int row = 0; row < 3; row++)
            {
                float y = 0.85f + row * 0.55f;
                VisualKit.Box(wall, "Shelf", new Vector3(0, y, 0.12f), new Vector3(1.86f, 0.03f, 0.3f), dark);
                kit.NeonTube(wall, new Vector3(-0.93f, y + 0.02f, 0.27f), new Vector3(0.93f, y + 0.02f, 0.27f), row % 2 == 0 ? Palette.Pink : Palette.Cyan, env, 0.008f, halo: false);
                for (int k = 0; k < 6; k++)
                    kit.Prize(wall, "WallPrize", row * 6 + k + 3, new Vector3(-0.75f + k * 0.3f, y + 0.015f, 0.12f), Quaternion.Euler(0, -15 + k * 6, 0), 1.35f + 0.25f * (row == 2 ? 1 : 0), env);
            }
            // Sign
            var sign = VisualKit.Group(c, "Sign", new Vector3(0, 2.75f, -0.7f));
            var label = VisualKit.Text(sign, "PRIZE COUNTER", Vector3.zero, 0.15f, Palette.White, 2.0f, true, Palette.Pink);
            label.transform.localRotation = Quaternion.Euler(0, 180, 0);
            MarqueeBulbs(kit, sign, new Vector3(0, 0, 0.02f), 1.95f, 0.36f, Palette.Warm, env, 0.08f);
        }

        /// <summary>A high-score board with original initials.</summary>
        public static void HighScores(VisualKit kit, Transform root, Vector3 pos, Quaternion rot, EnvironmentId env)
        {
            var b = VisualKit.Group(root, "HighScores", pos, rot);
            VisualKit.Box(b, "Panel", Vector3.zero, new Vector3(0.9f, 1.1f, 0.04f), kit.Glass(Palette.WithAlpha(Palette.Deep, 0.85f), Palette.Lemon, env, 0.5f));
            kit.NeonFrame(b, new Vector3(0, 0, 0.025f), 0.9f, 1.1f, Palette.Lemon, env, 0.01f);
            var title = VisualKit.Text(b, "HIGH SCORES", new Vector3(0, 0.42f, 0.03f), 0.075f, Palette.Lemon, 0.85f, true, Palette.Warm);
            title.transform.localRotation = Quaternion.Euler(0, 180, 0);
            var list = VisualKit.Text(b,
                "1  RGP  98,450\n2  ACE  87,120\n3  VRX  76,300\n4  NEO  64,990\n5  ZAP  51,775\n6  JIX  44,020\n7  OWL  38,610",
                new Vector3(0, -0.07f, 0.03f), 0.045f, Palette.Cyan, 0.8f, true);
            list.transform.localRotation = Quaternion.Euler(0, 180, 0);
            list.rectTransform.sizeDelta = new Vector2(0.8f, 0.8f);
            list.lineSpacing = 18f;
        }
    }

    /// <summary>Marquee chaser: every third bulb lit, stepping round.</summary>
    public class Chaser : MonoBehaviour
    {
        public Renderer[] bulbs;
        public Material on, off;
        public float interval = 0.12f;
        int phase;
        float next;

        void Update()
        {
            if (bulbs == null || Time.time < next) return;
            next = Time.time + interval;
            phase = (phase + 1) % 3;
            for (int i = 0; i < bulbs.Length; i++) bulbs[i].sharedMaterial = (i % 3 == phase) ? off : on;
        }
    }

    /// <summary>Blinks a GameObject on and off (e.g. "INSERT COIN").</summary>
    public class Blinker : MonoBehaviour
    {
        public GameObject target;
        public float period = 1.1f;
        void Update()
        {
            if (target != null) target.SetActive(Mathf.Repeat(Time.time, period) < period * 0.6f);
        }
    }
}
