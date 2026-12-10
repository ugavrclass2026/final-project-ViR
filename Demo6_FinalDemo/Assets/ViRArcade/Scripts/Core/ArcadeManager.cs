using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR;

namespace ViR
{
    /// <summary>
    /// Entry point. Put this on ONE empty GameObject in the scene and press Play.
    /// It builds the whole arcade around wherever the player is standing, then runs the flow:
    ///   Start menu (JOIN, or VIEW FROM ABOVE ⇄ menu) → Lobby (games spread around the hover-track; hop / glide / ride to one, PLAY)
    ///   → (transition) → InGame → ConfirmReturn → (transition) → Lobby
    /// Moving around shifts the arcade world (child of the origin), never the player's rig, so with a
    /// second headset in the room both share one world: moves, PLAY and exit are synced (ArcadeSession).
    /// </summary>
    public class ArcadeManager : MonoBehaviour
    {
        /// <summary>Welcome = the start menu (its own place, see <see cref="TitleScreen"/>); Spectate = watching from above.</summary>
        public enum State { Loading, Welcome, Lobby, Transitioning, InGame, ConfirmReturn, Spectate }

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
            if (ArcadeLayout.Pods) return ArcadeLayout.BoothPose;
            float angle = -0.5f * 360f / Mathf.Max(1, configs.Count);   // the gap before game 0
            var center = HoverTrack.CenterFor(configs);
            float radius = HoverTrack.RadiusFor(configs.Count) + 2.1f;  // front edge clears the outer rail
            Vector3 outward = Quaternion.Euler(0, angle, 0) * Vector3.forward;
            return new Pose(center + outward * radius, Quaternion.LookRotation(outward));
        }

        /// <summary>
        /// Where a joining friend appears: their own pad beside the first game's play spot (the host starts
        /// on that spot), facing the same game, so you don't start inside each other.
        /// </summary>
        public static readonly Pose JoinPad = new Pose(new Vector3(1.3f, 0, 0.1f), Quaternion.Euler(0, -12f, 0));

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
        int shownMoveMode = -1;
        const byte WorldChannel = 4; // 1 ZAP-A-ZORB, 2-3 avatars
        GameManager games;
        AudioSource sfx;
        AudioClip chime, confirmClip, backClip;
        readonly List<ArcadeMachineInteraction> machineViews = new List<ArcadeMachineInteraction>();
        readonly Dictionary<string, Transform> gameStations = new Dictionary<string, Transform>();
        Camera cam;
        TitleScreen title;
        SpectatorView spectator;
        SettingsMenu settings;
        ParticleSystem transitionBurst;
        AudioClip arriveWhoosh;
        bool busy; // a menu transition is running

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
            ShowTitle(intro: true);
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
            // Fully virtual: no passthrough (seeing the real room move under you made people sick).
            cam.backgroundColor = editorBackground;
            if (OVRManager.instance != null) OVRManager.instance.isInsightPassthroughEnabled = false;
            foreach (var layer in FindObjectsByType<OVRPassthroughLayer>(FindObjectsSortMode.None)) layer.enabled = false;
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
            var arcade = MakeEnvRoot(EnvironmentId.Arcade, world, ProceduralAudio.ArcadeAmbience(), 0.4f,
                new Color(1.0f, 0.92f, 1.1f), new Color(0.35f, 0.22f, 0.6f));
            var trackCenter = HoverTrack.CenterFor(machines);
            EnvironmentBuilders.BuildArcade(kit, arcade.transform, trackCenter, HoverTrack.RadiusFor(machines.Count), machines.Count, BoothGap(machines.Count));

            var machineGroup = VisualKit.Group(arcade.transform, "Machines");
            foreach (var cfg in machines)
            {
                var root = new GameObject("Machine_" + cfg.id).transform;
                root.SetParent(machineGroup, false);
                var parts = CabinetBuilder.Build(kit, root, cfg);
                var mini = root.GetComponent<Mini.MiniGame>();
                if (mini != null) { games.Register(cfg.id, mini); gameStations[cfg.id] = root; }
                var view = root.gameObject.AddComponent<ArcadeMachineInteraction>();
                view.Init(cfg, parts);
                machineViews.Add(view);
            }
            Track = arcade.gameObject.AddComponent<HoverTrack>();
            Track.Build(kit, arcade.transform, machineViews);
            ClearDecorAround(arcade.transform, machineGroup);
            Track.PlayPressed += OnPlayPressed; // keyboard Enter / debug panel only: in VR you press a game's own START

            // Your avatar (and your friend's), and the photo booth where you style it.
            // Avatars live in origin space (your real body), the booth in the arcade world (it moves with it).
            // Spectator view: a live web page any laptop on the same Wi-Fi can open (no headset needed)
            if (Application.isPlaying && GetComponent<SpectatorStream>() == null) gameObject.AddComponent<SpectatorStream>();
            Avatars = gameObject.AddComponent<PlayerAvatars>();
            Avatars.Build(kit, world, cam); // in arcade-world space: your friend's avatar is where they are in the arcade
            var boothPose = BoothPoseFor(machines);
            Booth = Photobooth.Build(kit, arcade.transform, boothPose, Avatars);

            // (A joining friend still appears at JoinPad, but it's no longer marked on the floor: the games have their own P1 / P2 circles.)

            move = gameObject.AddComponent<Locomotion>();
            // Hops snap onto every game's play spot, and onto the booth's stand spot (facing the mirror).
            var spotList = new List<Pose>(HoverTrack.Spots(machines))
            {
                new Pose(boothPose.position + boothPose.rotation * Photobooth.StandSpot, boothPose.rotation), // facing the mirror
                JoinPad,
            }.ToArray();
            move.Build(kit, origin, world, () => spotList, Track.Center, HoverTrack.RadiusFor(machines.Count) + EnvironmentBuilders.HallExtra);
            move.SetObstacles(BuildObstacles(arcade.transform, machineViews, world));
            foreach (var sp in spotList)
                if (move.Blocked(new Vector3(sp.position.x, 0f, sp.position.z))) Debug.LogWarning($"[Arcade] A play spot at {sp.position} is inside something solid");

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
                    var stagePad = EnvironmentBuilders.BuildDance(kit, env.transform);
                    gameStations[cfg.id] = stagePad;
                    var dance = env.gameObject.AddComponent<Dance.DanceGame>();
                    dance.Build(kit, stagePad); // song select, arrows, hand targets
                    games.Register(cfg.id, dance);
                }
                else if (cfg.environment == EnvironmentId.Claw)
                {
                    env = MakeEnvRoot(EnvironmentId.Claw, world, ProceduralAudio.ClawMusic(), 0.3f,
                        new Color(1.15f, 1.0f, 0.85f), new Color(0.55f, 0.3f, 0.25f));
                    EnvironmentBuilders.BuildClaw(kit, env.transform);
                    gameStations[cfg.id] = env.transform;
                    var clawGame = env.gameObject.AddComponent<Claw.ClawGame>();
                    clawGame.Build(kit, env.transform, Avatars); // joystick, START + DROP, physics prizes, accessory capsules
                    games.Register(cfg.id, clawGame);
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

            // Every game's own START buttons: press one from the arcade and that game starts right there.
            for (int mi = 0; mi < machines.Count; mi++)
            {
                if (!(games.Get(machines[mi].id) is IHasStartButtons hs) || hs.StartButtons == null) continue;
                for (int seat = 0; seat < hs.StartButtons.Length; seat++)
                {
                    int bay = mi, st = seat;
                    if (hs.StartButtons[seat] != null) hs.StartButtons[seat].Pressed += () => OnStartButton(bay, st);
                }
            }

            // UI + transition FX (always visible, never dissolved)
            var uiRoot = new GameObject("UI").transform;
            uiRoot.SetParent(transform, false);
            ui = uiRoot.gameObject.AddComponent<ArcadeUIManager>();
            ui.Build(kit);
            ui.WelcomeGo.Pressed += () => { if (Current == State.Welcome && welcomeStep == 0) StartCoroutine(JoinArcade()); };
            ui.BoardYes.Pressed += BoardYes;
            ui.BoardNo.Pressed += BoardNo;
            BalanceBoard.Ensure();
            ui.ReturnYes.Pressed += () => { if (Current == State.ConfirmReturn) StartCoroutine(ReturnToArcade(share: true)); };
            ui.ReturnNo.Pressed += KeepPlaying;
            settings = uiRoot.gameObject.AddComponent<SettingsMenu>();
            settings.Build(kit, origin); // volume, floor height, movement; saved
            palm = uiRoot.gameObject.AddComponent<PalmMenu>();
            palm.Build(kit);
            palm.Pressed += label =>
            {
                if (label == "EXIT" && Current == State.InGame) OnGameRequestsExit();
                else if (label == "EXIT" && Current == State.Spectate) StartCoroutine(StopSpectating());
                else if (label == "HOP" && (Current == State.Lobby || Current == State.InGame)) move.StartHandHop();
                else if (label == "SETTINGS" && (Current == State.Lobby || Current == State.Welcome)) { if (settings.IsOpen) settings.Close(); else settings.Open(); }
            };
            settings.LinedUp += ApplyLineUp;
            settings.BoardCalibrateRequested += CalibrateBoardFromSettings;
            var burst = kit.Burst(transform, "TransitionBurst", Palette.Pink, Palette.Cyan);
            transitionBurst = burst;
            Environments.Init(burst, sfx);
            arriveWhoosh = ProceduralAudio.Whoosh(1.6f);

            // The start menu (its own place) and the view from above
            title = uiRoot.gameObject.AddComponent<TitleScreen>();
            title.Build(kit, origin, cam);
            bool AtMenu() => Current == State.Welcome && welcomeStep == 0 && !busy;
            title.Join.Pressed += () => { if (AtMenu()) StartCoroutine(JoinArcade()); };
            title.Spectate.Pressed += () => { if (AtMenu()) StartCoroutine(StartSpectating()); };
            title.Settings.Pressed += () => { if (AtMenu()) { if (settings.IsOpen) settings.Close(); else settings.Open(); } };
            title.Board.Pressed += () => { if (AtMenu()) AskAboutBoard(); };
            SpectatorView.FitTo(HoverTrack.RadiusFor(machines.Count));
            spectator = uiRoot.gameObject.AddComponent<SpectatorView>();
            spectator.Build(kit, origin, move, Track.Center);
            spectator.ExitButton.Pressed += () => { if (Current == State.Spectate && !busy) StartCoroutine(StopSpectating()); };

            foreach (var r in GetComponentsInChildren<EnvironmentRoot>(true)) Environments.Register(r);
            Environments.SetImmediate(EnvironmentId.Arcade);
            ShowAllGames();

            gameObject.AddComponent<ArcadeDebugPanel>().Init(this);

            if (Application.isPlaying)
            {
                // On a laptop (editor / Multiplayer Play Mode): keep running when another player window has focus,
                // or the copy you're not looking at freezes and drops off the link
                if (Application.platform != RuntimePlatform.Android) Application.runInBackground = true;
                Session = new ArcadeSession(origin);
                Session.EventReceived += OnSessionEvent;
                Session.DataReceived += OnSessionData;
                Avatars.Attach(Session);
                Session.PeerLeft += () =>
                {
                    int left = friendBay;
                    friendBay = -1;
                    friendWithFriend = false;
                    if (left >= 0) StartCoroutine(LightUp(left, false));
                };
                Session.PeerJoined += () =>
                {
                    if (myBay >= 0) Session.Send(AirHockey.AirHockeyNet.EventKind.Play, (byte)myBay, (byte)(myWithFriend ? 1 : 0)); // show them what you're playing
                    // A friend joining an arcade that isn't lined up in the room starts on the PLAYER 2 pad,
                    // beside the host's spot. (When lined up, real positions decide: they just walk over.)
                    if (!Session.IsHost && (Current == State.Welcome || Current == State.Lobby) && !Session.Aligned && !Session.ManuallyLinedUp)
                        move.PlaceOn(JoinPad);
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
            MachineConfig.CreateDefault("hoops", "HOOP SHOT", "Grab a ball. Sink it. Beat your friend.",
                CabinetStyle.HoopShot, EnvironmentId.Arcade, Palette.Warm, Palette.Cyan, Vector3.zero, 0f),
            MachineConfig.CreateDefault("dance", "DANCE REVOLUTION", "Pick a song. Copy the dancer, arms and feet!",
                CabinetStyle.Dance, EnvironmentId.Dance, Palette.Pink, Palette.Cyan, Vector3.zero, 0f),
            MachineConfig.CreateDefault("blaster", "TARGET BLASTER", "Aim. Pull the trigger. Pew pew.",
                CabinetStyle.TargetBlaster, EnvironmentId.Arcade, Palette.Cyan, Palette.Pink, Vector3.zero, 0f),
            MachineConfig.CreateDefault("skeeball", "SKEE-BALL", "Roll it up the lane. Aim for the 100s.",
                CabinetStyle.SkeeBall, EnvironmentId.Arcade, Palette.Pink, Palette.Lemon, Vector3.zero, 0f),
            MachineConfig.CreateDefault("tower", "TOWER TUMBLE", "March on the board. Climb to the trophy. Dodge the drums!",
                CabinetStyle.TowerTumble, EnvironmentId.Arcade, Palette.Lemon, Palette.Pink, Vector3.zero, 0f),
            MachineConfig.CreateDefault("claw", "CLAW MACHINE", "Grab the joystick. Steer the claw. Win a prize!",
                CabinetStyle.Claw, EnvironmentId.Claw, Palette.Cyan, Palette.Lemon, Vector3.zero, 0f),
            MachineConfig.CreateDefault("pinball", "NEON PINBALL", "Triggers flip. Light N-E-O-N for multiball!",
                CabinetStyle.NeonPinball, EnvironmentId.Arcade, Palette.Purple, Palette.Cyan, Vector3.zero, 0f),
            MachineConfig.CreateDefault("jumprope", "JUMP ROPE", "Hop on the board as the rope swings under you!",
                CabinetStyle.JumpRope, EnvironmentId.Arcade, Palette.Lemon, Palette.Purple, Vector3.zero, 0f),
            MachineConfig.CreateDefault("splash", "SPLASH RACE", "Squirt the bullseye. Fill your rocket first!",
                CabinetStyle.SplashRace, EnvironmentId.Arcade, Palette.Cyan, Palette.Warm, Vector3.zero, 0f),
            MachineConfig.CreateDefault("hammer", "HAMMER TOWER", "Swing the mallet. Ring the bell!",
                CabinetStyle.HammerTower, EnvironmentId.Arcade, Palette.Warm, Palette.Lemon, Vector3.zero, 0f),
            MachineConfig.CreateDefault("jam", "NEON JAM", "Drums or keytar. Play the notes, rock the band!",
                CabinetStyle.NeonJam, EnvironmentId.Arcade, Palette.Pink, Palette.Mint, Vector3.zero, 0f),
            MachineConfig.CreateDefault("ringfling", "RING FLING", "Toss rings over the bottles. Far rows score big!",
                CabinetStyle.RingFling, EnvironmentId.Arcade, Palette.Pink, Palette.Cyan, Vector3.zero, 0f),
            MachineConfig.CreateDefault("axethrow", "AXE THROW", "Throw axes at the target. Hit the bullseye!",
                CabinetStyle.AxeThrow, EnvironmentId.Arcade, Palette.Warm, Palette.Lemon, Vector3.zero, 0f),
            MachineConfig.CreateDefault("surfer", "BOARD SURFER", "Lean to carve, hop to jump. Ride the neon wave!",
                CabinetStyle.BoardSurfer, EnvironmentId.Arcade, Palette.Cyan, Palette.Pink, Vector3.zero, 0f),
            MachineConfig.CreateDefault("bossforge", "BOSS FORGE", "Build a boss with the AI, in secret. Then battle!",
                CabinetStyle.BossForge, EnvironmentId.Arcade, Palette.Purple, Palette.Warm, Vector3.zero, 0f),
            MachineConfig.CreateDefault("djbattle", "DJ BATTLE", "Trade turns on the decks. Scratch, tap, hype the crowd!",
                CabinetStyle.DJBattle, EnvironmentId.Arcade, Palette.Pink, Palette.Cyan, Vector3.zero, 0f),
        };

        // ---------------------------------------------------------------- flow

        void SetState(State s)
        {
            // Into a game (or up above) part way through the board screens: drop them
            if (welcomeStep > 0 && s != State.Welcome && s != State.Lobby)
            {
                BalanceBoard.Instance?.Motion.CancelCalibration();
                welcomeStep = 0;
                ui.HideAll();
            }
            Current = s;
            if (Track != null) Track.SetControlsEnabled(s == State.Lobby);
            if (move != null) move.InputEnabled = s == State.Lobby || s == State.InGame; // hop away to leave a game (never up above)
            if (move != null) move.BoardWalkEnabled = s == State.Lobby; // march on the board to walk the arcade (in games the board is the game's)
            ControllerPointer.HandRays = s != State.InGame;   // in games, pinch grabs things
            if (palm != null)
            {
                if (s == State.InGame) palm.SetButtons(GameSettings.MoveMode != (int)Locomotion.Mode.Off ? new[] { "HOP" } : new string[0]);
                else if (s == State.Lobby && GameSettings.MoveMode != (int)Locomotion.Mode.Off) palm.SetButtons("HOP", "SETTINGS");
                else if (s == State.Lobby || s == State.Welcome) palm.SetButtons("SETTINGS");
                else if (s == State.Spectate) palm.SetButtons("EXIT");
                else palm.SetButtons();
            }
        }

        /// <summary>Games give the host (first headset in the arcade) the main spot, so the host lines up on it.</summary>
        bool HostOrSolo => Session == null || !Session.Connected || Session.IsHost;

        // The WII BOARD screens: 1 = "are you on a Wii Balance Board?", 2 = connecting to it, 3 = calibrating it to
        // you (0 = none). From the start menu, or SETTINGS > WII BOARD on the arcade floor.
        int welcomeStep;

        void AskAboutBoard()
        {
            if (settings.IsOpen) settings.Close();
            sfx.PlayOneShot(confirmClip, 0.6f);
            welcomeStep = 1;
            ui.ShowBoardQuestion();
        }

        void BoardYes()
        {
            if (welcomeStep == 0) return;
            var board = BalanceBoard.Ensure();
            if (welcomeStep == 1)
            {
                sfx.PlayOneShot(confirmClip, 0.6f);
                board.Connect();
                welcomeStep = 2;
            }
            else if (welcomeStep == 2 && board.Status == BalanceBoard.State.Connected) StartBoardCalibration();
            else if (welcomeStep == 3)
            {
                var m = board.Motion;
                if (m.Calibrated && !m.Calibrating) LeaveWelcome();   // LET'S GO
                else { sfx.PlayOneShot(confirmClip, 0.6f); m.BeginCalibration(); }   // START OVER
            }
        }

        void BoardNo()
        {
            if (welcomeStep == 0) return;
            if (welcomeStep == 3)
            {
                var m = BalanceBoard.Instance?.Motion;
                if (m != null && m.Calibrated && !m.Calibrating) { sfx.PlayOneShot(confirmClip, 0.6f); m.BeginCalibration(); return; }   // REDO
                m?.CancelCalibration();   // SKIP (keeps any calibration you had)
                LeaveWelcome();
                return;
            }
            if (Current == State.Welcome) BalanceBoard.Instance?.Disconnect();
            LeaveWelcome();
        }

        /// <summary>Connected: calibrate it to you once (stand, jump, right foot, left foot, forward, back); it's saved.</summary>
        void StartBoardCalibration()
        {
            sfx.PlayOneShot(confirmClip, 0.6f);
            welcomeStep = 3;
            BalanceBoard.Ensure().Motion.BeginCalibration();
        }

        /// <summary>SETTINGS > WII BOARD: (connect and) calibrate the board, on the start menu or the arcade floor.</summary>
        bool CalibrateBoardFromSettings()
        {
            if (Current != State.Welcome && Current != State.Lobby) return false;
            if (settings.IsOpen) settings.Close();
            var b = BalanceBoard.Ensure();
            if (b.Status == BalanceBoard.State.Connected) StartBoardCalibration();
            else { sfx.PlayOneShot(confirmClip, 0.6f); b.Connect(); welcomeStep = 2; }
            return true;
        }

        void UpdateBoardMenu()
        {
            var b = BalanceBoard.Instance;
            if (b == null) return;
            if (welcomeStep == 2)
                ui.ShowBoardConnecting(b.StatusLine, b.Status == BalanceBoard.State.Connected,
                    b.Status == BalanceBoard.State.Busy || b.Status == BalanceBoard.State.NoBoard);
            else if (welcomeStep == 3)
            {
                var m = b.Motion;
                ui.ShowBoardCalibrating(m.CalibStep, BoardMotion.CalibSteps, m.CalibPrompt, m.CalibProgress, m.Calibrated && !m.Calibrating, b.Live);
            }
        }

        /// <summary>Done with the board screens: back to the start menu.</summary>
        void LeaveWelcome()
        {
            welcomeStep = 0;
            sfx.PlayOneShot(confirmClip, 0.6f);
            ui.HideAll();
        }

        // ---------------------------------------------------------------- the start menu and the view from above

        /// <summary>Put the start menu up (its own place) with the arcade switched off underneath.</summary>
        void ShowTitle(bool intro)
        {
            welcomeStep = 0;
            ui.HideAll();
            Environments.HideAllImmediate();
            if (Avatars != null) { Avatars.Hidden = true; Avatars.HideRemote = true; }
            title.Show(intro);
            if (Application.isPlaying) StartCoroutine(Environments.FadeTo(EnvironmentId.Menu, 0f, intro ? 1.2f : 0.8f));
            else Environments.SetChannel(EnvironmentId.Menu, 0f);
            SetState(State.Welcome);
        }

        /// <summary>The menu warps away and the arcade (every game with it) fades in around you.</summary>
        void LeaveTitle()
        {
            welcomeStep = 0;
            ui.HideAll();
            if (settings.IsOpen) settings.Close();
            sfx.PlayOneShot(confirmClip, 0.6f);
            StartCoroutine(title.Leave(1.4f));
            StartCoroutine(Environments.FadeTo(EnvironmentId.Menu, 1f, 1.4f));
        }

        IEnumerator RevealArcade(float seconds, bool burstAtFeet)
        {
            if (burstAtFeet && transitionBurst != null) { transitionBurst.transform.position = PlayerFloor + Vector3.up * 0.05f; transitionBurst.Play(); }
            sfx.PlayOneShot(arriveWhoosh, 0.6f);
            foreach (var id in new List<EnvironmentId>(Environments.Registered))
                StartCoroutine(Environments.FadeTo(id, 0f, seconds));
            yield return new WaitForSeconds(seconds);
        }

        IEnumerator JoinArcade()
        {
            if (busy) yield break;
            busy = true;
            LeaveTitle();
            yield return new WaitForSeconds(0.6f);
            yield return RevealArcade(1.6f, true);
            Avatars.Hidden = false;
            Avatars.HideRemote = false;
            busy = false;
            SetState(State.Lobby);
        }

        IEnumerator StartSpectating()
        {
            if (busy) yield break;
            busy = true;
            LeaveTitle();
            yield return new WaitForSeconds(0.6f);
            spectator.Begin();            // the arcade far below you, still switched off
            Avatars.HideRemote = false;    // you see the players; Hidden stays on so they don't see you
            SetState(State.Spectate);
            yield return RevealArcade(1.6f, false);
            busy = false;
        }

        IEnumerator StopSpectating()
        {
            if (busy || Current != State.Spectate) yield break;
            busy = true;
            sfx.PlayOneShot(backClip, 0.6f);
            SetState(State.Loading); // nothing to press while it fades (and nothing shared)
            foreach (var id in new List<EnvironmentId>(Environments.Registered))
                StartCoroutine(Environments.FadeTo(id, 1f, 0.9f));
            yield return new WaitForSeconds(0.95f);
            spectator.End();
            busy = false;
            ShowTitle(intro: false);
        }

        /// <summary>Debug / editor: skip the menu (the arcade on, no animation).</summary>
        void SkipTitle()
        {
            if (Current != State.Welcome) return;
            welcomeStep = 0;
            ui.HideAll();
            title.HideImmediate();
            Environments.SetChannel(EnvironmentId.Menu, 1f);
            Environments.ShowAll();
            if (Avatars != null) { Avatars.Hidden = false; Avatars.HideRemote = false; }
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
            EnterGame(bay, 0);
        }

        /// <summary>
        /// A game's own START button. From the arcade it starts that game right where you stand (nothing moves
        /// you); in the game it's START / play again. Pressing another game's START switches to it.
        /// </summary>
        void OnStartButton(int bay, int seat)
        {
            if (bay < 0 || bay >= machineViews.Count) return;
            if (Current == State.Spectate || busy) return; // watching from above: nothing down there is yours to press
            SkipTitle();
            if (Current == State.InGame && bay == myBay)
            {
                // 1 PLAYER ↔ 2 PLAYER between rounds: start again in the other mode
                if (seat != mySeat && games.Get(machines[bay].id) is IHasStartButtons hs && hs.PlayerCountButtons && !hs.RoundRunning)
                {
                    games.End();
                    myBay = -1;
                    SetState(State.Lobby);
                    EnterGame(bay, seat);
                    return;
                }
                games.StartPressed();
                return;
            }
            if (Current == State.InGame) LeaveGame(share: true);
            if (Current != State.Lobby) return;
            EnterGame(bay, seat);
        }

        /// <summary>The other headset browsed, pressed PLAY, or left a game: do the same here.</summary>
        void OnSessionEvent(AirHockey.AirHockeyNet.EventMsg e)
        {
            switch (e.kind)
            {
                // Games play in place: your friend's game lights up at its machine for you too (you see
                // them play it); it never pulls you in. Press PLAY at the same machine to join them.
                case AirHockey.AirHockeyNet.EventKind.Play:
                    if (e.a >= machineViews.Count) break;
                    int old = friendBay;
                    bool wasWith = friendWithFriend && old == e.a;
                    friendBay = e.a;
                    friendWithFriend = e.b != 0;
                    Debug.Log($"[2P] friend at bay {e.a} withFriend={friendWithFriend} (me: bay {myBay}, {Current})");
                    if (old >= 0 && old != e.a) StartCoroutine(LightUp(old, false));
                    StartCoroutine(LightUp(e.a, true));
                    if (Current == State.InGame && myBay == e.a)
                    {
                        if (friendWithFriend) games.FriendJoined();   // they came to play with you
                        else if (wasWith) games.FriendLeft();         // they switched to SOLO here
                    }
                    break;
                case AirHockey.AirHockeyNet.EventKind.ExitToArcade:
                    int left = friendBay;
                    friendBay = -1;
                    friendWithFriend = false;
                    if (left >= 0 && left == myBay) games.FriendLeft();
                    if (left >= 0) StartCoroutine(LightUp(left, false));
                    break;
            }
        }

        // ---------------------------------------------------------------- shared world (channel 2)

        // In the arcade each player moves on their own (nobody drags anybody). Starting a game lines both
        // up: the host stands on the play spot and sends where its arcade is; the friend's arcade snaps there
        // too and stays there (a heartbeat a second) until they're back in the arcade.

        bool InGameStates => Current == State.Transitioning || Current == State.InGame || Current == State.ConfirmReturn;

        void SendWorld()
        {
            if (!InGameStates || Time.unscaledTime - lastWorldSend < 1f) return;
            SendWorldNow();
        }

        void SendWorldNow()
        {
            if (Session == null || !Session.Connected || !Session.IsHost || move == null) return;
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
            var pose = new Pose(new Vector3(r.ReadSingle(), 0, r.ReadSingle()), Quaternion.Euler(0, r.ReadSingle(), 0));
            // Line up once when you join a game your friend (the host) is on, so you both see the same table;
            // never again mid-game (being dragged around while you play is horrible).
            // No longer snapped: it bumped the joining player away from where they stood. Both players' positions
            // are shared in arcade space, so each of you stays exactly where you were and sees the other where they are.
            if (SnapToHostOnJoin && Current == State.InGame && friendBay == myBay && !(Session?.IsHost ?? true) && !worldSyncedThisGame)
            {
                move.SetWorldImmediate(pose);
                worldSyncedThisGame = true;
            }
        }

        void UpdateTitleStatus()
        {
            var b = BalanceBoard.Instance;
            string board = b == null || b.Status == BalanceBoard.State.Off ? "<color=#FFE45C>Wii Board:</color> not connected"
                : b.Status == BalanceBoard.State.Connected ? "<color=#FFE45C>Wii Board:</color> <color=#7CFFB2>connected</color>"
                : "<color=#FFE45C>Wii Board:</color> <color=#FF8FB1>" + b.StatusLine + "</color>";
            title.SetStatus(board, Session != null ? Session.Status : "Playing solo");
        }

        void UpdateLobbyStatus()
        {
            bool together = Session != null && Session.Connected;
            if (shownMoveMode != GameSettings.MoveMode) { shownMoveMode = GameSettings.MoveMode; SetState(Current); } // palm buttons
            string hint = !DesktopRig.XRActive ? "WASD walks, arrow keys look, click to press."
                : GameSettings.MoveMode == (int)Locomotion.Mode.Off ? "Hopping is off (Settings). < > still ride."
                : GameSettings.MoveMode == (int)Locomotion.Mode.Walk ? "Point a finger to walk. Hop: thumbstick forward or palm > HOP."
                : "Hop: thumbstick forward, or left palm up > HOP, point, pinch.";
            if (together && !(Session.Aligned || Session.ManuallyLinedUp)) hint += "\n<color=#5CF2FF>Not lined up: Settings > LINE UP.</color>";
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
                    UpdateTitleStatus();
                    UpdateBoardMenu();
                    title.PanelVisible(welcomeStep == 0 && !settings.IsOpen && !busy);
                    if (busy) break;
                    if (Nav.SelectPressed) { if (welcomeStep == 0) StartCoroutine(JoinArcade()); else BoardYes(); }
                    else if (Nav.BackPressed && welcomeStep > 0) BoardNo();
                    break;

                case State.Spectate:
                    if (!busy && spectator.Tick(Nav.BackPressed)) StartCoroutine(StopSpectating());
                    break;

                case State.Lobby:
                    UpdateLobbyStatus();
                    // SETTINGS > WII BOARD on the arcade floor
                    if (welcomeStep > 0)
                    {
                        UpdateBoardMenu();
                        if (Nav.SelectPressed) BoardYes();
                        else if (Nav.BackPressed) BoardNo();
                    }
                    break;

                case State.InGame:
                    games.Tick();
                    if (Current == State.InGame) CheckWalkedAway();
                    break;

                case State.ConfirmReturn:
                    if (Nav.SelectPressed) StartCoroutine(ReturnToArcade(share: true));
                    else if (Nav.BackPressed) KeepPlaying();
                    break;
            }
        }

        Vector3 PlayerFloor => new Vector3(cam.transform.position.x, origin.position.y, cam.transform.position.z);

        /// <summary>Where you stand to play, measured from the machine toward you (m).</summary>
        static readonly string[] DecorNames = { "BgCabinet", "TokenMachine", "PrizeCounter", "HighScores" };
        static readonly string[] SolidDecor = { "BgCabinet", "TokenMachine", "PrizeCounter", "HighScores", "Pillar", "Pylon" };

        /// <summary>
        /// What you can't walk or hop through, in arcade-world space: every machine's body (only the part behind
        /// where you stand to play it, so you can still walk right up to it) and the solid scenery.
        /// </summary>
        static List<Locomotion.Obstacle> BuildObstacles(Transform arcadeRoot, List<ArcadeMachineInteraction> views, Transform world)
        {
            var list = new List<Locomotion.Obstacle>();
            void Add(Transform t, Rect r)
            {
                var toWorld = world.worldToLocalMatrix * t.localToWorldMatrix;
                list.Add(new Locomotion.Obstacle { toLocal = toWorld.inverse, rect = r, name = t.name });
            }
            foreach (var v in views)
            {
                if (v == null || !LocalFootprint(v.transform, 1.2f, out var r)) continue;
                float front = StandDistance(v.config) - 0.45f;   // the play spot (and a step before it) stays open
                if (r.yMin >= front) continue;
                Add(v.transform, Rect.MinMaxRect(r.xMin, r.yMin, r.xMax, Mathf.Min(r.yMax, front)));
            }
            foreach (Transform d in arcadeRoot)
                if (System.Array.IndexOf(SolidDecor, d.name) >= 0 && LocalFootprint(d, 1.2f, out var r)) Add(d, r);
            Debug.Log($"[Arcade] {list.Count} solid things to walk around");
            return list;
        }

        /// <summary>
        /// The scenery between games is laid out on a circle without knowing how big each game is, and the deep
        /// ones (the axe lane, skee-ball, ring fling) reach back through it. Take out any piece of scenery that
        /// stands inside a machine's footprint (its meshes, in its own space, plus a little room).
        /// </summary>
        /// <summary>
        /// A piece's floor footprint in its own space (x, z): the box round its meshes, leaving out glows, skies and
        /// anything whose bottom is higher than <paramref name="maxBottom"/> (signs overhead don't block the floor).
        /// </summary>
        static bool LocalFootprint(Transform t, float maxBottom, out Rect r, float limit = 4f)
        {
            bool any = false;
            float x0 = 0, x1 = 0, z0 = 0, z1 = 0;
            foreach (var mf in t.GetComponentsInChildren<MeshFilter>(false))
            {
                if (mf.sharedMesh == null || mf.name.Contains("Halo") || mf.name.Contains("Glow") || mf.name.Contains("Beam")) continue;
                var mr = mf.GetComponent<MeshRenderer>();
                if (mr == null || !mr.enabled) continue;
                var b = mf.sharedMesh.bounds;
                var toLocal = t.worldToLocalMatrix * mf.transform.localToWorldMatrix;
                float lowY = float.MaxValue;
                var pts = new Vector3[8];
                for (int c = 0; c < 8; c++)
                {
                    var corner = b.center + Vector3.Scale(b.extents, new Vector3((c & 1) == 0 ? -1 : 1, (c & 2) == 0 ? -1 : 1, (c & 4) == 0 ? -1 : 1));
                    pts[c] = toLocal.MultiplyPoint3x4(corner);
                    lowY = Mathf.Min(lowY, pts[c].y);
                }
                if (lowY > maxBottom) continue;
                foreach (var p in pts)
                {
                    if (Mathf.Abs(p.x) > limit || Mathf.Abs(p.z) > limit || p.y > Mathf.Max(4f, limit * 0.5f)) continue;   // skies, sparkles: not the footprint
                    if (!any) { x0 = x1 = p.x; z0 = z1 = p.z; any = true; }
                    else { x0 = Mathf.Min(x0, p.x); x1 = Mathf.Max(x1, p.x); z0 = Mathf.Min(z0, p.z); z1 = Mathf.Max(z1, p.z); }
                }
            }
            r = any ? Rect.MinMaxRect(x0, z0, x1, z1) : default;
            return any && r.width > 0.01f && r.height > 0.01f;
        }

        static void ClearDecorAround(Transform arcadeRoot, Transform machines)
        {
            const float Room = 0.5f;
            var feet = new List<(Transform t, Rect r)>();
            foreach (Transform m in machines)
                if (LocalFootprint(m, 99f, out var fr)) feet.Add((m, Rect.MinMaxRect(fr.xMin - Room, fr.yMin - Room, fr.xMax + Room, fr.yMax + Room)));
            var doomed = new List<GameObject>();
            foreach (Transform d in arcadeRoot)
            {
                if (System.Array.IndexOf(DecorNames, d.name) < 0) continue;
                // A cabinet's body sits behind its pivot; test both its front and its middle
                Vector3[] probes = { d.position, d.position - d.forward * 0.3f, d.position - d.forward * 0.6f };
                foreach (var (t, r) in feet)
                {
                    bool hit = false;
                    foreach (var pr in probes) { var l = t.InverseTransformPoint(pr); if (r.Contains(new Vector2(l.x, l.z))) { hit = true; break; } }
                    if (hit) { doomed.Add(d.gameObject); break; }
                }
            }
            foreach (var g in doomed) VisualKit.DestroySafe(g);
            if (doomed.Count > 0) Debug.Log($"[Arcade] Cleared {doomed.Count} scenery piece(s) out of the games' way");
        }

        public static float StandDistance(MachineConfig m) =>
            m.style == CabinetStyle.AirHockey ? new AirHockey.TableSpec().HalfLength + 0.45f : m.style == CabinetStyle.ZapAZorb ? 0.85f : 0.75f;

        int myBay = -1, friendBay = -1, mySeat;
        // Did they press WITH A FRIEND there (or is it a game that's always shared)? SOLO at the same machine isn't "here to play with you".
        bool myWithFriend, friendWithFriend;

        /// <summary>
        /// Light a game up at its machine (its table / saucer / stage appear where the cabinet stood), or put
        /// the cabinet back. Stays lit while either of you is playing it.
        /// </summary>
        readonly Dictionary<int, Transform> friendSigns = new Dictionary<int, Transform>();

        /// <summary>
        /// Your friend is at a game (or left it): a sign floats over that machine for you, saying they're there
        /// and how to join (WITH A FRIEND on a two-player game). Never over the game you're playing yourself.
        /// </summary>
        IEnumerator LightUp(int bay, bool on)
        {
            if (friendSigns.TryGetValue(bay, out var old) && old != null) { VisualKit.DestroySafe(old.gameObject); friendSigns.Remove(bay); }
            if (!on || bay < 0 || bay >= machineViews.Count || Track == null) yield break;
            var pose = Track.MachinePoseOf(bay);
            bool twoP = games.Get(machines[bay].id) is IHasStartButtons hs && hs.PlayerCountButtons;
            var sign = VisualKit.Group(Track.transform, "FriendHereSign", pose.position + Vector3.up * 2.55f);
            var txt = VisualKit.Text(sign, twoP ? "YOUR FRIEND IS HERE\n<size=60%>press <color=#FFE45C>WITH A FRIEND</color> to play together</size>"
                                               : "YOUR FRIEND IS PLAYING HERE", Vector3.zero, 0.16f, Palette.Mint, 2.6f, true, Palette.Mint);
            txt.gameObject.AddComponent<Billboard>().yawOnly = true;
            kit.Halo(sign, Vector3.zero, 1.4f, Palette.Mint, EnvironmentId.Arcade, 0.35f);
            sign.gameObject.AddComponent<Pulse>().amount = 0.06f;
            friendSigns[bay] = sign;
            // Hidden while it's your own game too (you're both there: you can see them)
            while (sign != null)
            {
                sign.gameObject.SetActive(myBay != bay);
                yield return new WaitForSeconds(0.5f);
            }
        }

        /// <summary>
        /// Every game stands ready at its spot, all the time (the dance stage, the air hockey table, the saucer,
        /// the claw machine): selecting one just starts it. Their display cabinets are replaced by the real
        /// thing, and their background music stays off until a game plays it.
        /// </summary>
        void ShowAllGames()
        {
            foreach (var m in machineViews)
            {
                if (m.config.environment == EnvironmentId.Arcade) continue;
                var env = Environments.Get(m.config.environment);
                if (env == null) continue;
                // Its music plays from the game itself: you hear it as you walk up, not across the arcade.
                if (env.ambience != null)
                {
                    var src = env.ambience;
                    src.spatialBlend = 1f;
                    src.rolloffMode = AudioRolloffMode.Linear;
                    src.minDistance = 1.5f;
                    src.maxDistance = 7f;
                    src.dopplerLevel = 0f;
                    env.ambienceVolume = 0.6f;
                }
                m.gameObject.SetActive(false);
            }
            Environments.ShowAll();
        }

        /// <summary>Where the second player stands at a two-player game (the far end of the air hockey table,
        /// in front of the rival saucer), or beside the play spot.</summary>
        Pose PlayerTwoSpot(int bay)
        {
            var cfg = machines[bay];
            var mp = Track.MachinePoseOf(bay);
            var spot = Track.SpotOf(bay);
            if (cfg.style == CabinetStyle.AirHockey)
                return new Pose(mp.position - mp.rotation * Vector3.forward * StandDistance(cfg), mp.rotation);
            if (cfg.style == CabinetStyle.ZapAZorb)
                return new Pose(spot.position + mp.rotation * new Vector3(-1.5f, 0, 0), spot.rotation);
            if (cfg.style == CabinetStyle.HoopShot)
                return new Pose(spot.position + mp.rotation * new Vector3(Mini.HoopShot.LaneTwoX, 0, 0), spot.rotation); // the second hoop
            return new Pose(spot.position + spot.rotation * new Vector3(0.8f, 0, 0), spot.rotation);
        }

        void EnterGame(int bay, int seat)
        {
            var machine = machineViews[bay];
            sfx.PlayOneShot(confirmClip, 0.5f);
            ui.HideAll();
            // You play from where you are: nothing moves or turns you. Seat 1 is player two's side (the second
            // hoop, the far end of the table); joining a saucer your friend is already on makes you the rival.
            var style = machine.config.style;
            bool friendOnIt = Session != null && Session.Connected && friendBay == bay;
            bool secondPlayer = seat == 1 || (style == CabinetStyle.ZapAZorb && friendOnIt);
            // 1 PLAYER / 2 PLAYER games: the button is the mode, not the side. Two players: the host is player one.
            var hsb = games.Get(machine.config.id) as IHasStartButtons;
            bool countButtons = hsb != null && hsb.PlayerCountButtons;
            bool twoPlayerMode = countButtons && seat == 1;
            if (countButtons)
            {
                // Your side is the P1 / P2 circle you're standing in (no circles: the host is player one)
                // Two headsets: the host is always P1 and the one who joined P2, so the two sides never both think
                // they're P1 (that made both throw the same rings / ignore each other's axes). One headset shared by
                // two people: the P1 / P2 circle you're standing in.
                bool linked = twoPlayerMode && Session != null && Session.Connected;
                int circle = cam != null ? hsb.SeatFor(cam.transform.position) : -1;
                secondPlayer = linked ? !Session.IsHost : circle >= 0 && circle == 1;
            }
            mySeat = seat;
            myBay = bay;
            leaveTimer = 0f;
            worldSyncedThisGame = false;
            myWithFriend = !countButtons || twoPlayerMode;   // SOLO on a 1P / 2P game: you're not up for a friend
            Session?.Send(AirHockey.AirHockeyNet.EventKind.Play, (byte)bay, (byte)(myWithFriend ? 1 : 0));
            Debug.Log($"[2P] I entered bay {bay} ({machine.config.id}) withFriend={myWithFriend} connected={Session != null && Session.Connected} friend at bay {friendBay}/{friendWithFriend}");

            SetState(State.InGame);
            games.Begin(new GameContext
            {
                machine = machine.config,
                station = gameStations.TryGetValue(machine.config.id, out var st) ? st : machine.transform,
                environment = Environments.Get(machine.config.environment),
                ui = ui,
                nav = Nav,
                requestExit = OnGameRequestsExit,
                secondPlayer = secondPlayer,
                twoPlayerMode = twoPlayerMode,
                friendHere = () => Session != null && Session.Connected && friendBay == myBay && friendWithFriend,
            });
            if (games.StartsOnEnter) games.StartPressed();
        }

        float leaveTimer;
        bool worldSyncedThisGame;
        /// <summary>Snap the joiner's arcade onto the host's when they join a 2P game (off: it moved them).</summary>
        const bool SnapToHostOnJoin = false;

        /// <summary>Walked or hopped away from the game you're playing: it ends by itself.</summary>
        void CheckWalkedAway()
        {
            if (myBay < 0 || cam == null) return;
            var cfg = machines[myBay];
            Vector3 me = Track.transform.InverseTransformPoint(cam.transform.position);
            Vector3 d = me - Track.MachinePoseOf(myBay).position; d.y = 0;
            float reach = StandDistance(cfg) + (cfg.style == CabinetStyle.HoopShot ? 2.6f : 1.9f);
            leaveTimer = d.magnitude > reach ? leaveTimer + Time.deltaTime : 0f;
            if (leaveTimer > 0.6f) LeaveGame(share: true);
        }

        void LeaveGame(bool share)
        {
            if (share) Session?.Send(AirHockey.AirHockeyNet.EventKind.ExitToArcade, (byte)Mathf.Max(0, myBay));
            sfx.PlayOneShot(backClip, 0.4f);
            games.End();
            ui.HideAll();
            myBay = -1;
            SetState(State.Lobby);
        }

        /// <summary>Games no longer have an EXIT: you leave by walking or hopping away. (B does nothing.)</summary>
        void OnGameRequestsExit() { }

        IEnumerator ReturnToArcade(bool share)
        {
            if (Current == State.InGame || Current == State.ConfirmReturn) LeaveGame(share);
            yield break;
        }

        // ---------------------------------------------------------------- debug hooks

        /// <summary>Debug panel / editor: press PLAY on the game you're at (or the nearest one).</summary>
        public void DebugPlay()
        {
            SkipTitle();
            OnPlayPressed(Track.Current >= 0 ? Track.Current : Track.Nearest);
        }

        /// <summary>
        /// Manual LINE UP (Settings): you touched two real spots, A then B. Put the arcade's origin on A,
        /// facing along A→B. Your friend touches the same two spots, so both arcades sit in the same real
        /// place, no internet or shared anchor needed. The arcade starts over from its first game.
        /// </summary>
        void ApplyLineUp(Vector3 a, Vector3 b)
        {
            Vector3 dir = b - a; dir.y = 0;
            if (dir.sqrMagnitude < 0.04f) return;
            origin.SetPositionAndRotation(new Vector3(a.x, origin.position.y, a.z), Quaternion.LookRotation(dir.normalized));
            move.SetWorldImmediate(new Pose(Vector3.zero, Quaternion.identity));
            if (Session != null) Session.ManuallyLinedUp = true; // stop following the cloud anchor
            sfx.PlayOneShot(confirmClip, 0.6f);
        }

        /// <summary>Editor previews: the start menu (on = shown with the arcade off; off = back to the arcade).</summary>
        public void PreviewTitle(bool on)
        {
            if (on)
            {
                Environments.HideAllImmediate();
                Environments.SetChannel(EnvironmentId.Menu, 0f);
                title.ShowImmediate();
            }
            else
            {
                title.HideImmediate();
                Environments.SetChannel(EnvironmentId.Menu, 1f);
                Environments.ShowAll();
            }
        }

        /// <summary>Editor previews: up above the arcade (on), or back down (off).</summary>
        public void PreviewSpectate(bool on)
        {
            if (on) spectator.Begin(); else spectator.End();
        }

        /// <summary>Editor previews: move the world so you stand on a game's play spot (eye at the origin, facing +Z).</summary>
        public void PreviewBay(int bay)
        {
            move.SetWorldImmediate(Locomotion.Align(Track.SpotOf(bay), Vector3.zero, 0f));
            Track.PreviewAt(bay);
        }
    }
}
