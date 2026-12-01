using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR;

namespace ViR
{
    /// <summary>
    /// Entry point. Put this on ONE empty GameObject in the scene and press Play.
    /// It builds the whole arcade around wherever the player is standing, then runs the flow:
    ///   Welcome → Lobby (games spread around the hover-track; hop / glide / ride to one, PLAY)
    ///   → (transition) → InGame → ConfirmReturn → (transition) → Lobby
    /// Moving around shifts the arcade world (child of the origin), never the player's rig, so with a
    /// second headset in the room both share one world: moves, PLAY and exit are synced (ArcadeSession).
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
        /// The photo booth stands outside the track in the gap just left of the first game (in view when
        /// you start), its open front turned toward the middle of the arcade.
        /// </summary>
        public static Pose BoothPoseFor(IReadOnlyList<MachineConfig> configs)
        {
            float angle = -0.5f * 360f / Mathf.Max(1, configs.Count);   // the gap before game 0
            float radius = HoverTrack.Radius + 2.1f;                    // front edge clears the outer rail
            Vector3 outward = Quaternion.Euler(0, angle, 0) * Vector3.forward;
            return new Pose(HoverTrack.CenterFor(configs) + outward * radius, Quaternion.LookRotation(outward));
        }

        /// <summary>Which scenery gap the booth takes (the last one, just left of game 0).</summary>
        public static int BoothGap(int games) => Mathf.Max(1, games) - 1;

        VisualKit kit;
        Transform origin;
        ArcadeUIManager ui;
        Locomotion move;
        PalmMenu palm;
        Transform world;
        ushort worldSeq, peerWorldSeq;
        float lastWorldSend;
        bool worldDirty;
        const byte WorldChannel = 4; // 1 ZAP-A-ZORB, 2-3 avatars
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
            // Everything you see lives under the world, which moves when you hop / glide / ride.
            world = new GameObject("ArcadeWorld").transform;
            world.SetParent(origin, false);

            if (GetComponent<HandTracking>() == null) gameObject.AddComponent<HandTracking>();
            gameObject.AddComponent<HandOutline>().Build(kit); // see your hands: where to grab and poke
            Nav = gameObject.AddComponent<ArcadeNavigationInput>();
            gameObject.AddComponent<ControllerPointer>().Build(kit); // touch, or aim + trigger / pinch, presses any button
            games = gameObject.AddComponent<GameManager>();
            Environments = gameObject.AddComponent<EnvironmentManager>();

            // Audio
            sfx = gameObject.AddComponent<AudioSource>();
            sfx.playOnAwake = false;
            chime = ProceduralAudio.Chime();
            confirmClip = ProceduralAudio.Confirm();
            backClip = ProceduralAudio.Back();

            // Main arcade environment (decor + all cabinets)
            var arcade = MakeEnvRoot(EnvironmentId.Arcade, world, ProceduralAudio.ArcadeAmbience(), 0.3f,
                new Color(1.0f, 0.92f, 1.1f), new Color(0.35f, 0.22f, 0.6f));
            EnvironmentBuilders.BuildArcade(kit, arcade.transform, HoverTrack.CenterFor(machines), HoverTrack.Radius, machines.Count, BoothGap(machines.Count));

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
            Track.PlayPressed += OnPlayPressed;
            Track.RideRequested += i => { if (Current == State.Lobby) move.StartRide(Track.SpotOf(i)); };

            // Your avatar (and your friend's), and the photo booth where you style it.
            // Avatars live in origin space (your real body), the booth in the arcade world (it moves with it).
            Avatars = gameObject.AddComponent<PlayerAvatars>();
            Avatars.Build(kit, origin, cam);
            var boothPose = BoothPoseFor(machines);
            Booth = Photobooth.Build(kit, arcade.transform, boothPose, Avatars);

            move = gameObject.AddComponent<Locomotion>();
            // Hops snap onto every game's play spot, and onto the booth's stand spot (facing the mirror).
            var spotList = new List<Pose>(HoverTrack.Spots(machines))
            {
                new Pose(boothPose.position + boothPose.rotation * Photobooth.StandSpot, boothPose.rotation), // facing the mirror
            }.ToArray();
            move.Build(kit, origin, world, () => spotList, Track.Center, HoverTrack.Radius + 2.0f);
            move.WorldMoved += _ => worldDirty = true;

            // One game environment per machine, built around where that machine hovers
            for (int mi = 0; mi < machines.Count; mi++)
            {
                var cfg = machines[mi];
                if (Environments.Get(cfg.environment) != null) continue;
                EnvironmentRoot env;
                if (cfg.environment == EnvironmentId.Dance)
                {
                    env = MakeEnvRoot(EnvironmentId.Dance, world, ProceduralAudio.DanceBeat(), 0.35f,
                        new Color(1.1f, 0.85f, 1.15f), new Color(0.4f, 0.1f, 0.5f));
                    gameStations[cfg.id] = EnvironmentBuilders.BuildDance(kit, env.transform);
                }
                else if (cfg.environment == EnvironmentId.Claw)
                {
                    env = MakeEnvRoot(EnvironmentId.Claw, world, ProceduralAudio.ClawMusic(), 0.3f,
                        new Color(1.15f, 1.0f, 0.85f), new Color(0.55f, 0.3f, 0.25f));
                    EnvironmentBuilders.BuildClaw(kit, env.transform);
                    gameStations[cfg.id] = env.transform;
                }
                else if (cfg.environment == EnvironmentId.ZapAZorb)
                {
                    env = MakeEnvRoot(EnvironmentId.ZapAZorb, world, null, 0f,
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
                    env = MakeEnvRoot(EnvironmentId.AirHockey, world, null, 0f,
                        new Color(0.95f, 1.0f, 1.15f), new Color(0.2f, 0.25f, 0.55f));
                    var table = AirHockey.AirHockeyArena.Build(kit, env.transform, new AirHockey.TableSpec());
                    var game = env.gameObject.AddComponent<AirHockey.AirHockeyGame>();
                    game.view = table;
                    games.Register(cfg.id, game);
                    gameStations[cfg.id] = env.transform;
                }
                else continue;
                // Each game's world forms around its machine, facing its play spot.
                var pose = Track.MachinePoseOf(mi);
                env.transform.SetLocalPositionAndRotation(pose.position, pose.rotation);
            }

            // UI + transition FX (always visible, never dissolved)
            var uiRoot = new GameObject("UI").transform;
            uiRoot.SetParent(transform, false);
            ui = uiRoot.gameObject.AddComponent<ArcadeUIManager>();
            ui.Build(kit);
            ui.WelcomeGo.Pressed += () => { if (Current == State.Welcome) LeaveWelcome(); };
            ui.ReturnYes.Pressed += () => { if (Current == State.ConfirmReturn) StartCoroutine(ReturnToArcade(share: true)); };
            ui.ReturnNo.Pressed += KeepPlaying;
            var settings = uiRoot.gameObject.AddComponent<SettingsMenu>();
            settings.Build(kit, origin); // volume, floor height, movement; saved
            palm = uiRoot.gameObject.AddComponent<PalmMenu>();
            palm.Build(kit);
            palm.Pressed += () =>
            {
                if (Current == State.InGame) OnGameRequestsExit();
                else if (Current == State.Lobby || Current == State.Welcome) { if (settings.IsOpen) settings.Close(); else settings.Open(); }
            };
            var burst = kit.Burst(transform, "TransitionBurst", Palette.Pink, Palette.Cyan);
            Environments.Init(burst, sfx);

            foreach (var r in GetComponentsInChildren<EnvironmentRoot>(true)) Environments.Register(r);
            Environments.SetImmediate(EnvironmentId.Arcade);

            gameObject.AddComponent<ArcadeDebugPanel>().Init(this);

            if (Application.isPlaying)
            {
                Session = new ArcadeSession(origin);
                Session.EventReceived += OnSessionEvent;
                Session.DataReceived += OnSessionData;
                Avatars.Attach(Session);
                Session.PeerJoined += () =>
                {
                    // The host's arcade wins: the joiner jumps to where the host has moved it.
                    if (Session.IsHost) { worldDirty = true; lastWorldSend = -1f; }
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
            if (move != null) move.InputEnabled = s == State.Lobby;
            ControllerPointer.HandRays = s != State.InGame;   // in games, pinch grabs things
            if (palm != null) palm.SetLabel(s == State.InGame ? "EXIT" : s == State.Lobby || s == State.Welcome ? "SETTINGS" : "");
        }

        /// <summary>Games give the host (first headset in the arcade) the main spot, so the host lines up on it.</summary>
        bool HostOrSolo => Session == null || !Session.Connected || Session.IsHost;

        void LeaveWelcome()
        {
            sfx.PlayOneShot(confirmClip, 0.6f);
            ui.HideAll();
            SetState(State.Lobby);
        }

        void KeepPlaying()
        {
            if (Current != State.ConfirmReturn) return;
            sfx.PlayOneShot(backClip, 0.6f);
            ui.HideAll();
            games.SetPaused(false);
            SetState(State.InGame);
        }

        void OnPlayPressed(int bay)
        {
            if (Current != State.Lobby || bay < 0 || bay >= machineViews.Count) return;
            SendWorldNow(); // the friend lines up with you before the game forms
            Session?.Send(AirHockey.AirHockeyNet.EventKind.Play, (byte)bay);
            StartCoroutine(EnterGame(bay, snap: HostOrSolo));
        }

        /// <summary>The other headset browsed, pressed PLAY, or left a game: do the same here.</summary>
        void OnSessionEvent(AirHockey.AirHockeyNet.EventMsg e)
        {
            switch (e.kind)
            {
                case AirHockey.AirHockeyNet.EventKind.Play:
                    if (Current == State.Welcome) { ui.HideAll(); SetState(State.Lobby); }
                    if (Current != State.Lobby || e.a >= machineViews.Count) break;
                    StartCoroutine(EnterGame(e.a, snap: HostOrSolo)); // the host lines up on the spot; the friend follows
                    break;
                case AirHockey.AirHockeyNet.EventKind.ExitToArcade:
                    if (Current == State.InGame || Current == State.ConfirmReturn) StartCoroutine(ReturnToArcade(share: false));
                    break;
            }
        }

        // ---------------------------------------------------------------- shared world (channel 2)

        void SendWorld()
        {
            if (Session == null || !Session.Connected || move == null) return;
            bool heartbeat = Time.unscaledTime - lastWorldSend > 1f;
            if (!(worldDirty && Time.unscaledTime - lastWorldSend > 0.05f) && !heartbeat) return;
            SendWorldNow();
        }

        void SendWorldNow()
        {
            if (Session == null || !Session.Connected || move == null) return;
            worldDirty = false;
            lastWorldSend = Time.unscaledTime;
            var p = move.WorldPose;
            using var ms = new System.IO.MemoryStream(16);
            using var w = new System.IO.BinaryWriter(ms);
            w.Write(++worldSeq);
            w.Write(p.position.x);
            w.Write(p.position.z);
            w.Write(p.rotation.eulerAngles.y);
            Session.SendData(WorldChannel, ms.ToArray());
        }

        void OnSessionData(byte channel, byte[] data)
        {
            if (channel != WorldChannel || data.Length < 14 || move == null) return;
            using var r = new System.IO.BinaryReader(new System.IO.MemoryStream(data));
            ushort seq = r.ReadUInt16();
            if ((short)(seq - peerWorldSeq) <= 0 && peerWorldSeq != 0) return; // old or repeated packet
            peerWorldSeq = seq;
            if (worldDirty && Time.unscaledTime - lastWorldSend < 0.3f) return; // we're moving right now: ours wins
            var pose = new Pose(new Vector3(r.ReadSingle(), 0, r.ReadSingle()), Quaternion.Euler(0, r.ReadSingle(), 0));
            if (Current == State.Lobby || Current == State.Welcome) move.FollowPeer(pose);
            else move.SetWorldImmediate(pose);
        }

        void UpdateLobbyStatus()
        {
            bool together = Session != null && Session.Connected;
            string hint = !DesktopRig.XRActive ? "Arrow keys ride, Enter plays, WASD walks."
                : GameSettings.MoveMode == (int)Locomotion.Mode.Off ? "Moving is off (Settings). < > still ride."
                : together ? "Move and you both move. Walk to your side of the game."
                : "Aim at the floor: quick pinch hops, hold glides.";
            Track.SetStatus((Session != null ? Session.Status : "") + "\n" + hint);
        }

        void Update()
        {
            if (Nav == null) return;
            Session?.Update();
            SendWorld();
            switch (Current)
            {
                case State.Welcome:
                    UpdateLobbyStatus();
                    if (Session != null) ui.SetWelcomeStatus("<color=#FFE45C>" + Session.Status + "</color>");
                    if (Nav.SelectPressed) LeaveWelcome();
                    break;

                case State.Lobby:
                    UpdateLobbyStatus();
                    break;

                case State.InGame:
                    games.Tick();
                    break;

                case State.ConfirmReturn:
                    if (Nav.SelectPressed) StartCoroutine(ReturnToArcade(share: true));
                    else if (Nav.BackPressed) KeepPlaying();
                    break;
            }
        }

        Vector3 PlayerFloor => new Vector3(cam.transform.position.x, origin.position.y, cam.transform.position.z);

        /// <summary>Where you stand to play, measured from the machine toward you (m).</summary>
        public static float StandDistance(MachineConfig m) =>
            m.style == CabinetStyle.AirHockey ? new AirHockey.TableSpec().HalfLength + 0.45f : m.style == CabinetStyle.ZapAZorb ? 0.85f : 0.75f;

        IEnumerator EnterGame(int bay, bool snap)
        {
            var machine = machineViews[bay];
            SetState(State.Transitioning);
            sfx.PlayOneShot(confirmClip, 0.7f);
            ui.HideAll();
            // Line up exactly on the play spot, facing the game (shared, so a friend lines up too).
            if (snap && DesktopRig.XRActive) yield return move.RideTo(Track.SpotOf(bay), 0.35f);
            SendWorldNow();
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

        /// <summary>Debug panel / editor: press PLAY on the game you're at (or the nearest one).</summary>
        public void DebugPlay()
        {
            if (Current == State.Welcome) { ui.HideAll(); SetState(State.Lobby); }
            OnPlayPressed(Track.Current >= 0 ? Track.Current : Track.Nearest);
        }

        /// <summary>Editor previews: move the world so you stand on a game's play spot (eye at the origin, facing +Z).</summary>
        public void PreviewBay(int bay)
        {
            move.SetWorldImmediate(Locomotion.Align(Track.SpotOf(bay), Vector3.zero, 0f));
            Track.PreviewAt(bay);
        }
    }
}
