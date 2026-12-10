using TMPro;
using UnityEngine;

namespace ViR.Mini
{
    /// <summary>
    /// Shared frame for the quick single-player booth games (whack-a-mole, hoop shot, blaster, memory):
    /// a counter with a score screen, a 3-2-1 countdown, a timer, a saved high score, and a START button
    /// built into the booth. Everything lives on the machine itself (they play in place, in the arcade's own
    /// channel), so a friend walking by sees you play. Walking away leaves.
    /// </summary>
    public abstract class MiniGame : MonoBehaviour, IArcadeGame, IStartable, IHasStartButtons
    {
        protected const EnvironmentId Env = EnvironmentId.Arcade;
        static readonly Quaternion FaceFront = Quaternion.Euler(0, 180, 0);

        protected VisualKit kit;
        protected MachineConfig cfg;
        protected GameContext ctx;
        protected TextMeshPro scoreText, infoText;
        protected AudioSource audioSrc;
        protected int score;
        protected float timeLeft;
        protected bool playing;   // a round is running (after the countdown)

        enum Phase { Idle, Ready, WaitBoard, Countdown, Playing, Over }
        Phase phase = Phase.Idle;
        float countdown;
        bool paused;
        readonly bool[] trigWas = new bool[2];
        AudioClip startClip, overClip, beepClip, goClip;
        int lastBeep = -1;
        PokeButton[] startButtons;
        public PokeButton[] StartButtons => startButtons;
        public bool PlayerCountButtons => UsesPlayerCount;
        public bool RoundRunning => playing;
        /// <summary>The START posts are 1 PLAYER / 2 PLAYER instead of P1 / P2 (see <see cref="IHasStartButtons"/>).</summary>
        protected virtual bool UsesPlayerCount => false;
        /// <summary>Does pressing the booth's START walk you in and start a round at once? (No for games with a menu first.)</summary>
        public virtual bool StartsOnEnter => true;
        /// <summary>The P1 and P2 standing circles (machine-local floor points). With 1 PLAYER / 2 PLAYER buttons, the
        /// circle you stand in decides which side you play.</summary>
        protected virtual Vector3[] SeatSpots => null;
        /// <summary>The game draws its own P1 / P2 circles at <see cref="SeatSpots"/> (otherwise the booth draws them).</summary>
        protected virtual bool OwnSeatCircles => false;

        public int SeatFor(Vector3 world)
        {
            var spots = SeatSpots;
            if (spots == null || spots.Length == 0) return -1;
            Vector3 p = transform.InverseTransformPoint(world);
            int best = 0;
            float bd = float.MaxValue;
            for (int i = 0; i < spots.Length; i++)
            {
                float d = new Vector2(p.x - spots[i].x, p.z - spots[i].z).sqrMagnitude;
                if (d < bd) { bd = d; best = i; }
            }
            return best;
        }
        protected HowToPlay howTo;
        float resetLeft, resetTotal, boardReadyAt = -1f;
        bool startAfterReset, boardSkipped;

        /// <summary>This game is played standing on the Wii Balance Board (START waits for you to step on).</summary>
        protected virtual bool NeedsBoard => false;
        /// <summary>The rules, a few short lines, for the HOW TO PLAY sign (defaults to <see cref="HowTo"/>).</summary>
        protected virtual string[] HowToSteps => HowTo.Split('\n');
        /// <summary>
        /// Seconds of visible "putting it all back" after a round (balls rolling home, targets swinging up…);
        /// <see cref="ResetTick"/> animates it. START during the reset waits for it to finish.
        /// </summary>
        protected virtual float ResetSeconds => 0f;
        /// <summary>0..1 through the reset (after <see cref="OnRoundStop"/>).</summary>
        protected virtual void ResetTick(float t01) { }
        /// <summary>The 3-2-1: 0..1 (props getting set up for the round).</summary>
        protected virtual void CountdownTick(float t01) { }
        /// <summary>The board's being used for this round (false: no board, played with the fallback controls).</summary>
        protected bool BoardInUse => NeedsBoard && !boardSkipped && BalanceBoard.Instance != null && BalanceBoard.Instance.Live;
        protected bool Resetting => resetLeft > 0f;

        /// <summary>Where the START post(s) stand (machine-local floor point); one per seat.</summary>
        protected virtual Vector3[] StartPosts => new[] { new Vector3(-0.72f, 0f, 0.45f) };

        /// <summary>Height of the counter you stand at (Skee-Ball's is low: its lane starts at knee height).</summary>
        protected virtual float CounterHeight => 0.84f;

        /// <summary>Seconds per round; 0 = no timer (the game ends itself with <see cref="GameOver"/>).</summary>
        protected virtual float Duration => 45f;
        protected virtual string HowTo => "";
        /// <summary>What the START button for a seat says.</summary>
        protected virtual string StartLabel(int seat) => UsesPlayerCount ? (seat == 0 ? "SOLO" : "WITH A\nFRIEND") : "START";
        string HiKey => "ViR.Mini." + cfg.id;
        protected int HighScore { get => PlayerPrefs.GetInt(HiKey, 0); set { PlayerPrefs.SetInt(HiKey, value); PlayerPrefs.Save(); } }

        /// <summary>Every booth game: Hoop Shot onward (the four big machines come first in <see cref="CabinetStyle"/>).</summary>
        public static bool IsMini(CabinetStyle s) => (int)s >= (int)CabinetStyle.HoopShot;

        /// <summary>Builds the booth and its game onto a machine root (local +Z faces the player).</summary>
        public static MiniGame Create(VisualKit kit, Transform root, MachineConfig cfg, CabinetParts parts)
        {
            MiniGame g = cfg.style switch
            {
                CabinetStyle.HoopShot => root.gameObject.AddComponent<HoopShot>(),
                CabinetStyle.SkeeBall => root.gameObject.AddComponent<SkeeBall>(),
                CabinetStyle.TowerTumble => root.gameObject.AddComponent<ViR.Tower.TowerGame>(),
                CabinetStyle.NeonPinball => root.gameObject.AddComponent<NeonPinball>(),
                CabinetStyle.JumpRope => root.gameObject.AddComponent<JumpRope>(),
                CabinetStyle.SplashRace => root.gameObject.AddComponent<SplashRace>(),
                CabinetStyle.HammerTower => root.gameObject.AddComponent<HammerTower>(),
                CabinetStyle.NeonJam => root.gameObject.AddComponent<NeonJam>(),
                CabinetStyle.RingFling => root.gameObject.AddComponent<RingFling>(),
                CabinetStyle.AxeThrow => root.gameObject.AddComponent<AxeThrow>(),
                CabinetStyle.BoardSurfer => root.gameObject.AddComponent<BoardSurfer>(),
                CabinetStyle.BossForge => root.gameObject.AddComponent<BossForge>(),
                CabinetStyle.DJBattle => root.gameObject.AddComponent<DJBattle>(),
                _ => root.gameObject.AddComponent<TargetBlaster>(),
            };
            g.kit = kit;
            g.cfg = cfg;
            g.audioSrc = root.gameObject.AddComponent<AudioSource>();
            g.audioSrc.playOnAwake = false;
            g.audioSrc.spatialBlend = 0.8f;
            g.startClip = MiniAudio.Arp(new[] { 72, 76, 79, 84 }, 0.08f);
            g.overClip = MiniAudio.Arp(new[] { 79, 76, 72, 67 }, 0.12f);
            g.beepClip = MiniAudio.Tone(69, 0.3f, 9f);   // 3, 2, 1 ...
            g.goClip = MiniAudio.Tone(81, 0.6f, 4f);     // ... GO! (an octave up, held longer)
            g.BuildBooth(parts);
            g.BuildGame(root);
            g.ShowAttract();
            return g;
        }

        void BuildBooth(CabinetParts p)
        {
            Color a = cfg.primaryColor, b = cfg.secondaryColor;
            var root = transform;
            var body = kit.Surface(Palette.Plum, Color.black, Env, 0.8f, a);
            var dark = kit.Surface(Palette.Deep, Color.black, Env, 0.5f, b);

            // Counter you stand at
            float ch = CounterHeight;
            VisualKit.Box(root, "Counter", new Vector3(0, ch * 0.5f, 0), new Vector3(1.2f, ch, 0.7f), body);
            kit.NeonTube(root, new Vector3(-0.6f, ch + 0.005f, 0.355f), new Vector3(0.6f, ch + 0.005f, 0.355f), a, Env, 0.012f, halo: false);
            kit.NeonTube(root, new Vector3(-0.6f, 0.05f, 0.355f), new Vector3(0.6f, 0.05f, 0.355f), b, Env, 0.01f, halo: false);
            ArcadeDecor.CoinDoor(kit, root, new Vector3(0, Mathf.Min(0.35f, ch - 0.16f), 0.356f), Env);

            // START button on a post at your right hand
            var posts = StartPosts;
            startButtons = new PokeButton[posts.Length];
            for (int i = 0; i < posts.Length; i++)
                startButtons[i] = StartButton.OnPost(kit, root, posts[i], 0.95f, 0f, Env, Palette.Mint, StartLabel(i));
            // P1 / P2 circles on the floor: where each player stands
            var seats = SeatSpots;
            if (UsesPlayerCount && seats != null && !OwnSeatCircles)
                for (int i = 0; i < seats.Length; i++)
                {
                    Color sc = i == 0 ? a : b;
                    kit.Ring(root, "SeatCircle" + (i + 1), seats[i] + Vector3.up * 0.016f, 0.24f, sc, Env, 0.012f);
                    var sl = VisualKit.Text(root, "P" + (i + 1), seats[i] + new Vector3(0, 0.018f, 0.04f), 0.12f, sc, 0.3f, true, sc);
                    sl.transform.localRotation = Quaternion.Euler(90, 180, 0);   // flat on the floor, reads from where you stand
                    var sh = VisualKit.Text(root, "STAND HERE", seats[i] + new Vector3(0, 0.018f, -0.1f), 0.032f, Palette.White, 0.4f, true);
                    sh.transform.localRotation = Quaternion.Euler(90, 180, 0);
                    seatTags.Add(sh);
                }
            // HOW TO PLAY on the first post
            if (posts.Length > 0)
            {
                var postT = startButtons[0].transform.parent.parent;
                howTo = HowToPlay.Attach(kit, root, postT, 0.95f, new Vector3(0, 0, 0.75f), Env, a, cfg.displayName, () => HowToSteps);
            }

            // Score screen on a tall back post (above everything the game puts on the counter)
            var post = VisualKit.Group(root, "ScorePost", new Vector3(0.85f, 0, -0.1f), Quaternion.Euler(0, -18, 0));
            VisualKit.Box(post, "Pole", new Vector3(0, 0.9f, 0), new Vector3(0.08f, 1.8f, 0.08f), dark);
            VisualKit.Box(post, "Panel", new Vector3(0, 1.85f, 0), new Vector3(0.62f, 0.44f, 0.06f), dark);
            var screen = VisualKit.Primitive(PrimitiveType.Quad, post, "Screen", new Vector3(0, 1.85f, 0.035f), new Vector3(0.56f, 0.38f, 1), null, FaceFront);
            p.screenMaterial = kit.Screen(CabinetStyle.Dance, Palette.Deep, a, Env);
            screen.GetComponent<MeshRenderer>().sharedMaterial = p.screenMaterial;
            kit.NeonFrame(post, new Vector3(0, 1.85f, 0.04f), 0.6f, 0.42f, b, Env, 0.01f);
            scoreText = VisualKit.Text(post, "", new Vector3(0, 1.9f, 0.045f), 0.11f, Palette.White, 0.55f, true, a);
            scoreText.transform.localRotation = FaceFront;
            infoText = VisualKit.Text(post, "", new Vector3(0, 1.74f, 0.045f), 0.035f, b, 0.55f, false);
            infoText.transform.localRotation = FaceFront;

            // Marquee with the game's name
            var mq = VisualKit.Group(root, "Marquee", new Vector3(0, 2.55f, -0.2f));
            VisualKit.Box(mq, "Face", Vector3.zero, new Vector3(1.3f, 0.32f, 0.06f), kit.Neon(a, Env, 0.6f));
            var t = VisualKit.Text(mq, cfg.displayName, new Vector3(0, 0, 0.04f), 0.14f, Palette.White, 1.25f, true, b);
            t.transform.localRotation = FaceFront;
            ArcadeDecor.MarqueeBulbs(kit, VisualKit.Group(mq, "Bulbs", new Vector3(0, 0, 0.045f), FaceFront), Vector3.zero, 1.36f, 0.38f, Palette.Lemon, Env, 0.08f);
        }

        /// <summary>The game's own props, under the machine root.</summary>
        protected abstract void BuildGame(Transform root);
        protected abstract void OnRoundStart();
        protected abstract void OnRoundTick(float dt);
        /// <summary>Round over or game left: put props back to rest.</summary>
        protected abstract void OnRoundStop();
        /// <summary>Idle animation while nobody is playing.</summary>
        protected virtual void AttractTick(float dt) { }

        // ---------------------------------------------------------------- IArcadeGame

        public void Begin(GameContext c)
        {
            ctx = c;
            waitingFriend = false;
            LabelSeats(true);
            paused = false;
            OnEnter();
            EnterReady();
        }

        /// <summary>You just pressed START from the arcade (StartPressed follows right away).</summary>
        protected virtual void OnEnter() { }

        /// <summary>START (on the booth): a round only ever begins when you press it.</summary>
        public void StartPressed()
        {
            if (ctx == null || paused) return;
            if (Resetting) { startAfterReset = true; infoText.text = "Resetting the game…\n<color=#FFE45C>Starting as soon as it's ready</color>"; return; }
            if (phase == Phase.WaitBoard)
            {
                // No board to stand on: START again plays with the other controls
                var bb = BalanceBoard.Instance;
                if (bb == null || bb.Status != BalanceBoard.State.Connected) { boardSkipped = true; bb?.Motion.CancelCalibration(); StartCountdown(); }
                return;
            }
            if (phase == Phase.Ready || phase == Phase.Over)
            {
                if (WaitsForFriend) { Debug.Log($"[2P] {name}: waiting for friend"); if (phase == Phase.Over) EnterReady(); waitingFriend = true; WaitFriendTick(); return; }
                Debug.Log($"[2P] {name}: START (twoPlayer={ctx.twoPlayerMode} otherHeadset={OtherHeadset} friendAtGame={FriendAtGame})");
                if (NeedsBoard) EnterWaitBoard();
                else StartCountdown();
            }
        }

        void EnterWaitBoard()
        {
            if (playing) OnRoundStop();
            playing = false;
            boardSkipped = false;
            boardReadyAt = -1f;
            phase = Phase.WaitBoard;
            howTo?.Hide();
            WaitBoardTick();
        }

        /// <summary>START on a board game: wait for you on the board (calibration is done once, in setup / Settings).</summary>
        void WaitBoardTick()
        {
            var bb = BalanceBoard.Instance;
            if (bb == null || bb.Status != BalanceBoard.State.Connected || !bb.Live)
            {
                scoreText.text = "<size=60%>WAITING…</size>";
                infoText.text = "Waiting for player to stand on board…\n<color=#FF7AB8>No Wii board connected</color> (choose WII BOARD on the start menu)\n<color=#FFE45C>Press START again to play without it</color>";
                return;
            }
            var m = bb.Motion;
            if (m.Calibrating)
            {
                // (Calibrating happens in setup / Settings, never here: just wait for it to finish)
                scoreText.text = "<size=55%>WAITING…</size>";
                infoText.text = "Finish calibrating the board first";
                boardReadyAt = -1f;
                return;
            }
            if (!m.OnBoard)
            {
                scoreText.text = "<size=60%>WAITING…</size>";
                infoText.text = "Waiting for player to stand on board…";
                boardReadyAt = -1f;
                return;
            }
            // On the board: off you go (it was calibrated to you in setup / Settings)
            if (boardReadyAt < 0f) boardReadyAt = Time.time + 0.8f;
            scoreText.text = "READY!";
            infoText.text = "<color=#7CFFB2>You're on the board!</color>" + (m.Calibrated ? "" : "\n<size=80%>Tip: calibrate it in SETTINGS > WII BOARD</size>");
            if (Time.time >= boardReadyAt) StartCountdown();
        }

        /// <summary>2 PLAYER chosen but nobody else is at this game yet: hold the round until they join.</summary>
        // Only with another headset connected: with none, WITH A FRIEND is two people sharing this headset (taking turns)
        bool WaitsForFriend => UsesPlayerCount && ctx != null && ctx.twoPlayerMode && OtherHeadset && !FriendAtGame;
        static bool OtherHeadset => ArcadeSession.Instance != null && ArcadeSession.Instance.Connected;
        readonly System.Collections.Generic.List<TextMeshPro> seatTags = new System.Collections.Generic.List<TextMeshPro>();
        int MySeat => ctx != null && ctx.secondPlayer ? 1 : 0;

        /// <summary>The floor circles say whose is whose: YOU / FRIEND (or P2 sharing this headset); STAND HERE otherwise.</summary>
        void LabelSeats(bool inGame)
        {
            for (int i = 0; i < seatTags.Count; i++)
            {
                if (seatTags[i] == null) continue;
                bool two = inGame && ctx != null && ctx.twoPlayerMode;
                seatTags[i].text = !two ? "STAND HERE" : i == MySeat ? "YOU" : OtherHeadset ? "FRIEND" : "PLAYER 2";
            }
        }

        /// <summary>Which side you're on, said plainly (two players).</summary>
        string SideLine => UsesPlayerCount && ctx != null && ctx.twoPlayerMode
            ? (OtherHeadset ? $"<color=#FFE45C>You're P{MySeat + 1}</color>: stand in the P{MySeat + 1} circle\n"
                            : "<color=#FF7AB8>No other headset connected</color>: two players share this one\n") : "";
        bool FriendAtGame => ctx != null && ctx.friendHere != null && ctx.friendHere();
        bool waitingFriend;

        void WaitFriendTick()
        {
            if (!FriendAtGame)
            {
                // A little lobby card: who's in, who isn't, and how to get going
                int dots = 1 + (int)(Time.time * 2f) % 3;
                scoreText.text = "<size=50%>WAITING" + new string('.', dots) + "</size>";
                infoText.text = $"<color=#7CFFB2>P{MySeat + 1}: YOU ✓</color>     <color=#FFFFFF>P{2 - MySeat}: waiting…</color>\n"
                    + "<size=80%>Your friend walks over and presses <color=#FFE45C>WITH A FRIEND</color> here.\n"
                    + "It starts by itself when they're in  ·  press <color=#7FE8FF>SOLO</color> to play alone</size>";
                return;
            }
            waitingFriend = false;
            Debug.Log($"[2P] {name}: friend arrived, starting");
            if (NeedsBoard) EnterWaitBoard(); else StartCountdown();   // they're here: both rounds start together
        }

        /// <summary>Waiting for START.</summary>
        protected void EnterReady()
        {
            if (playing) OnRoundStop();
            playing = false;
            phase = Phase.Ready;
            scoreText.text = "READY";
            infoText.text = (NeedsBoard ? "<color=#7CFFB2>Wii board game</color>\n" : "") + "Press START  ·  <color=#7FE8FF>?</color> HOW TO PLAY on the post";
        }

        protected bool IsReady => phase == Phase.Ready;

        public void Tick()
        {
            if (paused || ctx == null) return;
            float dt = Time.deltaTime;
            if (waitingFriend && phase == Phase.Ready) { WaitFriendTick(); return; }
            switch (phase)
            {
                case Phase.WaitBoard:
                    WaitBoardTick();
                    break;
                case Phase.Countdown:
                    if (goAtShared > 0f && goAtShared - SharedNow > ShareLead + 2f) goAtShared = -1f;   // (the clock jumped: count down here)
                    if (goAtShared > 0f) countdown = goAtShared - SharedNow;
                    else countdown -= dt;
                    CountdownTick(Mathf.Clamp01(1f - countdown / 3.5f));
                    {
                        // A beep on every number and a higher one on GO, so you know exactly when to begin
                        int shown = countdown > 0.5f ? Mathf.CeilToInt(countdown - 0.5f) : 0;
                        if (shown != lastBeep) { lastBeep = shown; audioSrc.PlayOneShot(shown > 0 ? beepClip : goClip, 0.8f); }
                        scoreText.text = shown > 0 ? shown.ToString() : "GO!";
                    }
                    if (countdown <= 0f)
                    {
                        phase = Phase.Playing;
                        playing = true;
                        score = 0;
                        timeLeft = Duration;
                        audioSrc.PlayOneShot(startClip, 0.6f);
                        OnRoundStart();
                    }
                    break;
                case Phase.Playing:
                    if (Duration > 0f)
                    {
                        // Two players: the clock is "time since the shared GO!" (never runs backwards; a game may still cut it short)
                        timeLeft = goAtShared > 0f ? Mathf.Min(timeLeft - dt, Duration - (SharedNow - goAtShared)) : timeLeft - dt;
                        if (timeLeft <= 0f) { timeLeft = 0f; OnRoundTick(0f); GameOver(); break; }
                    }
                    OnRoundTick(dt);
                    ShowScore();
                    break;
                case Phase.Over:
                    break; // START plays again
            }
            TrackTriggers();
        }

        public void SetPaused(bool p) => paused = p;

        /// <summary>Editor previews (kept for the stills; the START post is always there).</summary>
        public void PreviewExit(bool on) { }

        public void End()
        {
            bool was = playing;
            if (phase == Phase.WaitBoard) BalanceBoard.Instance?.Motion.CancelCalibration();
            if (playing) OnRoundStop();
            playing = false;
            phase = Phase.Idle;
            waitingFriend = false;
            LabelSeats(false);
            ctx = null;
            startAfterReset = false;
            howTo?.Hide();
            if (was) BeginReset();
            ShowAttract();
        }

        /// <summary>Start the visible reset (if this game has one).</summary>
        protected void BeginReset()
        {
            if (ResetSeconds <= 0f) return;
            resetTotal = resetLeft = ResetSeconds;
            ResetTick(0f);
        }

        // ---------------------------------------------------------------- flow helpers

        protected virtual void StartCountdown()
        {
            goAtShared = -1f;
            waitingFriend = false;
            if (playing) OnRoundStop();
            playing = false;
            phase = Phase.Countdown;
            countdown = 3.5f;
            lastBeep = -1;
            infoText.text = SideLine + HowTo;
            howTo?.Hide();
        }

        /// <summary>Two players: line the countdown up with the other headset (seconds until GO!).</summary>
        protected void SetCountdown(float secondsToGo)
        {
            if (phase == Phase.Countdown) countdown = Mathf.Clamp(secondsToGo, 0.3f, 6f);
        }

        // ---- Two players: one shared GO! moment on the host's clock. The countdown and the round clock are read
        // from it every frame (not counted down frame by frame), so both headsets show the same number and run out
        // together, even if one of them stalled for a moment.
        float goAtShared = -1f;
        const float ShareLead = 4f;   // 3.5 s of countdown + time for START to reach the other headset
        static float SharedNow => ArcadeSession.Instance != null ? ArcadeSession.Instance.SharedTime : Time.realtimeSinceStartup;
        protected bool HasSharedGo => goAtShared > 0f;

        /// <summary>Call right after StartCountdown when a friend is playing too: picks GO! and returns it to send them.</summary>
        protected float ShareGo()
        {
            goAtShared = SharedNow + ShareLead;
            countdown = ShareLead;
            return goAtShared;
        }

        /// <summary>Their START arrived with their GO!: use it (both pressed at once: both use the later one).</summary>
        protected void AdoptGo(float theirGo)
        {
            if (theirGo <= 0f) return;
            float left = theirGo - SharedNow;
            if (left < -2f || left > ShareLead + 2f) return;   // our clocks don't agree yet: just count down here
            if (goAtShared <= 0f) countdown = Mathf.Max(0.3f, left);
            goAtShared = goAtShared > 0f ? Mathf.Max(goAtShared, theirGo) : theirGo;
        }
        protected float CountdownLeft => phase == Phase.Countdown ? countdown : -1f;
        protected bool IsCountingDown => phase == Phase.Countdown;

        /// <summary>The round just ended (before the result line is written): two-player games share final scores here.</summary>
        protected virtual void OnGameOverShared() { }

        /// <summary>Rewrite the result (e.g. once your friend's final score arrives).</summary>
        protected void RefreshResult()
        {
            if (phase != Phase.Over) return;
            scoreText.text = FinalText;
            infoText.text = OverLine(false) + "\nPress START to play again";
        }

        /// <summary>End the round now (timer ran out, or the game decided).</summary>
        protected void GameOver()
        {
            if (phase != Phase.Playing) return;
            playing = false;
            phase = Phase.Over;
            OnRoundStop();
            OnGameOverShared();
            BeginReset();
            audioSrc.PlayOneShot(overClip, 0.6f);
            bool best = score > HighScore;
            if (best) HighScore = score;
            scoreText.text = FinalText;
            infoText.text = OverLine(best) + "\nPress START to play again";
        }

        /// <summary>What the big line shows when time is up (the score; a scoreboard clock shows 0:00).</summary>
        protected virtual string FinalText => score.ToString();
        protected virtual string OverLine(bool best) => best ? "<color=#FFE45C>NEW HIGH SCORE!</color>" : $"HIGH SCORE {HighScore}";
        protected bool IsOver => phase == Phase.Over;

        protected virtual void ShowScore()
        {
            scoreText.text = score.ToString();
            infoText.text = Duration > 0f ? $"TIME {Mathf.CeilToInt(timeLeft)}   ·   HIGH {HighScore}" : $"HIGH {HighScore}";
        }

        protected virtual void ShowAttract()
        {
            if (scoreText == null) return;
            scoreText.text = "PLAY!";
            infoText.text = HighScore > 0 ? $"HIGH SCORE {HighScore}" : "Press START to play";
        }

        void Update()
        {
            if (resetLeft > 0f)
            {
                resetLeft -= Time.deltaTime;
                ResetTick(Mathf.Clamp01(1f - resetLeft / resetTotal));
                if (resetLeft <= 0f)
                {
                    resetLeft = 0f;
                    if (startAfterReset && ctx != null && phase == Phase.Over) { startAfterReset = false; StartPressed(); }
                }
                return;
            }
            if (phase == Phase.Idle) AttractTick(Time.deltaTime);
        }

        // ---------------------------------------------------------------- shared helpers for the new booths

        protected static Camera Cam => Camera.main;

        /// <summary>Hand i's palm in machine space, and whether it's tracked.</summary>
        protected bool PalmLocal(int i, out Vector3 p)
        {
            var s = Hand(i);
            p = s.tracked ? Local(s.palm) : default;
            return s.tracked;
        }

        /// <summary>Your head in machine space.</summary>
        protected Vector3 HeadLocal => Cam != null ? Local(Cam.transform.position) : new Vector3(0, 1.6f, 0.75f);

        protected void Buzz(int h, float amp, float seconds = 0.06f)
        {
            if (!Hand(h).isController) return;
            var c = h == 0 ? OVRInput.Controller.LTouch : OVRInput.Controller.RTouch;
            OVRInput.SetControllerVibration(0.5f, amp, c);
            buzzOff[h] = Time.time + seconds;
        }
        readonly float[] buzzOff = new float[2];

        protected virtual void LateUpdate()
        {
            for (int h = 0; h < 2; h++)
                if (buzzOff[h] > 0 && Time.time > buzzOff[h])
                {
                    buzzOff[h] = 0;
                    OVRInput.SetControllerVibration(0, 0, h == 0 ? OVRInput.Controller.LTouch : OVRInput.Controller.RTouch);
                }
        }

        /// <summary>Hide the standard booth counter (games that build their own cabinet or need the floor clear).</summary>
        protected void HideCounter()
        {
            foreach (Transform c in transform)
            {
                bool coinLabel = c.name == "Text" && Mathf.Abs(c.localPosition.z - 0.364f) < 0.01f && c.localPosition.y < 0.6f;
                if (c.name == "Counter" || c.name == "NeonTube" || c.name == "CoinDoor" || c.name == "CoinSlot" || coinLabel) c.gameObject.SetActive(false);
            }
        }

        /// <summary>Move the booth's score post (and so its screen) somewhere else in machine space.</summary>
        protected void MoveScorePost(Vector3 pos, float yaw)
        {
            var post = transform.Find("ScorePost");
            if (post != null) post.SetLocalPositionAndRotation(pos, Quaternion.Euler(0, yaw, 0));
        }

        /// <summary>
        /// The game has its own scoreboard: the score (and countdown) and info texts move onto it, facing you,
        /// and the standard score post goes away.
        /// </summary>
        protected void UseOwnScoreboard(Transform board, Vector3 scorePos, float scoreHeight, Vector2 scoreBox, Vector3 infoPos, float infoHeight, Vector2 infoBox)
        {
            void Put(TextMeshPro t, Vector3 pos, float h, Vector2 box)
            {
                t.transform.SetParent(board, false);
                t.transform.SetLocalPositionAndRotation(pos, FaceFront);
                t.fontSize = h * 10f;
                t.rectTransform.sizeDelta = box;
                t.enableAutoSizing = true;
                t.fontSizeMax = h * 10f;
                t.fontSizeMin = h * 4f;
                t.overflowMode = TextOverflowModes.Truncate;
            }
            Put(scoreText, scorePos, scoreHeight, scoreBox);
            Put(infoText, infoPos, infoHeight, infoBox);
            var post = transform.Find("ScorePost");
            if (post != null) post.gameObject.SetActive(false);
        }

        /// <summary>A grab test: hand i is gripping (grip or trigger) now.</summary>
        protected static bool Gripping(int i) { var s = Hand(i); return s.tracked && s.GrabStrength > 0.6f; }

        // ---------------------------------------------------------------- input helpers

        protected static HandSample Hand(int i) =>
            HandTracking.Instance != null ? HandTracking.Instance.Get((HandSide)i) : default;

        static float Trigger(int i) { var s = Hand(i); return s.tracked ? s.pinch : 0f; }

        /// <summary>Trigger (or pinch) pressed this frame on hand i.</summary>
        protected bool TriggerDown(int i) => Trigger(i) > 0.75f && !trigWas[i];

        void TrackTriggers()
        {
            for (int i = 0; i < 2; i++)
            {
                float t = Trigger(i);
                if (t > 0.75f) trigWas[i] = true;
                else if (t < 0.35f) trigWas[i] = false;
            }
        }

        protected Vector3 Local(Vector3 world) => transform.InverseTransformPoint(world);
        protected Vector3 World(Vector3 local) => transform.TransformPoint(local);

        protected void Play(AudioClip c, float vol = 0.6f) { if (c != null) audioSrc.PlayOneShot(c, vol); }
    }

    /// <summary>Tiny synth for the booth games' blips.</summary>
    public static class MiniAudio
    {
        const int SR = 22050;
        public static float Midi(int n) => 440f * Mathf.Pow(2f, (n - 69) / 12f);

        public static AudioClip Make(string name, float seconds, System.Func<float, float> f)
        {
            int n = Mathf.CeilToInt(SR * seconds);
            var d = new float[n];
            for (int i = 0; i < n; i++) d[i] = Mathf.Clamp(f(i / (float)SR), -1f, 1f);
            var c = AudioClip.Create(name, n, 1, SR, false);
            c.SetData(d, 0);
            return c;
        }

        public static AudioClip Tone(int note, float seconds = 0.35f, float decay = 6f) => Make("Tone", seconds, t =>
            0.35f * (Mathf.Sin(2 * Mathf.PI * Midi(note) * t) + 0.25f * Mathf.Sin(4 * Mathf.PI * Midi(note) * t)) * Mathf.Exp(-t * decay) * Mathf.Clamp01(t * 200f));

        public static AudioClip Arp(int[] notes, float step) => Make("Arp", step * notes.Length + 0.3f, t =>
        {
            float s = 0;
            for (int k = 0; k < notes.Length; k++)
            {
                float u = t - k * step;
                if (u > 0) s += Mathf.Sin(2 * Mathf.PI * Midi(notes[k]) * u) * Mathf.Exp(-u * 9f);
            }
            return s * 0.25f;
        });

        public static AudioClip Bonk() => Make("Bonk", 0.25f, t =>
            0.5f * Mathf.Sin(2 * Mathf.PI * (180f + 400f * Mathf.Exp(-t * 30f)) * t) * Mathf.Exp(-t * 14f));

        public static AudioClip Zap() => Make("Zap", 0.22f, t =>
            0.3f * Mathf.Sign(Mathf.Sin(2 * Mathf.PI * (1400f * Mathf.Exp(-t * 12f) + 200f) * t)) * Mathf.Exp(-t * 10f));

        public static AudioClip Buzz() => Make("Buzz", 0.5f, t =>
            0.25f * Mathf.Sign(Mathf.Sin(2 * Mathf.PI * 90f * t)) * Mathf.Exp(-t * 3f));

        public static AudioClip Swish() => Make("Swish", 0.4f, t =>
            0.3f * (Random.value * 2f - 1f) * Mathf.Exp(-t * 8f) * Mathf.Clamp01(t * 30f));
    }
}
