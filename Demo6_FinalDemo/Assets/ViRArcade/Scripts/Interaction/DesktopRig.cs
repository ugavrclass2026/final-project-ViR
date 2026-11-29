using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR;

namespace ViR
{
    /// <summary>
    /// Lets you explore the arcade in the Unity editor without a headset (Quest Link doesn't run on macOS).
    ///   WASD / arrows: walk     Hold right mouse: look around     Shift: walk faster
    /// Turns itself off automatically when a real XR headset is running.
    /// </summary>
    public class DesktopRig : MonoBehaviour
    {
        public float eyeHeight = 1.6f;
        public float walkSpeed = 1.4f;
        public float lookSensitivity = 0.15f;
        public bool showCrosshair = true;

        Transform cam;
        float yaw, pitch;

        /// <summary>
        /// On the Quest it is always a headset. (XRSettings.isDeviceActive can still be false during the
        /// first frames with OpenXR, which used to switch this desktop rig on and lift the player 1.6 m.)
        /// </summary>
        public static bool XRActive => Application.platform == RuntimePlatform.Android || XRSettings.isDeviceActive;

        void Start()
        {
            if (XRActive) { enabled = false; return; }
            // Move the whole rig (e.g. OVRCameraRig), since the rig resets its eye camera every frame.
            cam = Camera.main != null ? Camera.main.transform.root : null;
            if (cam == null) { enabled = false; return; }
            var p = cam.position;
            cam.position = new Vector3(p.x, eyeHeight, p.z);
            var e = cam.eulerAngles;
            yaw = e.y;
            pitch = 0;
            cam.rotation = Quaternion.Euler(pitch, yaw, 0);
        }

        /// <summary>Move the desktop camera (games use this to put you at your end of a table).</summary>
        public void Teleport(Vector3 position, Quaternion rotation)
        {
            if (cam == null) return;
            cam.SetPositionAndRotation(position, rotation);
            var e = rotation.eulerAngles;
            yaw = e.y;
            pitch = e.x > 180f ? e.x - 360f : e.x;
        }

        void Update()
        {
            var kb = Keyboard.current;
            var mouse = Mouse.current;
            if (cam == null) return;

            if (mouse != null && mouse.rightButton.isPressed)
            {
                Vector2 d = mouse.delta.ReadValue() * lookSensitivity;
                yaw += d.x;
                pitch = Mathf.Clamp(pitch - d.y, -80f, 80f);
                cam.rotation = Quaternion.Euler(pitch, yaw, 0);
            }

            if (kb == null) return;
            Vector2 move = Vector2.zero;
            if (kb.wKey.isPressed) move.y += 1;   // arrow keys belong to the hover-track
            if (kb.sKey.isPressed) move.y -= 1;
            if (kb.dKey.isPressed) move.x += 1;
            if (kb.aKey.isPressed) move.x -= 1;
            if (move.sqrMagnitude > 1) move.Normalize();

            float speed = walkSpeed * (kb.leftShiftKey.isPressed ? 2f : 1f);
            Vector3 fwd = Quaternion.Euler(0, yaw, 0) * Vector3.forward;
            Vector3 right = Quaternion.Euler(0, yaw, 0) * Vector3.right;
            cam.position += (fwd * move.y + right * move.x) * speed * Time.deltaTime;
        }

        void OnGUI()
        {
            if (!showCrosshair) return;
            float s = 6f;
            var c = new Vector2(Screen.width / 2f, Screen.height / 2f);
            GUI.color = new Color(1f, 1f, 1f, 0.8f);
            GUI.DrawTexture(new Rect(c.x - s / 2, c.y - s / 2, s, s), Texture2D.whiteTexture);
            GUI.color = new Color(1f, 1f, 1f, 0.6f);
            GUI.Label(new Rect(10, Screen.height - 46, 700, 40),
                "WASD walk · hold Right Mouse to look · E / Click select · Esc back · F1 debug panel");
        }
    }
}
