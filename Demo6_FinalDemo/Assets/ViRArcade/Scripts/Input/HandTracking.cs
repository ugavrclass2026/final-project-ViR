using UnityEngine;
using UnityEngine.InputSystem;

namespace ViR
{
    public enum HandSide { Left = 0, Right = 1 }

    /// <summary>One hand this frame, in world space.</summary>
    public struct HandSample
    {
        public bool tracked;
        public bool isController;
        public Vector3 palm;          // centre of the palm (hand tracking) or the controller grip
        public Vector3 pinchPoint;    // between thumb and index tips
        public Vector3 indexTip;
        /// <summary>0 = open hand, 1 = fist. From finger curl (hands) or the grip button (controllers).</summary>
        public float grip;
        /// <summary>0..1 thumb-index pinch (hands) or the trigger (controllers).</summary>
        public float pinch;
        public float GrabStrength => Mathf.Max(grip, pinch);
    }

    /// <summary>
    /// Hands for every game, from whatever is available:
    ///   Quest hand tracking (OVRHand + OVRSkeleton, OpenXR hand skeleton): grip from finger curl, pinch from Meta.
    ///   Quest Touch controllers: grip button / trigger.
    ///   Editor without a headset: the mouse is the right hand (see <see cref="desktopPlane"/>).
    /// Games never talk to the Meta SDK directly.
    /// </summary>
    [DefaultExecutionOrder(-110)] // before ArcadeNavigationInput reads pinches
    public class HandTracking : MonoBehaviour
    {
        public static HandTracking Instance { get; private set; }

        public OVRHand[] hands = new OVRHand[2];
        public OVRSkeleton[] skeletons = new OVRSkeleton[2];
        public Transform[] anchors = new Transform[2];

        /// <summary>Editor: the mouse hand moves on this plane (e.g. the air hockey table). Null = 1 m in front of the camera.</summary>
        public static Plane? desktopPlane;
        /// <summary>Set by games that use pinch themselves, so it doesn't also mean "select" in menus.</summary>
        public static bool suppressMenuPinch;

        readonly HandSample[] samples = new HandSample[2];
        Camera cam;

        public HandSample Get(HandSide side) => samples[(int)side];

        void Awake()
        {
            Instance = this;
            AutoWire();
        }

        void AutoWire()
        {
            foreach (var h in FindObjectsByType<OVRHand>(FindObjectsInactive.Include))
            {
                var parent = h.transform.parent;
                int i = (parent != null && parent.name.Contains("Left")) || h.name.Contains("Left") ? 0 : 1;
                var sk = h.GetComponent<OVRSkeleton>();
                if (sk != null) i = sk.GetSkeletonType() == OVRSkeleton.SkeletonType.XRHandLeft || sk.GetSkeletonType() == OVRSkeleton.SkeletonType.HandLeft ? 0 : 1;
                hands[i] = h;
                skeletons[i] = sk;
            }
            var rig = FindAnyObjectByType<OVRCameraRig>();
            if (rig != null)
            {
                anchors[0] = rig.transform.Find("TrackingSpace/LeftHandAnchor");
                anchors[1] = rig.transform.Find("TrackingSpace/RightHandAnchor");
            }
        }

        void Update()
        {
            if (cam == null) cam = Camera.main;
            if (!DesktopRig.XRActive) { UpdateDesktop(); return; }
            for (int i = 0; i < 2; i++) samples[i] = Sample(i);
        }

        HandSample Sample(int i)
        {
            var controller = i == 0 ? OVRInput.Controller.LTouch : OVRInput.Controller.RTouch;
            bool controllerActive = (OVRInput.GetActiveController() & controller) != 0 && OVRInput.IsControllerConnected(controller);
            if (controllerActive && anchors[i] != null)
            {
                var a = anchors[i];
                Vector3 gripPos = a.position + a.rotation * new Vector3(0f, -0.01f, -0.03f);
                return new HandSample
                {
                    tracked = true, isController = true, palm = gripPos, pinchPoint = a.position + a.forward * 0.04f,
                    indexTip = a.position + a.forward * 0.06f,
                    grip = OVRInput.Get(OVRInput.Axis1D.PrimaryHandTrigger, controller),
                    pinch = OVRInput.Get(OVRInput.Axis1D.PrimaryIndexTrigger, controller),
                };
            }

            var hand = hands[i];
            var sk = skeletons[i];
            if (hand == null || !hand.IsTracked || sk == null || !sk.IsDataValid || sk.Bones == null) return default;

            Transform palm = null, thumb = null, index = null, middle = null, ring = null, little = null;
            foreach (var b in sk.Bones)
            {
                switch (b.Id)
                {
                    case OVRSkeleton.BoneId.XRHand_Palm: palm = b.Transform; break;
                    case OVRSkeleton.BoneId.XRHand_ThumbTip: thumb = b.Transform; break;
                    case OVRSkeleton.BoneId.XRHand_IndexTip: index = b.Transform; break;
                    case OVRSkeleton.BoneId.XRHand_MiddleTip: middle = b.Transform; break;
                    case OVRSkeleton.BoneId.XRHand_RingTip: ring = b.Transform; break;
                    case OVRSkeleton.BoneId.XRHand_LittleTip: little = b.Transform; break;
                }
            }
            if (palm == null || index == null || thumb == null) return default;

            // Finger curl: fingertips come in toward the palm as the hand closes (~9 cm open → ~3.5 cm fist).
            float Curl(Transform tip) => tip == null ? 0f : Mathf.InverseLerp(0.085f, 0.04f, Vector3.Distance(tip.position, palm.position));
            float grip = (Curl(index) + Curl(middle) + Curl(ring) + Curl(little)) * 0.25f;

            return new HandSample
            {
                tracked = true, palm = palm.position, indexTip = index.position,
                pinchPoint = (thumb.position + index.position) * 0.5f,
                grip = grip,
                pinch = hand.GetFingerPinchStrength(OVRHand.HandFinger.Index),
            };
        }

        void UpdateDesktop()
        {
            samples[0] = default;
            var mouse = Mouse.current;
            if (cam == null || mouse == null) { samples[1] = default; return; }
            var ray = cam.ScreenPointToRay(mouse.position.ReadValue());
            var plane = desktopPlane ?? new Plane(-cam.transform.forward, cam.transform.position + cam.transform.forward);
            if (!plane.Raycast(ray, out float d)) { samples[1] = default; return; }
            Vector3 p = ray.GetPoint(d) + plane.normal * 0.03f;
            bool down = mouse.leftButton.isPressed;
            samples[1] = new HandSample { tracked = true, palm = p, pinchPoint = p, indexTip = p, grip = down ? 1f : 0f, pinch = down ? 1f : 0f };
        }
    }
}
