using UnityEngine;

namespace ViR
{
    /// <summary>
    /// A balance-board replica to stand on: a white rounded board with a grey plate for each foot. Games light
    /// the plates to show where your weight is, or where it should go.
    /// </summary>
    public static class BalanceBoardModel
    {
        /// <summary>Builds the board (top at y 0.055 above pos). Returns the foot plates: [0] on +X, [1] on -X.</summary>
        public static Renderer[] Build(VisualKit kit, Transform parent, string name, Vector3 pos, EnvironmentId env, Material plate, Quaternion? rot = null)
        {
            var g = VisualKit.Group(parent, name, pos, rot ?? Quaternion.identity);
            var white = kit.Surface(new Color(0.94f, 0.94f, 0.96f), new Color(0.05f, 0.05f, 0.06f), env, 0.4f, Color.white);
            VisualKit.Box(g, "Body", new Vector3(0, 0.025f, 0), new Vector3(0.36f, 0.05f, 0.34f), white);
            foreach (float s in new[] { -1f, 1f })
                VisualKit.Primitive(PrimitiveType.Cylinder, g, "End", new Vector3(s * 0.18f, 0.025f, 0), new Vector3(0.34f, 0.025f, 0.34f), white);
            var plates = new Renderer[2];
            for (int p = 0; p < 2; p++)
                plates[p] = VisualKit.Box(g, "FootPlate", new Vector3(p == 0 ? 0.17f : -0.17f, 0.052f, 0), new Vector3(0.24f, 0.006f, 0.27f), plate).GetComponent<Renderer>();
            VisualKit.Primitive(PrimitiveType.Sphere, g, "PowerLight", new Vector3(0, 0.03f, 0.172f), Vector3.one * 0.015f, kit.Neon(Palette.Cyan, env, 1.5f));
            return plates;
        }
    }
}
