using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR;

namespace ViR
{
    /// <summary>
    /// Lets you explore the arcade in the Unity editor without a headset (Quest Link doesn't run on macOS).
    ///   WASD: walk     Arrow keys or hold right mouse: look around     Shift: walk faster     R: look straight ahead
    /// Turns itself off automatically when a real XR headset is running.
    /// </summary>
    public class DesktopRig : MonoBehaviour
    {
        public float eyeHeight = 1.6f;
        public float walkSpeed = 1.4f;
        public float lookSensitivity = 0.15f;
        public float keyTurnSpeed = 110f;   // degrees a second with the arrow keys
        public float keyTiltSpeed = 70f;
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
            if (mouse != null) ClickButtons(mouse);

            bool looked = false;
            if (mouse != null && mouse.rightButton.isPressed)
            {
                looked = true;
                Vector2 d = mouse.delta.ReadValue() * lookSensitivity;
                yaw += d.x;
                pitch = Mathf.Clamp(pitch - d.y, -80f, 80f);
            }

            if (kb == null) { if (looked) cam.rotation = Quaternion.Euler(pitch, yaw, 0); return; }

            // Arrow keys look around (left / right turn, up / down tilt); hold Shift to turn faster
            float fast = kb.leftShiftKey.isPressed || kb.rightShiftKey.isPressed ? 1.8f : 1f;
            float turn = (kb.rightArrowKey.isPressed ? 1f : 0f) - (kb.leftArrowKey.isPressed ? 1f : 0f);
            float tilt = (kb.upArrowKey.isPressed ? 1f : 0f) - (kb.downArrowKey.isPressed ? 1f : 0f);
            yaw += turn * keyTurnSpeed * fast * Time.deltaTime;
            pitch = Mathf.Clamp(pitch - tilt * keyTiltSpeed * fast * Time.deltaTime, -80f, 80f);
            if (kb.rKey.wasPressedThisFrame) pitch = 0f;   // look straight ahead again
            looked |= turn != 0f || tilt != 0f || kb.rKey.wasPressedThisFrame;
            if (looked) cam.rotation = Quaternion.Euler(pitch, yaw, 0);   // (only when you look: games may turn you too)

            Vector2 move = Vector2.zero;
            if (kb.wKey.isPressed) move.y += 1;
            if (kb.sKey.isPressed) move.y -= 1;
            if (kb.dKey.isPressed) move.x += 1;
            if (kb.aKey.isPressed) move.x -= 1;
            if (move.sqrMagnitude > 1) move.Normalize();

            float speed = walkSpeed * (kb.leftShiftKey.isPressed ? 2f : 1f);
            Vector3 fwd = Quaternion.Euler(0, yaw, 0) * Vector3.forward;
            Vector3 right = Quaternion.Euler(0, yaw, 0) * Vector3.right;
            cam.position += (fwd * move.y + right * move.x) * speed * Time.deltaTime;
        }

        /// <summary>
        /// On a laptop the mouse "hand" only touches things at one distance, so poking a glowing button was hit or miss.
        /// Instead: the button under the mouse grows (hover) and a left click presses it, at any distance within reach.
        /// </summary>
        void ClickButtons(Mouse mouse)
        {
            var c = Camera.main;
            if (c == null) return;
            Vector2 mp = mouse.position.ReadValue();
            PokeButton best = null;
            float bestScore = float.MaxValue;
            foreach (var b in PokeButton.Active)
            {
                if (b == null || !b.isActiveAndEnabled) continue;
                Vector3 w = b.transform.position;
                Vector3 sp = c.WorldToScreenPoint(w);
                if (sp.z < 0.05f || sp.z > 6f) continue;   // behind you, or across the room
                Vector3 edge = c.WorldToScreenPoint(w + c.transform.right * b.radius * 1.6f);
                float rpx = Mathf.Max(22f, Vector2.Distance(sp, edge));   // a generous target, never tiny
                float dpx = Vector2.Distance(mp, sp);
                if (dpx > rpx) continue;
                float score = dpx / rpx + sp.z * 0.05f;   // nearest the mouse, then nearest to you
                if (score < bestScore) { bestScore = score; best = b; }
            }
            if (best == null) return;
            best.Hover();
            if (mouse.leftButton.wasPressedThisFrame) best.Press();
        }

        void OnGUI()
        {
            if (!showCrosshair) return;
            float s = 6f;
            var c = new Vector2(Screen.width / 2f, Screen.height / 2f);
            GUI.color = new Color(1f, 1f, 1f, 0.8f);
            GUI.DrawTexture(new Rect(c.x - s / 2, c.y - s / 2, s, s), Texture2D.whiteTexture);
            GUI.color = new Color(1f, 1f, 1f, 0.6f);
            GUI.Label(new Rect(10, Screen.height - 46, 900, 40),
                "WASD walk · Arrow keys or hold Right Mouse look · R look ahead · Shift faster · Click grab / press · E select · Esc back · F1 debug · F2 settings · F3 fake lag");
        }
    }
}
