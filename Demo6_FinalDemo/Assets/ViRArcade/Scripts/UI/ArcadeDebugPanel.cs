using UnityEngine;
using UnityEngine.InputSystem;

namespace ViR
{
    /// <summary>Developer panel (editor / desktop window only). F1 toggles it.</summary>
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
            if (!visible || arcade == null || arcade.Track == null || DesktopRig.XRActive) return;
            GUILayout.BeginArea(new Rect(10, 10, 280, 220), GUI.skin.box);
            GUILayout.Label($"ViR Arcade   state: {arcade.Current}");
            var s = arcade.Session;
            GUILayout.Label(s == null ? "Session: none" : $"Session: {s.role}{(s.Connected ? " (connected)" : "")}");
            var m = arcade.Machines[arcade.Track.Selected].config;
            GUILayout.Label($"On the track: {m.displayName}");
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("<")) arcade.Track.Step(-1);
            if (GUILayout.Button("PLAY")) arcade.DebugPlay();
            if (GUILayout.Button(">")) arcade.Track.Step(+1);
            GUILayout.EndHorizontal();
            if (GUILayout.Button("Back (Esc)")) arcade.Nav.Simulate(false, true);
            GUILayout.Label("Arrows browse · Enter plays · F1 hides");
            GUILayout.EndArea();
        }
    }
}
