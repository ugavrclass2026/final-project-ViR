using UnityEngine;
using UnityEngine.InputSystem;

namespace ViR
{
    /// <summary>
    /// Developer panel (editor / desktop window only). Press F1 to toggle.
    /// Buttons for select/back, jumping straight into a game, and moving stations
    /// (manual calibration) without needing a headset.
    /// </summary>
    public class ArcadeDebugPanel : MonoBehaviour
    {
        ArcadeManager arcade;
        bool visible = true;

        public void Init(ArcadeManager manager) => arcade = manager;

        void Update()
        {
            if (Keyboard.current != null && Keyboard.current.f1Key.wasPressedThisFrame) visible = !visible;
        }

        void OnGUI()
        {
            if (!visible || arcade == null) return;
            GUILayout.BeginArea(new Rect(10, 10, 270, 400), GUI.skin.box);
            GUILayout.Label($"<b>ViR Arcade</b>   state: {arcade.Current}", new GUIStyle(GUI.skin.label) { richText = true });
            GUILayout.Label($"Environment: {arcade.Environments.Current}");

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Select (E)")) arcade.Nav.Simulate(true, false);
            if (GUILayout.Button("Back (Esc)")) arcade.Nav.Simulate(false, true);
            GUILayout.EndHorizontal();

            GUILayout.Space(6);
            foreach (var m in arcade.Machines)
            {
                GUILayout.Label($"{m.config.displayName}  {(m.Focused ? "● focused" : "")} {(m.InRange ? "● in range" : "")}");
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("Play now")) arcade.DebugEnter(m);
                if (GUILayout.Button("Move here")) arcade.DebugMoveHere(m);
                GUILayout.EndHorizontal();
            }

            GUILayout.Space(6);
            if (GUILayout.Button("Reset station positions")) arcade.DebugResetStations();
            GUILayout.Label("F1 hides this panel");
            GUILayout.EndArea();
        }
    }
}
