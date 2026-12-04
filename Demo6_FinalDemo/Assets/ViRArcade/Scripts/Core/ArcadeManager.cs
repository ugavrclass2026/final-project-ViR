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
            Track.PlayPressed += OnPlayPressed; // keyboard Enter / debug panel only: in VR you press a game's own START

            // Your avatar (and your friend's), and the photo booth where you style it.
            // Avatars live in origin space (your real body), the booth in the arcade world (it moves with it).
            Avatars = gameObject.AddComponent<PlayerAvatars>();
            Avatars.Build(kit, world, cam); // in arcade-world space: your friend's avatar is where they are in the arcade
            var boothPose = BoothPoseFor(machines);
            Booth = Photobooth.Build(kit, arcade.transform, boothPose, Avatars);

            // PLAYER 2 pad: where a friend who joins appears
            var pad = kit.Ring(arcade.transform, "JoinPad", JoinPad.position + Vector3.up * 0.012f, 0.32f, Palette.Cyan, EnvironmentId.Arcade, 0.012f);
            pad.AddComponent<Pulse>().amount = 0.05f;
            var padLabel = VisualKit.Text(arcade.transform, "PLAYER 2", JoinPad.position + JoinPad.rotation * new Vector3(0, 0.02f, -0.45f), 0.06f, Palette.Cyan, 0.6f, true, Palette.Purple);
            padLabel.transform.localRotation = JoinPad.rotation * Quaternion.Euler(90, 0, 0);

            move = gameObject.AddComponent<Locomotion>();
            // Hops snap onto every game's play spot, and onto the booth's stand spot (facing the mirror).
            var spotList = new List<Pose>(HoverTrack.Spots(machines))
            {
                new Pose(boothPose.position + boothPose.rotation * Photobooth.StandSpot, boothPose.rotation), // facing the mirror
                JoinPad,
            }.ToArray();
            move.Build(kit, origin, world, () => spotList, Track.Center, HoverTrack.RadiusFor(machines.Count) + EnvironmentBuilders.HallExtra);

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
            ui.WelcomeGo.Pressed += () => { if (Current == State.Welcome) LeaveWelcome(); };
            ui.ReturnYes.Pressed += () => { if (Current == State.ConfirmReturn) StartCoroutine(ReturnToArcade(share: true)); };
            ui.ReturnNo.Pressed += KeepPlaying;
            var settings = uiRoot.gameObject.AddComponent<SettingsMenu>();
            settings.Build(kit, origin); // volume, floor height, movement; saved
            palm = uiRoot.gameObject.AddComponent<PalmMenu>();
            palm.Build(kit);
            palm.Pressed += label =>
            {
                if (label == "EXIT" && Current == State.InGame) OnGameRequestsExit();
                else if (label == "HOP" && (Current == State.Lobby || Current == State.InGame)) move.StartHandHop();
                else if (label == "SETTINGS" && (Current == State.Lobby || Current == State.Welcome)) { if (settings.IsOpen) settings.Close(); else settings.Open(); }
            };
            settings.LinedUp += ApplyLineUp;
            var burst = kit.Burst(transform, "TransitionBurst", Palette.Pink, Palette.Cyan);
            Environments.Init(burst, sfx);

            foreach (var r in GetComponentsInChildren<EnvironmentRoot>(true)) Environments.Register(r);
            Environments.SetImmediate(EnvironmentId.Arcade);
            ShowAllGames();

            gameObject.AddComponent<ArcadeDebugPanel>().Init(this);

            if (Application.isPlaying)
            {
                Session = new ArcadeSession(origin);
                Session.EventReceived += OnSessionEvent;
                Session.DataReceived += OnSessionData;
                Avatars.Attach(Session);
                Session.PeerLeft += () =>
                {
                    int left = friendBay;
                    friendBay = -1;
                    if (left >= 0) StartCoroutine(LightUp(left, false));
                };
                Session.PeerJoined += () =>
                {
                    if (myBay >= 0) Session.Send(AirHockey.AirHockeyNet.EventKind.Play, (byte)myBay); // show them what you're playing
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
            MachineConfig.CreateDefault("claw", "CLAW MACHINE", "Grab the joystick. Steer the claw. Win a prize!",
                CabinetStyle.Claw, EnvironmentId.Claw, Palette.Cyan, Palette.Lemon, Vector3.zero, 0f),
        };

        // ---------------------------------------------------------------- flow

        void SetState(State s)
        {
            Current = s;
            if (Track != null) Track.SetControlsEnabled(s == State.Lobby);
            if (move != null) move.InputEnabled = s == State.Lobby || s == State.InGame; // hop away to leave a game
            ControllerPointer.HandRays = s != State.InGame;   // in games, pinch grabs things
            if (palm != null)
            {
                if (s == State.InGame) palm.SetButtons(GameSettings.MoveMode != (int)Locomotion.Mode.Off ? new[] { "HOP" } : new string[0]);
                else if (s == State.Lobby && GameSettings.MoveMode != (int)Locomotion.Mode.Off) palm.SetButtons("HOP", "SETTINGS");
                else if (s == State.Lobby || s == State.Welcome) palm.SetButtons("SETTINGS");
                else palm.SetButtons();
            }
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
            EnterGame(bay, 0);
        }

        /// <summary>
        /// A game's own START button. From the arcade it starts that game right where you stand (nothing moves
        /// you); in the game it's START / play again. Pressing another game's START switches to it.
        /// </summary>
        void OnStartButton(int bay, int seat)
        {
            if (bay < 0 || bay >= machineViews.Count) return;
            if (Current == State.Welcome) { ui.HideAll(); SetState(State.Lobby); }
            if (Current == State.InGame && bay == myBay) { games.StartPressed(); return; }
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
                    friendBay = e.a;
                    if (old >= 0 && old != e.a) StartCoroutine(LightUp(old, false));
                    StartCoroutine(LightUp(e.a, true));
                    if (Current == State.InGame && myBay == e.a) games.FriendJoined(); // they came to play with you
                    break;
                case AirHockey.AirHockeyNet.EventKind.ExitToArcade:
                    int left = friendBay;
                    friendBay = -1;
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
            if (Current == State.InGame && friendBay == myBay && !(Session?.IsHost ?? true) && !worldSyncedThisGame)
            {
                move.SetWorldImmediate(pose);
                worldSyncedThisGame = true;
            }
        }

        void UpdateLobbyStatus()
        {
            bool together = Session != null && Session.Connected;
            if (shownMoveMode != GameSettings.MoveMode) { shownMoveMode = GameSettings.MoveMode; SetState(Current); } // palm buttons
            string hint = !DesktopRig.XRActive ? "Arrow keys ride, Enter plays, WASD walks."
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
                    if (Session != null) ui.SetWelcomeStatus("<color=#FFE45C>" + Session.Status + "</color>");
                    if (Nav.SelectPressed) LeaveWelcome();
                    break;

                case State.Lobby:
                    UpdateLobbyStatus();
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
        public static float StandDistance(MachineConfig m) =>
            m.style == CabinetStyle.AirHockey ? new AirHockey.TableSpec().HalfLength + 0.45f : m.style == CabinetStyle.ZapAZorb ? 0.85f : 0.75f;

        int myBay = -1, friendBay = -1;

        /// <summary>
        /// Light a game up at its machine (its table / saucer / stage appear where the cabinet stood), or put
        /// the cabinet back. Stays lit while either of you is playing it.
        /// </summary>
        IEnumerator LightUp(int bay, bool on)
        {
            // Nothing transforms any more: every game is always set up at its machine and just starts.
            yield break;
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
            myBay = bay;
            leaveTimer = 0f;
            worldSyncedThisGame = false;
            Session?.Send(AirHockey.AirHockeyNet.EventKind.Play, (byte)bay);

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
                friendHere = () => Session != null && Session.Connected && friendBay == myBay,
            });
            if (games.StartsOnEnter) games.StartPressed();
        }

        float leaveTimer;
        bool worldSyncedThisGame;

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
            if (Current == State.Welcome) { ui.HideAll(); SetState(State.Lobby); }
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

        /// <summary>Editor previews: move the world so you stand on a game's play spot (eye at the origin, facing +Z).</summary>
        public void PreviewBay(int bay)
        {
            move.SetWorldImmediate(Locomotion.Align(Track.SpotOf(bay), Vector3.zero, 0f));
            Track.PreviewAt(bay);
        }
    }
}
