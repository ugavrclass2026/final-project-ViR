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
        const string MoveKey = "ViR.MoveMode", FadeKey = "ViR.ComfortFade";

        public static float Volume { get; private set; } = 0.8f;
        public static bool Muted { get; private set; }
        /// <summary>Height of the virtual floor in tracking space (m). 0 = Meta's floor.</summary>
        public static float FloorOffset { get; private set; }
        /// <summary>How you get around: 0 glide + hop, 1 hop only, 2 off (see Locomotion.Mode).</summary>
        public static int MoveMode { get; private set; }
        /// <summary>Darken the edge of your view while moving (helps with motion sickness).</summary>
        public static bool ComfortFade { get; private set; } = true;

        public static void Load()
        {
            Volume = PlayerPrefs.GetFloat(VolumeKey, 0.8f);
            Muted = PlayerPrefs.GetInt(MuteKey, 0) == 1;
            FloorOffset = PlayerPrefs.GetFloat(FloorKey, 0f);
            MoveMode = Mathf.Clamp(PlayerPrefs.GetInt(MoveKey, 1), 0, 2); // 0 hop, 1 walk + hop, 2 off
            ComfortFade = PlayerPrefs.GetInt(FadeKey, 1) == 1;
            ApplyAudio();
        }

        public static void SetVolume(float v) { Volume = Mathf.Clamp01(v); Muted = false; Save(); ApplyAudio(); }
        public static void SetMuted(bool m) { Muted = m; Save(); ApplyAudio(); }
        public static void SetFloor(float y) { FloorOffset = Mathf.Clamp(y, -0.8f, 0.8f); Save(); }
        public static void SetMoveMode(int m) { MoveMode = (m % 3 + 3) % 3; Save(); }
        public static void SetComfortFade(bool on) { ComfortFade = on; Save(); }
        public static void ResetMovement() { MoveMode = 1; ComfortFade = true; Save(); }   // back to WALK + HOP (the default)

        static void ApplyAudio() => AudioListener.volume = Muted ? 0f : Volume;

        static void Save()
        {
            PlayerPrefs.SetFloat(VolumeKey, Volume);
            PlayerPrefs.SetInt(MuteKey, Muted ? 1 : 0);
            PlayerPrefs.SetFloat(FloorKey, FloorOffset);
            PlayerPrefs.SetInt(MoveKey, MoveMode);
            PlayerPrefs.SetInt(FadeKey, ComfortFade ? 1 : 0);
            PlayerPrefs.Save();
        }
    }

    /// <summary>
    /// Settings panel you poke with a fingertip (or aim + pinch / trigger): volume, mute, world height,
    /// "set floor" (touch the real floor and hold still), and how you move (glide + hop / hop only / off,
    /// comfort fade), and LINE UP: both players touch the same two real spots so their arcades line up. Opens from the gear by your left hip (hold your finger on it for half a
    /// second), the palm-up SETTINGS button, the controller's menu button, or F2.
    /// </summary>
    public class SettingsMenu : MonoBehaviour
    {
        /// <summary>Everything that should move when the floor height changes (the generated world).</summary>
        public Transform worldRoot;

        WorldPanel panel;
        TextMeshPro volumeText, heightText, statusText, moveText, fadeText;
        PokeButton volDown, volUp, mute, heightDown, heightUp, setFloor, reset, close, moveOff, moveOn, lineUp, fadeOff, fadeOn, layout, boardCal;

        /// <summary>WII BOARD: connect (if needed) and calibrate the balance board. Returns false where it can't (in a game).</summary>
        public event System.Func<bool> BoardCalibrateRequested;

        /// <summary>LINE UP finished: the first and second real spots you touched (world space).</summary>
        public event System.Action<Vector3, Vector3> LinedUp;
        int lineStep;              // 0 off, 1 waiting for spot A, 2 waiting for spot B
        Vector3 spotA;
        float lineUntil;
        Transform spotMarker;
        readonly bool[] triggerHeld = new bool[2];
        PokeButton[] all;
        static SettingsMenu instance;

        /// <summary>The settings panel is open (movement pauses so your pinches go to the panel).</summary>
        public static bool AnyOpen => instance != null && instance.IsOpen;
        Transform gear;
        float gearDwell, calibrateUntil, stillSince;
        Vector3 lastTip;
        bool calibrating;
        Camera cam;

        public bool IsOpen => panel != null && panel.IsShown;

        public void Build(VisualKit kit, Transform world)
        {
            worldRoot = world;
            instance = this;
            GameSettings.Load();
            ApplyFloor();

            const EnvironmentId E = EnvironmentId.UI;
            panel = WorldPanel.Create(kit, transform, "SettingsPanel", Palette.Mint, 0.62f, 0.88f);
            var follow = panel.gameObject.AddComponent<HeadFollower>();
            follow.distance = 0.6f;        // within arm's reach, so you can poke it (or aim + pinch)
            follow.heightOffset = -0.2f;
            panel.Set("SETTINGS", "", "");
            panel.body.gameObject.SetActive(false);
            var p = panel.transform;
            // Solid backing: readable against the busy arcade behind it
            VisualKit.Box(p, "Backing", new Vector3(0, 0, 0.016f), new Vector3(0.6f, 0.86f, 0.004f), kit.Surface(Palette.Deep, Color.black, E, 0.3f, Palette.Mint));

            Label(kit, p, "VOLUME", new Vector2(-0.2f, 0.28f));
            volDown = Button(kit, p, "-", new Vector2(0.02f, 0.28f), Palette.Cyan);
            volumeText = Value(kit, p, new Vector2(0.13f, 0.28f));
            volUp = Button(kit, p, "+", new Vector2(0.24f, 0.28f), Palette.Cyan);

            // Your height in the arcade: taller lowers the whole world under you (and shorter raises it)
            Label(kit, p, "MY\nHEIGHT", new Vector2(-0.2f, 0.18f));
            heightDown = Button(kit, p, "SHORTER", new Vector2(0.02f, 0.18f), Palette.Pink);
            heightText = Value(kit, p, new Vector2(0.13f, 0.18f));
            heightUp = Button(kit, p, "TALLER", new Vector2(0.24f, 0.18f), Palette.Pink);

            Label(kit, p, "MOVE", new Vector2(-0.2f, 0.08f));
            moveOff = Button(kit, p, "<", new Vector2(0.02f, 0.08f), Palette.Lemon);
            moveText = Value(kit, p, new Vector2(0.13f, 0.08f));
            moveOn = Button(kit, p, ">", new Vector2(0.24f, 0.08f), Palette.Lemon);

            Label(kit, p, "PLAYING\nTOGETHER", new Vector2(-0.2f, -0.02f));
            lineUp = Button(kit, p, "LINE UP", new Vector2(0.02f, -0.02f), Palette.Cyan);
            // Testing two players: pretend the Wi-Fi is bad (OFF / 100 ms / 250 ms + 10% lost). F3 on a laptop.
            netSim = Button(kit, p, "FAKE LAG\nOFF", new Vector2(0.24f, -0.02f), Palette.Pink);
            spotMarker = kit.Ring(transform, "LineUpSpot", Vector3.zero, 0.04f, Palette.Cyan, E, 0.008f).transform;
            spotMarker.gameObject.SetActive(false);

            Label(kit, p, "COMFORT\nFADE", new Vector2(-0.2f, -0.12f));
            fadeOff = Button(kit, p, "OFF", new Vector2(0.02f, -0.12f), Palette.Purple);
            fadeText = Value(kit, p, new Vector2(0.13f, -0.12f));
            fadeOn = Button(kit, p, "ON", new Vector2(0.24f, -0.12f), Palette.Purple);

            setFloor = Button(kit, p, "SET FLOOR", new Vector2(-0.17f, -0.23f), Palette.Lemon);
            mute = Button(kit, p, "MUTE", new Vector2(0.02f, -0.23f), Palette.Purple);
            reset = Button(kit, p, "RESET", new Vector2(0.2f, -0.23f), Palette.Warm);
            close = Button(kit, p, "CLOSE", new Vector2(0f, -0.33f), Palette.Mint);
            layout = Button(kit, p, "LAYOUT", new Vector2(-0.2f, -0.33f), Palette.Cyan);   // RING or PODS (next start)
            boardCal = Button(kit, p, "WII BOARD", new Vector2(0.2f, -0.33f), Palette.Lemon);   // connect + calibrate the balance board
            statusText = VisualKit.Text(p, "", new Vector3(0, -0.395f, -0.006f), 0.022f, Palette.Cream, 0.58f, false);
            all = new[] { volDown, volUp, mute, heightDown, heightUp, setFloor, reset, close, moveOff, moveOn, lineUp, fadeOff, fadeOn, layout, boardCal, netSim };

            volDown.Pressed += () => GameSettings.SetVolume(GameSettings.Volume - 0.1f);
            volUp.Pressed += () => GameSettings.SetVolume(GameSettings.Volume + 0.1f);
            mute.Pressed += () => GameSettings.SetMuted(!GameSettings.Muted);
            heightDown.Pressed += () => { GameSettings.SetFloor(GameSettings.FloorOffset + HeightStep); ApplyFloor(); };
            heightUp.Pressed += () => { GameSettings.SetFloor(GameSettings.FloorOffset - HeightStep); ApplyFloor(); };
            reset.Pressed += () => { GameSettings.SetFloor(0f); GameSettings.SetVolume(0.8f); GameSettings.ResetMovement(); ApplyFloor(); };
            moveOff.Pressed += () => GameSettings.SetMoveMode(GameSettings.MoveMode - 1);
            moveOn.Pressed += () => GameSettings.SetMoveMode(GameSettings.MoveMode + 1);
            lineUp.Pressed += StartLineUp;
            netSim.Pressed += CycleNetSim;
            fadeOff.Pressed += () => GameSettings.SetComfortFade(false);
            fadeOn.Pressed += () => GameSettings.SetComfortFade(true);
            foreach (var b in all) b.Pressed += Refresh; // pointer presses update the values too
            setFloor.Pressed += () => { lineStep = 0; StartFloorCalibration(); };
            layout.Pressed += () =>
            {
                ArcadeLayout.SetPodsNextStart(!ArcadeLayout.PodsNextStart);
                Refresh();
                statusText.text = ArcadeLayout.PodsNextStart == ArcadeLayout.Pods
                    ? $"Layout: {(ArcadeLayout.Pods ? "PODS" : "RING")} (what you're in now)"
                    : $"<color=#FFE45C>Layout {(ArcadeLayout.PodsNextStart ? "PODS" : "RING")} next time the app starts</color> (close and reopen it)";
            };
            close.Pressed += Close;
            boardCal.Pressed += () =>
            {
                bool ok = BoardCalibrateRequested != null && BoardCalibrateRequested();
                if (!ok) statusText.text = "<color=#FFE45C>Calibrate the Wii board from the arcade floor</color> (not during a game)";
            };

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

        TextMeshPro Value(VisualKit kit, Transform p, Vector2 at)
        {
            var t = VisualKit.Text(p, "", new Vector3(at.x, at.y, -0.006f), 0.026f, Palette.Lemon, 0.15f, true);
            // Long values ("GLIDE + HOP") shrink to fit between the buttons instead of wrapping.
            t.textWrappingMode = TextWrappingModes.NoWrap;
            t.enableAutoSizing = true;
            t.fontSizeMax = t.fontSize;
            t.fontSizeMin = t.fontSize * 0.45f;
            t.rectTransform.sizeDelta = new Vector2(0.15f, 0.05f);
            return t;
        }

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

        const float HeightStep = 0.05f;

        /// <summary>About how tall you are in the arcade (your eyes above its floor, plus the top of your head).</summary>
        string HeightLabel()
        {
            if (cam == null) cam = Camera.main;
            float cm = -GameSettings.FloorOffset * 100f;
            string change = Mathf.Abs(cm) < 0.5f ? "" : $"\n<size=60%>{(cm > 0 ? "+" : "")}{cm:0} cm</size>";
            if (cam == null || worldRoot == null || !DesktopRig.XRActive) return $"{(cm >= 0 ? "+" : "")}{cm:0} cm";
            float tall = (cam.transform.position.y - worldRoot.position.y + 0.11f) * 100f;
            return $"{tall:0} cm" + change;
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
            lineStep = 0;
            if (spotMarker != null) spotMarker.gameObject.SetActive(false);
            panel.Hide();
        }

        void StartFloorCalibration()
        {
            calibrating = true;
            calibrateUntil = Time.time + 20f;
            stillSince = Time.time;
            statusText.text = "Touch the real floor with a fingertip and hold still…";
        }

        PokeButton netSim;
        static int netSimLevel;

        /// <summary>OFF → 100 ms → 250 ms + 10% lost → OFF: try the two-player games on a "bad Wi-Fi".</summary>
        static void CycleNetSim()
        {
            netSimLevel = (netSimLevel + 1) % 3;
            AirHockey.AirHockeyNet.SimDelay = netSimLevel == 0 ? 0f : netSimLevel == 1 ? 0.05f : 0.125f;   // each way
            AirHockey.AirHockeyNet.SimLoss = netSimLevel == 2 ? 0.1f : 0f;
        }

        static string NetSimLabel => netSimLevel == 0 ? "FAKE LAG\nOFF" : netSimLevel == 1 ? "FAKE LAG\n100 ms" : "FAKE LAG\n250+10%";

        void Refresh()
        {
            if (volumeText == null) return;
            volumeText.text = GameSettings.Muted ? "MUTED" : $"{Mathf.RoundToInt(GameSettings.Volume * 100)}%";
            heightText.text = HeightLabel();
            if (netSim != null && netSim.label != null) netSim.label.text = NetSimLabel;
            if (layout != null && layout.label != null) layout.label.text = "LAYOUT\n" + (ArcadeLayout.PodsNextStart ? "PODS" : "RING");
            moveText.text = GameSettings.MoveMode == 2 ? "OFF" : GameSettings.MoveMode == 1 ? "WALK + HOP" : "HOP";
            fadeText.text = GameSettings.ComfortFade ? "ON" : "OFF";
            if (!calibrating && lineStep == 0)
            {
                var spec = SpectatorStream.Instance;
                var ses = ArcadeSession.Instance;
                string net = ses != null && ses.Connected ? $"\n<color=#7FE8FF>NET</color> {ses.NetStats}" : "";
                statusText.text = (spec != null && spec.Url.Length > 0
                    ? $"Watch on a laptop (same Wi-Fi): <color=#7CFFB2>{spec.Url}</color>" + (spec.Watchers > 0 ? $"  <color=#FFE45C>({spec.Watchers} watching)</color>" : "")
                    : "Floor wrong? Touch SET FLOOR, then touch the floor.") + net;
            }
        }

        void Update()
        {
            if (cam == null) cam = Camera.main;
            if (cam == null || panel == null) return;
            var ht = HandTracking.Instance;

            bool menuButton = (OVRInput.GetDown(OVRInput.Button.Start)) ||
                              (Keyboard.current != null && Keyboard.current.f2Key.wasPressedThisFrame);
            if (menuButton) { if (IsOpen) Close(); else Open(); }
            if (Keyboard.current != null && Keyboard.current.f3Key.wasPressedThisFrame) { CycleNetSim(); Refresh(); Debug.Log("[NET] fake lag: " + NetSimLabel.Replace("\n", " ")); }
            if (IsOpen && !calibrating && lineStep == 0 && Time.frameCount % 30 == 0) Refresh();   // live NET line
            if (IsOpen && heightText != null && Time.frameCount % 20 == 0) heightText.text = HeightLabel(); // follows you standing up / sitting down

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
                foreach (var b in all) b.Check(tip);

                if (calibrating) Calibrate(tip);
                if (lineStep > 0) LineUpStep(h, s, tip);
            }
            if (!IsOpen) gearDwell = Mathf.MoveTowards(gearDwell, 0, Time.deltaTime);
        }

        // ---------------------------------------------------------------- LINE UP

        void StartLineUp()
        {
            calibrating = false;
            lineStep = 1;
            lineUntil = Time.time + 45f;
            stillSince = Time.time;
            statusText.text = "<color=#5CF2FF>LINE UP 1/2:</color> touch a spot you can both find (a table corner) and hold still. Controller: tip on it + trigger.";
        }

        /// <summary>Spot = a fingertip held still for a second (hands), or the controller tip + trigger.</summary>
        void LineUpStep(int h, HandSample s, Vector3 tip)
        {
            if (Time.time > lineUntil) { lineStep = 0; spotMarker.gameObject.SetActive(false); statusText.text = "LINE UP timed out. Touch LINE UP to try again."; return; }
            if (Vector3.Distance(tip, panel.transform.position) < 0.35f) { if (h == 1) stillSince = Time.time; return; } // pressing the panel, not a spot
            bool marked;
            if (s.isController)
            {
                bool down = s.pinch > 0.75f;
                marked = down && !triggerHeld[h];
                triggerHeld[h] = down;
            }
            else
            {
                if (h != 1) return; // right index finger
                if ((tip - lastTip).magnitude > 0.012f) { stillSince = Time.time; lastTip = tip; return; }
                marked = Time.time - stillSince > 1f;
            }
            if (!marked) return;
            stillSince = Time.time + 0.8f; // don't mark the same spot twice

            if (lineStep == 1)
            {
                spotA = tip;
                spotMarker.position = tip;
                spotMarker.gameObject.SetActive(true);
                lineStep = 2;
                statusText.text = "<color=#5CF2FF>LINE UP 2/2:</color> now a second spot at least 50 cm away (another corner).";
            }
            else
            {
                Vector3 d = tip - spotA; d.y = 0;
                if (d.magnitude < 0.5f) { statusText.text = "<color=#FF6080>Too close.</color> Pick a second spot at least 50 cm from the first."; return; }
                lineStep = 0;
                spotMarker.gameObject.SetActive(false);
                LinedUp?.Invoke(spotA, tip);
                statusText.text = "<color=#7DFFB0>Lined up!</color> Your friend touches the SAME two spots, in the same order.";
            }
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
