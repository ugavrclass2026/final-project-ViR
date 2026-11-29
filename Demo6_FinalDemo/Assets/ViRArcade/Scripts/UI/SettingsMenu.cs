using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using ViR.AirHockey;

namespace ViR
{
    /// <summary>Player settings, saved between sessions.</summary>
    public static class GameSettings
    {
        const string VolumeKey = "ViR.Volume", FloorKey = "ViR.FloorOffset", MuteKey = "ViR.Muted";

        public static float Volume { get; private set; } = 0.8f;
        public static bool Muted { get; private set; }
        /// <summary>Height of the virtual floor in tracking space (m). 0 = Meta's floor.</summary>
        public static float FloorOffset { get; private set; }

        public static void Load()
        {
            Volume = PlayerPrefs.GetFloat(VolumeKey, 0.8f);
            Muted = PlayerPrefs.GetInt(MuteKey, 0) == 1;
            FloorOffset = PlayerPrefs.GetFloat(FloorKey, 0f);
            ApplyAudio();
        }

        public static void SetVolume(float v) { Volume = Mathf.Clamp01(v); Muted = false; Save(); ApplyAudio(); }
        public static void SetMuted(bool m) { Muted = m; Save(); ApplyAudio(); }
        public static void SetFloor(float y) { FloorOffset = Mathf.Clamp(y, -0.6f, 0.6f); Save(); }

        static void ApplyAudio() => AudioListener.volume = Muted ? 0f : Volume;

        static void Save()
        {
            PlayerPrefs.SetFloat(VolumeKey, Volume);
            PlayerPrefs.SetInt(MuteKey, Muted ? 1 : 0);
            PlayerPrefs.SetFloat(FloorKey, FloorOffset);
            PlayerPrefs.Save();
        }
    }

    /// <summary>
    /// Settings panel you poke with a fingertip (or a controller tip): volume, mute, world height and
    /// "set floor" (touch the real floor and hold still). Opens from the gear by your left hip (hold your
    /// finger on it for half a second), the controller's menu button, or F2.
    /// </summary>
    public class SettingsMenu : MonoBehaviour
    {
        /// <summary>Everything that should move when the floor height changes (the generated world).</summary>
        public Transform worldRoot;

        WorldPanel panel;
        TextMeshPro volumeText, heightText, statusText;
        PokeButton volDown, volUp, mute, heightDown, heightUp, setFloor, reset, close;
        Transform gear;
        float gearDwell, calibrateUntil, stillSince;
        Vector3 lastTip;
        bool calibrating;
        Camera cam;

        public bool IsOpen => panel != null && panel.IsShown;

        public void Build(VisualKit kit, Transform world)
        {
            worldRoot = world;
            GameSettings.Load();
            ApplyFloor();

            const EnvironmentId E = EnvironmentId.UI;
            panel = WorldPanel.Create(kit, transform, "SettingsPanel", Palette.Mint, 0.62f, 0.6f);
            var follow = panel.gameObject.AddComponent<HeadFollower>();
            follow.distance = 0.5f;        // within arm's reach, so you can poke it
            follow.heightOffset = -0.3f;
            panel.Set("SETTINGS", "", "");
            panel.body.gameObject.SetActive(false);
            var p = panel.transform;
            // Solid backing: readable against the busy arcade behind it
            VisualKit.Box(p, "Backing", new Vector3(0, 0, 0.016f), new Vector3(0.6f, 0.58f, 0.004f), kit.Surface(Palette.Deep, Color.black, E, 0.3f, Palette.Mint));

            Label(kit, p, "VOLUME", new Vector2(-0.2f, 0.13f));
            volDown = Button(kit, p, "-", new Vector2(0.02f, 0.13f), Palette.Cyan);
            volumeText = Value(kit, p, new Vector2(0.13f, 0.13f));
            volUp = Button(kit, p, "+", new Vector2(0.24f, 0.13f), Palette.Cyan);

            Label(kit, p, "HEIGHT", new Vector2(-0.2f, 0.02f));
            heightDown = Button(kit, p, "DOWN", new Vector2(0.02f, 0.02f), Palette.Pink);
            heightText = Value(kit, p, new Vector2(0.13f, 0.02f));
            heightUp = Button(kit, p, "UP", new Vector2(0.24f, 0.02f), Palette.Pink);

            setFloor = Button(kit, p, "SET FLOOR", new Vector2(-0.17f, -0.09f), Palette.Lemon);
            mute = Button(kit, p, "MUTE", new Vector2(0.02f, -0.09f), Palette.Purple);
            reset = Button(kit, p, "RESET", new Vector2(0.2f, -0.09f), Palette.Warm);
            close = Button(kit, p, "CLOSE", new Vector2(0f, -0.2f), Palette.Mint);
            statusText = VisualKit.Text(p, "", new Vector3(0, -0.265f, -0.006f), 0.022f, Palette.Cream, 0.58f, false);

            volDown.Pressed += () => GameSettings.SetVolume(GameSettings.Volume - 0.1f);
            volUp.Pressed += () => GameSettings.SetVolume(GameSettings.Volume + 0.1f);
            mute.Pressed += () => GameSettings.SetMuted(!GameSettings.Muted);
            heightDown.Pressed += () => { GameSettings.SetFloor(GameSettings.FloorOffset - 0.02f); ApplyFloor(); };
            heightUp.Pressed += () => { GameSettings.SetFloor(GameSettings.FloorOffset + 0.02f); ApplyFloor(); };
            reset.Pressed += () => { GameSettings.SetFloor(0f); GameSettings.SetVolume(0.8f); ApplyFloor(); };
            setFloor.Pressed += StartFloorCalibration;
            close.Pressed += Close;

            // Gear by the left hip
            gear = VisualKit.Group(transform, "SettingsGear");
            kit.Ring(gear, "GearRing", Vector3.zero, 0.035f, Palette.Mint, E, 0.006f).transform.localRotation = Quaternion.Euler(90, 0, 0);
            VisualKit.Primitive(PrimitiveType.Sphere, gear, "GearCore", Vector3.zero, Vector3.one * 0.03f, kit.Neon(Palette.Mint, E, 1.1f));
            var gl = VisualKit.Text(gear, "SETTINGS", new Vector3(0, -0.055f, 0), 0.018f, Palette.Mint, 0.2f);
            gl.gameObject.AddComponent<Billboard>().yawOnly = true;
            Refresh();
        }

        void Label(VisualKit kit, Transform p, string text, Vector2 at) =>
            VisualKit.Text(p, text, new Vector3(at.x, at.y, -0.006f), 0.028f, Palette.White, 0.2f, true);

        TextMeshPro Value(VisualKit kit, Transform p, Vector2 at) =>
            VisualKit.Text(p, "", new Vector3(at.x, at.y, -0.006f), 0.026f, Palette.Lemon, 0.14f, true);

        PokeButton Button(VisualKit kit, Transform p, string text, Vector2 at, Color col)
        {
            float w = text.Length > 2 ? 0.075f : 0.055f;
            var go = VisualKit.Primitive(PrimitiveType.Cylinder, p, "Btn_" + text, new Vector3(at.x, at.y, -0.01f), new Vector3(w, 0.006f, w),
                kit.Neon(col, EnvironmentId.UI, 0.8f), Quaternion.Euler(90, 0, 0));
            var b = go.AddComponent<PokeButton>();
            b.radius = 0.045f;
            b.label = VisualKit.Text(p, text, new Vector3(at.x, at.y - 0.047f, -0.006f), 0.024f, Palette.White, 0.18f, true);
            return b;
        }

        void ApplyFloor()
        {
            if (worldRoot == null) return;
            var pos = worldRoot.localPosition;
            worldRoot.localPosition = new Vector3(pos.x, GameSettings.FloorOffset, pos.z);
        }

        public void Open()
        {
            panel.Show();
            calibrating = false;
            Refresh();
        }

        public void Close()
        {
            calibrating = false;
            panel.Hide();
        }

        void StartFloorCalibration()
        {
            calibrating = true;
            calibrateUntil = Time.time + 20f;
            stillSince = Time.time;
            statusText.text = "Touch the real floor with a fingertip and hold still…";
        }

        void Refresh()
        {
            if (volumeText == null) return;
            volumeText.text = GameSettings.Muted ? "MUTED" : $"{Mathf.RoundToInt(GameSettings.Volume * 100)}%";
            float cm = GameSettings.FloorOffset * 100f;
            heightText.text = $"{(cm >= 0 ? "+" : "")}{cm:0} cm";
            if (!calibrating) statusText.text = "Floor wrong? Touch SET FLOOR, then touch the floor.";
        }

        void Update()
        {
            if (cam == null) cam = Camera.main;
            if (cam == null || panel == null) return;
            var ht = HandTracking.Instance;

            bool menuButton = (OVRInput.GetDown(OVRInput.Button.Start)) ||
                              (Keyboard.current != null && Keyboard.current.f2Key.wasPressedThisFrame);
            if (menuButton) { if (IsOpen) Close(); else Open(); }

            PlaceGear();
            if (ht == null) return;

            for (int h = 0; h < 2; h++)
            {
                var s = ht.Get((HandSide)h);
                if (!s.tracked) continue;
                Vector3 tip = s.isController ? s.pinchPoint : s.indexTip;

                // Gear: hold a fingertip on it for half a second
                if (!IsOpen && gear.gameObject.activeSelf && Vector3.Distance(tip, gear.position) < 0.05f)
                {
                    gearDwell += Time.deltaTime / 2f; // two hands are checked per frame
                    gear.localScale = Vector3.one * (1f + gearDwell);
                    if (gearDwell > 0.5f) { gearDwell = 0; gear.localScale = Vector3.one; Open(); }
                }

                if (!IsOpen) continue;
                foreach (var b in new[] { volDown, volUp, mute, heightDown, heightUp, setFloor, reset, close })
                    if (b.Check(tip)) Refresh();

                if (calibrating) Calibrate(tip);
            }
            if (!IsOpen) gearDwell = Mathf.MoveTowards(gearDwell, 0, Time.deltaTime);
        }

        /// <summary>The fingertip resting low and still for 1 s is the real floor.</summary>
        void Calibrate(Vector3 tip)
        {
            if (Time.time > calibrateUntil) { calibrating = false; statusText.text = "Didn't feel the floor. Try SET FLOOR again."; return; }
            float headHeight = cam.transform.position.y - tip.y;
            if (headHeight < 0.9f || (tip - lastTip).magnitude > 0.01f) { stillSince = Time.time; lastTip = tip; return; }
            if (Time.time - stillSince < 1f) return;
            // The world's floor sits at worldRoot's height: move it to where the fingertip touched (minus a fingertip's thickness).
            float parentY = worldRoot.parent != null ? worldRoot.parent.position.y : 0f;
            GameSettings.SetFloor(tip.y - 0.008f - parentY);
            ApplyFloor();
            calibrating = false;
            statusText.text = "Floor set!";
            Refresh();
        }

        void PlaceGear()
        {
            if (gear == null) return;
            Vector3 fwd = cam.transform.forward; fwd.y = 0;
            if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
            fwd.Normalize();
            Vector3 right = Vector3.Cross(Vector3.up, fwd);
            Vector3 target = cam.transform.position + fwd * 0.3f - right * 0.3f + Vector3.down * 0.6f;
            gear.position = Vector3.Lerp(gear.position, target, 1f - Mathf.Exp(-6f * Time.deltaTime));
            gear.gameObject.SetActive(!IsOpen);
        }
    }
}
