using UnityEngine;

namespace ViR
{
    /// <summary>
    /// Thumbstick teleport (solo play): push either stick forward to aim a glowing arc from that
    /// controller, release to jump there. Landing near the play spot snaps you exactly onto it.
    /// Off while two headsets share the room (your virtual position must match your real body there).
    /// </summary>
    public class Teleport : MonoBehaviour
    {
        public float maxRange = 6f;
        public bool Allowed { get; set; } = true;
        /// <summary>Set when someone tries to teleport while it isn't allowed (for a hint).</summary>
        public bool TriedWhileLocked { get; private set; }

        Transform origin;
        LineRenderer arc;
        Transform marker;
        Renderer markerRenderer;
        Material good, bad;
        int aimingHand = -1;
        Vector3 target;
        bool valid;
        Vector3 rigHome;
        bool homeSaved;
        AudioSource sfx;
        AudioClip blip;
        const int Points = 40;

        public void Build(VisualKit kit, Transform arcadeOrigin)
        {
            origin = arcadeOrigin;
            arc = new GameObject("TeleportArc").AddComponent<LineRenderer>();
            arc.transform.SetParent(transform, false);
            arc.sharedMaterial = kit.Additive(Color.white, VisualKit.GlowShape.Trail, EnvironmentId.UI, 1.5f);
            arc.widthMultiplier = 0.02f;
            arc.positionCount = Points;
            arc.useWorldSpace = true;
            arc.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            arc.enabled = false;
            good = kit.Neon(Palette.Mint, EnvironmentId.UI, 1.6f);
            bad = kit.Neon(new Color(1f, 0.25f, 0.2f), EnvironmentId.UI, 1.4f);
            marker = kit.Ring(transform, "TeleportTarget", Vector3.zero, 0.25f, Palette.Mint, EnvironmentId.UI, 0.015f).transform;
            markerRenderer = marker.GetComponent<Renderer>();
            marker.gameObject.AddComponent<Pulse>().amount = 0.1f;
            marker.gameObject.SetActive(false);
            sfx = gameObject.AddComponent<AudioSource>();
            sfx.playOnAwake = false;
            blip = ProceduralAudio.Whoosh(0.35f);
        }

        Transform Rig => Camera.main != null ? Camera.main.transform.root : null;

        void Update()
        {
            TriedWhileLocked = false;
            var ht = HandTracking.Instance;
            if (ht == null || origin == null || !DesktopRig.XRActive) return;

            if (aimingHand < 0)
            {
                for (int h = 0; h < 2; h++)
                {
                    if (StickY(h) > 0.65f && ht.TryGetPointer((HandSide)h, out _))
                    {
                        if (!Allowed) { TriedWhileLocked = true; continue; }
                        aimingHand = h;
                    }
                }
                if (aimingHand < 0) return;
            }

            if (!ht.TryGetPointer((HandSide)aimingHand, out var ray) || !Allowed) { Cancel(); return; }
            Aim(ray);
            if (StickY(aimingHand) < 0.25f)
            {
                if (valid) Jump();
                Cancel();
            }
        }

        static float StickY(int h) =>
            OVRInput.Get(OVRInput.Axis2D.PrimaryThumbstick, h == 0 ? OVRInput.Controller.LTouch : OVRInput.Controller.RTouch).y;

        void Aim(Ray ray)
        {
            float floorY = origin.position.y;
            Vector3 v = ray.direction * 6.5f;
            Vector3 p = ray.origin;
            valid = false;
            int n = 0;
            const float dt = 0.03f;
            for (; n < Points; n++)
            {
                arc.SetPosition(n, p);
                Vector3 nextP = p + v * dt;
                v += Physics.gravity * dt;
                if (nextP.y <= floorY)
                {
                    float f = (p.y - floorY) / Mathf.Max(p.y - nextP.y, 1e-4f);
                    target = Vector3.Lerp(p, nextP, f);
                    target.y = floorY;
                    Vector3 flat = target - Camera.main.transform.position; flat.y = 0;
                    valid = flat.magnitude <= maxRange;
                    n++;
                    break;
                }
                p = nextP;
            }
            for (int i = n; i < Points; i++) arc.SetPosition(i, arc.GetPosition(Mathf.Max(0, n - 1)));

            // Snap onto the play spot when close
            if (valid && (target - origin.position).sqrMagnitude < 0.45f * 0.45f) target = origin.position;

            arc.enabled = true;
            arc.startColor = arc.endColor = valid ? Palette.Mint : new Color(1f, 0.3f, 0.25f);
            marker.gameObject.SetActive(n < Points);
            marker.position = target + Vector3.up * 0.01f;
            markerRenderer.sharedMaterial = valid ? good : bad;
        }

        void Jump()
        {
            var rig = Rig;
            if (rig == null) return;
            if (!homeSaved) { rigHome = rig.position; homeSaved = true; }
            Vector3 head = Camera.main.transform.position;
            Vector3 delta = target - new Vector3(head.x, target.y, head.z);
            rig.position += delta;
            sfx.PlayOneShot(blip, 0.4f);
        }

        void Cancel()
        {
            aimingHand = -1;
            arc.enabled = false;
            marker.gameObject.SetActive(false);
        }

        /// <summary>Back to where your body really is (when a second player joins).</summary>
        public void ResetToHome()
        {
            Cancel();
            if (homeSaved && Rig != null) Rig.position = rigHome;
        }
    }
}
