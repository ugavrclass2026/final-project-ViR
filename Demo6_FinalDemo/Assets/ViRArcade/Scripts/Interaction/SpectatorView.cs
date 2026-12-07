using UnityEngine;
using UnityEngine.InputSystem;

namespace ViR
{
    /// <summary>
    /// VIEW FROM ABOVE (from the start menu): you float on a small glass platform high over the arcade, looking down
    /// at it at an angle (not straight down), and watch the people playing. You can't walk, hop or press anything
    /// down there; push either stick left / right to turn the arcade (it turns around its middle in 30° steps, so
    /// it stays in front of you). Nobody playing sees you: your avatar isn't sent while you watch
    /// (<see cref="PlayerAvatars.Hidden"/>). EXIT (the button, B / Esc, or palm up > EXIT) goes back to the menu.
    ///
    /// Like every other move, it shifts the arcade world (sinks it <see cref="Height"/> m below you), never your rig.
    /// </summary>
    public class SpectatorView : MonoBehaviour
    {
        /// <summary>How high above the floor you float (fitted to the hall by <see cref="FitTo"/>).</summary>
        public static float Height { get; private set; } = 8f;
        /// <summary>How far down you look to see the middle of the arcade (degrees below level).</summary>
        public static float Pitch { get; private set; } = 38f;

        /// <summary>A bigger hall (more games) needs a higher, steeper view to take it all in.</summary>
        public static void FitTo(float hallRadius)
        {
            Height = Mathf.Max(8f, hallRadius * 0.85f);
            Pitch = Mathf.Lerp(38f, 50f, Mathf.InverseLerp(9f, 16f, hallRadius));
        }
        public const float Step = 30f;
        const EnvironmentId E = EnvironmentId.UI;

        public PokeButton ExitButton { get; private set; }
        public bool Active { get; private set; }

        Locomotion move;
        Vector3 center;
        Transform pod;
        WorldPanel panel;
        AudioSource sfx;
        AudioClip turnClip;
        Vector3 floorPoint;
        float yaw0, angle, nextTurn;
        Pose savedWorld;
        float savedHeight;

        /// <summary>Horizontal distance from the arcade's middle that puts it <see cref="Pitch"/>° below your eyes.</summary>
        public static float Distance(float eye = 1.6f) => (Height + eye) / Mathf.Tan(Pitch * Mathf.Deg2Rad);

        /// <summary>
        /// The world pose (origin space) that puts you <see cref="Distance"/> from the arcade's middle, around it by
        /// <paramref name="angleDeg"/>, facing the middle along <paramref name="yawDeg"/>, standing on <paramref name="floor"/>.
        /// </summary>
        public static Pose ViewPose(Vector3 arcadeCenter, float angleDeg, Vector3 floor, float yawDeg)
        {
            Vector3 outward = Quaternion.Euler(0, angleDeg, 0) * Vector3.forward;
            var spot = new Pose(arcadeCenter + outward * Distance(), Quaternion.LookRotation(-outward));
            return Locomotion.Align(spot, floor, yawDeg);
        }

        public void Build(VisualKit kit, Transform origin, Locomotion locomotion, Vector3 arcadeCenter)
        {
            move = locomotion;
            center = arcadeCenter;
            pod = VisualKit.Group(origin, "SpectatorPod");

            // A glass disc under your feet with a neon rim, so you're standing on something up here
            VisualKit.Primitive(PrimitiveType.Cylinder, pod, "Glass", new Vector3(0, -0.012f, 0), new Vector3(1.3f, 0.01f, 1.3f),
                kit.Glass(Palette.WithAlpha(new Color(0.25f, 0.2f, 0.45f), 0.35f), Palette.Cyan, E, 0.8f));
            var rim = kit.Ring(pod, "Rim", new Vector3(0, 0.005f, 0), 0.66f, Palette.Cyan, E, 0.014f);
            rim.AddComponent<Pulse>().amount = 0.02f;
            kit.Ring(pod, "Rim2", new Vector3(0, 0.005f, 0), 0.5f, Palette.Pink, E, 0.006f);

            // A low lectern panel in front, out of the way of the view
            panel = WorldPanel.Create(kit, pod, "SpectatorPanel", Palette.Cyan, 0.56f, 0.4f);
            panel.Set("VIEW FROM ABOVE", "<size=85%>Stick < > turns the arcade.\n<color=#9BE7FF>The players can't see you.</color></size>", "");
            panel.body.transform.localPosition = new Vector3(0, 0.055f, -0.005f);
            ExitButton = panel.AddButton("EXIT", 0f, Palette.Pink, 0.26f);
            panel.hints.text = "<color=#FFFFFF>B</color> · <color=#FFFFFF>Esc</color>  Back to the menu";

            sfx = gameObject.AddComponent<AudioSource>();
            sfx.playOnAwake = false;
            turnClip = ProceduralAudio.Whoosh(0.35f);
            pod.gameObject.SetActive(false);
        }

        /// <summary>Go up: sink the arcade under you and face its middle (the arcade's own fade is the caller's).</summary>
        public void Begin()
        {
            savedWorld = move.WorldPose;
            savedHeight = move.Height;
            floorPoint = move.HeadFloorPoint;
            yaw0 = move.HeadYawDeg;
            angle = 0f;
            move.SetWorldImmediate(ViewPose(center, angle, floorPoint, yaw0));
            move.SetHeight(-Height);

            pod.localPosition = floorPoint;
            pod.localRotation = Quaternion.Euler(0, yaw0, 0);
            pod.gameObject.SetActive(true);
            // A lectern low on your left, tipped up toward your eyes, so the middle of the view stays clear
            panel.transform.localPosition = new Vector3(-0.42f, 0.85f, 0.4f);
            panel.transform.localRotation = Quaternion.Euler(0, -40f, 0) * Quaternion.Euler(45f, 0, 0);
            if (Application.isPlaying) panel.Show(); else panel.ShowImmediate();
            Active = true;
        }

        /// <summary>Come back down: the arcade goes back where it was.</summary>
        public void End()
        {
            if (!Active) return;
            Active = false;
            move.SetHeight(savedHeight);
            move.SetWorldImmediate(savedWorld);
            panel.HideImmediate();
            pod.gameObject.SetActive(false);
        }

        /// <summary>Per frame while watching: stick / arrow keys turn the arcade. Returns true when you asked to leave.</summary>
        public bool Tick(bool backPressed)
        {
            if (!Active) return false;
            float x = 0f;
            if (DesktopRig.XRActive)
            {
                float l = OVRInput.Get(OVRInput.Axis2D.PrimaryThumbstick, OVRInput.Controller.LTouch).x;
                float r = OVRInput.Get(OVRInput.Axis2D.PrimaryThumbstick, OVRInput.Controller.RTouch).x;
                x = Mathf.Abs(l) > Mathf.Abs(r) ? l : r;
            }
            var kb = Keyboard.current;
            if (kb != null)
            {
                if (kb.leftArrowKey.isPressed || kb.aKey.isPressed) x = -1f;
                if (kb.rightArrowKey.isPressed || kb.dKey.isPressed) x = 1f;
            }
            if (Mathf.Abs(x) < 0.3f) nextTurn = 0f; // let go: the next push turns at once
            else if (Mathf.Abs(x) > 0.7f && Time.time >= nextTurn)
            {
                // Hold it over to keep turning, a step at a time
                nextTurn = Time.time + 0.45f;
                angle += Mathf.Sign(x) * Step;
                move.GlideTo(ViewPose(center, angle, floorPoint, yaw0), 0.3f);
                if (sfx != null) sfx.PlayOneShot(turnClip, 0.25f);
            }
            return backPressed;
        }
    }
}
