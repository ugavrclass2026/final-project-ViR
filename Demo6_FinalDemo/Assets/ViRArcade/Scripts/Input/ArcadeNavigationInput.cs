using UnityEngine;
using UnityEngine.InputSystem;

namespace ViR
{
    /// <summary>
    /// "Select" and "Back" for moving around the arcade, from any device:
    ///   Select: E, Enter, Space, left mouse | Quest: A, X... (A / right trigger / left trigger)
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
            select.AddBinding("<XRController>{RightHand}/triggerPressed");
            select.AddBinding("<XRController>{LeftHand}/triggerPressed");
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
        readonly bool[] pinchHeld = new bool[2];

        void Update()
        {
            // Hand tracking: pinch with the right hand = select, with the left hand = back.
            bool pinchSelect = PinchEdge(HandSide.Right), pinchBack = PinchEdge(HandSide.Left);
            SelectPressed = select.WasPressedThisFrame() || queuedSelect || pinchSelect;
            BackPressed = back.WasPressedThisFrame() || queuedBack || pinchBack;
            queuedSelect = queuedBack = false;
        }

        bool PinchEdge(HandSide side)
        {
            var ht = HandTracking.Instance;
            if (ht == null || !DesktopRig.XRActive) return false;
            var h = ht.Get(side);
            int i = (int)side;
            bool usable = h.tracked && !h.isController && !HandTracking.suppressMenuPinch;
            bool down = usable && (pinchHeld[i] ? h.pinch > 0.5f : h.pinch > 0.85f);
            bool edge = down && !pinchHeld[i];
            pinchHeld[i] = down;
            return edge;
        }

        /// <summary>Lets debug UI or other code fire inputs (e.g. on-screen buttons). Takes effect next frame.</summary>
        public void Simulate(bool selectPressed, bool backPressed)
        {
            queuedSelect |= selectPressed;
            queuedBack |= backPressed;
        }
    }
}
