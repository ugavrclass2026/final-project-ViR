using UnityEngine;

namespace ViR.AirHockey
{
    /// <summary>
    /// The air hockey environment: a neon arena around a full-size table. Root's origin is the table
    /// centre on the floor; side A's end is at +Z (where the host walked up), side B's at -Z.
    /// </summary>
    public static class AirHockeyArena
    {
        public static AirHockeyTableView Build(VisualKit kit, Transform root, TableSpec spec)
        {
            const EnvironmentId E = EnvironmentId.AirHockey;
            Color a = AirHockeyTableBuilder.ColorA, b = AirHockeyTableBuilder.ColorB, c = Palette.Purple;
            float L = spec.length;

            // Floor: a cyan/pink grid that fades out, plus a glowing oval "rink" around the table
            VisualKit.Primitive(PrimitiveType.Plane, root, "ArenaFloor", new Vector3(0, 0.003f, 0), Vector3.one * 0.7f,
                kit.Grid(a, b, Palette.WithAlpha(Palette.Deep, 0.4f), 3.4f, 0.33f, E));
            for (int i = 0; i < 2; i++)
            {
                var rink = kit.Ring(root, "Rink", new Vector3(0, 0.012f + i * 0.002f, 0), 1.0f, i == 0 ? a : b, E, 0.012f);
                rink.transform.localScale = new Vector3(0.9f + i * 0.12f, 1f, (L * 0.5f + 0.75f) + i * 0.12f);
            }

            // Player spots at both ends
            for (int s = 0; s < 2; s++)
            {
                float z = (s == 0 ? 1 : -1) * (L * 0.5f + 0.45f);
                var spot = kit.Ring(root, "PlayerSpot", new Vector3(0, 0.014f, z), 0.3f, s == 0 ? a : b, E, 0.01f);
                spot.AddComponent<Pulse>().amount = 0.05f;
            }

            // Light pylons at the corners
            var pylonMat = kit.Surface(Palette.Deep, Color.black, E, 0.6f, c);
            foreach (float x in new[] { -1.35f, 1.35f })
                foreach (float z in new[] { -1.55f, 1.55f })
                {
                    var p = VisualKit.Group(root, "Pylon", new Vector3(x, 0, z));
                    VisualKit.Box(p, "Column", new Vector3(0, 1.1f, 0), new Vector3(0.12f, 2.2f, 0.12f), pylonMat);
                    Color col = z > 0 ? a : b;
                    kit.NeonTube(p, new Vector3(0, 0.05f, 0.065f), new Vector3(0, 2.15f, 0.065f), col, E, 0.014f);
                    kit.NeonTube(p, new Vector3(0, 0.05f, -0.065f), new Vector3(0, 2.15f, -0.065f), col, E, 0.014f);
                    var orb = VisualKit.Primitive(PrimitiveType.Sphere, p, "Orb", new Vector3(0, 2.32f, 0), Vector3.one * 0.13f, kit.Neon(col, E, 1.4f));
                    orb.AddComponent<Bobber>().amplitude = 0.03f;
                    kit.Halo(orb.transform, Vector3.zero, 5f, col, E, 0.55f);
                    // Light spills down and AWAY from the table: beams crossing the players' view would wash out the puck.
                    var beam = VisualKit.Group(p, "Beam", new Vector3(0, 2.25f, 0));
                    kit.Beam(beam, Vector3.zero, new Vector3(Mathf.Sign(x) * 0.35f, -1f, Mathf.Sign(z) * 0.25f), 2.2f, 0.4f, col, E);
                    var sw = beam.gameObject.AddComponent<Sweeper>();
                    sw.angle = 6f;
                    sw.phase = x + z;
                }

            // Overhead halo rings (no beams over the table)
            var halo = VisualKit.Group(root, "HaloRig", new Vector3(0, 2.6f, 0));
            kit.Ring(halo, "HaloOuter", Vector3.zero, 1.25f, c, E, 0.025f).AddComponent<Spinner>().degreesPerSecond = new Vector3(0, 10, 0);
            kit.Ring(halo, "HaloInner", new Vector3(0, 0.06f, 0), 0.95f, a, E, 0.015f).AddComponent<Spinner>().degreesPerSecond = new Vector3(0, -14, 0);

            // Floating title on both sides
            for (int s = 0; s < 2; s++)
            {
                var title = VisualKit.Text(root, "AIR HOCKEY", new Vector3(s == 0 ? -1.35f : 1.35f, 2.75f, 0), 0.2f, Palette.White, 2.4f, true, s == 0 ? a : b);
                title.transform.localRotation = Quaternion.Euler(0, s == 0 ? -90 : 90, 0);
                title.gameObject.AddComponent<Bobber>().amplitude = 0.04f;
            }

            kit.Sparkles(root, new Vector3(0, 1.5f, 0), new Vector3(3.2f, 2.4f, 3.6f), a, b, E, 70);

            var tableRoot = VisualKit.Group(root, "Table");
            return AirHockeyTableBuilder.Build(kit, tableRoot, spec, E, interactive: true);
        }
    }
}
