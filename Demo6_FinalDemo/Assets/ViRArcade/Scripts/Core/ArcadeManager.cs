using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR;

namespace ViR
{
    /// <summary>
    /// Entry point. Put this on ONE empty GameObject in the scene and press Play.
    /// It builds the whole arcade around wherever the player is standing, then runs the flow:
    ///   Welcome → Exploring → Confirming → (transition) → InGame → ConfirmReturn → (transition) → Exploring
    /// </summary>
    public class ArcadeManager : MonoBehaviour
    {
        public enum State { Loading, Welcome, Exploring, Confirming, Transitioning, InGame, ConfirmReturn }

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
        public SpatialStationManager Stations { get; private set; }
        public ArcadeNavigationInput Nav { get; private set; }

        VisualKit kit;
        Transform origin;
        GazeSelector gaze;
        ArcadeUIManager ui;
        GameManager games;
        AudioSource sfx;
        AudioClip chime, confirmClip, backClip;
        readonly List<ArcadeMachineInteraction> machineViews = new List<ArcadeMachineInteraction>();
        readonly Dictionary<string, Transform> gameStations = new Dictionary<string, Transform>();
        ArcadeMachineInteraction selected;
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
            Nav = gameObject.AddComponent<ArcadeNavigationInput>();
            gaze = gameObject.AddComponent<GazeSelector>();
            games = gameObject.AddComponent<GameManager>();
            Stations = gameObject.AddComponent<SpatialStationManager>();
            Stations.Init(origin);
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
            var spots = new List<Vector3>();
            foreach (var m in machines)
            {
                // Breadcrumbs lead to where you stand to play, not into the machine.
                var st = Stations.Get(m);
                float standZ = m.style == CabinetStyle.AirHockey ? new AirHockey.TableSpec().HalfLength + 0.45f : 0.75f;
                spots.Add(st.localPosition + st.Rotation * new Vector3(0, 0, standZ));
            }
            EnvironmentBuilders.BuildArcade(kit, arcade.transform, spots);

            var machineGroup = VisualKit.Group(arcade.transform, "Machines");
            foreach (var cfg in machines)
            {
                var root = new GameObject("Machine_" + cfg.id).transform;
                root.SetParent(machineGroup, false);
                Stations.Attach(cfg, root);
                var parts = CabinetBuilder.Build(kit, root, cfg);
                var view = root.gameObject.AddComponent<ArcadeMachineInteraction>();
                view.Init(cfg, parts);
                view.FocusChanged += OnFocusChanged;
                gaze.Register(view);
                machineViews.Add(view);
            }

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
                Stations.Attach(cfg, env.transform);
            }

            // UI + transition FX (always visible, never dissolved)
            var uiRoot = new GameObject("UI").transform;
            uiRoot.SetParent(transform, false);
            ui = uiRoot.gameObject.AddComponent<ArcadeUIManager>();
            ui.Build(kit);
            var burst = kit.Burst(transform, "TransitionBurst", Palette.Pink, Palette.Cyan);
            Environments.Init(burst, sfx);

            foreach (var r in GetComponentsInChildren<EnvironmentRoot>(true)) Environments.Register(r);
            Environments.SetImmediate(EnvironmentId.Arcade);

            gameObject.AddComponent<ArcadeDebugPanel>().Init(this);
        }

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
            MachineConfig.CreateDefault("dance", "DANCE REVOLUTION", "Step to the beat on the glowing pad!",
                CabinetStyle.Dance, EnvironmentId.Dance, Palette.Pink, Palette.Cyan, new Vector3(-1.7f, 0, 2.0f), 140f),
            MachineConfig.CreateDefault("airhockey", "AIR HOCKEY", "Two players, one table. Grab a mallet!",
                CabinetStyle.AirHockey, EnvironmentId.AirHockey, Palette.Cyan, Palette.Pink, new Vector3(0f, 0, 2.6f), 180f),
            MachineConfig.CreateDefault("claw", "CLAW MACHINE", "Steer the claw. Grab a prize. Glory awaits.",
                CabinetStyle.Claw, EnvironmentId.Claw, Palette.Cyan, Palette.Lemon, new Vector3(1.7f, 0, 2.0f), 220f),
        };

        // ---------------------------------------------------------------- flow

        void SetState(State s)
        {
            Current = s;
            bool selectable = s == State.Exploring;
            foreach (var m in machineViews) m.Selectable = selectable;
            gaze.enabled = s == State.Exploring;
            if (!gaze.enabled) gaze.Clear();
        }

        void OnFocusChanged(ArcadeMachineInteraction m, bool focused)
        {
            if (focused && Current == State.Exploring) sfx.PlayOneShot(chime, 0.6f);
        }

        void Update()
        {
            if (Nav == null) return;
            switch (Current)
            {
                case State.Welcome:
                    if (Nav.SelectPressed)
                    {
                        sfx.PlayOneShot(confirmClip, 0.6f);
                        ui.HideAll();
                        SetState(State.Exploring);
                    }
                    break;

                case State.Exploring:
                    if (Nav.SelectPressed && gaze.Focused != null && gaze.Focused.Ready)
                    {
                        selected = gaze.Focused;
                        sfx.PlayOneShot(confirmClip, 0.6f);
                        SetState(State.Confirming);
                        ui.ShowConfirm(selected.config);
                    }
                    break;

                case State.Confirming:
                    if (Nav.SelectPressed) StartCoroutine(EnterGame(selected));
                    else if (Nav.BackPressed)
                    {
                        sfx.PlayOneShot(backClip, 0.6f);
                        ui.HideAll();
                        selected = null;
                        SetState(State.Exploring);
                    }
                    break;

                case State.InGame:
                    games.Tick();
                    break;

                case State.ConfirmReturn:
                    if (Nav.SelectPressed) StartCoroutine(ReturnToArcade());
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

        IEnumerator EnterGame(ArcadeMachineInteraction machine)
        {
            SetState(State.Transitioning);
            sfx.PlayOneShot(confirmClip, 0.7f);
            ui.HideAll();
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

        IEnumerator ReturnToArcade()
        {
            SetState(State.Transitioning);
            sfx.PlayOneShot(backClip, 0.6f);
            games.End();
            ui.HideAll();
            yield return Environments.TransitionTo(EnvironmentId.Arcade, PlayerFloor);
            selected = null;
            SetState(State.Exploring);
        }

        // ---------------------------------------------------------------- debug hooks

        /// <summary>Skip straight into a machine's game (debug panel).</summary>
        public void DebugEnter(ArcadeMachineInteraction m)
        {
            if (Current != State.Exploring && Current != State.Welcome) return;
            ui.HideAll();
            StartCoroutine(EnterGame(m));
        }

        public void DebugMoveHere(ArcadeMachineInteraction m)
        {
            Stations.MoveToPlayer(m.config, cam.transform);
        }

        public void DebugResetStations() => Stations.ResetAll(machines);
    }
}
