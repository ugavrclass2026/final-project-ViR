using UnityEngine;

namespace ViR
{
    /// <summary>
    /// Pressing buttons, from any input:
    ///   • Touch a button with your index fingertip (hand tracking).
    ///   • Aim at it (controller, or a hand held out in front) and pull the trigger / pinch.
    /// The beam only appears while it's on a button, so it never clutters the view. Hand aiming is off in
    /// games (<see cref="HandRays"/>), where pinching grabs things.
    /// Runs before Locomotion so a pinch on a button never also moves you.
    /// </summary>
    [DefaultExecutionOrder(-50)]
    public class ControllerPointer : MonoBehaviour
    {
        /// <summary>Aim-and-pinch with bare hands (menus and the arcade; off in games).</summary>
        public static bool HandRays = true;

        public float maxDistance = 5f;
        readonly LineRenderer[] beams = new LineRenderer[2];
        readonly Transform[] dots = new Transform[2];
        readonly bool[] triggerHeld = new bool[2];
        readonly Transform[] pads = new Transform[2];
        AudioSource click;
        AudioClip clickClip;

        /// <summary>True while this hand's pointer is on a button (games ignore the trigger then).</summary>
        public static readonly bool[] OnButton = new bool[2];

        public void Build(VisualKit kit)
        {
            var mat = kit.Additive(Color.white, VisualKit.GlowShape.Trail, EnvironmentId.UI, 1.4f);
            for (int h = 0; h < 2; h++)
            {
                var lr = new GameObject("PointerBeam").AddComponent<LineRenderer>();
                lr.transform.SetParent(transform, false);
                lr.sharedMaterial = mat;
                lr.positionCount = 2;
                lr.widthMultiplier = 0.008f;
                lr.useWorldSpace = true;
                lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                lr.enabled = false;
                beams[h] = lr;
                var dot = VisualKit.Primitive(PrimitiveType.Sphere, transform, "PointerDot", Vector3.zero, Vector3.one * 0.025f, kit.Neon(Palette.Lemon, EnvironmentId.UI, 1.8f));
                dot.SetActive(false);
                dots[h] = dot.transform;
            }
            // Visible neon controllers (the arcade is fully virtual, so you need to see what you hold)
            for (int h = 0; h < 2; h++)
            {
                var c = VisualKit.Group(transform, h == 0 ? "LeftController" : "RightController");
                var col = h == 0 ? Palette.Cyan : Palette.Pink;
                VisualKit.Primitive(PrimitiveType.Capsule, c, "Grip", new Vector3(0, -0.035f, -0.04f), new Vector3(0.032f, 0.05f, 0.032f),
                    kit.Neon(new Color(0.12f, 0.1f, 0.2f), EnvironmentId.UI, 0.4f), Quaternion.Euler(-30, 0, 0));
                kit.Ring(c, "Halo", new Vector3(0, 0.005f, 0f), 0.04f, col, EnvironmentId.UI, 0.006f);
                VisualKit.Primitive(PrimitiveType.Sphere, c, "Tip", new Vector3(0, 0, 0.02f), Vector3.one * 0.012f, kit.Neon(col, EnvironmentId.UI, 1.6f));
                c.gameObject.SetActive(false);
                pads[h] = c;
            }
            click = gameObject.AddComponent<AudioSource>();
            click.playOnAwake = false;
            clickClip = ProceduralAudio.Confirm();
        }

        readonly System.Collections.Generic.List<PokeButton> scratch = new System.Collections.Generic.List<PokeButton>();

        void Update()
        {
            var ht = HandTracking.Instance;
            for (int h = 0; h < 2; h++)
            {
                if (pads[h] != null)
                {
                    var a = ht != null ? ht.Anchor(h) : null;
                    bool show = a != null && DesktopRig.XRActive && ht.Get((HandSide)h).isController;
                    if (show) pads[h].SetPositionAndRotation(a.position, a.rotation);
                    if (pads[h].gameObject.activeSelf != show) pads[h].gameObject.SetActive(show);
                }
                OnButton[h] = false;
                if (beams[h] == null) continue;
                var s = ht != null ? ht.Get((HandSide)h) : default;

                // Fingertip touch (hands): any visible button
                if (s.tracked && !s.isController && DesktopRig.XRActive)
                {
                    scratch.Clear();
                    scratch.AddRange(PokeButton.Active);
                    foreach (var b in scratch)
                        if (b != null && b.ignoreHand != h && b.Check(s.indexTip)) click.PlayOneShot(clickClip, 0.4f);
                }

                Ray ray = default;
                bool aim = ht != null && (s.isController ? ht.TryGetPointer((HandSide)h, out ray) : HandRays && ht.TryGetAimRay((HandSide)h, out ray));
                if (!aim) { beams[h].enabled = false; dots[h].gameObject.SetActive(false); triggerHeld[h] = false; continue; }

                PokeButton best = null;
                float bestT = maxDistance;
                foreach (var b in PokeButton.Active)
                {
                    if (b == null || !b.isActiveAndEnabled || (!s.isController && b.ignoreHand == h)) continue;
                    Vector3 to = b.transform.position - ray.origin;
                    float t = Vector3.Dot(to, ray.direction);
                    if (t < 0.05f || t > bestT) continue;
                    float miss = (to - ray.direction * t).magnitude;
                    if (miss < Mathf.Max(0.07f, b.radius * 1.4f)) { best = b; bestT = t; }
                }

                bool trigger = triggerHeld[h] ? s.pinch > 0.4f : s.pinch > (s.isController ? 0.75f : 0.85f);
                bool pressedNow = trigger && !triggerHeld[h];
                triggerHeld[h] = trigger;

                var lr = beams[h];
                if (best != null)
                {
                    OnButton[h] = true;
                    best.Hover();
                    lr.enabled = true;
                    lr.SetPosition(0, ray.origin);
                    lr.SetPosition(1, best.transform.position);
                    lr.startColor = lr.endColor = Palette.Lemon;
                    dots[h].gameObject.SetActive(true);
                    dots[h].position = best.transform.position;
                    if (pressedNow && best.Press())
                    {
                        click.PlayOneShot(clickClip, 0.4f);
                        if (s.isController)
                        {
                            var c = h == 0 ? OVRInput.Controller.LTouch : OVRInput.Controller.RTouch;
                            OVRInput.SetControllerVibration(0.4f, 0.4f, c);
                            CancelInvoke(nameof(StopBuzz));
                            Invoke(nameof(StopBuzz), 0.05f);
                        }
                    }
                }
                else
                {
                    dots[h].gameObject.SetActive(false);
                    lr.enabled = trigger && s.isController;
                    if (trigger)
                    {
                        lr.SetPosition(0, ray.origin);
                        lr.SetPosition(1, ray.origin + ray.direction * 1.2f);
                        lr.startColor = lr.endColor = Palette.WithAlpha(Palette.Cyan, 0.4f);
                    }
                }
            }
        }

        void StopBuzz()
        {
            OVRInput.SetControllerVibration(0, 0, OVRInput.Controller.LTouch);
            OVRInput.SetControllerVibration(0, 0, OVRInput.Controller.RTouch);
        }
    }
}
