using System.Collections.Generic;
using UnityEngine;

namespace ViR
{
    /// <summary>
    /// Builds the three environments. Each environment is a root you can dissolve in/out.
    /// Layouts are kept within ~3 m of their centre so they fit a typical room in MR.
    /// Floors are semi-transparent so the real floor stays visible through passthrough.
    /// </summary>
    public static class EnvironmentBuilders
    {
        // ---------------------------------------------------------------- main arcade

        public static void BuildArcade(VisualKit kit, Transform root, IList<Vector3> machineSpots)
        {
            const EnvironmentId E = EnvironmentId.Arcade;

            // Floor grid
            // Blacklight arcade carpet (falls back to the neon grid if the carpet shader is missing)
            var carpet = kit.Carpet(4.4f, E);
            VisualKit.Primitive(PrimitiveType.Plane, root, "Floor", new Vector3(0, 0.002f, 1.5f), Vector3.one * 0.95f,
                carpet != null ? carpet : kit.Grid(Palette.Cyan, Palette.Pink, Palette.WithAlpha(Palette.Deep, 0.35f), 4f, 0.5f, E));

            // A real arcade around you: more cabinets, tokens, prizes, high scores
            ArcadeDecor.BackgroundCabinets(kit, root, E, new Vector3(0, 0, 1.2f), 3.35f, -64f, 64f, 7, 3);
            ArcadeDecor.TokenMachine(kit, root, new Vector3(-2.75f, 0, 0.9f), Quaternion.LookRotation(new Vector3(1f, 0, -0.25f)), E);
            ArcadeDecor.HighScores(kit, root, new Vector3(-2.85f, 1.55f, -0.25f), Quaternion.LookRotation(new Vector3(1f, 0, -0.1f)), E);
            ArcadeDecor.PrizeCounter(kit, root, new Vector3(2.65f, 0, 0.9f), Quaternion.LookRotation(new Vector3(-1f, 0, -0.3f)), E);

            // Central emblem: where the player starts
            kit.Ring(root, "StartRingOuter", new Vector3(0, 0.01f, 0), 0.75f, Palette.Purple, E, 0.012f).AddComponent<Spinner>();
            kit.Ring(root, "StartRingInner", new Vector3(0, 0.012f, 0), 0.6f, Palette.Cyan, E, 0.008f);

            // Glowing breadcrumb dots leading to each machine
            foreach (var spot in machineSpots)
            {
                Vector3 to = new Vector3(spot.x, 0, spot.z);
                int n = Mathf.Max(2, Mathf.FloorToInt(to.magnitude / 0.3f));
                for (int i = 1; i < n - 1; i++)
                {
                    var p = Vector3.Lerp(Vector3.zero, to, i / (float)n) + Vector3.up * 0.015f;
                    var dot = VisualKit.Primitive(PrimitiveType.Sphere, root, "Crumb", p, new Vector3(0.05f, 0.01f, 0.05f), kit.Neon(Palette.Pink, E, 1.2f));
                    var pulse = dot.AddComponent<Pulse>();
                    pulse.amount = 0.25f;
                    pulse.speed = 4f + i * 0.2f;
                }
            }

            // Big floating sign
            var sign = VisualKit.Group(root, "Sign", new Vector3(0, 2.75f, 4.3f));
            sign.gameObject.AddComponent<Bobber>().amplitude = 0.05f;
            // TMP text faces -Z by default, which is toward the player at the origin.
            VisualKit.Text(sign, "ViR ARCADE", Vector3.zero, 0.38f, Palette.White, 4f, true, Palette.Pink);
            VisualKit.Text(sign, "mixed reality · est. 2026", new Vector3(0, -0.36f, 0), 0.1f, Palette.Cyan, 3f, false);
            kit.NeonFrame(sign, Vector3.zero, 3.0f, 0.95f, Palette.Purple, E, 0.022f);
            ArcadeDecor.MarqueeBulbs(kit, VisualKit.Group(sign, "Bulbs", new Vector3(0, 0, -0.02f)), Vector3.zero, 3.15f, 1.1f, Palette.Lemon, E, 0.09f);
            kit.Halo(sign, new Vector3(0, 0, 0.1f), 3.5f, Palette.Purple, E, 0.35f);

            // Neon pillars framing the space
            var pillarMat = kit.Surface(Palette.Plum, Color.black, E, 0.6f, Palette.Purple);
            var pillarSpots = new[] { new Vector3(-3.1f, 0, 4.3f), new Vector3(3.1f, 0, 4.3f), new Vector3(-3.1f, 0, -0.9f), new Vector3(3.1f, 0, -0.9f) };
            for (int i = 0; i < pillarSpots.Length; i++)
            {
                var pt = VisualKit.Group(root, "Pillar", pillarSpots[i]);
                VisualKit.Box(pt, "Column", new Vector3(0, 1.4f, 0), new Vector3(0.22f, 2.8f, 0.22f), pillarMat);
                Color c = i % 2 == 0 ? Palette.Pink : Palette.Cyan;
                kit.NeonTube(pt, new Vector3(0.12f, 0.05f, 0.12f), new Vector3(0.12f, 2.75f, 0.12f), c, E, 0.018f);
                kit.NeonTube(pt, new Vector3(-0.12f, 0.05f, 0.12f), new Vector3(-0.12f, 2.75f, 0.12f), c, E, 0.018f);
                var orb = VisualKit.Primitive(PrimitiveType.Sphere, pt, "Orb", new Vector3(0, 3.0f, 0), Vector3.one * 0.16f, kit.Neon(c, E, 1.3f));
                orb.AddComponent<Bobber>();
                kit.Halo(orb.transform, Vector3.zero, 5f, c, E, 0.6f);
            }

            // Ceiling rings
            var ceiling = VisualKit.Group(root, "Ceiling", new Vector3(0, 2.95f, 1.4f));
            Color[] rc = { Palette.Purple, Palette.Cyan, Palette.Pink };
            for (int i = 0; i < 3; i++)
            {
                var ring = kit.Ring(ceiling, "CeilingRing", new Vector3(0, i * 0.08f, 0), 1.0f + i * 0.45f, rc[i], E, 0.02f);
                ring.transform.localRotation = Quaternion.Euler(4f * (i - 1), 0, 3f * i);
                ring.AddComponent<Spinner>().degreesPerSecond = new Vector3(0, (i % 2 == 0 ? 1 : -1) * (8 + i * 4), 0);
            }

            // Floating whimsical shapes
            var shapes = new (PrimitiveType type, Vector3 pos, Color col)[]
            {
                (PrimitiveType.Cube, new Vector3(-1.6f, 2.2f, 2.6f), Palette.Lemon),
                (PrimitiveType.Sphere, new Vector3(1.7f, 2.4f, 2.4f), Palette.Mint),
                (PrimitiveType.Cube, new Vector3(2.2f, 1.9f, 0.9f), Palette.Pink),
                (PrimitiveType.Sphere, new Vector3(-2.2f, 2.1f, 1.0f), Palette.Cyan),
            };
            foreach (var s in shapes)
            {
                var g = VisualKit.Primitive(s.type, root, "Floaty", s.pos, Vector3.one * 0.18f,
                    kit.Glass(Palette.WithAlpha(s.col, 0.25f), s.col, E, 1.6f), Quaternion.Euler(30, 20, 45));
                g.AddComponent<Spinner>().degreesPerSecond = new Vector3(15, 35, 10);
                g.AddComponent<Bobber>().amplitude = 0.08f;
                kit.Ring(g.transform, "Orbit", Vector3.zero, 1.6f, s.col, E, 0.05f);
            }

            kit.Sparkles(root, new Vector3(0, 1.6f, 1.5f), new Vector3(6f, 2.6f, 5f), Palette.Cyan, Palette.Pink, E, 70);
        }

        // ---------------------------------------------------------------- dance stage

        /// <summary>Built around the dance machine's station. Local +Z faces the player (the cabinet's front).</summary>
        public static Transform BuildDance(VisualKit kit, Transform root)
        {
            const EnvironmentId E = EnvironmentId.Dance;
            Color a = Palette.Pink, b = Palette.Cyan, c = Palette.Purple;

            // Stage floor centred on the pad
            var padCenter = new Vector3(0, 0, 0.8f);
            VisualKit.Primitive(PrimitiveType.Plane, root, "StageFloor", padCenter + Vector3.up * 0.003f, Vector3.one * 0.6f,
                kit.Grid(a, b, Palette.WithAlpha(Palette.Deep, 0.45f), 3f, 0.4f, E));
            for (int i = 0; i < 4; i++)
            {
                var ring = kit.Ring(root, "StageRing", padCenter + Vector3.up * (0.012f + i * 0.002f), 1.0f + i * 0.45f, i % 2 == 0 ? a : b, E, 0.014f);
                var pulse = ring.AddComponent<Pulse>();
                pulse.speed = 12.566f; // 120 BPM
                pulse.amount = 0.02f + i * 0.01f;
            }

            // Stage pad (the game platform; the balance board will sit here)
            var pad = VisualKit.Group(root, "StagePad", padCenter);
            VisualKit.Box(pad, "Platform", new Vector3(0, 0.04f, 0), new Vector3(1.3f, 0.08f, 1.3f), kit.Surface(Palette.Deep, Color.black, E, 0.8f, a));
            var arrows = new (Vector3 pos, float yaw, Color col)[]
            {
                (new Vector3(0.42f, 0, 0), 90f, a), (new Vector3(-0.42f, 0, 0), -90f, a),
                (new Vector3(0, 0, -0.42f), 180f, b), (new Vector3(0, 0, 0.42f), 0f, b),
            };
            foreach (var ar in arrows)
            {
                var arrow = VisualKit.MeshObject(pad, "Arrow", MeshFactory.Arrow(), kit.Neon(ar.col, E, 1.3f),
                    ar.pos + new Vector3(0, 0.09f, 0), Quaternion.Euler(0, ar.yaw, 0), Vector3.one * 0.32f);
                arrow.AddComponent<Pulse>().speed = 12.566f;
            }

            // Backdrop: giant screen frame behind where the cabinet stood
            var back = VisualKit.Group(root, "Backdrop", new Vector3(0, 1.7f, -1.4f));
            kit.NeonFrame(back, Vector3.zero, 3.2f, 1.8f, a, E, 0.03f);
            kit.NeonFrame(back, Vector3.zero, 3.35f, 1.95f, b, E, 0.015f);
            var title = VisualKit.Text(back, "DANCE REVOLUTION", new Vector3(0, 0.55f, 0), 0.28f, Palette.White, 3.2f, true, a);
            title.transform.localRotation = Quaternion.Euler(0, 180, 0);
            var bigScreen = VisualKit.Primitive(PrimitiveType.Quad, back, "BigScreen", new Vector3(0, -0.15f, -0.02f), new Vector3(3.0f, 1.2f, 1f),
                kit.Screen(CabinetStyle.Dance, a, b, E), Quaternion.Euler(0, 180, 0));

            // Equalizer bars along the base of the backdrop
            var eqMat = new[] { kit.Neon(a, E, 1.1f), kit.Neon(c, E, 1.1f), kit.Neon(b, E, 1.1f) };
            for (int i = 0; i < 14; i++)
            {
                float x = -1.55f + i * (3.1f / 13f);
                var bar = VisualKit.Box(back, "EQ", new Vector3(x, -1.7f, 0.05f), new Vector3(0.14f, 0.3f, 0.06f), eqMat[i % 3]);
                var eq = bar.AddComponent<EqualizerBar>();
                eq.maxHeight = 0.9f;
                eq.minHeight = 0.08f;
            }

            // Speaker towers
            foreach (float side in new[] { -1f, 1f })
            {
                var tower = VisualKit.Group(root, "SpeakerTower", new Vector3(side * 2.1f, 0, -0.6f), Quaternion.Euler(0, -side * 25f, 0));
                VisualKit.Box(tower, "Cabinet", new Vector3(0, 0.9f, 0), new Vector3(0.6f, 1.8f, 0.5f), kit.Surface(Palette.Deep, Color.black, E, 0.6f, b));
                for (int k = 0; k < 3; k++)
                {
                    var ring = kit.Ring(tower, "Woofer", new Vector3(0, 0.35f + k * 0.55f, 0.26f), 0.18f - k * 0.03f, k % 2 == 0 ? a : b, E, 0.015f);
                    ring.transform.localRotation = Quaternion.Euler(90, 0, 0);
                    var pulse = ring.AddComponent<Pulse>();
                    pulse.speed = 12.566f;
                    pulse.amount = 0.12f;
                }
            }

            // Lighting truss with sweeping beams
            var truss = VisualKit.Group(root, "Truss", new Vector3(0, 3.0f, 0.4f));
            var trussMat = kit.Surface(new Color(0.25f, 0.25f, 0.3f), Color.black, E, 0.5f, c);
            VisualKit.Box(truss, "Bar", Vector3.zero, new Vector3(4.2f, 0.08f, 0.08f), trussMat);
            Color[] beamCols = { a, b, c, Palette.Lemon };
            for (int i = 0; i < 4; i++)
            {
                float x = -1.5f + i * 1.0f;
                var head = VisualKit.Group(truss, "LightHead", new Vector3(x, -0.05f, 0));
                kit.Beam(head, Vector3.zero, new Vector3(-x * 0.15f, -1f, 0.15f), 3.2f, 0.55f, beamCols[i], E);
                VisualKit.Primitive(PrimitiveType.Sphere, head, "Lens", Vector3.zero, Vector3.one * 0.1f, kit.Neon(beamCols[i], E, 1.4f));
                var sw = head.gameObject.AddComponent<Sweeper>();
                sw.angle = 22f;
                sw.speed = 0.9f;
                sw.phase = i * 1.3f;
            }

            kit.Sparkles(root, new Vector3(0, 1.5f, 0.5f), new Vector3(4.5f, 2.5f, 3.5f), a, b, E, 80);
            return pad;
        }

        // ---------------------------------------------------------------- prize room

        /// <summary>Built around the claw machine's station. Local +Z faces the player.</summary>
        public static void BuildClaw(VisualKit kit, Transform root)
        {
            const EnvironmentId E = EnvironmentId.Claw;
            Color warm = Palette.Warm, lemon = Palette.Lemon, pink = Palette.Pink, mint = Palette.Mint, cyan = Palette.Cyan;

            var carpet = kit.Carpet(3.2f, E, 0.8f);
            VisualKit.Primitive(PrimitiveType.Plane, root, "PrizeFloor", new Vector3(0, 0.003f, 0.6f), Vector3.one * 0.7f,
                carpet != null ? carpet : kit.Grid(lemon, pink, Palette.WithAlpha(new Color(0.18f, 0.06f, 0.08f), 0.4f), 3f, 0.35f, E));

            // The star: a large polished claw machine at the station (playable in Milestone 3)
            var big = VisualKit.Group(root, "BigClawMachine", new Vector3(0, 0, -0.45f));
            var body = kit.Surface(new Color(0.9f, 0.3f, 0.45f), Color.black, E, 0.8f, lemon);
            var trim = kit.Surface(Palette.Cream, Color.black, E, 0.6f, warm);
            VisualKit.Box(big, "Base", new Vector3(0, 0.5f, 0), new Vector3(1.4f, 1.0f, 1.2f), body);
            VisualKit.Box(big, "Top", new Vector3(0, 2.45f, 0), new Vector3(1.46f, 0.36f, 1.26f), body);
            VisualKit.Box(big, "Glass", new Vector3(0, 1.7f, 0), new Vector3(1.36f, 1.4f, 1.16f), kit.Glass(Palette.WithAlpha(cyan, 0.05f), cyan, E, 0.9f));
            foreach (var cx in new[] { -0.69f, 0.69f })
                foreach (var cz in new[] { -0.59f, 0.59f })
                    VisualKit.Box(big, "Post", new Vector3(cx, 1.7f, cz), new Vector3(0.05f, 1.42f, 0.05f), trim);
            kit.NeonTube(big, new Vector3(-0.72f, 2.25f, 0.62f), new Vector3(0.72f, 2.25f, 0.62f), lemon, E, 0.02f);
            kit.NeonTube(big, new Vector3(-0.72f, 1.0f, 0.62f), new Vector3(0.72f, 1.0f, 0.62f), pink, E, 0.02f);
            var sign = VisualKit.Text(big, "PRIZE CLAW", new Vector3(0, 2.45f, 0.64f), 0.17f, Palette.White, 1.4f, true, warm);
            sign.transform.localRotation = Quaternion.Euler(0, 180, 0);
            var claw = VisualKit.Group(big, "Claw", new Vector3(0, 2.2f, 0));
            CabinetBuilder.BuildClawHead(kit, claw, kit.Surface(new Color(0.8f, 0.8f, 0.9f), Color.black, E, 1.2f, Color.white), lemon, 1.4f);
            claw.gameObject.AddComponent<ClawIdleMover>().range = new Vector2(0.45f, 0.4f);
            // Fix the claw-head light to this environment's channel
            foreach (var r in claw.GetComponentsInChildren<MeshRenderer>())
                if (r.name == "Light") r.sharedMaterial = kit.Neon(lemon, E, 1.3f);

            var prizeCols = new[] { pink, cyan, lemon, mint, Palette.Purple, warm };
            var rng = new System.Random(11);
            for (int i = 0; i < 26; i++)
            {
                var rot = Quaternion.Euler((float)rng.NextDouble() * 60f - 30f, (float)rng.NextDouble() * 360f, (float)rng.NextDouble() * 60f - 30f);
                kit.Prize(big, "Prize", i, new Vector3((float)rng.NextDouble() * 1.1f - 0.55f, 1.0f + (float)rng.NextDouble() * 0.1f, (float)rng.NextDouble() * 0.9f - 0.45f),
                    rot, 0.9f + (float)rng.NextDouble() * 0.3f, E);
            }

            // Prize shelves on both sides
            var shelfMat = kit.Surface(new Color(0.12f, 0.06f, 0.2f), Color.black, E, 0.8f, pink);
            foreach (float side in new[] { -1f, 1f })
            {
                var shelf = VisualKit.Group(root, "Shelf", new Vector3(side * 2.2f, 0, 0.2f), Quaternion.Euler(0, -side * 70f, 0));
                VisualKit.Box(shelf, "Back", new Vector3(0, 1.1f, -0.2f), new Vector3(1.6f, 2.2f, 0.05f), shelfMat);
                for (int row = 0; row < 4; row++)
                {
                    float y = 0.3f + row * 0.5f;
                    VisualKit.Box(shelf, "Board", new Vector3(0, y, 0), new Vector3(1.6f, 0.04f, 0.4f), shelfMat);
                    kit.NeonTube(shelf, new Vector3(-0.8f, y + 0.03f, 0.2f), new Vector3(0.8f, y + 0.03f, 0.2f), row % 2 == 0 ? lemon : pink, E, 0.01f, false);
                    for (int k = 0; k < 5; k++)
                    {
                        var prize = kit.Prize(shelf, "ShelfPrize", row * 5 + k + (side > 0 ? 3 : 0), new Vector3(-0.6f + k * 0.3f, y + 0.02f, 0),
                            Quaternion.Euler(0, (k - 2) * 12f, 0), 1.4f + 0.3f * ((k + row) % 2), E);
                        if ((row + k) % 4 == 0) prize.AddComponent<Bobber>().amplitude = 0.012f;
                        var tag = VisualKit.Text(shelf, $"{(row + 1) * 500 + k * 100}", new Vector3(-0.6f + k * 0.3f, y + 0.012f, 0.205f), 0.022f, Palette.Lemon, 0.2f);
                        tag.transform.localRotation = Quaternion.Euler(0, 180, 0);
                    }
                }
            }

            // Bunting: little flags strung overhead
            var flagCols = new[] { pink, lemon, cyan, mint, warm };
            for (int line = 0; line < 3; line++)
            {
                // High enough (lowest flag ~2.9 m) to clear the big machine's sign at 2.6 m
                var from = new Vector3(-2.4f, 3.2f, -1.2f + line * 1.1f);
                var to = new Vector3(2.4f, 3.2f, -1.2f + line * 1.1f);
                const int flags = 16;
                for (int i = 0; i <= flags; i++)
                {
                    float u = i / (float)flags;
                    var p = Vector3.Lerp(from, to, u) + Vector3.down * Mathf.Sin(u * Mathf.PI) * 0.22f;
                    var flag = VisualKit.Box(root, "Flag", p + Vector3.down * 0.08f, new Vector3(0.12f, 0.12f, 0.01f),
                        kit.Surface(flagCols[(i + line) % flagCols.Length], flagCols[(i + line) % flagCols.Length] * 0.25f, E, 0.5f, Color.white),
                        Quaternion.Euler(0, 0, 45));
                    var sway = flag.AddComponent<Sweeper>();
                    sway.axis = Vector3.right;
                    sway.angle = 10f;
                    sway.phase = i * 0.5f;
                }
            }

            // Giant decorative claw hanging overhead
            var giant = VisualKit.Group(root, "GiantClaw", new Vector3(-1.3f, 3.4f, -1.0f));
            CabinetBuilder.BuildClawHead(kit, giant, kit.Surface(new Color(0.9f, 0.85f, 0.95f), Color.black, E, 1.4f, lemon), pink, 3.5f);
            foreach (var r in giant.GetComponentsInChildren<MeshRenderer>())
                if (r.name == "Light") r.sharedMaterial = kit.Neon(pink, E, 1.3f);
            giant.gameObject.AddComponent<Bobber>().amplitude = 0.1f;
            giant.gameObject.AddComponent<Spinner>().degreesPerSecond = new Vector3(0, 12, 0);

            // Warm marquee bulbs around the room's "entrance" arch
            var arch = VisualKit.Group(root, "Arch", new Vector3(0, 0, -1.5f));
            for (int i = 0; i <= 20; i++)
            {
                float u = i / 20f;
                float ang = Mathf.Lerp(0, Mathf.PI, u);
                var p = new Vector3(Mathf.Cos(ang) * 1.6f, 1.2f + Mathf.Sin(ang) * 1.6f, 0);
                var bulb = VisualKit.Primitive(PrimitiveType.Sphere, arch, "Bulb", p, Vector3.one * 0.07f, kit.Neon(i % 2 == 0 ? warm : lemon, E, 1.4f));
                var pulse = bulb.AddComponent<Pulse>();
                pulse.speed = 6f;
                pulse.amount = 0.3f;
            }

            kit.Sparkles(root, new Vector3(0, 1.6f, 0.3f), new Vector3(4.5f, 2.4f, 3.5f), lemon, pink, E, 60);
        }
    }
}
