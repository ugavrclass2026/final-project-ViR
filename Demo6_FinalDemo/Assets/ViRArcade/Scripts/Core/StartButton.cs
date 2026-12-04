using UnityEngine;

namespace ViR
{
    /// <summary>
    /// A real arcade START button: a dark housing with a big glowing round button and its label printed on
    /// the housing. Built into each game (on its counter, rail, deck or a post), never floating in the air.
    /// The group's +Z points at the player; tilt it with rot so the top faces them.
    /// </summary>
    public static class StartButton
    {
        public static PokeButton Build(VisualKit kit, Transform parent, Vector3 pos, Quaternion rot, EnvironmentId env, Color col, string text = "START")
        {
            var g = VisualKit.Group(parent, "StartButton", pos, rot);
            var dark = kit.Surface(new Color(0.06f, 0.04f, 0.1f), Color.black, env, 0.6f, col);
            VisualKit.Box(g, "Housing", new Vector3(0, -0.02f, 0.01f), new Vector3(0.16f, 0.04f, 0.15f), dark);
            VisualKit.Primitive(PrimitiveType.Cylinder, g, "Bezel", new Vector3(0, 0.002f, -0.012f), new Vector3(0.095f, 0.004f, 0.095f), kit.Surface(Palette.Cream, Color.black, env, 0.8f, Color.white));
            var go = VisualKit.Primitive(PrimitiveType.Cylinder, g, "Button_" + text, new Vector3(0, 0.012f, -0.012f), new Vector3(0.075f, 0.012f, 0.075f), kit.Neon(col, env, 1.3f));
            var b = go.AddComponent<PokeButton>();
            b.radius = 0.06f;
            var label = VisualKit.Text(g, text, new Vector3(0, 0.001f, 0.058f), 0.022f, Palette.White, 0.16f, true, col);
            label.transform.localRotation = Quaternion.Euler(90, 180, 0); // printed on the housing, reads right way up from where you stand
            b.label = label;
            return b;
        }

        /// <summary>A START button on top of a post standing on the floor (local floor point, +Z toward the player).</summary>
        public static PokeButton OnPost(VisualKit kit, Transform parent, Vector3 floor, float height, float yaw, EnvironmentId env, Color col, string text = "START")
        {
            var post = VisualKit.Group(parent, "StartPost", floor, Quaternion.Euler(0, yaw, 0));
            var dark = kit.Surface(new Color(0.06f, 0.04f, 0.1f), Color.black, env, 0.6f, col);
            VisualKit.Box(post, "Base", new Vector3(0, 0.015f, 0), new Vector3(0.22f, 0.03f, 0.22f), dark);
            VisualKit.Box(post, "Pole", new Vector3(0, height * 0.5f, 0), new Vector3(0.05f, height, 0.05f), dark);
            kit.NeonTube(post, new Vector3(0, 0.03f, 0.027f), new Vector3(0, height - 0.05f, 0.027f), col, env, 0.008f, halo: false);
            return Build(kit, post, new Vector3(0, height + 0.02f, 0), Quaternion.Euler(30f, 0, 0), env, col, text);
        }
    }
}
