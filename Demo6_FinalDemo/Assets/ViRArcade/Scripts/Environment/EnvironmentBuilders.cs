using System.Collections.Generic;
using UnityEngine;

namespace ViR
{
    /// <summary>
    /// Builds the three environments. Each environment is a root you can dissolve in/out.
    /// Game layouts are kept within ~3 m of their machine; the arcade hall is bigger (you hop / glide around it).
    /// Floors are semi-transparent so the real floor stays visible through passthrough.
    /// </summary>
    public static class EnvironmentBuilders
    {
        // ---------------------------------------------------------------- main arcade

        /// <summary>
        /// The arcade hall around the hover-track loop (centre <paramref name="c"/>, radius <paramref name="r"/>).
        /// Games hover on the loop; scenery fills the gaps between them, outside the rails, so every game
        /// has clear space in front of it.
        /// </summary>
        /// <summary>How far past the track you can walk (m): out among the outer rows of cabinets.</summary>
        public const float HallExtra = 4.4f;

        static readonly string[] AisleNames = { "RETRO ROW", "RACING", "SHOOTERS", "PUZZLE ZONE", "FIGHTERS", "CLASSICS", "SPACE", "RHYTHM", "PINBALL", "PRIZES" };

        public static void BuildArcade(VisualKit kit, Transform root, Vector3 c, float r, int games, int keepClearGap = -1)
        {
            const EnvironmentId E = EnvironmentId.Arcade;
            int n = Mathf.Max(1, games);

            // Blacklight arcade carpet under the whole hall
            float carpetR = r + HallExtra + 2.5f;
            var carpet = kit.Carpet(carpetR, E);
            VisualKit.Primitive(PrimitiveType.Plane, root, "Floor", c + new Vector3(0, 0.002f, 0), Vector3.one * carpetR * 0.213f,
                carpet != null ? carpet : kit.Grid(Palette.Cyan, Palette.Pink, Palette.WithAlpha(Palette.Deep, 0.35f), 5f, 0.5f, E));

            Vector3 At(float deg, float radius) => c + new Vector3(Mathf.Sin(deg * Mathf.Deg2Rad), 0, Mathf.Cos(deg * Mathf.Deg2Rad)) * radius;
            Quaternion Facing(Vector3 p) { var d = c - p; d.y = 0; return Quaternion.LookRotation(d.normalized); }

            // PODS layout: a sign hanging over each pod and the prize counter by the entrance (no ring of gaps)
            if (ArcadeLayout.Pods)
            {
                foreach (var pod in ArcadeLayout.PodCenters)
                {
                    var sgn = VisualKit.Group(root, "PodSign", pod.at + Vector3.up * 3.1f);
                    kit.Ring(sgn, "Halo", Vector3.zero, 1.1f, pod.color, E, 0.03f).AddComponent<Spinner>().degreesPerSecond = new Vector3(0, 20f, 0);
                    var tx = VisualKit.Text(sgn, pod.name, new Vector3(0, 0.25f, 0), 0.32f, Palette.White, 3f, true, pod.color);
                    tx.gameObject.AddComponent<Billboard>();
                    kit.Halo(sgn, Vector3.zero, 3.5f, pod.color, E, 0.35f);
                }
                var pc = ArcadeLayout.PrizeCounterPose;
                ArcadeDecor.PrizeCounter(kit, root, pc.position, pc.rotation, E);
            }

            // Scenery in the gaps between games, outside the track (RING layout)
            float decorR = r + 1.7f;
            for (int k = 0; k < (ArcadeLayout.Pods ? 0 : n); k++)
            {
                if (k == keepClearGap) continue; // the photo booth stands here
                float gap = (k + 0.5f) * 360f / n;
                float span = Mathf.Min(20f, 360f / n * 0.3f);
                switch (k % 4)
                {
                    case 0: ArcadeDecor.BackgroundCabinets(kit, root, E, c, decorR + 0.3f, gap - span, gap + span, 4, 3 + k); break;
                    case 1: { var p = At(gap, decorR); ArcadeDecor.TokenMachine(kit, root, p, Facing(p), E); ArcadeDecor.BackgroundCabinets(kit, root, E, c, decorR + 0.3f, gap + span * 0.6f, gap + span * 1.3f, 2, 11 + k); break; }
                    case 2: { var p = At(gap, decorR + 0.4f); ArcadeDecor.HighScores(kit, root, p + Vector3.up * 1.6f, Facing(p), E); ArcadeDecor.BackgroundCabinets(kit, root, E, c, decorR + 0.3f, gap - span * 1.3f, gap - span * 0.6f, 2, 17 + k); break; }
                    default: { var p = At(gap, decorR); ArcadeDecor.PrizeCounter(kit, root, p, Facing(p), E); break; }
                }

                // Neon pylon between games, just outside the rails
                var pt = VisualKit.Group(root, "Pillar", At(gap, r + 0.85f));
                Color col = k % 2 == 0 ? Palette.Pink : Palette.Cyan;
                VisualKit.Box(pt, "Column", new Vector3(0, 1.5f, 0), new Vector3(0.22f, 3f, 0.22f), kit.Surface(Palette.Plum, Color.black, E, 0.6f, Palette.Purple));
                kit.NeonTube(pt, new Vector3(0.12f, 0.05f, 0.12f), new Vector3(0.12f, 2.95f, 0.12f), col, E, 0.018f);
                kit.NeonTube(pt, new Vector3(-0.12f, 0.05f, 0.12f), new Vector3(-0.12f, 2.95f, 0.12f), col, E, 0.018f);
                var orb = VisualKit.Primitive(PrimitiveType.Sphere, pt, "Orb", new Vector3(0, 3.2f, 0), Vector3.one * 0.18f, kit.Neon(col, E, 1.3f));
                kit.Halo(orb.transform, Vector3.zero, 5f, col, E, 0.6f);
            }

            // Big sign high above the far side of the first game (straight ahead when you start)
            var sign = VisualKit.Group(root, "Sign", At(0f, r + 2.4f) + Vector3.up * 3.3f);
            VisualKit.Text(sign, "ARCADIUM", Vector3.zero, 0.5f, Palette.White, 5f, true, Palette.Pink);
            VisualKit.Text(sign, "virtual arcade · est. 2026", new Vector3(0, -0.45f, 0), 0.12f, Palette.Cyan, 3f, false);
            kit.NeonFrame(sign, Vector3.zero, 3.8f, 1.2f, Palette.Purple, E, 0.025f);
            ArcadeDecor.MarqueeBulbs(kit, VisualKit.Group(sign, "Bulbs", new Vector3(0, 0, -0.02f)), Vector3.zero, 3.95f, 1.35f, Palette.Lemon, E, 0.1f);
            kit.Halo(sign, new Vector3(0, 0, 0.1f), 4.5f, Palette.Purple, E, 0.35f);

            // Ceiling halo rings over the middle of the hall
            var ceiling = VisualKit.Group(root, "Ceiling", c + new Vector3(0, 3.4f, 0));
            Color[] rc = { Palette.Purple, Palette.Cyan, Palette.Pink };
            for (int i = 0; i < 3; i++)
            {
                var ring = kit.Ring(ceiling, "CeilingRing", new Vector3(0, i * 0.12f, 0), 2.4f + i * 0.9f, rc[i], E, 0.03f);
                ring.transform.localRotation = Quaternion.Euler(4f * (i - 1), 0, 3f * i);
                ring.AddComponent<Spinner>().degreesPerSecond = new Vector3(0, (i % 2 == 0 ? 1 : -1) * (6 + i * 3), 0);
            }

            kit.Sparkles(root, c + new Vector3(0, 1.8f, 0), new Vector3(2f * carpetR, 3f, 2f * carpetR), Palette.Cyan, Palette.Pink, E, 260);

            // ---- The big hall: rows and rows of cabinets around the outside
            float rowR = r + HallExtra + 0.9f;
            int arcs = 10;
            for (int k = 0; k < arcs; k++)
            {
                float mid = (k + 0.5f) * 360f / arcs;
                if (Mathf.Abs(Mathf.DeltaAngle(mid, 0f)) < 14f) continue;          // keep the view to the big sign open
                float span = 360f / arcs * 0.36f;
                ArcadeDecor.BackgroundCabinets(kit, root, E, c, rowR, mid - span, mid + span, 5, 40 + k * 7);
                // A tall glowing aisle sign between the rows
                float gapAng = k * 360f / arcs;
                var aisle = VisualKit.Group(root, "AisleSign", At(gapAng, rowR - 0.2f) + Vector3.up * 2.9f, Facing(At(gapAng, rowR)));
                Color col = k % 3 == 0 ? Palette.Pink : k % 3 == 1 ? Palette.Cyan : Palette.Lemon;
                kit.NeonFrame(aisle, Vector3.zero, 1.5f, 0.42f, col, E, 0.018f);
                var label = VisualKit.Text(aisle, AisleNames[k % AisleNames.Length], Vector3.zero, 0.14f, Palette.White, 1.4f, true, col);
                label.transform.localRotation = Quaternion.Euler(0, 180, 0);
                var pole = At(gapAng, rowR + 0.3f);
                var pl = VisualKit.Group(root, "Pylon", pole);
                VisualKit.Box(pl, "Column", new Vector3(0, 2.2f, 0), new Vector3(0.3f, 4.4f, 0.3f), kit.Surface(Palette.Plum, Color.black, E, 0.6f, Palette.Purple));
                kit.NeonTube(pl, new Vector3(0.16f, 0.05f, 0.16f), new Vector3(0.16f, 4.35f, 0.16f), col, E, 0.02f, halo: false);
                kit.NeonTube(pl, new Vector3(-0.16f, 0.05f, -0.16f), new Vector3(-0.16f, 4.35f, -0.16f), col, E, 0.02f, halo: false);
            }

            // Outer ring of rails marking the hall's edge, and a high ceiling ring
            kit.Ring(root, "HallEdge", c + new Vector3(0, 0.03f, 0), rowR + 1.1f, Palette.Purple, E, 0.04f);
            var high = kit.Ring(root, "HighRing", c + new Vector3(0, 5.2f, 0), rowR - 1f, Palette.Pink, E, 0.05f);
            high.AddComponent<Spinner>().degreesPerSecond = new Vector3(0, 4f, 0);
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
            // (No moving rings on the floor: a still floor is easier on the stomach.)

            // Two dance platforms, side by side (P1 on your left as you face the screen, P2 on your right).
            // The game puts a balance-board replica on each.
            var pad = VisualKit.Group(root, "StagePad", padCenter);
            foreach (int seat in new[] { 0, 1 })
            {
                float x = seat == 0 ? Dance.DanceGame.PadX : -Dance.DanceGame.PadX;
                Color col = seat == 0 ? a : b;
                VisualKit.Box(pad, "Platform", new Vector3(x, 0.01f, 0), new Vector3(1.1f, 0.02f, 1.1f), kit.Surface(Palette.Deep, Color.black, E, 0.8f, col));
                kit.NeonFrame(VisualKit.Group(pad, "PlatformEdge", new Vector3(x, 0.022f, 0), Quaternion.Euler(90, 0, 0)), Vector3.zero, 1.1f, 1.1f, col, E, 0.012f);
                var tag = VisualKit.Text(pad, seat == 0 ? "P1" : "P2", new Vector3(x, 0.023f, 0.45f), 0.12f, col, 0.4f, true);
                tag.transform.localRotation = Quaternion.Euler(90, 180, 0);
            }

            // Backdrop: giant screen frame behind where the cabinet stood
            var back = VisualKit.Group(root, "Backdrop", new Vector3(0, 1.7f, -1.4f));
            kit.NeonFrame(back, Vector3.zero, 3.2f, 1.8f, a, E, 0.03f);
            kit.NeonFrame(back, Vector3.zero, 3.35f, 1.95f, b, E, 0.015f);
            var title = VisualKit.Text(back, "DANCE REVOLUTION", new Vector3(0, 1.08f, 0), 0.24f, Palette.White, 3.2f, true, a); // above the screen
            title.transform.localRotation = Quaternion.Euler(0, 180, 0);
            // The dancer and both players' scores appear on this screen (the game draws them just in front of it)
            var bigScreen = VisualKit.Primitive(PrimitiveType.Quad, back, "BigScreen", new Vector3(0, 0f, -0.02f), new Vector3(3.0f, 1.7f, 1f),
                kit.Surface(new Color(0.05f, 0.02f, 0.1f), new Color(0.06f, 0.02f, 0.1f), E, 0.5f, c), Quaternion.Euler(0, 180, 0)); // a dark screen, so the dancer stands out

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

            // (The big machine's prizes are accessory capsules, made and simulated by ClawGame.)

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
                    // What you can win: accessory capsules (you wear what you win), with the accessory's name
                    for (int k = 0; k < 5; k++)
                    {
                        int idx = (row * 5 + k + (side > 0 ? 3 : 0)) % ViR.Claw.ClawGame.CapsuleAccessories.Length;
                        var cap = ViR.Claw.ClawGame.CapsuleVisual(kit, shelf, "ShelfCapsule", ViR.Claw.ClawGame.CapsuleColors[idx], E, 0.085f);
                        cap.localPosition = new Vector3(-0.6f + k * 0.3f, y + 0.11f, 0);
                        var tag = VisualKit.Text(shelf, ViR.Claw.ClawGame.CapsuleAccessories[idx].ToString().ToUpper(), new Vector3(-0.6f + k * 0.3f, y + 0.012f, 0.205f), 0.022f, Palette.Lemon, 0.28f);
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
