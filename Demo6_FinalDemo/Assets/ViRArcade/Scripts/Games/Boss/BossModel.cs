using System;
using System.Threading.Tasks;
using GLTFast;
using GLTFast.Logging;
using GLTFast.Materials;
using GLTFast.Schema;
using UnityEngine;

namespace ViR.Mini
{
    /// <summary>
    /// A boss's body. The real one is the AI's 3D model (a GLB from VelChat's TRELLIS, loaded with glTFast and drawn
    /// with the arcade's PrizeToy shader so it fades with the room); until it arrives, or if it never does, a
    /// stand-in is built from parts in the boss's colours: body, head, glowing eyes, horns, maybe wings and spikes.
    /// </summary>
    public static class BossModel
    {
        /// <summary>Every glTF material becomes this one material (no glTF shaders needed in the build).</summary>
        class OneMaterial : IMaterialGenerator
        {
            readonly UnityEngine.Material mat;
            public OneMaterial(UnityEngine.Material m) => mat = m;
            public UnityEngine.Material GetDefaultMaterial(bool pointsSupport = false) => mat;
            public UnityEngine.Material GenerateMaterial(MaterialBase gltfMaterial, IGltfReadable gltf, bool pointsSupport = false) => mat;
            public void SetLogger(ICodeLogger logger) { }
        }

        /// <summary>A loaded model: its object, and the importer that owns its meshes and textures (dispose with it).</summary>
        public class Loaded : IDisposable
        {
            public GameObject root;
            public GltfImport import;
            public void Dispose()
            {
                if (root != null) VisualKit.DestroySafe(root);
                import?.Dispose();
                root = null; import = null;
            }
        }

        /// <summary>
        /// Builds the model from GLB bytes under <paramref name="parent"/>: feet at the parent's origin, facing +Z,
        /// its biggest side <paramref name="size"/> metres. Null if the file can't be read.
        /// </summary>
        public static async Task<Loaded> FromGlb(byte[] glb, VisualKit kit, Transform parent, EnvironmentId env, float size)
        {
            if (glb == null || glb.Length < 20 || kit.prizeToy == null) return null;
            var mat = new UnityEngine.Material(kit.prizeToy) { name = "BossSkin" };
            mat.SetFloat("_EnvChannel", (float)env);
            mat.SetFloat("_Rim", 0.35f);
            var import = new GltfImport(materialGenerator: new OneMaterial(mat));
            bool ok;
            try { ok = await import.Load(glb); }
            catch (Exception) { ok = false; }
            if (!ok || parent == null) { import.Dispose(); return null; }
            var meshes = import.GetMeshes();
            if (meshes == null || meshes.Length == 0) { import.Dispose(); return null; }
            if (import.TextureCount > 0) mat.SetTexture("_BaseMap", import.GetTexture(0));

            var root = new GameObject("BossModel");
            root.transform.SetParent(parent, false);
            var holder = new GameObject("Mesh").transform;
            holder.SetParent(root.transform, false);
            var bounds = new Bounds();
            bool first = true;
            foreach (var mesh in meshes)
            {
                if (mesh == null) continue;
                var go = new GameObject(mesh.name);
                go.transform.SetParent(holder, false);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var r = go.AddComponent<MeshRenderer>();
                var mats = new UnityEngine.Material[Mathf.Max(1, mesh.subMeshCount)];
                for (int i = 0; i < mats.Length; i++) mats[i] = mat;
                r.sharedMaterials = mats;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                if (first) { bounds = mesh.bounds; first = false; }
                else bounds.Encapsulate(mesh.bounds);
            }
            float s = size / Mathf.Max(bounds.size.x, bounds.size.y, bounds.size.z, 1e-4f);
            holder.localScale = Vector3.one * s;
            holder.localPosition = -new Vector3(bounds.center.x, bounds.min.y, bounds.center.z) * s;
            return new Loaded { root = root, import = import };
        }

        /// <summary>The stand-in body, built from parts in the boss's colours (feet at the parent's origin, facing +Z).</summary>
        public static GameObject StandIn(VisualKit kit, Transform parent, BossSheet sheet, EnvironmentId env, float size)
        {
            var el = sheet.Element;
            Color main = sheet.Tint, glow = BossRules.ElementColor(el);
            string look = ((sheet.look ?? "") + " " + (sheet.name ?? "")).ToLowerInvariant();
            int h = 7;
            foreach (char c in sheet.name ?? "") h = h * 31 + c;
            var rng = new System.Random(h);

            var root = VisualKit.Group(parent, "StandIn", Vector3.zero);
            var skin = kit.Surface(main, main * 0.2f, env, 0.9f, glow);
            var dark = kit.Surface(main * 0.35f, Color.black, env, 0.7f, glow);
            var neon = kit.Neon(glow, env, 1.6f);
            float k = size / 1.8f; // designed 1.8 m tall
            var body = VisualKit.Group(root, "Body", Vector3.zero);
            body.localScale = Vector3.one * k;

            bool blob = look.Contains("slime") || look.Contains("jelly") || look.Contains("cloud") || look.Contains("ghost") || look.Contains("smoke");
            bool robot = look.Contains("robot") || look.Contains("mech") || look.Contains("armor") || look.Contains("chrome") || look.Contains("clockwork") || look.Contains("cyber");
            bool wings = look.Contains("wing") || look.Contains("moth") || look.Contains("owl") || look.Contains("bat") || look.Contains("dragon") || look.Contains("feather") || rng.Next(3) == 0;
            bool spikes = look.Contains("spike") || look.Contains("crystal") || look.Contains("thorn") || look.Contains("ice") || rng.Next(2) == 0;
            var torsoShape = robot ? PrimitiveType.Cube : PrimitiveType.Sphere;

            // Legs (not for floaty ones), torso, belly glow
            if (!blob)
                foreach (float sx in new[] { -1f, 1f })
                {
                    VisualKit.Primitive(PrimitiveType.Capsule, body, "Leg", new Vector3(sx * 0.25f, 0.3f, 0), new Vector3(0.24f, 0.3f, 0.24f), dark);
                    VisualKit.Primitive(PrimitiveType.Sphere, body, "Foot", new Vector3(sx * 0.27f, 0.06f, 0.08f), new Vector3(0.28f, 0.12f, 0.36f), dark);
                }
            float torsoY = blob ? 0.6f : 0.95f;
            VisualKit.Primitive(torsoShape, body, "Torso", new Vector3(0, torsoY, 0), blob ? new Vector3(0.95f, 1.0f, 0.85f) : new Vector3(0.78f, 0.82f, 0.62f), skin);
            VisualKit.Primitive(PrimitiveType.Sphere, body, "Belly", new Vector3(0, torsoY - 0.05f, 0.24f), new Vector3(0.42f, 0.46f, 0.2f), neon);
            // Arms with claws
            foreach (float sx in new[] { -1f, 1f })
            {
                var arm = VisualKit.Group(body, "Arm", new Vector3(sx * 0.45f, torsoY + 0.2f, 0.02f), Quaternion.Euler(0, 0, sx * 25f));
                VisualKit.Primitive(robot ? PrimitiveType.Cube : PrimitiveType.Capsule, arm, "Upper", new Vector3(sx * 0.1f, -0.22f, 0), new Vector3(0.17f, 0.25f, 0.17f), skin);
                for (int c = 0; c < 3; c++)
                    VisualKit.Primitive(PrimitiveType.Cylinder, arm, "Claw", new Vector3(sx * 0.12f + (c - 1) * 0.04f, -0.5f, 0.05f), new Vector3(0.025f, 0.06f, 0.025f), neon, Quaternion.Euler(20, 0, 0));
            }
            // Head, eyes, mouth, horns
            float headY = torsoY + (blob ? 0.55f : 0.62f);
            var head = VisualKit.Group(body, "Head", new Vector3(0, headY, 0.05f));
            VisualKit.Primitive(robot ? PrimitiveType.Cube : PrimitiveType.Sphere, head, "Skull", Vector3.zero, new Vector3(0.5f, 0.42f, 0.46f), skin);
            int eyes = look.Contains("third eye") || look.Contains("three") ? 3 : 2;
            for (int e = 0; e < eyes; e++)
            {
                float ex = eyes == 3 ? (e - 1) * 0.13f : (e == 0 ? -0.11f : 0.11f);
                float ey = eyes == 3 && e == 1 ? 0.12f : 0.04f;
                VisualKit.Primitive(PrimitiveType.Sphere, head, "Eye", new Vector3(ex, ey, 0.21f), Vector3.one * 0.09f, kit.Neon(Palette.White, env, 2f));
                VisualKit.Primitive(PrimitiveType.Sphere, head, "Pupil", new Vector3(ex, ey, 0.25f), Vector3.one * 0.045f, kit.Neon(glow, env, 2.5f));
            }
            VisualKit.Box(head, "Mouth", new Vector3(0, -0.11f, 0.22f), new Vector3(0.26f, 0.05f, 0.02f), kit.Neon(glow * 0.6f, env, 1f));
            foreach (float sx in new[] { -1f, 1f })
                VisualKit.Primitive(PrimitiveType.Cylinder, head, "Horn", new Vector3(sx * 0.17f, 0.25f, -0.02f), new Vector3(0.05f, 0.14f, 0.05f), neon, Quaternion.Euler(-15, 0, -sx * 25f));
            // Wings
            if (wings)
                foreach (float sx in new[] { -1f, 1f })
                {
                    var w = VisualKit.Group(body, "Wing", new Vector3(sx * 0.3f, torsoY + 0.35f, -0.3f), Quaternion.Euler(10, -sx * 30f, sx * 30f));
                    VisualKit.Box(w, "Membrane", new Vector3(sx * 0.45f, 0.15f, 0), new Vector3(0.9f, 0.55f, 0.02f), kit.Glass(Palette.WithAlpha(glow, 0.45f), glow, env, 1.4f));
                    kit.NeonTube(w, Vector3.zero, new Vector3(sx * 0.9f, 0.4f, 0), glow, env, 0.02f, halo: false);
                }
            // Back spikes
            if (spikes)
                for (int i = 0; i < 4; i++)
                    VisualKit.Primitive(PrimitiveType.Cylinder, body, "Spike", new Vector3(0, torsoY + 0.35f - i * 0.18f, -0.3f - i * 0.02f), new Vector3(0.07f, 0.12f, 0.07f), neon, Quaternion.Euler(-60, 0, 0));
            // Tail
            if (!blob)
                for (int i = 0; i < 4; i++)
                    VisualKit.Primitive(PrimitiveType.Sphere, body, "Tail", new Vector3(0, 0.45f - i * 0.08f, -0.35f - i * 0.16f), Vector3.one * (0.22f - i * 0.04f), i == 3 ? neon : skin);
            kit.Halo(root, new Vector3(0, torsoY * k, 0.25f * k), 1.2f * k, glow, env, 0.25f);
            return root.gameObject;
        }
    }
}
