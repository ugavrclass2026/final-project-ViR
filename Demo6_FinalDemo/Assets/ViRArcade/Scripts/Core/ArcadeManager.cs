using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR;

namespace ViR
{
    /// <summary>
    /// Entry point. Put this on ONE empty GameObject in the scene and press Play.
    /// It builds the whole arcade around wherever the player is standing, then runs the flow:
    ///   Welcome → Lobby (hover-track: ◀ PLAY ▶) → (transition) → InGame → ConfirmReturn → (transition) → Lobby
    /// With a second headset in the room, the track, PLAY and exit are shared (see ArcadeSession).
    /// </summary>
    public class ArcadeManager : MonoBehaviour
    {
        public enum State { Loading, Welcome, Lobby, Transitioning, InGame, ConfirmReturn }

        [Header("Machines (leave empty to use the two built-in defaults)")]
        public List<MachineConfig> machines = new List<MachineConfig>();

        [Header("Shaders (filled automatically; referenced here so builds include them)")]
        public Shader neonSurface;
        public Shader neonGlass;
        public Shader neonGrid;
        public Shader neonAdditive;
        public Shader arcadeScreen;
        public Shader airTable;
        public Shader carpet;
        public Shader prizeToy;

        [Header("Prizes (generated with VelChat: Tools/arcade.sh prizes)")]
        public PrizeLibrary prizes;

        [Header("Look")]
        [Tooltip("Background colour when running in the editor without passthrough")]
        public Color editorBackground = new Color(0.03f, 0.02f, 0.07f);

        public State Current { get; private set; } = State.Loading;
        public IReadOnlyList<ArcadeMachineInteraction> Machines => machineViews;
        public EnvironmentManager Environments { get; private set; }
        public ArcadeNavigationInput Nav { get; private set; }
        public HoverTrack Track { get; private set; }
        public ArcadeSession Session { get; private set; }
        public PlayerAvatars Avatars { get; private set; }
        public Photobooth Booth { get; private set; }

        /// <summary>
        /// The photo booth stands just outside the track on the front-left, in view when you start,
        /// its open front turned toward the middle of the arcade.
        /// </summary>
        public static Pose BoothPose
        {
            get
            {
                const float angle = -35f, radius = 4.7f; // from the track centre; front edge clears the outer rail
                Vector3 outward = Quaternion.Euler(0, angle, 0) * Vector3.forward;
                return new Pose(HoverTrack.Center + outward * radius, Quaternion.LookRotation(outward));
            }
        }

        VisualKit kit;
        Transform origin;
        ArcadeUIManager ui;
        Teleport teleport;
        GameManager games;
        AudioSource sfx;
        AudioClip chime, confirmClip, backClip;
        readonly List<ArcadeMachineInteraction> machineViews = new List<ArcadeMachineInteraction>();
        readonly Dictionary<string, Transform> gameStations = new Dictionary<string, Transform>();
        Camera cam;

#if UNITY_EDITOR
        void OnValidate()
        {
            if (neonSurface == null) neonSurface = Shader.Find("ViR/NeonSurface");
            if (neonGlass == null) neonGlass = Shader.Find("ViR/NeonGlass");
            if (neonGrid == null) neonGrid = Shader.Find("ViR/NeonGrid");
            if (neonAdditive == null) neonAdditive = Shader.Find("ViR/NeonAdditive");
            if (arcadeScreen == null) arcadeScreen = Shader.Find("ViR/ArcadeScreen");
            if (airTable == null) airTable = Shader.Find("ViR/AirTableSurface");
            if (carpet == null) carpet = Shader.Find("ViR/ArcadeCarpet");
            if (prizeToy == null) prizeToy = Shader.Find("ViR/PrizeToy");
        }
#endif

        IEnumerator Start()
        {
            // Wait for the camera (and, in a headset, for head tracking to report a pose).
            float wait = 0;
            while ((cam = Camera.main) == null || (XRSettings.isDeviceActive && cam.transform.localPosition == Vector3.zero && wait < 2f))
            {
                wait += Time.deltaTime;
                yield return null;
            }
            if (cam == null) { Debug.LogError("ViR: No camera tagged MainCamera in the scene."); yield break; }

            if (!ValidateShaders()) yield break;
            SetupCamera();
            BuildWorld(cam);
            SetState(State.Welcome);
            ui.ShowWelcome();
        }

        /// <summary>
        /// Builds the arcade, cabinets, game environments and UI around the camera's position.
        /// Called on Start at runtime, and directly by the editor preview tool (no Play mode needed).
        /// </summary>
        public void BuildWorld(Camera camera)
        {
            cam = camera;
            Build();
        }

        public ArcadeUIManager UI => ui;

        bool ValidateShaders()
        {
#if UNITY_EDITOR
            OnValidate();
#endif
            if (neonSurface && neonGlass && neonGrid && neonAdditive && arcadeScreen && airTable) return true;
            Debug.LogError("ViR: A ViR shader is missing. Check Assets/Shaders compiled without errors, then re-add ArcadeManager.");
            return false;
        }

        void SetupCamera()
        {
            cam.clearFlags = CameraClearFlags.SolidColor;
            // In the headset, a fully transparent background lets passthrough (the real room) show.
            cam.backgroundColor = DesktopRig.XRActive ? new Color(0, 0, 0, 0) : editorBackground;
            cam.nearClipPlane = 0.03f;
            if (!DesktopRig.XRActive && cam.GetComponent<DesktopRig>() == null && GetComponent<DesktopRig>() == null)
                gameObject.AddComponent<DesktopRig>();
        }

        // ---------------------------------------------------------------- build

        void Build()
        {
            kit = new VisualKit(neonSurface, neonGlass, neonGrid, neonAdditive, arcadeScreen, airTable)
            {
                carpet = carpet,
                prizeToy = prizeToy,
                prizeLibrary = prizes,
            };
            if (machines.Count == 0) machines = DefaultMachines();

            // Origin = the player's starting spot on the floor, facing where they look.
            Vector3 head = cam.transform.position;
            Vector3 fwd = cam.transform.forward; fwd.y = 0;
            if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
            origin = new GameObject("ArcadeOrigin").transform;
            origin.SetParent(transform, false);
            origin.SetPositionAndRotation(new Vector3(head.x, 0, head.z), Quaternion.LookRotation(fwd.normalized));

            if (GetComponent<HandTracking>() == null) gameObject.AddComponent<HandTracking>();
            gameObject.AddComponent<HandOutline>().Build(kit); // see your hands: where to grab and poke
            Nav = gameObject.AddComponent<ArcadeNavigationInput>();
            gameObject.AddComponent<ControllerPointer>().Build(kit); // aim + trigger presses any button
            teleport = gameObject.AddComponent<Teleport>();
            teleport.Build(kit, origin);
            games = gameObject.AddComponent<GameManager>();
            Environments = gameObject.AddComponent<EnvironmentManager>();

            // Audio
            sfx = gameObject.AddComponent<AudioSource>();
            sfx.playOnAwake = false;
            chime = ProceduralAudio.Chime();
            confirmClip = ProceduralAudio.Confirm();
            backClip = ProceduralAudio.Back();

            // Main arcade environment (decor + all cabinets)
            var arcade = MakeEnvRoot(EnvironmentId.Arcade, origin, ProceduralAudio.ArcadeAmbience(), 0.3f,
                new Color(1.0f, 0.92f, 1.1f), new Color(0.35f, 0.22f, 0.6f));
            EnvironmentBuilders.BuildArcade(kit, arcade.transform);

            var machineGroup = VisualKit.Group(arcade.transform, "Machines");
            foreach (var cfg in machines)
            {
                var root = new GameObject("Machine_" + cfg.id).transform;
                root.SetParent(machineGroup, false);
                var parts = CabinetBuilder.Build(kit, root, cfg);
                var view = root.gameObject.AddComponent<ArcadeMachineInteraction>();
                view.Init(cfg, parts);
                machineViews.Add(view);
            }
            Track = arcade.gameObject.AddComponent<HoverTrack>();
            Track.Build(kit, arcade.transform, machineViews);
            Track.LocalSelectionChanged += i => Session?.Send(AirHockey.AirHockeyNet.EventKind.TrackSelect, (byte)i);
            Track.PlayPressed += OnPlayPressed;

            // Your avatar (and your friend's), and the photo booth where you style it
            Avatars = gameObject.AddComponent<PlayerAvatars>();
            Avatars.Build(kit, origin, cam);
            Booth = Photobooth.Build(kit, arcade.transform, BoothPose, Avatars);

            // One game environment per machine, anchored to that machine's station
            foreach (var cfg in machines)
            {
                if (Environments.Get(cfg.environment) != null) continue;
                EnvironmentRoot env;
                if (cfg.environment == EnvironmentId.Dance)
                {
                    env = MakeEnvRoot(EnvironmentId.Dance, origin, ProceduralAudio.DanceBeat(), 0.35f,
                        new Color(1.1f, 0.85f, 1.15f), new Color(0.4f, 0.1f, 0.5f));
                    gameStations[cfg.id] = EnvironmentBuilders.BuildDance(kit, env.transform);
                }
                else if (cfg.environment == EnvironmentId.Claw)
                {
                    env = MakeEnvRoot(EnvironmentId.Claw, origin, ProceduralAudio.ClawMusic(), 0.3f,
                        new Color(1.15f, 1.0f, 0.85f), new Color(0.55f, 0.3f, 0.25f));
                    EnvironmentBuilders.BuildClaw(kit, env.transform);
                    gameStations[cfg.id] = env.transform;
                }
                else if (cfg.environment == EnvironmentId.ZapAZorb)
                {
                    env = MakeEnvRoot(EnvironmentId.ZapAZorb, origin, null, 0f,
                        new Color(0.95f, 1.1f, 1.0f), new Color(0.2f, 0.35f, 0.25f));
                    var saucer = Zorb.ZorbArena.Build(kit, env.transform, new Zorb.ZorbSpec(), out var rivalSaucer);
                    var zgame = env.gameObject.AddComponent<Zorb.ZorbGame>();
                    zgame.view = saucer;
                    zgame.hostView = saucer;
                    zgame.friendView = rivalSaucer;
                    games.Register(cfg.id, zgame);
                    gameStations[cfg.id] = env.transform;
                }
                else if (cfg.environment == EnvironmentId.AirHockey)
                {
                    env = MakeEnvRoot(EnvironmentId.AirHockey, origin, null, 0f,
                        new Color(0.95f, 1.0f, 1.15f), new Color(0.2f, 0.25f, 0.55f));
                    var table = AirHockey.AirHockeyArena.Build(kit, env.transform, new AirHockey.TableSpec());
                    var game = env.gameObject.AddComponent<AirHockey.AirHockeyGame>();
                    game.view = table;
                    games.Register(cfg.id, game);
                    gameStations[cfg.id] = env.transform;
                }
                else continue;
                // Each game's world forms around the play spot, facing you (like the machine in the play zone).
                var pose = HoverTrack.PlayPose(cfg);
                env.transform.SetLocalPositionAndRotation(pose.position, pose.rotation);
            }

            // UI + transition FX (always visible, never dissolved)
            var uiRoot = new GameObject("UI").transform;
            uiRoot.SetParent(transform, false);
            ui = uiRoot.gameObject.AddComponent<ArcadeUIManager>();
            ui.Build(kit);
            uiRoot.gameObject.AddComponent<SettingsMenu>().Build(kit, origin); // volume + floor height, saved
            var burst = kit.Burst(transform, "TransitionBurst", Palette.Pink, Palette.Cyan);
            Environments.Init(burst, sfx);

            foreach (var r in GetComponentsInChildren<EnvironmentRoot>(true)) Environments.Register(r);
            Environments.SetImmediate(EnvironmentId.Arcade);

            gameObject.AddComponent<ArcadeDebugPanel>().Init(this);

            if (Application.isPlaying)
            {
                Session = new ArcadeSession(origin);
                Session.EventReceived += OnSessionEvent;
                Avatars.Attach(Session);
                Session.PeerJoined += () =>
                {
                    teleport.ResetToHome(); // your virtual spot must match your real body now
                    if (Session.IsHost) Session.Send(AirHockey.AirHockeyNet.EventKind.TrackSelect, (byte)Track.Selected);
                };
            }
        }

        void OnDestroy() => Session?.Dispose();

        EnvironmentRoot MakeEnvRoot(EnvironmentId id, Transform parent, AudioClip ambience, float volume, Color top, Color bottom)
        {
            var go = new GameObject("Env_" + id);
            go.transform.SetParent(parent, false);
            var r = go.AddComponent<EnvironmentRoot>();
            r.id = id;
            r.ambientTop = top;
            r.ambientBottom = bottom;
            r.ambienceVolume = volume;
            if (ambience == null) return r;
            var src = go.AddComponent<AudioSource>();
            src.clip = ambience;
            src.loop = true;
            src.playOnAwake = false;
            src.volume = 0;
            if (Application.isPlaying) src.Play();
            r.ambience = src;
            return r;
        }

        static List<MachineConfig> DefaultMachines() => new List<MachineConfig>
        {
            MachineConfig.CreateDefault("airhockey", "AIR HOCKEY", "Two players, one table. Grab a mallet!",
                CabinetStyle.AirHockey, EnvironmentId.AirHockey, Palette.Cyan, Palette.Pink, Vector3.zero, 0f),
            MachineConfig.CreateDefault("zapazorb", "ZAP-A-ZORB", "Bonk the aliens. Don't bonk the bomb!",
                CabinetStyle.ZapAZorb, EnvironmentId.ZapAZorb, Palette.Mint, Palette.Purple, Vector3.zero, 0f),
            MachineConfig.CreateDefault("dance", "DANCE REVOLUTION", "Step to the beat on the glowing pad!",
                CabinetStyle.Dance, EnvironmentId.Dance, Palette.Pink, Palette.Cyan, Vector3.zero, 0f),
            MachineConfig.CreateDefault("claw", "CLAW MACHINE", "Steer the claw. Grab a prize. Glory awaits.",
                CabinetStyle.Claw, EnvironmentId.Claw, Palette.Cyan, Palette.Lemon, Vector3.zero, 0f),
        };

        // ---------------------------------------------------------------- flow

        void SetState(State s)
        {
            Current = s;
            if (Track != null) Track.SetControlsEnabled(s == State.Lobby);
        }

        void OnPlayPressed()
        {
            if (Current != State.Lobby) return;
            Session?.Send(AirHockey.AirHockeyNet.EventKind.Play, (byte)Track.Selected);
            StartCoroutine(EnterGame(machineViews[Track.Selected]));
        }

        /// <summary>The other headset browsed, pressed PLAY, or left a game: do the same here.</summary>
        void OnSessionEvent(AirHockey.AirHockeyNet.EventMsg e)
        {
            switch (e.kind)
            {
                case AirHockey.AirHockeyNet.EventKind.TrackSelect:
                    if (Current == State.Lobby || Current == State.Welcome) Track.Select(e.a, animate: Current == State.Lobby);
                    break;
                case AirHockey.AirHockeyNet.EventKind.Play:
                    if (Current == State.Welcome) { ui.HideAll(); SetState(State.Lobby); }
                    if (Current != State.Lobby || e.a >= machineViews.Count) break;
                    Track.Select(e.a, animate: false);
                    StartCoroutine(EnterGame(machineViews[e.a]));
                    break;
                case AirHockey.AirHockeyNet.EventKind.ExitToArcade:
                    if (Current == State.InGame || Current == State.ConfirmReturn) StartCoroutine(ReturnToArcade(share: false));
                    break;
            }
        }

        void UpdateLobbyStatus()
        {
            bool together = Session != null && Session.Connected;
            if (teleport != null) teleport.Allowed = !together;
            string move = !DesktopRig.XRActive ? "Arrow keys browse, Enter plays."
                : together ? "Teleport is off while playing together: walk to your spot."
                : "Push a thumbstick forward to teleport.";
            if (teleport != null && teleport.TriedWhileLocked) move = "<color=#FF6080>Teleport is off while playing together.</color>";
            Track.SetStatus((Session != null ? Session.Status : "") + "\n" + move);
        }

        void Update()
        {
            if (Nav == null) return;
            Session?.Update();
            switch (Current)
            {
                case State.Welcome:
                    if (Nav.SelectPressed)
                    {
                        sfx.PlayOneShot(confirmClip, 0.6f);
                        ui.HideAll();
                        SetState(State.Lobby);
                    }
                    break;

                case State.Lobby:
                    UpdateLobbyStatus();
                    break;

                case State.InGame:
                    games.Tick();
                    break;

                case State.ConfirmReturn:
                    if (Nav.SelectPressed) StartCoroutine(ReturnToArcade(share: true));
                    else if (Nav.BackPressed)
                    {
                        sfx.PlayOneShot(backClip, 0.6f);
                        games.SetPaused(false);
                        SetState(State.InGame);
                    }
                    break;
            }
        }

        Vector3 PlayerFloor => new Vector3(cam.transform.position.x, origin.position.y, cam.transform.position.z);

        /// <summary>Where you stand to play, measured from the machine toward you (m).</summary>
        public static float StandDistance(MachineConfig m) =>
            m.style == CabinetStyle.AirHockey ? new AirHockey.TableSpec().HalfLength + 0.45f : m.style == CabinetStyle.ZapAZorb ? 0.85f : 0.75f;

        IEnumerator EnterGame(ArcadeMachineInteraction machine)
        {
            SetState(State.Transitioning);
            sfx.PlayOneShot(confirmClip, 0.7f);
            ui.HideAll();
            teleport.ResetToHome(); // games are played from the play spot
            yield return machine.PowerUp();
            yield return Environments.TransitionTo(machine.config.environment, PlayerFloor);

            SetState(State.InGame);
            games.Begin(new GameContext
            {
                machine = machine.config,
                station = gameStations.TryGetValue(machine.config.id, out var st) ? st : machine.transform,
                environment = Environments.Get(machine.config.environment),
                ui = ui,
                nav = Nav,
                requestExit = OnGameRequestsExit,
            });
        }

        void OnGameRequestsExit()
        {
            if (Current != State.InGame) return;
            games.SetPaused(true);
            SetState(State.ConfirmReturn);
            ui.ShowReturnConfirm();
        }

        IEnumerator ReturnToArcade(bool share)
        {
            if (share) Session?.Send(AirHockey.AirHockeyNet.EventKind.ExitToArcade);
            SetState(State.Transitioning);
            sfx.PlayOneShot(backClip, 0.6f);
            games.End();
            ui.HideAll();
            yield return Environments.TransitionTo(EnvironmentId.Arcade, PlayerFloor);
            SetState(State.Lobby);
        }

        // ---------------------------------------------------------------- debug hooks

        /// <summary>Debug panel / editor: press PLAY on the selected game.</summary>
        public void DebugPlay()
        {
            if (Current == State.Welcome) { ui.HideAll(); SetState(State.Lobby); }
            OnPlayPressed();
        }
    }
}
