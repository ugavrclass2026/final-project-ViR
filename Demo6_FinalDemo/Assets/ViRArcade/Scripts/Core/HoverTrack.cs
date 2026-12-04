using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ViR
{
    /// <summary>
    /// The hover-track: a big glowing monorail loop with the arcade's games spread out around it, each
    /// hovering at its own bay. Every bay has a glowing PLAY SPOT on the floor and a console:
    ///   ◀ / ▶  ride the track to the previous / next game (you glide there, see <see cref="Locomotion"/>)
    ///   PLAY   start this game
    /// You can also walk, hop or glide anywhere (Locomotion). The bay you're standing at lights up.
    ///
    /// Coordinates are local to the arcade world. The first game's play spot is where you started
    /// (the origin, facing +Z); the loop's centre is behind you.
    /// </summary>
    public class HoverTrack : MonoBehaviour
    {
        /// <summary>Loop radius for the current arcade (grows with the number of games: about 5 m of track per game).</summary>
        public static float Radius { get; private set; } = 4.6f;
        public static float RadiusFor(int games) => Mathf.Max(4.6f, games * 6.5f / (2f * Mathf.PI));
        /// <summary>How close to a play spot counts as "at this game" (m).</summary>
        public const float BayReach = 1.5f;

        public Vector3 Center { get; private set; }
        /// <summary>The bay you're standing at, or -1.</summary>
        public int Current { get; private set; } = -1;
        /// <summary>The closest bay, wherever you are.</summary>
        public int Nearest { get; private set; }
        public IReadOnlyList<ArcadeMachineInteraction> Machines => machines;

        /// <summary>PLAY pressed at a bay (index).</summary>
        public event Action<int> PlayPressed;
        /// <summary>START / EXIT on the podium of the bay whose game you're playing.</summary>
        public event Action<int> StartPressed, ExitPressed;
        /// <summary>◀ / ▶ or a thumbstick flick: ride to this bay.</summary>
        public event Action<int> RideRequested;

        readonly List<ArcadeMachineInteraction> machines = new List<ArcadeMachineInteraction>();
        Pose[] machinePoses, spots;
        Bay[] bays;
        Transform root;
        Camera cam;
        readonly float[] stickHeld = new float[2];
        bool controlsEnabled = true;
        int previewBay = -2;

        class Bay
        {
            public PokeButton prev, play, next, start, exit;
            public bool inGame;
            public TextMeshPro status;
            public bool live = true;
        }

        // ---------------------------------------------------------------- layout (pure, tested)

        /// <summary>Loop centre, chosen so the first game's play spot is at the origin.</summary>
        public static Vector3 CenterFor(IReadOnlyList<MachineConfig> configs)
        {
            Radius = RadiusFor(configs.Count);
            return new Vector3(0, 0, -(Radius - ArcadeManager.StandDistance(configs[0])));
        }

        /// <summary>Where game i of n hovers on the loop, its front (+Z) facing the middle.</summary>
        public static Pose MachinePose(int i, int n, Vector3 center)
        {
            float ang = i * 360f / Mathf.Max(1, n) * Mathf.Deg2Rad;   // 0 = straight ahead of where you start
            var pos = center + new Vector3(Mathf.Sin(ang), 0, Mathf.Cos(ang)) * Radius;
            var dir = center - pos; dir.y = 0;
            return new Pose(pos, Quaternion.LookRotation(dir.normalized));
        }

        /// <summary>Where you stand to play a machine: in front of it, facing it.</summary>
        public static Pose SpotPose(MachineConfig m, Pose machine) =>
            new Pose(machine.position + machine.rotation * Vector3.forward * ArcadeManager.StandDistance(m),
                     machine.rotation * Quaternion.Euler(0, 180, 0));

        public static Pose[] MachinePoses(IReadOnlyList<MachineConfig> configs)
        {
            var c = CenterFor(configs);
            var poses = new Pose[configs.Count];
            for (int i = 0; i < poses.Length; i++) poses[i] = MachinePose(i, poses.Length, c);
            return poses;
        }

        public static Pose[] Spots(IReadOnlyList<MachineConfig> configs)
        {
            var m = MachinePoses(configs);
            var s = new Pose[m.Length];
            for (int i = 0; i < s.Length; i++) s[i] = SpotPose(configs[i], m[i]);
            return s;
        }

        public Pose MachinePoseOf(int i) => machinePoses[i];
        public Pose SpotOf(int i) => spots[i];

        // ---------------------------------------------------------------- build

        public void Build(VisualKit kit, Transform arcadeRoot, List<ArcadeMachineInteraction> views)
        {
            root = arcadeRoot;
            machines.AddRange(views);
            var configs = Configs();
            Center = CenterFor(configs);
            machinePoses = MachinePoses(configs);
            spots = Spots(configs);
            const EnvironmentId E = EnvironmentId.Arcade;

            // Monorail loop: two neon rails and chasing light pulses
            var rail = VisualKit.Group(arcadeRoot, "HoverTrack", Center);
            kit.Ring(rail, "RailInner", new Vector3(0, 0.05f, 0), Radius - 0.45f, Palette.Cyan, E, 0.02f);
            kit.Ring(rail, "RailOuter", new Vector3(0, 0.05f, 0), Radius + 0.45f, Palette.Pink, E, 0.02f);
            kit.Ring(rail, "RailGlow", new Vector3(0, 0.01f, 0), Radius, Palette.Purple, E, 0.06f);
            rail.gameObject.AddComponent<TrackPulses>().Build(kit, Radius, E);

            bays = new Bay[machines.Count];
            for (int i = 0; i < machines.Count; i++)
            {
                var m = machines[i];
                m.transform.SetLocalPositionAndRotation(machinePoses[i].position, machinePoses[i].rotation);

                // Thruster glow under every machine (they hover)
                var glow = VisualKit.Primitive(PrimitiveType.Quad, m.transform, "Thrusters", new Vector3(0, 0.005f, -0.25f), new Vector3(1.3f, 1.3f, 1f),
                    kit.Additive(m.config.secondaryColor, VisualKit.GlowShape.SoftCircle, E, 0.7f), Quaternion.Euler(90, 0, 0));
                glow.AddComponent<Pulse>().speed = 9f;

                bays[i] = BuildBay(kit, arcadeRoot, i, m.config);
            }

            SetCurrent(-1, force: true);
        }

        Bay BuildBay(VisualKit kit, Transform arcadeRoot, int i, MachineConfig m)
        {
            const EnvironmentId E = EnvironmentId.Arcade;
            var bay = new Bay();
            // The bay's frame: origin on the play spot, +Z toward the machine (same as where you start).
            var g = VisualKit.Group(arcadeRoot, "Bay_" + m.id, spots[i].position, spots[i].rotation);

            var spot = kit.Ring(g, "PlaySpot", new Vector3(0, 0.012f, 0), 0.32f, Palette.Lemon, E, 0.012f);
            spot.AddComponent<Pulse>().amount = 0.05f;
            var spotLabel = VisualKit.Text(g, "PLAY SPOT", new Vector3(0, 0.02f, -0.45f), 0.06f, Palette.Lemon, 0.6f, true, Palette.Warm);
            spotLabel.transform.localRotation = Quaternion.Euler(90, 0, 0);
            var nameLabel = VisualKit.Text(g, m.displayName, new Vector3(0, 0.02f, -0.58f), 0.08f, m.primaryColor, 1.4f, true, m.secondaryColor);
            nameLabel.transform.localRotation = Quaternion.Euler(90, 0, 0);

            // Podium at your left hand, turned to face you, its panel tipped up toward you like a lectern.
            // PLAY in the arcade; START and EXIT while you're playing this game.
            var podiumPos = new Vector3(-0.55f, 0f, 0.3f);
            var podium = VisualKit.Group(g, "Podium", podiumPos, Quaternion.LookRotation(new Vector3(-podiumPos.x, 0f, -podiumPos.z))); // +Z points at you
            var podBody = kit.Surface(Palette.Plum, Color.black, E, 0.7f, m.primaryColor);
            VisualKit.Box(podium, "Base", new Vector3(0, 0.03f, 0), new Vector3(0.4f, 0.06f, 0.34f), podBody);
            VisualKit.Box(podium, "Column", new Vector3(0, 0.47f, 0), new Vector3(0.2f, 0.86f, 0.18f), podBody);
            kit.NeonTube(podium, new Vector3(-0.1f, 0.06f, 0.091f), new Vector3(-0.1f, 0.88f, 0.091f), m.secondaryColor, E, 0.008f, halo: false);
            kit.NeonTube(podium, new Vector3(0.1f, 0.06f, 0.091f), new Vector3(0.1f, 0.88f, 0.091f), m.secondaryColor, E, 0.008f, halo: false);
            var console = VisualKit.Group(podium, "Panel", new Vector3(0, 0.98f, 0), Quaternion.Euler(35f, 0f, 0f)); // top tilts toward you
            VisualKit.Box(console, "Top", Vector3.zero, new Vector3(0.44f, 0.03f, 0.26f), kit.Surface(Palette.Deep, Color.black, E, 0.6f, Palette.Purple));
            kit.NeonTube(console, new Vector3(-0.22f, 0.017f, 0.13f), new Vector3(0.22f, 0.017f, 0.13f), Palette.Cyan, E, 0.008f, halo: false);
            VisualKit.Box(podium, "Neck", new Vector3(0, 0.92f, -0.02f), new Vector3(0.18f, 0.1f, 0.14f), podBody);
            // The panel faces you (its +Z points at you), so your left is its +X.
            bay.play = Pad(kit, console, "PLAY", new Vector3(0f, 0.02f, 0f), Palette.Lemon, 0.12f);
            bay.start = Pad(kit, console, "START", new Vector3(0.1f, 0.02f, 0f), Palette.Mint, 0.1f);
            bay.exit = Pad(kit, console, "EXIT", new Vector3(-0.1f, 0.02f, 0f), Palette.Warm, 0.1f);
            bay.prev = bay.next = null;
            int n = machines.Count, me = i;
            bay.play.Pressed += () => { if (controlsEnabled && !bay.inGame) PlayPressed?.Invoke(me); };
            bay.start.Pressed += () => { if (bay.inGame) StartPressed?.Invoke(me); };
            bay.exit.Pressed += () => { if (bay.inGame) ExitPressed?.Invoke(me); };
            ShowPad(bay.start, false);
            ShowPad(bay.exit, false);

            var screen = VisualKit.Group(g, "TrackScreen", new Vector3(-0.55f, 1.32f, 0.38f), Quaternion.Euler(0, 200, 0));
            VisualKit.Box(screen, "Backing", new Vector3(0, 0, -0.012f), new Vector3(0.62f, 0.3f, 0.01f), kit.Surface(Palette.Deep, Color.black, E, 0.6f, Palette.Pink));
            kit.NeonFrame(screen, Vector3.zero, 0.62f, 0.3f, Palette.Pink, E, 0.007f);
            var title = VisualKit.Text(screen, m.displayName, new Vector3(0, 0.07f, 0), 0.05f, Palette.White, 0.58f, true, Palette.Pink);
            var subtitle = VisualKit.Text(screen, m.tagline + "\n<size=85%>" + Players(m) + "</size>", new Vector3(0, -0.02f, 0), 0.026f, Palette.Cyan, 0.56f, false);
            bay.status = VisualKit.Text(screen, "", new Vector3(0, -0.105f, 0), 0.022f, Palette.Lemon, 0.58f, false);
            foreach (var t in new[] { title, subtitle, bay.status }) t.transform.localRotation = Quaternion.Euler(0, 180, 0);
            return bay;
        }

        PokeButton Pad(VisualKit kit, Transform parent, string text, Vector3 pos, Color col, float size)
        {
            var go = VisualKit.Primitive(PrimitiveType.Cylinder, parent, "Pad_" + text, pos, new Vector3(size, 0.01f, size), kit.Neon(col, EnvironmentId.Arcade, 0.9f));
            var b = go.AddComponent<PokeButton>();
            b.radius = size * 0.6f;
            var label = VisualKit.Text(parent, text, pos + new Vector3(0, 0.012f, 0f), text.Length > 4 ? 0.022f : text.Length > 1 ? 0.028f : 0.05f, Palette.Deep, 0.2f, true);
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

        static string Players(MachineConfig m) => m.style switch
        {
            CabinetStyle.AirHockey => "1-2 PLAYERS",
            CabinetStyle.ZapAZorb => "1-2 PLAYERS (VERSUS)",
            CabinetStyle.HoopShot => "1-2 PLAYERS (VERSUS) · 45 SECONDS",
            CabinetStyle.TargetBlaster => "1 PLAYER · 45 SECONDS",
            CabinetStyle.SkeeBall => "1 PLAYER · 9 BALLS",
            CabinetStyle.Dance => "1 PLAYER · 4 SONGS · 3 LEVELS",
            CabinetStyle.Claw => "1 PLAYER · GRAB THE JOYSTICK",
            _ => "PREVIEW - GAMEPLAY COMING SOON",
        };

        // ---------------------------------------------------------------- runtime

        public void SetStatus(string text)
        {
            if (bays == null) return;
            foreach (var b in bays) b.status.text = text;
        }

        /// <summary>Lock the controls (e.g. while entering a game).</summary>
        public void SetControlsEnabled(bool on) => controlsEnabled = on;

        /// <summary>Thumbstick flick / arrow keys: ride from the bay you're at (or the nearest) to the next one.</summary>
        public void Step(int dir)
        {
            if (!controlsEnabled || machines.Count == 0) return;
            int from = Current >= 0 ? Current : Nearest;
            int to = (from + dir + machines.Count) % machines.Count;
            // Away from every bay, the first flick just takes you to the nearest one.
            if (Current < 0 && dir != 0) to = Nearest;
            RideRequested?.Invoke(to);
        }

        void Update()
        {
            if (cam == null) cam = Camera.main;
            if (cam != null && root != null && previewBay == -2)
            {
                Vector3 p = root.InverseTransformPoint(cam.transform.position);
                int best = 0;
                float bestD = float.MaxValue;
                for (int i = 0; i < spots.Length; i++)
                {
                    Vector3 d = p - spots[i].position; d.y = 0;
                    if (d.sqrMagnitude < bestD) { bestD = d.sqrMagnitude; best = i; }
                }
                Nearest = best;
                SetCurrent(bestD < BayReach * BayReach ? best : -1);
            }

            // Hover bob
            for (int i = 0; i < machines.Count; i++)
                machines[i].transform.localPosition = machinePoses[i].position + Vector3.up * (0.06f + Mathf.Sin(Time.time * 1.7f + i) * 0.015f);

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
                if (kb.enterKey.wasPressedThisFrame && Current >= 0) PlayPressed?.Invoke(Current);
            }
        }

        void SetCurrent(int bay, bool force = false)
        {
            if (bay == Current && !force) return;
            Current = bay;
            for (int i = 0; i < machines.Count; i++)
            {
                bool live = i == bay;
                machines[i].SetSpotlight(live);
                var b = bays[i];
                if (b.live == live && !force) continue;
                b.live = live;
                // Only the console you're standing at takes presses (so a far-away one never steals your pointer).
                b.play.enabled = b.start.enabled = b.exit.enabled = live || b.inGame;
            }
        }

        /// <summary>Switch a bay's podium between PLAY (arcade) and START / EXIT (you're playing its game).</summary>
        public void SetInGame(int bay, bool on)
        {
            if (bays == null || bay < 0 || bay >= bays.Length) return;
            var b = bays[bay];
            b.inGame = on;
            ShowPad(b.play, !on);
            ShowPad(b.start, on);
            ShowPad(b.exit, on);
            b.play.enabled = b.start.enabled = b.exit.enabled = true;
        }

        static void ShowPad(PokeButton p, bool on)
        {
            p.gameObject.SetActive(on);
            if (p.label != null) p.label.gameObject.SetActive(on);
        }

        /// <summary>Editor previews: pretend you're at a bay (no camera tracking).</summary>
        public void PreviewAt(int bay)
        {
            previewBay = bay;
            SetCurrent(bay, force: true);
            for (int i = 0; i < machines.Count; i++)
            {
                machines[i].ApplyVisuals(i == bay ? 1f : 0f);
                machines[i].transform.localPosition = machinePoses[i].position + Vector3.up * 0.06f;
            }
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
            pulses = new Transform[16];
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
                float a = time * 0.3f + i * Mathf.PI * 2f / pulses.Length;
                float r = radius + (i % 2 == 0 ? -0.45f : 0.45f);
                pulses[i].localPosition = new Vector3(Mathf.Cos(a) * r, 0.06f, Mathf.Sin(a) * r);
            }
        }
    }
}
