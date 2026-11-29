using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ViR
{
    /// <summary>
    /// The hover-track: the arcade's machines float on a glowing monorail loop around the play zone.
    /// ◀ / ▶ glide the current game back onto the track and bring the next one right in front of you
    /// (onto the play spot where you started); PLAY starts it. The machines move, not you, so it works
    /// in any room and keeps two players in the same room lined up (selection is shared over the session).
    ///
    /// Coordinates are local to the arcade origin: the play spot is at the origin, facing +Z.
    /// </summary>
    public class HoverTrack : MonoBehaviour
    {
        public static readonly Vector3 Center = new Vector3(0, 0, 1.4f);
        public const float Radius = 2.8f;
        const float GlideSeconds = 1.1f;

        public int Selected { get; private set; }
        public IReadOnlyList<ArcadeMachineInteraction> Machines => machines;

        /// <summary>Raised when the local player changes the selection (to share it).</summary>
        public event Action<int> LocalSelectionChanged;
        /// <summary>Raised when the local player presses PLAY.</summary>
        public event Action PlayPressed;

        readonly List<ArcadeMachineInteraction> machines = new List<ArcadeMachineInteraction>();
        Pose[] from, to;
        float glideT = 1f;
        TextMeshPro title, subtitle, status;
        PokeButton prev, play, next;
        AudioSource sfx;
        AudioClip whoosh;
        readonly float[] stickHeld = new float[2];
        bool controlsEnabled = true;

        // ---------------------------------------------------------------- layout (pure, tested)

        /// <summary>Where the k-th parked machine waits (0-based among the parked ones), facing the play zone.</summary>
        public static Pose ParkedPose(int k, int parkedCount)
        {
            float t = parkedCount <= 1 ? 0.5f : k / (float)(parkedCount - 1);
            float ang = Mathf.Lerp(-95f, 95f, t) * Mathf.Deg2Rad;   // 0 = far side of the loop
            var pos = Center + new Vector3(Mathf.Sin(ang), 0, Mathf.Cos(ang)) * Radius;
            var dir = Center - pos; dir.y = 0;
            return new Pose(pos, Quaternion.LookRotation(dir.normalized)); // front (+Z) faces the middle
        }

        /// <summary>The play spot: the machine sits so that its "stand here" spot is where you started.</summary>
        public static Pose PlayPose(MachineConfig m) => new Pose(new Vector3(0, 0, ArcadeManager.StandDistance(m)), Quaternion.Euler(0, 180, 0));

        /// <summary>Pose for every machine when <paramref name="selected"/> is in the play zone.</summary>
        public static Pose[] Layout(IReadOnlyList<MachineConfig> configs, int selected)
        {
            int n = configs.Count;
            var poses = new Pose[n];
            int k = 0;
            for (int j = 1; j < n; j++)
            {
                int i = (selected + j) % n;  // the rest, in track order after the selected one
                poses[i] = ParkedPose(k++, n - 1);
            }
            poses[selected] = PlayPose(configs[selected]);
            return poses;
        }

        // ---------------------------------------------------------------- build

        public void Build(VisualKit kit, Transform arcadeRoot, List<ArcadeMachineInteraction> views)
        {
            machines.AddRange(views);
            const EnvironmentId E = EnvironmentId.Arcade;

            // Monorail loop: two neon rails and chasing light pulses
            var rail = VisualKit.Group(arcadeRoot, "HoverTrack", Center);
            kit.Ring(rail, "RailInner", new Vector3(0, 0.05f, 0), Radius - 0.45f, Palette.Cyan, E, 0.018f);
            kit.Ring(rail, "RailOuter", new Vector3(0, 0.05f, 0), Radius + 0.45f, Palette.Pink, E, 0.018f);
            kit.Ring(rail, "RailGlow", new Vector3(0, 0.01f, 0), Radius, Palette.Purple, E, 0.05f);
            var pulses = rail.gameObject.AddComponent<TrackPulses>();
            pulses.Build(kit, Radius, E);

            // Thruster glow under every machine (they hover)
            foreach (var m in machines)
            {
                var glow = VisualKit.Primitive(PrimitiveType.Quad, m.transform, "Thrusters", new Vector3(0, 0.005f, -0.25f), new Vector3(1.3f, 1.3f, 1f),
                    kit.Additive(m.config.secondaryColor, VisualKit.GlowShape.SoftCircle, E, 0.7f), Quaternion.Euler(90, 0, 0));
                glow.AddComponent<Pulse>().speed = 9f;
            }

            // Play spot: one glowing ring where you stand
            var spot = kit.Ring(arcadeRoot, "PlaySpot", new Vector3(0, 0.012f, 0), 0.32f, Palette.Lemon, E, 0.012f);
            spot.AddComponent<Pulse>().amount = 0.05f;
            var spotLabel = VisualKit.Text(arcadeRoot, "PLAY SPOT", new Vector3(0, 0.02f, 0.42f), 0.06f, Palette.Lemon, 0.6f, true, Palette.Warm);
            spotLabel.transform.localRotation = Quaternion.Euler(90, 0, 0);

            // Console at your left hand: ◀  PLAY  ▶ plus the selected game's name
            var console = VisualKit.Group(arcadeRoot, "TrackConsole", new Vector3(-0.55f, 0.95f, 0.25f), Quaternion.Euler(-30, 200, 0));
            VisualKit.Box(console, "Panel", Vector3.zero, new Vector3(0.5f, 0.02f, 0.26f), kit.Surface(Palette.Deep, Color.black, E, 0.6f, Palette.Purple));
            kit.NeonTube(console, new Vector3(-0.25f, 0.012f, 0.13f), new Vector3(0.25f, 0.012f, 0.13f), Palette.Cyan, E, 0.008f, halo: false);
            // The console faces you (its +Z points at you), so your left is its +X.
            prev = Pad(kit, console, "<", new Vector3(0.17f, 0.015f, 0.03f), Palette.Cyan, 0.07f);
            play = Pad(kit, console, "PLAY", new Vector3(0f, 0.015f, 0.03f), Palette.Lemon, 0.1f);
            next = Pad(kit, console, ">", new Vector3(-0.17f, 0.015f, 0.03f), Palette.Cyan, 0.07f);
            prev.Pressed += () => Step(-1);
            next.Pressed += () => Step(+1);
            play.Pressed += () => PlayPressed?.Invoke();

            var screen = VisualKit.Group(arcadeRoot, "TrackScreen", new Vector3(-0.55f, 1.32f, 0.38f), Quaternion.Euler(0, 200, 0));
            VisualKit.Box(screen, "Backing", new Vector3(0, 0, -0.012f), new Vector3(0.62f, 0.3f, 0.01f), kit.Surface(Palette.Deep, Color.black, E, 0.6f, Palette.Pink));
            kit.NeonFrame(screen, Vector3.zero, 0.62f, 0.3f, Palette.Pink, E, 0.007f);
            title = VisualKit.Text(screen, "", new Vector3(0, 0.07f, 0), 0.05f, Palette.White, 0.58f, true, Palette.Pink);
            subtitle = VisualKit.Text(screen, "", new Vector3(0, -0.02f, 0), 0.026f, Palette.Cyan, 0.56f, false);
            status = VisualKit.Text(screen, "", new Vector3(0, -0.105f, 0), 0.022f, Palette.Lemon, 0.58f, false);
            foreach (var t in new[] { title, subtitle, status }) t.transform.localRotation = Quaternion.Euler(0, 180, 0);

            sfx = arcadeRoot.gameObject.AddComponent<AudioSource>();
            sfx.playOnAwake = false;
            sfx.spatialBlend = 0.6f;
            whoosh = ProceduralAudio.Whoosh(1.1f);

            var poses = Layout(Configs(), 0);
            for (int i = 0; i < machines.Count; i++) machines[i].transform.SetLocalPositionAndRotation(poses[i].position, poses[i].rotation);
            from = to = poses;
            Select(0, animate: false, raise: false);
        }

        PokeButton Pad(VisualKit kit, Transform parent, string text, Vector3 pos, Color col, float size)
        {
            var go = VisualKit.Primitive(PrimitiveType.Cylinder, parent, "Pad_" + text, pos, new Vector3(size, 0.01f, size), kit.Neon(col, EnvironmentId.Arcade, 0.9f));
            var b = go.AddComponent<PokeButton>();
            b.radius = size * 0.6f;
            var label = VisualKit.Text(parent, text, pos + new Vector3(0, 0.012f, 0f), text.Length > 1 ? 0.03f : 0.05f, Palette.Deep, 0.2f, true);
            label.transform.localRotation = Quaternion.Euler(90, 180, 0); // top of the text points away from you
            b.label = label;
            return b;
        }

        List<MachineConfig> Configs()
        {
            var list = new List<MachineConfig>();
            foreach (var m in machines) list.Add(m.config);
            return list;
        }

        // ---------------------------------------------------------------- selection

        public void Step(int dir)
        {
            if (!controlsEnabled || machines.Count == 0) return;
            Select((Selected + dir + machines.Count) % machines.Count, animate: true, raise: true);
        }

        /// <summary>Glide the machines so <paramref name="index"/> is in the play zone.</summary>
        public void Select(int index, bool animate = true, bool raise = false)
        {
            index = Mathf.Clamp(index, 0, machines.Count - 1);
            bool changed = index != Selected;
            Selected = index;
            from = new Pose[machines.Count];
            for (int i = 0; i < machines.Count; i++) from[i] = new Pose(machines[i].transform.localPosition, machines[i].transform.localRotation);
            to = Layout(Configs(), index);
            glideT = animate ? 0f : 1f;
            if (!animate) Apply(1f);
            for (int i = 0; i < machines.Count; i++) machines[i].SetSpotlight(i == index);
            var m = machines[index].config;
            title.text = m.displayName;
            subtitle.text = m.tagline + "\n<size=85%>" + Players(m) + "</size>";
            if (animate && changed && sfx != null && Application.isPlaying) sfx.PlayOneShot(whoosh, 0.6f);
            if (raise && changed) LocalSelectionChanged?.Invoke(index);
        }

        static string Players(MachineConfig m) => m.style switch
        {
            CabinetStyle.AirHockey => "1-2 PLAYERS",
            CabinetStyle.ZapAZorb => "1-2 PLAYERS (VERSUS)",
            _ => "PREVIEW - GAMEPLAY COMING SOON",
        };

        public void SetStatus(string text) { if (status != null) status.text = text; }

        /// <summary>Lock the controls (e.g. while entering a game).</summary>
        public void SetControlsEnabled(bool on) => controlsEnabled = on;

        void Update()
        {
            if (glideT < 1f)
            {
                glideT = Mathf.Min(1f, glideT + Time.deltaTime / GlideSeconds);
                Apply(glideT);
            }
            if (!controlsEnabled) return;

            // Thumbstick flick left/right on either controller, arrow keys in the editor
            for (int h = 0; h < 2; h++)
            {
                var c = h == 0 ? OVRInput.Controller.LTouch : OVRInput.Controller.RTouch;
                float x = DesktopRig.XRActive ? OVRInput.Get(OVRInput.Axis2D.PrimaryThumbstick, c).x : 0f;
                if (Mathf.Abs(x) > 0.75f && stickHeld[h] == 0) { stickHeld[h] = Mathf.Sign(x); Step((int)Mathf.Sign(x)); }
                else if (Mathf.Abs(x) < 0.3f) stickHeld[h] = 0;
            }
            var kb = Keyboard.current;
            if (kb != null)
            {
                if (kb.leftArrowKey.wasPressedThisFrame) Step(-1);
                if (kb.rightArrowKey.wasPressedThisFrame) Step(+1);
                if (kb.enterKey.wasPressedThisFrame) PlayPressed?.Invoke();
            }
        }

        void Apply(float t)
        {
            float e = t * t * (3f - 2f * t);
            for (int i = 0; i < machines.Count; i++)
            {
                var tr = machines[i].transform;
                Vector3 p = Vector3.Lerp(from[i].position, to[i].position, e);
                bool moving = (from[i].position - to[i].position).sqrMagnitude > 1e-4f;
                float lift = moving ? Mathf.Sin(Mathf.PI * t) * 0.35f : 0f;
                float hover = 0.06f + Mathf.Sin(Time.time * 1.7f + i) * 0.015f;
                tr.localPosition = p + Vector3.up * (lift + hover);
                tr.localRotation = Quaternion.Slerp(from[i].rotation, to[i].rotation, e);
            }
        }

        /// <summary>Editor previews: jump straight to a selection.</summary>
        public void PreviewSelect(int index)
        {
            Select(index, animate: false);
            for (int i = 0; i < machines.Count; i++) machines[i].ApplyVisuals(i == index ? 1f : 0f);
        }

        /// <summary>Editor previews: freeze a glide part-way.</summary>
        public void PreviewGlide(int fromIndex, int toIndex, float t)
        {
            Select(fromIndex, animate: false);
            Select(toIndex, animate: true);
            Apply(t);
        }
    }

    /// <summary>Glowing pulses racing around the monorail.</summary>
    public class TrackPulses : MonoBehaviour
    {
        Transform[] pulses;
        float radius;

        public void Build(VisualKit kit, float r, EnvironmentId env)
        {
            radius = r;
            pulses = new Transform[10];
            for (int i = 0; i < pulses.Length; i++)
            {
                var col = i % 2 == 0 ? Palette.Cyan : Palette.Pink;
                var p = VisualKit.Primitive(PrimitiveType.Sphere, transform, "Pulse", Vector3.zero, new Vector3(0.05f, 0.03f, 0.05f), kit.Neon(col, env, 1.8f));
                kit.Halo(p.transform, Vector3.zero, 8f, col, env, 0.6f);
                pulses[i] = p.transform;
            }
            Place(0f);
        }

        void Update() => Place(Time.time);

        void Place(float time)
        {
            if (pulses == null) return;
            for (int i = 0; i < pulses.Length; i++)
            {
                float a = time * 0.45f + i * Mathf.PI * 2f / pulses.Length;
                float r = radius + (i % 2 == 0 ? -0.45f : 0.45f);
                pulses[i].localPosition = new Vector3(Mathf.Cos(a) * r, 0.06f, Mathf.Sin(a) * r) * 1f;
            }
        }
    }
}
