using System.Collections.Generic;
using UnityEngine;

namespace ViR
{
    /// <summary>
    /// One instance of the rigged player avatar (Resources/Avatar/VRPlayerAvatar): yours, your friend's,
    /// or a reflection in the photo booth mirror. Restyles the imported materials with the arcade's
    /// NeonSurface shader (the arcade has no scene lights) while keeping the material names that
    /// <see cref="AvatarAppearance"/> uses to tint skin, hair, eyes and shirt.
    /// </summary>
    public class AvatarRig
    {
        public const string PrefabPath = "Avatar/VRPlayerAvatar";

        public readonly GameObject root;
        public readonly AvatarAppearance appearance;
        /// <summary>Null on mirror reflections (they copy another rig's pose instead).</summary>
        public readonly AvatarVRTracking tracking;
        /// <summary>Every transform under the root, in a fixed order (for copying poses between rigs).</summary>
        public readonly Transform[] bones;
        readonly Transform skeleton;
        /// <summary>Increases whenever the appearance changes (mirrors compare it to stay in sync).</summary>
        public int AppearanceVersion { get; private set; }
        public bool Visible => root != null && root.activeSelf;

        static GameObject prefab;
        static readonly Dictionary<string, Material> placeholders = new Dictionary<string, Material>();
        static readonly Dictionary<EnvironmentId, Dictionary<string, Material>> materialSets = new Dictionary<EnvironmentId, Dictionary<string, Material>>();

        // Untinted parts keep the model's own colours (glTF linear factors → sRGB).
        static readonly Dictionary<string, Color> FixedColors = new Dictionary<string, Color>
        {
            { "white", new Color(0.96f, 0.95f, 0.94f) },
            { "dark", new Color(0.022f, 0.018f, 0.018f).gamma },
            { "mouth", new Color(0.178f, 0.070f, 0.048f).gamma },
            { "shoes", new Color(0.022f, 0.033f, 0.028f).gamma },
            { "pants", new Color(0.047f, 0.060f, 0.070f).gamma },
            { "blush", new Color(1f, 0.56f, 0.62f) },
            { "eyeblack", new Color(0.015f, 0.012f, 0.02f) },
            { "accent", new Color(1f, 0.32f, 0.62f) },
            { "accent2", new Color(0.2f, 0.85f, 1f) },
            { "accent3", new Color(1f, 0.92f, 0.4f) },
            { "frame", new Color(0.08f, 0.06f, 0.1f) },
            { "lens", new Color(0.02f, 0.02f, 0.05f) },
            { "gold", new Color(1f, 0.76f, 0.22f) },
            { "pearl", new Color(0.97f, 0.95f, 0.9f) },
        };

        public static bool Available => LoadPrefab() != null;

        static GameObject LoadPrefab()
        {
            if (prefab == null) prefab = Resources.Load<GameObject>(PrefabPath);
            return prefab;
        }

        /// <param name="tracked">False for a mirror reflection: no tracking component.</param>
        /// <param name="env">Shader channel: UI (never dissolves) for players, Arcade for the booth reflection.</param>
        public static AvatarRig Create(VisualKit kit, Transform parent, string name, bool tracked, EnvironmentId env)
        {
            var p = LoadPrefab();
            if (p == null) { Debug.LogError("ViR: avatar prefab missing at Resources/" + PrefabPath); return null; }
            var go = Object.Instantiate(p, parent, false);
            go.name = name;
            return new AvatarRig(kit, go, tracked, env);
        }

        AvatarRig(VisualKit kit, GameObject go, bool tracked, EnvironmentId env)
        {
            root = go;
            appearance = go.GetComponent<AvatarAppearance>();
            tracking = go.GetComponent<AvatarVRTracking>();
            if (!tracked && tracking != null)
            {
                VisualKit.DestroySafe(tracking);
                tracking = null;
            }
            // Our own round, simple character on the supplied skeleton
            AvatarModel.Build(go, role =>
            {
                if (!placeholders.TryGetValue(role, out var m) || m == null) placeholders[role] = m = new Material(kit.surface) { name = role };
                return m;
            });
            Restyle(kit, env);
            bones = go.GetComponentsInChildren<Transform>(true);
            foreach (var b in bones) if (b.name == "AvatarSkeleton") { skeleton = b; break; }
            appearance?.Apply();
        }

        void Restyle(VisualKit kit, EnvironmentId env)
        {
            if (!materialSets.TryGetValue(env, out var set)) materialSets[env] = set = new Dictionary<string, Material>();
            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
            {
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.receiveShadows = false;
                var mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++)
                {
                    string role = mats[i] != null ? mats[i].name.Split('.')[0].Replace(" (Instance)", "").ToLowerInvariant() : "white";
                    if (!set.TryGetValue(role, out var m) || m == null)
                    {
                        m = new Material(kit.surface) { name = role };
                        m.SetColor("_BaseColor", FixedColors.TryGetValue(role, out var c) ? c : Color.white);
                        m.SetColor("_EmissionColor", role == "eyes" || role == "white" ? new Color(0.05f, 0.05f, 0.06f) : role == "blush" ? new Color(0.12f, 0.03f, 0.05f) : Color.black);
                        m.SetFloat("_Rim", role == "skin" ? 0.25f : role == "eyeblack" ? 0.12f : 0.35f);
                        m.SetColor("_RimColor", Palette.Purple);
                        m.SetFloat("_EnvChannel", (float)env);
                        set[role] = m;
                    }
                    mats[i] = m;
                }
                r.sharedMaterials = mats;
            }
        }

        public string Export() => appearance != null ? appearance.ExportSettings() : "";

        public void Import(string json)
        {
            if (appearance == null || string.IsNullOrEmpty(json) || json == Export()) return;
            appearance.ImportSettings(json);
            AppearanceVersion++;
        }

        /// <summary>Call after changing <see cref="appearance"/> fields directly.</summary>
        public void ApplyAppearance()
        {
            appearance?.Apply();
            AppearanceVersion++;
        }

        /// <summary>Puts the whole rig (and anything added under it later stays as built) on one layer.</summary>
        public void SetLayer(int layer)
        {
            if (root == null) return;
            foreach (var t in root.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = layer;
        }

        public void SetVisible(bool on)
        {
            if (root != null && root.activeSelf != on) root.SetActive(on);
        }

        /// <summary>The body size <see cref="AvatarVRTracking.Calibrate"/> fitted to the player's height.</summary>
        public float SkeletonScale
        {
            get => skeleton != null ? skeleton.localScale.x : 1f;
            set { if (skeleton != null && value > 0f) skeleton.localScale = Vector3.one * Mathf.Clamp(value, 0.5f, 2f); }
        }

        /// <summary>
        /// Copies <paramref name="source"/>'s pose onto this rig as seen in a mirror: the root goes to
        /// the source's pose expressed in <paramref name="from"/>'s space, under a parent whose scale
        /// reflects it; every bone copies its local transform. Both rigs come from the same prefab.
        /// </summary>
        public void CopyPose(AvatarRig source, Transform from)
        {
            if (source == null || source.bones.Length != bones.Length) return;
            var s = source.root.transform;
            root.transform.SetLocalPositionAndRotation(from.InverseTransformPoint(s.position), Quaternion.Inverse(from.rotation) * s.rotation);
            for (int i = 1; i < bones.Length; i++)
            {
                var a = source.bones[i];
                var b = bones[i];
                if (a == null || b == null) continue;
                b.SetLocalPositionAndRotation(a.localPosition, a.localRotation);
                b.localScale = a.localScale;
                if (b.gameObject.activeSelf != a.gameObject.activeSelf) b.gameObject.SetActive(a.gameObject.activeSelf);
            }
        }
    }
}
