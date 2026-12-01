using UnityEngine;
using UnityEngine.InputSystem;

namespace ViR
{
    /// <summary>
    /// "Select" and "Back" for moving around the arcade, from any device:
    ///   Select: E, Enter, Space, left mouse | Quest: A (the trigger aims and moves, see Locomotion)
    ///   Back:   Esc, Backspace, Q           | Quest: B, Y
    /// Uses Unity Input System XR bindings, so it works with OpenXR controllers without
    /// depending on any Meta SDK script.
    /// </summary>
    [DefaultExecutionOrder(-100)] // read input before anything uses it this frame
    public class ArcadeNavigationInput : MonoBehaviour
    {
        InputAction select, back;

        public bool SelectPressed { get; private set; }
        public bool BackPressed { get; private set; }

        void Awake()
        {
            select = new InputAction("Select", InputActionType.Button);
            select.AddBinding("<Keyboard>/e");
            select.AddBinding("<Keyboard>/enter");
            select.AddBinding("<Keyboard>/space");
            select.AddBinding("<Mouse>/leftButton");
            select.AddBinding("<XRController>{RightHand}/primaryButton");   // A
            select.AddBinding("<Gamepad>/buttonSouth");

            back = new InputAction("Back", InputActionType.Button);
            back.AddBinding("<Keyboard>/escape");
            back.AddBinding("<Keyboard>/backspace");
            back.AddBinding("<Keyboard>/q");
            back.AddBinding("<XRController>{RightHand}/secondaryButton");   // B
            back.AddBinding("<XRController>{LeftHand}/secondaryButton");    // Y
            back.AddBinding("<Gamepad>/buttonEast");
        }

        void OnEnable() { select.Enable(); back.Enable(); }
        void OnDisable() { select.Disable(); back.Disable(); }

        bool queuedSelect, queuedBack;

        // Hands don't use pinch shortcuts any more (pinch = move around the arcade). With hands you press
        // buttons (touch or aim + pinch) and leave a game from the palm-up EXIT button (see PalmMenu).
        void Update()
        {
            SelectPressed = select.WasPressedThisFrame() || queuedSelect;
            BackPressed = back.WasPressedThisFrame() || queuedBack;
            queuedSelect = queuedBack = false;
        }

        /// <summary>Lets debug UI or other code fire inputs (e.g. on-screen buttons). Takes effect next frame.</summary>
        public void Simulate(bool selectPressed, bool backPressed)
        {
            queuedSelect |= selectPressed;
            queuedBack |= backPressed;
        }
    }
}
