using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace ViR
{
    /// <summary>
    /// Builds the arcade's look from code: cached materials using the ViR shaders, plus
    /// helpers for boxes, neon tubes, glow, text, and particles. Every material is tagged
    /// with an EnvironmentId so the EnvironmentManager can dissolve it.
    /// </summary>
    public class VisualKit
    {
        public readonly Shader surface, glass, grid, additive, screen, airTable;

        readonly Dictionary<string, Material> materials = new Dictionary<string, Material>();

        static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
        static readonly int EmissionColor = Shader.PropertyToID("_EmissionColor");
        static readonly int Rim = Shader.PropertyToID("_Rim");
        static readonly int RimColor = Shader.PropertyToID("_RimColor");
        static readonly int EnvChannel = Shader.PropertyToID("_EnvChannel");
        static readonly int ColorId = Shader.PropertyToID("_Color");
        static readonly int Shape = Shader.PropertyToID("_Shape");
        static readonly int Intensity = Shader.PropertyToID("_Intensity");

        public VisualKit(Shader surface, Shader glass, Shader grid, Shader additive, Shader screen, Shader airTable = null)
        {
            this.airTable = airTable;
            this.surface = surface;
            this.glass = glass;
            this.grid = grid;
            this.additive = additive;
            this.screen = screen;
        }

        // ---------------------------------------------------------------- materials

        public Material Surface(Color baseColor, Color emission, EnvironmentId env, float rim = 0.5f, Color? rimColor = null)
        {
            var rc = rimColor ?? Palette.Purple;
            string key = $"s{baseColor}{emission}{env}{rim}{rc}";
            if (materials.TryGetValue(key, out var m)) return m;
            m = new Material(surface) { name = "Surface" };
            m.SetColor(BaseColor, baseColor);
            m.SetColor(EmissionColor, emission);
            m.SetFloat(Rim, rim);
            m.SetColor(RimColor, rc);
            m.SetFloat(EnvChannel, (float)env);
            return materials[key] = m;
        }

        /// <summary>Solid glowing neon (for tubes, signs, trims).</summary>
        public Material Neon(Color c, EnvironmentId env, float intensity = 1.2f) =>
            Surface(c * 0.3f, Palette.Glow(c, intensity), env, 0.3f, Color.white);

        public Material Glass(Color tint, Color rim, EnvironmentId env, float rimStrength = 1f)
        {
            string key = $"g{tint}{rim}{env}{rimStrength}";
            if (materials.TryGetValue(key, out var m)) return m;
            m = new Material(glass) { name = "Glass" };
            m.SetColor(BaseColor, tint);
            m.SetColor(RimColor, rim);
            m.SetFloat(Rim, rimStrength);
            m.SetFloat(EnvChannel, (float)env);
            return materials[key] = m;
        }

        public enum GlowShape { SoftCircle = 0, Strip = 1, Beam = 2, Trail = 3 }

        public Material Additive(Color c, GlowShape shape, EnvironmentId env, float intensity = 1f)
        {
            string key = $"a{c}{shape}{env}{intensity}";
            if (materials.TryGetValue(key, out var m)) return m;
            m = new Material(additive) { name = "Additive" };
            m.SetColor(ColorId, c);
            m.SetFloat(Shape, (float)shape);
            m.SetFloat(Intensity, intensity);
            m.SetFloat(EnvChannel, (float)env);
            return materials[key] = m;
        }

        public Material Grid(Color line, Color pulse, Color fill, float radius, float cell, EnvironmentId env)
        {
            var m = new Material(grid) { name = "Grid" };
            m.SetColor("_LineColor", line);
            m.SetColor("_PulseColor", pulse);
            m.SetColor("_FillColor", fill);
            m.SetFloat("_Radius", radius);
            m.SetFloat("_CellSize", cell);
            m.SetFloat(EnvChannel, (float)env);
            return m;
        }

        /// <summary>Screens get their own material instance so brightness can be animated per machine.</summary>
        public Material Screen(CabinetStyle style, Color a, Color b, EnvironmentId env)
        {
            var m = new Material(screen) { name = "Screen" };
            m.SetFloat("_Style", (float)style);
            m.SetColor("_ColorA", Palette.Glow(a, 1.2f));
            m.SetColor("_ColorB", Palette.Glow(b, 1.2f));
            m.SetFloat(EnvChannel, (float)env);
            return m;
        }

        // ---------------------------------------------------------------- carpet & prizes

        /// <summary>Optional extras, set by ArcadeManager (older scenes may not have them).</summary>
        public Shader carpet, prizeToy;
        public PrizeLibrary prizeLibrary;

        public Material Carpet(float radius, EnvironmentId env, float scale = 1f)
        {
            string key = $"c{radius}{env}{scale}";
            if (materials.TryGetValue(key, out var m)) return m;
            if (carpet == null) return null;
            m = new Material(carpet) { name = "Carpet" };
            m.SetFloat("_Radius", radius);
            m.SetFloat("_Scale", scale);
            m.SetFloat(EnvChannel, (float)env);
            return materials[key] = m;
        }

        static readonly Color[] PrizeFallbackColors = { Palette.Pink, Palette.Cyan, Palette.Lemon, Palette.Mint, Palette.Purple, Palette.Warm };

        /// <summary>
        /// A prize toy (VelChat-generated, see PrizeLibrary) sitting with its base at <paramref name="pos"/>.
        /// <paramref name="sizeScale"/> multiplies the toy's real-world size. Falls back to a simple
        /// shape if no prizes have been baked.
        /// </summary>
        public GameObject Prize(Transform parent, string name, int index, Vector3 pos, Quaternion rot, float sizeScale, EnvironmentId env)
        {
            if (prizeLibrary != null && prizeLibrary.Count > 0 && prizeToy != null)
            {
                var p = prizeLibrary.prizes[Mathf.Abs(index) % prizeLibrary.Count];
                if (p.mesh != null)
                {
                    string key = $"p{p.id}{env}";
                    if (!materials.TryGetValue(key, out var m))
                    {
                        m = new Material(prizeToy) { name = "Prize_" + p.id, enableInstancing = true };
                        if (p.texture != null) m.SetTexture("_BaseMap", p.texture);
                        m.SetFloat(EnvChannel, (float)env);
                        materials[key] = m;
                    }
                    return MeshObject(parent, name, p.mesh, m, pos, rot, Vector3.one * p.size * sizeScale);
                }
            }
            var col = PrizeFallbackColors[Mathf.Abs(index) % PrizeFallbackColors.Length];
            float s = 0.12f * sizeScale;
            var type = index % 3 == 0 ? PrimitiveType.Cube : (index % 3 == 1 ? PrimitiveType.Sphere : PrimitiveType.Capsule);
            return Primitive(type, parent, name, pos + Vector3.up * s * 0.5f, type == PrimitiveType.Capsule ? new Vector3(s, s * 0.6f, s) : Vector3.one * s,
                Surface(col, col * 0.15f, env, 0.9f, Color.white), rot);
        }

        // ---------------------------------------------------------------- shapes

        /// <summary>Destroy that also works when the world is built in the editor (previews).</summary>
        public static void DestroySafe(Object o)
        {
            if (o == null) return;
            if (Application.isPlaying) Object.Destroy(o);
            else Object.DestroyImmediate(o);
        }

        public static GameObject Primitive(PrimitiveType type, Transform parent, string name, Vector3 localPos, Vector3 localScale,
            Material mat, Quaternion? localRot = null)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = name;
            DestroySafe(go.GetComponent<Collider>());
            var t = go.transform;
            t.SetParent(parent, false);
            t.localPosition = localPos;
            t.localRotation = localRot ?? Quaternion.identity;
            t.localScale = localScale;
            var r = go.GetComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            return go;
        }

        public static GameObject Box(Transform parent, string name, Vector3 pos, Vector3 size, Material mat, Quaternion? rot = null) =>
            Primitive(PrimitiveType.Cube, parent, name, pos, size, mat, rot);

        public static GameObject MeshObject(Transform parent, string name, Mesh mesh, Material mat, Vector3 pos, Quaternion rot, Vector3 scale)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = rot;
            go.transform.localScale = scale;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            return go;
        }

        public static Transform Group(Transform parent, string name, Vector3 localPos = default, Quaternion? rot = null)
        {
            var t = new GameObject(name).transform;
            t.SetParent(parent, false);
            t.localPosition = localPos;
            t.localRotation = rot ?? Quaternion.identity;
            return t;
        }

        /// <summary>A glowing neon tube between two local points, with a soft halo around it.</summary>
        public GameObject NeonTube(Transform parent, Vector3 from, Vector3 to, Color color, EnvironmentId env, float thickness = 0.025f, bool halo = true)
        {
            Vector3 mid = (from + to) * 0.5f;
            Vector3 dir = to - from;
            float len = dir.magnitude;
            var rot = Quaternion.FromToRotation(Vector3.up, dir.normalized);
            var tube = Primitive(PrimitiveType.Cylinder, parent, "NeonTube", mid, new Vector3(thickness, len * 0.5f, thickness), Neon(color, env), rot);
            if (halo)
            {
                var haloMat = Additive(color, GlowShape.Strip, env, 0.9f);
                // Two crossed quads (siblings, so the tube's non-uniform scale doesn't skew them)
                // so the glow reads from any angle. Quad local Y runs along the tube; X is across it.
                for (int i = 0; i < 2; i++)
                    Primitive(PrimitiveType.Quad, parent, "Halo", mid, new Vector3(thickness * 7f, len, 1f), haloMat,
                        rot * Quaternion.Euler(0, i * 90f, 0));
            }
            return tube;
        }

        /// <summary>Neon outline of a rectangle in the local XY plane.</summary>
        public void NeonFrame(Transform parent, Vector3 center, float width, float height, Color color, EnvironmentId env, float thickness = 0.02f)
        {
            float w = width * 0.5f, h = height * 0.5f;
            var a = center + new Vector3(-w, -h); var b = center + new Vector3(w, -h);
            var c = center + new Vector3(w, h); var d = center + new Vector3(-w, h);
            NeonTube(parent, a, b, color, env, thickness);
            NeonTube(parent, b, c, color, env, thickness);
            NeonTube(parent, c, d, color, env, thickness);
            NeonTube(parent, d, a, color, env, thickness);
        }

        public GameObject Ring(Transform parent, string name, Vector3 pos, float radius, Color color, EnvironmentId env, float tube = 0.02f)
        {
            return MeshObject(parent, name, MeshFactory.Torus(1f, tube / radius), Neon(color, env), pos, Quaternion.identity, Vector3.one * radius);
        }

        public GameObject Halo(Transform parent, Vector3 pos, float size, Color color, EnvironmentId env, float intensity = 1f)
        {
            var q = Primitive(PrimitiveType.Quad, parent, "Glow", pos, Vector3.one * size, Additive(color, GlowShape.SoftCircle, env, intensity));
            q.AddComponent<Billboard>();
            return q;
        }

        public GameObject Beam(Transform parent, Vector3 apex, Vector3 direction, float length, float radius, Color color, EnvironmentId env)
        {
            var rot = Quaternion.FromToRotation(Vector3.down, direction.normalized);
            return MeshObject(parent, "LightBeam", MeshFactory.Cone(1f, 1f), Additive(color, GlowShape.Beam, env, 1f),
                apex, rot, new Vector3(radius, length, radius));
        }

        // ---------------------------------------------------------------- text

        /// <summary>
        /// World-space TextMeshPro label. heightMeters is roughly the cap height.
        /// Requires TMP Essential Resources (Window → TextMeshPro → Import TMP Essential Resources).
        /// </summary>
        public static TextMeshPro Text(Transform parent, string text, Vector3 pos, float heightMeters, Color color,
            float width = 2f, bool bold = true, Color? glow = null)
        {
            var go = new GameObject("Text");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            var tmp = go.AddComponent<TextMeshPro>();
            if (tmp.font == null && TMP_Settings.defaultFontAsset == null)
                Debug.LogError("ViR: No TextMeshPro font found. Run Window → TextMeshPro → Import TMP Essential Resources.");
            tmp.text = text;
            tmp.fontSize = heightMeters * 10f; // TMP 3D text: font size 10 ≈ 1 m line
            tmp.color = color;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.textWrappingMode = TextWrappingModes.Normal;
            tmp.fontStyle = bold ? FontStyles.Bold : FontStyles.Normal;
            tmp.rectTransform.sizeDelta = new Vector2(width, heightMeters * 4f);
            if (glow.HasValue && tmp.font != null)
            {
                var m = tmp.fontMaterial; // instance
                m.EnableKeyword(ShaderUtilities.Keyword_Glow);
                m.SetColor(ShaderUtilities.ID_GlowColor, Palette.WithAlpha(glow.Value, 0.6f));
                m.SetFloat(ShaderUtilities.ID_GlowOuter, 0.6f);
                m.SetFloat(ShaderUtilities.ID_GlowPower, 0.6f);
                tmp.outlineWidth = 0.15f;
                tmp.outlineColor = glow.Value;
            }
            return tmp;
        }

        // ---------------------------------------------------------------- particles

        /// <summary>Slow drifting sparkles in a box volume (ambient atmosphere).</summary>
        public ParticleSystem Sparkles(Transform parent, Vector3 pos, Vector3 size, Color a, Color b, EnvironmentId env, int count = 60)
        {
            var go = new GameObject("Sparkles");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            var main = ps.main;
            main.loop = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(4f, 7f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.02f, 0.08f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.02f, 0.06f);
            main.startColor = new ParticleSystem.MinMaxGradient(a, b);
            main.maxParticles = count;
            main.simulationSpace = ParticleSystemSimulationSpace.Local;

            var em = ps.emission;
            em.rateOverTime = count / 5f;

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = size;

            var col = ps.colorOverLifetime;
            col.enabled = true;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0), new GradientColorKey(Color.white, 1) },
                new[] { new GradientAlphaKey(0, 0), new GradientAlphaKey(1, 0.3f), new GradientAlphaKey(0, 1) });
            col.color = g;

            var noise = ps.noise;
            noise.enabled = true;
            noise.strength = 0.05f;
            noise.frequency = 0.3f;

            var r = go.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = Additive(Color.white, GlowShape.SoftCircle, env, 1.4f);
            ps.Play();
            return ps;
        }

        /// <summary>A one-shot burst used for transitions and selection feedback.</summary>
        public ParticleSystem Burst(Transform parent, string name, Color a, Color b)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            var main = ps.main;
            main.loop = false;
            main.playOnAwake = false;
            main.duration = 1f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.8f, 1.6f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.6f, 2.2f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.03f, 0.09f);
            main.startColor = new ParticleSystem.MinMaxGradient(a, b);
            main.maxParticles = 300;
            main.gravityModifier = -0.05f;

            var em = ps.emission;
            em.rateOverTime = 0;
            em.SetBursts(new[] { new ParticleSystem.Burst(0f, 160) });

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Circle;
            shape.radius = 0.6f;
            shape.rotation = new Vector3(90, 0, 0);

            var col = ps.colorOverLifetime;
            col.enabled = true;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0), new GradientColorKey(Color.white, 1) },
                new[] { new GradientAlphaKey(1, 0), new GradientAlphaKey(0, 1) });
            col.color = g;

            var r = go.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = Additive(Color.white, GlowShape.SoftCircle, EnvironmentId.UI, 1.6f);
            return ps;
        }
    }
}
