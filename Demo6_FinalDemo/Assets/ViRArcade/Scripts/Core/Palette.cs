using UnityEngine;

namespace ViR
{
    /// <summary>The arcade's colour language. Use these instead of ad-hoc colours.</summary>
    public static class Palette
    {
        public static readonly Color Purple = new Color(0.58f, 0.22f, 1f);
        public static readonly Color Cyan = new Color(0.1f, 0.92f, 1f);
        public static readonly Color Pink = new Color(1f, 0.25f, 0.72f);
        public static readonly Color Blue = new Color(0.22f, 0.42f, 1f);
        public static readonly Color Warm = new Color(1f, 0.62f, 0.2f);
        public static readonly Color Lemon = new Color(1f, 0.92f, 0.35f);
        public static readonly Color Mint = new Color(0.35f, 1f, 0.7f);
        public static readonly Color White = new Color(1f, 0.97f, 1f);

        public static readonly Color Deep = new Color(0.07f, 0.03f, 0.14f);
        public static readonly Color Plum = new Color(0.2f, 0.08f, 0.32f);
        public static readonly Color Midnight = new Color(0.05f, 0.06f, 0.18f);
        public static readonly Color Cream = new Color(0.98f, 0.9f, 0.85f);

        public static Color Glow(Color c, float intensity = 1.3f) => new Color(c.r * intensity, c.g * intensity, c.b * intensity, 1f);
        public static Color WithAlpha(Color c, float a) => new Color(c.r, c.g, c.b, a);
    }
}
