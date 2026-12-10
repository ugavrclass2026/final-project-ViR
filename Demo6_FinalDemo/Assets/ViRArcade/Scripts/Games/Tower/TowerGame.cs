using System.Collections.Generic;
using TMPro;
using UnityEngine;
using ViR.Mini;

namespace ViR.Tower
{
    /// <summary>
    /// TOWER TUMBLE: a two-player tabletop tower. The CLIMBER stands on the balance board in front of the
    /// booth and gets their little avatar to the trophy at the top: march in place to walk (lean to pick the
    /// way), lean forward at a ladder to climb, hop to jump. The BOSS stands at the booth's left side and
    /// grabs drums off the pile at the top and sends them rolling down the girders (a harder push rolls
    /// faster). Three knocks, or the clock running out, and the boss wins. Either side plays a computer
    /// opponent when you're alone. Both players appear on the tower as their own avatars.
    ///
    /// Local space = the machine (+Z faces the climber). The tower's own x (its rules, see <see cref="TowerSim"/>)
    /// runs to the climber's right, which is the machine's -X.
    /// </summary>
    public class TowerGame : MiniGame, ISharedGame
    {
        const float TowerZ = -0.12f, Depth = 0.07f;
        float BaseY => CounterHeight + 0.03f;
        protected override float CounterHeight => 0.62f;
        protected override float Duration => 120f;
        protected override string HowTo => "CLIMBER: march, lean, hop on the board\nBOSS: grab a drum, drop it in the tube";
        protected override bool NeedsBoard => mySeat == 0;
        protected override string[] HowToSteps => new[]
        {
            "CLIMBER: stand on the Wii board. March in place to walk, lean left or right to pick the way",
            "Lean forward at a ladder to climb it; hop to jump over things",
            "Barrels roll (and sometimes take a ladder). Bouncy balls hop: jump them low, walk under them high",
            "Fireballs always come down the ladders after you. Spiky balls are fast!",
            "BOSS: grab one from the crate and drop it in the tube (throw it in hard: it rolls faster)",
            "Reach the trophy before three knocks or the clock runs out",
        };
        static readonly Vector3 BoardSpot = new Vector3(0, 0, 0.78f);
        static readonly Vector3 BossSpot = new Vector3(0.84f, 0, 0.55f);
        protected override Vector3[] StartPosts => new[] { new Vector3(-0.5f, 0f, 0.82f), new Vector3(1.14f, 0f, 0.66f) };
        // The boss's drum crate on the counter's corner, and the launch tube that carries a drum up to the top
        Vector3 CrateSpot => new Vector3(0.43f, CounterHeight, 0.2f);
        Vector3 FunnelMouth => new Vector3(0.5f, CounterHeight + 0.17f, -0.01f);
        Vector3[] TubePath => new[]
        {
            FunnelMouth, new Vector3(0.6f, CounterHeight + 0.13f, -0.03f), new Vector3(0.64f, CounterHeight + 0.2f, -0.03f),
            new Vector3(0.64f, BaseY + 1.04f, -0.03f), P(-0.575f, sim.girders[sim.Goal - 1].Y(-0.575f) + 0.08f, 0f),
        };
        protected override string StartLabel(int seat) => seat == 0 ? "CLIMB" : "BOSS";

        readonly TowerSim sim = new TowerSim();
        readonly TowerControls controls = new TowerControls();
        TowerMini climber, boss;
        readonly List<Transform> drumViews = new List<Transform>();
        Transform pile, heldDrum, trophy, riser;
        float riserT = -1f, riserPush;
        int nextKind, riserKind;   // what the boss throws next (a barrel, a bouncy ball, a fireball, a spiky ball)
        Renderer[] plates;
        Material plateOff, plateOn;
        TextMeshPro boardText, climberText, bossText, statusText;
        AudioSource music;
        AudioClip stepClip, jumpClip, clearClip, hitClip, thudClip, winClip, loseClip, throwClip, climbClip;
        PlayerAvatars avatars;

        int mySeat;                 // 0 climber, 1 boss
        int friendSeat = -1;        // the friend's seat, once they've said
        float botThrowIn, throwPose = 10f, lookCheckAt, sendAt, attractOverAt = -1f;
        int holdingHand = -1;
        Vector3 lastHandLocal, handVel;
        bool authority = true, roundEnded;
        // First person: the life-size tower you play on (the booth's model is for people watching)
        TowerWorld world;
        float exitWorldAt = -1f;
        string fpTip = "";
        readonly List<EnvironmentId> fadedAway = new List<EnvironmentId>();

        // ---------------------------------------------------------------- build

        protected override void BuildGame(Transform root)
        {
            Color a = cfg.primaryColor, b = cfg.secondaryColor;
            var dark = kit.Surface(Palette.Deep, Color.black, Env, 0.5f, b);
            var steel = kit.Surface(new Color(0.55f, 0.56f, 0.62f), Color.black, Env, 1f, Color.white);

            // The booth's floating score post goes: the scoreboard is built into the top of the tower
            var post = root.Find("ScorePost");
            if (post != null) post.gameObject.SetActive(false);
            var mq = root.Find("Marquee");
            if (mq != null) mq.localPosition = new Vector3(0, BaseY + 1.64f, TowerZ);

            // ---- Frame: a backboard with a neon grid, posts at the sides, a header with the scoreboard
            float h = 1.36f;
            VisualKit.Box(root, "Backboard", new Vector3(0, BaseY + h * 0.5f, TowerZ - Depth * 0.5f - 0.02f), new Vector3(1.34f, h, 0.02f), dark);
            for (int k = 1; k < 7; k++)
                kit.NeonTube(root, new Vector3(-0.66f, BaseY + k * 0.19f, TowerZ - 0.065f), new Vector3(0.66f, BaseY + k * 0.19f, TowerZ - 0.065f), Palette.WithAlpha(Palette.Purple, 0.5f), Env, 0.003f, halo: false);
            foreach (float s in new[] { -1f, 1f })
            {
                VisualKit.Box(root, "Post", new Vector3(s * 0.68f, BaseY + h * 0.5f + 0.1f, TowerZ), new Vector3(0.04f, h + 0.2f, 0.09f), dark);
                kit.NeonTube(root, new Vector3(s * 0.68f, BaseY, TowerZ + 0.047f), new Vector3(s * 0.68f, BaseY + h + 0.18f, TowerZ + 0.047f), s > 0 ? a : b, Env, 0.008f, halo: false);
            }
            BuildScoreboard(root, dark, a, b);

            // ---- Girders and ladders
            var beamMats = new[] { kit.Neon(a, Env, 0.9f), kit.Neon(b, Env, 0.9f) };
            for (int gi = 0; gi < sim.girders.Count; gi++)
            {
                var g = sim.girders[gi];
                float cx = (g.x0 + g.x1) * 0.5f, cy = (g.yLeft + g.yRight) * 0.5f;
                var beam = VisualKit.Group(root, "Girder" + gi, P(cx, cy - 0.009f, 0), Quaternion.Euler(0, 0, -g.AngleDeg));
                VisualKit.Box(beam, "Beam", Vector3.zero, new Vector3(g.Length, 0.018f, Depth), steel);
                VisualKit.Box(beam, "Face", new Vector3(0, 0, Depth * 0.5f + 0.001f), new Vector3(g.Length, 0.014f, 0.002f), beamMats[gi % 2]);
                // Rivets along the front
                for (float u = -g.Length * 0.5f + 0.04f; u < g.Length * 0.5f; u += 0.08f)
                    VisualKit.Primitive(PrimitiveType.Sphere, beam, "Rivet", new Vector3(u, 0, Depth * 0.5f + 0.003f), Vector3.one * 0.007f, steel);
            }
            var rail = kit.Surface(new Color(0.85f, 0.85f, 0.9f), Color.black, Env, 0.8f, Palette.Cyan);
            foreach (var l in sim.ladders)
            {
                float y0 = sim.LadderBottom(l), y1 = sim.LadderTop(l);
                var lad = VisualKit.Group(root, "Ladder", P(l.x, y0, -0.012f));
                foreach (float s in new[] { -1f, 1f })
                    VisualKit.Box(lad, "Rail", new Vector3(s * 0.022f, (y1 - y0) * 0.5f, 0), new Vector3(0.006f, y1 - y0, 0.006f), rail);
                for (float y = 0.025f; y < y1 - y0 - 0.005f; y += 0.03f)
                    VisualKit.Box(lad, "Rung", new Vector3(0, y, 0), new Vector3(0.044f, 0.005f, 0.005f), rail);
            }

            // ---- The trophy on the top ledge, the drum bin at the bottom, the boss's drum pile
            var gold = kit.Surface(new Color(1f, 0.82f, 0.25f), new Color(0.35f, 0.25f, 0.02f), Env, 1.3f, Palette.Lemon);
            trophy = VisualKit.Group(root, "Trophy", P(TowerSim.TrophyX + 0.06f, sim.girders[sim.Goal].Y(0.5f), 0f));
            VisualKit.Primitive(PrimitiveType.Cylinder, trophy, "Base", new Vector3(0, 0.008f, 0), new Vector3(0.05f, 0.008f, 0.05f), dark);
            VisualKit.Primitive(PrimitiveType.Cylinder, trophy, "Stem", new Vector3(0, 0.03f, 0), new Vector3(0.012f, 0.015f, 0.012f), gold);
            VisualKit.Primitive(PrimitiveType.Sphere, trophy, "Cup", new Vector3(0, 0.065f, 0), new Vector3(0.055f, 0.05f, 0.055f), gold);
            foreach (float s in new[] { -1f, 1f })
                VisualKit.Primitive(PrimitiveType.Sphere, trophy, "Handle", new Vector3(s * 0.032f, 0.07f, 0), new Vector3(0.014f, 0.024f, 0.01f), gold);
            kit.Halo(trophy, new Vector3(0, 0.06f, 0), 1.6f, Palette.Lemon, Env, 0.6f);
            var bin = VisualKit.Group(root, "DrumBin", P(-0.66f, 0f, 0f));
            VisualKit.Box(bin, "Bin", new Vector3(0, 0.035f, 0), new Vector3(0.08f, 0.07f, 0.09f), dark);
            kit.NeonFrame(VisualKit.Group(bin, "Rim", new Vector3(0, 0.072f, 0), Quaternion.Euler(90, 0, 0)), Vector3.zero, 0.08f, 0.09f, Palette.Warm, Env, 0.005f);

            pile = VisualKit.Group(root, "DrumPile", P(-0.575f, sim.girders[sim.Goal - 1].Y(-0.575f), 0f));
            for (int i = 0; i < 3; i++)
            {
                var d = BuildDrum(pile, "PileDrum");
                d.localPosition = new Vector3(i == 2 ? 0f : (i == 0 ? -0.012f : 0.012f), TowerSim.DrumR + (i == 2 ? TowerSim.DrumR * 1.8f : 0f), i == 2 ? 0f : (i == 0 ? 0.02f : -0.02f));
            }
            heldDrum = BuildDrum(root, "HeldDrum");
            heldDrum.gameObject.SetActive(false);
            riser = BuildDrum(root, "RisingDrum");
            riser.gameObject.SetActive(false);
            BuildCrateAndTube(root, dark, b);
            for (int i = 0; i < TowerSim.MaxDrums + 1; i++)
            {
                var d = BuildDrum(root, "Drum");
                d.gameObject.SetActive(false);
                drumViews.Add(d);
            }

            // ---- The two little players (dressed as you and your friend when you play)
            climber = new TowerMini(kit, root, "ClimberMini", TowerSim.ClimberH, Env);
            boss = new TowerMini(kit, root, "BossMini", TowerSim.ClimberH * 1.25f, Env);

            // ---- Where you stand: the balance board for the climber, a spot for the boss
            plateOff = kit.Surface(new Color(0.75f, 0.76f, 0.8f), Color.black, Env, 0.5f, Color.white);
            plateOn = kit.Neon(Palette.Lemon, Env, 2f);
            plates = BalanceBoardModel.Build(kit, root, "BalanceBoard", BoardSpot, Env, plateOff);
            var floorTag = VisualKit.Text(root, "CLIMBER: STAND ON THE BOARD", BoardSpot + new Vector3(0, 0.01f, 0.32f), 0.04f, Palette.Lemon, 0.8f, true, Palette.Warm);
            floorTag.transform.localRotation = Quaternion.Euler(90, 180, 0);
            kit.Ring(root, "BossSpot", BossSpot + Vector3.up * 0.012f, 0.26f, Palette.Pink, Env, 0.012f);
            var bossTag = VisualKit.Text(root, "BOSS", BossSpot + new Vector3(0, 0.014f, 0.34f), 0.07f, Palette.Pink, 0.5f, true);
            bossTag.transform.localRotation = Quaternion.Euler(90, 180, 0);
            boardText = VisualKit.Text(root, "", new Vector3(0, CounterHeight + 0.002f, 0.3f), 0.026f, Palette.Cyan, 1.0f, true);
            boardText.transform.localRotation = Quaternion.Euler(90, 180, 0); // printed on the counter's front edge

            // ---- Sound
            music = gameObject.AddComponent<AudioSource>();
            music.playOnAwake = false;
            music.loop = true;
            music.spatialBlend = 0.8f;
            music.rolloffMode = AudioRolloffMode.Linear;
            music.minDistance = 1.5f;
            music.maxDistance = 8f;
            music.volume = 0.4f;
            music.clip = TowerAudio.Music();
            stepClip = MiniAudio.Tone(91, 0.04f, 60f);
            jumpClip = MiniAudio.Make("TowerJump", 0.22f, t => 0.25f * Mathf.Sign(Mathf.Sin(2 * Mathf.PI * (300f + 2200f * t) * t)) * Mathf.Exp(-t * 9f));
            clearClip = MiniAudio.Arp(new[] { 79, 84, 91 }, 0.05f);
            hitClip = MiniAudio.Make("TowerHit", 0.6f, t => 0.3f * Mathf.Sign(Mathf.Sin(2 * Mathf.PI * (420f - 500f * t) * t)) * Mathf.Exp(-t * 4f));
            thudClip = MiniAudio.Make("TowerThud", 0.1f, t => 0.2f * Mathf.Sin(2 * Mathf.PI * 110f * t) * Mathf.Exp(-t * 40f));
            winClip = MiniAudio.Arp(new[] { 72, 76, 79, 84, 79, 84, 88, 91 }, 0.09f);
            loseClip = MiniAudio.Arp(new[] { 74, 71, 67, 62, 55 }, 0.14f);
            throwClip = MiniAudio.Swish();
            climbClip = MiniAudio.Tone(86, 0.03f, 70f);

            sim.Reset();
            Render(0f);
            if (Application.isPlaying) world = new TowerWorld(kit, sim, (push, kind) => Throw(push, kind));
        }

        /// <summary>The boss's corner: a crate of drums to grab, and a funnel that launches one up the tube to the top.</summary>
        void BuildCrateAndTube(Transform root, Material dark, Color b)
        {
            var wood = kit.Surface(new Color(0.55f, 0.32f, 0.16f), Color.black, Env, 0.5f, Palette.Warm);
            var crate = VisualKit.Group(root, "DrumCrate", CrateSpot);
            VisualKit.Box(crate, "Floor", new Vector3(0, 0.005f, 0), new Vector3(0.2f, 0.01f, 0.16f), wood);
            foreach (float s in new[] { -1f, 1f })
            {
                VisualKit.Box(crate, "Side", new Vector3(s * 0.1f, 0.03f, 0), new Vector3(0.01f, 0.06f, 0.16f), wood);
                VisualKit.Box(crate, "End", new Vector3(0, 0.03f, s * 0.08f), new Vector3(0.2f, 0.06f, 0.01f), wood);
            }
            for (int i = 0; i < 3; i++)
            {
                var d = BuildDrum(crate, "CrateDrum");
                d.localPosition = new Vector3(-0.06f + i * 0.06f, 0.01f + TowerSim.DrumR, 0f);
                d.localRotation = Quaternion.Euler(0, 90f, 0);
            }
            kit.NeonFrame(VisualKit.Group(crate, "Glow", new Vector3(0, 0.062f, 0), Quaternion.Euler(90, 0, 0)), Vector3.zero, 0.2f, 0.16f, Palette.Pink, Env, 0.005f);
            var grab = VisualKit.Text(crate, "GRAB A DRUM", new Vector3(0, 0.11f, 0.02f), 0.024f, Palette.Pink, 0.4f, true);
            grab.transform.localRotation = Quaternion.Euler(0, 180, 0);

            // The funnel (a stack of rings, wide at the top) and the tube up the side of the tower
            var glass = kit.Neon(Palette.WithAlpha(b, 0.6f), Env, 0.7f);
            var mouth = FunnelMouth;
            for (int k = 0; k < 4; k++)
                kit.Ring(root, "Funnel", mouth - Vector3.up * (k * 0.035f), 0.075f - k * 0.015f, b, Env, 0.006f);
            VisualKit.Primitive(PrimitiveType.Cylinder, root, "FunnelStem", new Vector3(mouth.x, CounterHeight + 0.03f, mouth.z), new Vector3(0.04f, 0.03f, 0.04f), dark);
            var path = TubePath;
            for (int k = 1; k < path.Length; k++)
                kit.NeonTube(root, k == 1 ? path[0] - Vector3.up * 0.1f : path[k - 1], path[k], b, Env, 0.014f, halo: false);
            var drop = VisualKit.Text(root, "DROP IT IN!", mouth + new Vector3(0, 0.06f, 0.02f), 0.024f, b, 0.4f, true);
            drop.transform.localRotation = Quaternion.Euler(0, 180, 0);
        }

        /// <summary>A point in the tower's plane: x to the climber's right, y up from the base, z toward the climber.</summary>
        Vector3 P(float x, float y, float z) => new Vector3(-x, BaseY + y, TowerZ + z);
        Vector2 ToTower(Vector3 local) => new Vector2(-local.x, local.y - BaseY);

        Transform BuildDrum(Transform parent, string name) => TowerHazards.Build(kit, parent, name, TowerSim.DrumR, 0.024f, Env);

        void BuildScoreboard(Transform root, Material dark, Color a, Color b)
        {
            var board = VisualKit.Group(root, "Scoreboard", new Vector3(0, BaseY + 1.31f, TowerZ + 0.02f));
            VisualKit.Box(board, "Case", Vector3.zero, new Vector3(1.4f, 0.22f, 0.05f), dark);
            kit.NeonFrame(board, new Vector3(0, 0, 0.027f), 1.38f, 0.2f, Palette.Lemon, Env, 0.008f);
            TextMeshPro T(string text, float x, float y, float size, Color c, float w, bool bold = true)
            {
                var t = VisualKit.Text(board, text, new Vector3(x, y, 0.03f), size, c, w, bold);
                t.transform.localRotation = Quaternion.Euler(0, 180, 0);
                return t;
            }
            T("CLIMBER", 0.48f, 0.065f, 0.035f, a, 0.4f);
            T("BOSS", -0.48f, 0.065f, 0.035f, b, 0.4f);
            climberText = T("", 0.48f, -0.025f, 0.05f, Palette.White, 0.42f);
            bossText = T("", -0.48f, -0.025f, 0.05f, Palette.White, 0.42f);
            scoreText = T("", 0f, 0.02f, 0.1f, Palette.Lemon, 0.5f);
            infoText = T("", 0f, -0.075f, 0.028f, Palette.Cream, 0.5f, false);
            statusText = T("", 0f, 0.1f, 0.018f, Palette.Cyan, 0.5f, false);
        }

        // ---------------------------------------------------------------- roles

        bool Versus => ArcadeSession.Instance != null && ArcadeSession.Instance.Connected && ctx != null && ctx.friendHere();
        /// <summary>Your friend is playing the other side.</summary>
        bool Against => Versus && friendSeat == 1 - mySeat;
        string Role(int seat) => seat == 0 ? "CLIMBER" : "BOSS";

        protected override void OnEnter()
        {
            mySeat = ctx != null && ctx.secondPlayer ? 1 : 0;
            BalanceBoard.Ensure();
            avatars ??= FindAnyObjectByType<PlayerAvatars>();
            Hook();
            SendHello();
            UpdateLooks(true);
        }

        public void FriendJoined() { Hook(); SendHello(); UpdateLooks(true); }

        public void FriendLeft()
        {
            friendSeat = -1;
            authority = true;
            UpdateLooks(true);
        }

        /// <summary>Who runs the game: the climber's headset (or yours, when you're alone or both on one side).</summary>
        void ChooseAuthority() => authority = mySeat == 0 || !Against;

        // ---------------------------------------------------------------- round

        protected override void StartCountdown()
        {
            base.StartCountdown();
            ResetRound();
            EnterWorld();
            if (Versus)
            {
                var go = System.BitConverter.GetBytes(ShareGo());   // one shared GO! (sent so it can't be lost)
                ArcadeSession.Instance.SendReliable(Channel, new[] { MsgRestart, go[0], go[1], go[2], go[3] });
            }
        }

        void ResetRound()
        {
            ChooseAuthority();
            sim.Reset();
            roundEnded = false;
            nextKind = TowerSim.Barrel;
            botThrowIn = 2.5f;
            Render(0f);
        }

        protected override void OnRoundStart()
        {
            controls.Calibrate(Head());
            sim.Reset();
            world?.HoldJumps(1.5f);   // no jump the instant it starts (a bob of your head on GO isn't a hop)
            roundEnded = false;
            music.time = 0f;
            music.Play();
        }

        protected override void OnRoundTick(float dt)
        {
            ChooseAuthority();
            var input = new TowerInput();
            bool fp = world != null && world.Active;
            if (mySeat == 0) input = fp ? world.ClimberInput(dt, out fpTip) : controls.Read(Head(), Time.time, dt);
            else if (authority) input = sim.BotClimber();

            if (fp && mySeat == 1) fpTip = world.BossTick(dt, true);
            else HandleBoss(dt);
            StepRiser(dt);
            if (authority)
            {
                if (!(mySeat == 1) && !Against) BotBoss(dt);
                sim.Step(dt, input);
                React();
                if (sim.Over && !roundEnded) { roundEnded = true; score = MyScore(); GameOver(); }
                if (Against && Time.time >= sendAt) SendState();
            }
            else React();
            score = MyScore();
            Render(Time.deltaTime);
        }

        protected override void OnRoundStop()
        {
            music.Stop();
            holdingHand = -1;
            heldDrum.gameObject.SetActive(false);
            riserT = -1f;
            riser.gameObject.SetActive(false);
            if (Against && authority) SendState();
            if (world != null && world.Active) exitWorldAt = Time.time + 4f; // see how it ended, then back to the arcade
        }

        int MyScore() => mySeat == 0 ? sim.score : sim.hits * 500 + (sim.Over && !sim.ClimberWon ? 1000 : 0);

        protected override string FinalText => sim.ClimberWon ? (mySeat == 0 ? "YOU WIN!" : "CLIMBER WINS") : (mySeat == 1 ? "YOU WIN!" : "BOSS WINS");

        protected override string OverLine(bool best) =>
            (sim.ClimberWon ? "The climber reached the trophy!" : sim.lives <= 0 ? "Knocked off three times!" : "Time's up!") +
            (best ? "  <color=#FFE45C>NEW HIGH SCORE!</color>" : "");

        protected override void ShowScore()
        {
            int t = Mathf.CeilToInt(timeLeft);
            scoreText.text = $"{t / 60}:{t % 60:00}";
            infoText.text = $"YOU: {Role(mySeat)}" + (Against ? "  ·  VS FRIEND" : "  ·  VS COMPUTER");
            ShowSides();
        }

        void ShowSides()
        {
            climberText.text = new string('♥', Mathf.Max(0, sim.lives)) + $"  {sim.score}";
            bossText.text = $"HITS {sim.hits}";
        }

        protected override void ShowAttract()
        {
            if (scoreText == null) return;
            scoreText.text = "TOWER TUMBLE";
            infoText.text = HighScore > 0 ? $"HIGH SCORE {HighScore}  ·  Press CLIMB or BOSS START" : "Press CLIMB or BOSS START";
            if (climberText != null) ShowSides();
        }

        // ---------------------------------------------------------------- the boss

        /// <summary>You're the boss: grab a drum from the crate (squeeze grip by it) and drop it in the funnel: it shoots up the
        /// tube and rolls off the top girder (throw it in hard for a fast one).</summary>
        void HandleBoss(float dt)
        {
            if (mySeat != 1) return;
            var ht = HandTracking.Instance;
            if (ht == null) return;
            if (holdingHand < 0)
            {
                for (int h = 0; h < 2; h++)
                {
                    var s = ht.Get((HandSide)h);
                    if (!s.tracked || s.grip < 0.6f) continue;
                    if (Vector3.Distance(Local(s.palm), CrateSpot + Vector3.up * 0.05f) > 0.15f) continue;
                    holdingHand = h;
                    lastHandLocal = Local(s.palm);
                    handVel = Vector3.zero;
                    heldDrum.gameObject.SetActive(true);
                    TowerHazards.Show(heldDrum, nextKind);
                    Play(climbClip, 0.5f);
                    Rumble(h, 0.4f);
                    break;
                }
                return;
            }
            var hs = ht.Get((HandSide)holdingHand);
            Vector3 hand = Local(hs.palm);
            handVel = Vector3.Lerp(handVel, (hand - lastHandLocal) / Mathf.Max(1e-3f, dt), 0.4f);
            lastHandLocal = hand;
            heldDrum.localPosition = hand;
            heldDrum.localRotation = Quaternion.identity;
            if (hs.tracked && hs.grip > 0.3f) return;

            // Let go over the funnel: up the tube it goes (faster the harder you threw it in). Anywhere else: back in the crate.
            holdingHand = -1;
            heldDrum.gameObject.SetActive(false);
            var off = hand - FunnelMouth;
            bool inFunnel = new Vector2(off.x, off.z).magnitude < 0.12f && off.y > -0.08f && off.y < 0.35f;
            if (!inFunnel || riserT >= 0f) return;
            riserT = 0f;
            riserPush = Mathf.Clamp01(handVel.magnitude / 1.5f);
            riserKind = nextKind;
            TowerHazards.Show(riser, riserKind);
            riser.gameObject.SetActive(true);
            Play(clearClip, 0.4f);
        }

        /// <summary>A drum on its way up the launch tube; at the top the boss sends it.</summary>
        void StepRiser(float dt)
        {
            if (riserT < 0f) return;
            riserT += dt / 0.6f;
            var path = TubePath;
            float u = Mathf.Clamp01(riserT) * (path.Length - 1);
            int i = Mathf.Min(path.Length - 2, (int)u);
            riser.localPosition = Vector3.Lerp(path[i], path[i + 1], u - i);
            if (riserT < 1f) return;
            riserT = -1f;
            riser.gameObject.SetActive(false);
            Throw(riserPush);
        }

        void Throw(float push) => Throw(push, nextKind);

        void Throw(float push, int kind)
        {
            if (authority) { if (sim.Spawn(push, kind)) Thrown(); }
            else { Send(new[] { MsgThrow, (byte)Mathf.RoundToInt(push * 255f), (byte)kind }); Thrown(); }
        }

        float Progress => Duration > 0f ? Mathf.Clamp01(1f - timeLeft / Duration) : 0f;

        void Thrown()
        {
            nextKind = TowerHazards.Pick(Progress);
            throwPose = 0f;
            Play(throwClip, 0.5f);
        }

        void BotBoss(float dt)
        {
            botThrowIn -= dt;
            if (botThrowIn > 0f) return;
            float progress = 1f - timeLeft / Duration;
            if (sim.Spawn(Random.Range(0f, 0.7f) + progress * 0.3f, nextKind)) Thrown();
            botThrowIn = Random.Range(1.7f, 3.0f) * Mathf.Lerp(1f, 0.6f, progress);
        }

        // ---------------------------------------------------------------- what happened

        void React()
        {
            foreach (var e in sim.events)
                switch (e)
                {
                    case TowerEvent.Jump: Play(jumpClip, 0.5f); break;
                    case TowerEvent.JumpedDrum: Play(clearClip, 0.6f); if (mySeat == 0) RumbleBoth(0.3f); break;
                    case TowerEvent.Hit:
                        Play(hitClip, 0.7f); RumbleBoth(0.8f);
                        // Knocked out on the life-size tower: a slow fade to black, back to the start while it's dark,
                        // and a slow fade up again (no sudden jump across the tower, no motion sickness)
                        if (mySeat == 0 && world != null && world.Active) ComfortVeil.Swap(kit, () => { }, 0.9f, 0.7f, 1.3f);
                        break;
                    case TowerEvent.DrumLanded: Play(thudClip, 0.25f); break;
                    case TowerEvent.ClimbedUp: Play(climbClip, 0.5f); break;
                    case TowerEvent.Won: Play(winClip, 0.8f); break;
                    case TowerEvent.Lost: Play(loseClip, 0.7f); break;
                }
        }

        void RumbleBoth(float amp) { for (int h = 0; h < 2; h++) Rumble(h, amp); }

        readonly float[] rumbleOff = new float[2];
        void Rumble(int h, float amp)
        {
            if (!Hand(h).isController) return;
            OVRInput.SetControllerVibration(0.5f, amp, h == 0 ? OVRInput.Controller.LTouch : OVRInput.Controller.RTouch);
            rumbleOff[h] = Time.time + 0.12f;
        }

        Vector3 Head()
        {
            var cam = Camera.main;
            return cam != null ? Local(cam.transform.position) : new Vector3(0, 1.6f, BoardSpot.z);
        }

        // ---------------------------------------------------------------- drawing

        void Render(float dt)
        {
            throwPose += dt;
            // The climber
            var cs = sim.state;
            MiniPose pose = cs switch
            {
                ClimberState.Climb => MiniPose.Climb,
                ClimberState.Jump or ClimberState.Fall => MiniPose.Jump,
                ClimberState.Hit => MiniPose.Tumble,
                ClimberState.Won => sim.ClimberWon ? MiniPose.Cheer : MiniPose.Tumble,
                _ => Mathf.Abs(sim.walkPhase - lastPhase) > 1e-4f ? MiniPose.Walk : MiniPose.Idle,
            };
            lastPhase = sim.walkPhase;
            float yaw = pose == MiniPose.Climb ? 180f : pose == MiniPose.Walk || pose == MiniPose.Jump ? (sim.facing > 0 ? -90f : 90f) : 0f;
            bool blink = sim.invulnerable > 0f && cs == ClimberState.Walk && Mathf.Repeat(Time.time * 8f, 1f) < 0.3f;
            climber.Visible = !blink && !(cs == ClimberState.Won && !sim.ClimberWon && sim.stateTime > 1.2f);
            climber.Pose(P(sim.cx, sim.cy, 0.012f), yaw, pose, sim.walkPhase, sim.stateTime);

            // The boss, by the pile
            var bs = sim.BossSpot;
            MiniPose bp = holdingHand >= 0 ? MiniPose.Hold : throwPose < 0.5f ? MiniPose.Throw : (sim.Over && !sim.ClimberWon ? MiniPose.Cheer : MiniPose.Idle);
            boss.Pose(P(bs.x, bs.y, 0.01f), bp == MiniPose.Throw ? -60f : 0f, bp, 0f, bp == MiniPose.Throw ? throwPose : Time.time);

            // Drums
            int i = 0;
            foreach (var d in sim.drums)
            {
                if (!d.alive || i >= drumViews.Count) continue;
                var v = drumViews[i++];
                v.gameObject.SetActive(true);
                TowerHazards.Show(v, d.kind);
                v.localPosition = P(d.x, d.y + TowerSim.Lift(d) + TowerSim.DrumR, 0f);
                v.localRotation = Quaternion.Euler(0, 0, -d.spin * Mathf.Rad2Deg);
            }
            for (; i < drumViews.Count; i++) if (drumViews[i].gameObject.activeSelf) drumViews[i].gameObject.SetActive(false);
            trophy.localRotation = Quaternion.Euler(0, Time.time * 60f, 0);
        }
        float lastPhase;

        /// <summary>Between rounds the tower keeps going: board lights, avatars' looks, and a demo when nobody's playing.</summary>
        protected override void LateUpdate()
        {
            base.LateUpdate();
            for (int h = 0; h < 2; h++)
                if (rumbleOff[h] > 0 && Time.time > rumbleOff[h])
                {
                    rumbleOff[h] = 0;
                    OVRInput.SetControllerVibration(0, 0, h == 0 ? OVRInput.Controller.LTouch : OVRInput.Controller.RTouch);
                }
            if (ctx != null && Time.time > lookCheckAt) { UpdateLooks(false); lookCheckAt = Time.time + 2f; }
            ShowBoard();
            if (ctx != null && !playing) Render(Time.deltaTime);
            if (world != null && world.Active)
            {
                if (ctx == null || (exitWorldAt > 0f && Time.time > exitWorldAt)) ExitWorld();
                if (ctx != null && (!leaving || !ComfortVeil.Dark)) DrawWorld();
            }
        }

        /// <summary>Nobody's here: two computer players show how it works.</summary>
        protected override void AttractTick(float dt)
        {
            if (sim.Over)
            {
                if (attractOverAt < 0f) attractOverAt = Time.time + 3f;
                else if (Time.time > attractOverAt) { sim.Reset(); attractOverAt = -1f; }
            }
            else
            {
                botThrowIn -= dt;
                if (botThrowIn <= 0f) { if (sim.Spawn(Random.Range(0f, 0.6f), TowerHazards.Pick(0.5f))) throwPose = 0f; botThrowIn = Random.Range(2f, 3.4f); }
                sim.Step(dt, sim.BotClimber(0.22f));
            }
            climber.SetLook("", AvatarAppearance.Accessory.headband);
            boss.SetLook("", AvatarAppearance.Accessory.sunglasses);
            Render(dt);
        }

        /// <summary>The board's plates show where your weight is; the counter says what's driving the climber.</summary>
        void ShowBoard()
        {
            var b = BalanceBoard.Instance;
            bool live = b != null && b.Live;
            var m = live ? b.Motion : null;
            bool on = m != null && m.OnBoard;
            plates[0].sharedMaterial = on && m.Cop.x < 0.12f ? plateOn : plateOff;   // plate 0 is on your left
            plates[1].sharedMaterial = on && m.Cop.x > -0.12f ? plateOn : plateOff;
            if (boardText == null) return;
            if (ctx == null) { boardText.text = live ? "BALANCE BOARD CONNECTED" : ""; return; }
            boardText.text = live
                ? (on ? $"BOARD: CONNECTED ({b.Source})  ·  march to walk, lean to steer, hop to jump" : $"BOARD CONNECTED ({b.Source}): step on it!")
                : "NO BOARD: march in place, lean and hop with your head  ·  (run board_relay.py on the Mac)";
            statusText.text = mySeat == 0 ? $"CONTROLS: {controls.Source}" : $"Grab one from the crate, drop it in the tube (throw it in hard: it rolls faster)  ·  NEXT: {TowerSim.KindName(nextKind)}";
        }

        /// <summary>The little players wear your look and your friend's (computer players get a default look).</summary>
        void UpdateLooks(bool force)
        {
            if (climber == null) return;
            avatars ??= FindAnyObjectByType<PlayerAvatars>();
            string mine = avatars?.Local?.Export() ?? "";
            string theirs = Against && avatars?.Remote != null ? avatars.Remote.Export() : "";
            climber.SetLook(mySeat == 0 ? mine : theirs, AvatarAppearance.Accessory.headband);
            boss.SetLook(mySeat == 1 ? mine : theirs, AvatarAppearance.Accessory.sunglasses);
        }

        // ---------------------------------------------------------------- first person

        bool leaving;

        /// <summary>Editor previews: stand on the life-size tower as the boss (camera = Camera.main, needs a parent rig).</summary>
        public void PreviewBossWorld()
        {
            world ??= new TowerWorld(kit, sim, (push, kind) => { });
            world.Enter(1, "", "");
            world.PreviewBoss();
            var em = FindAnyObjectByType<EnvironmentManager>();
            if (em != null) em.SetChannel(EnvironmentId.TowerWorld, 0f);
        }

        /// <summary>Onto the life-size tower. Comfortably: your view dims to black, the arcade goes and the tower
        /// is put round you while it's dark, then it gently lights back up (nothing slides past your eyes).</summary>
        void EnterWorld()
        {
            if (world == null || !Application.isPlaying) return;
            exitWorldAt = -1f;
            leaving = false;
            ComfortVeil.Swap(kit, SwapIn);
        }

        void SwapIn()
        {
            if (world == null || ctx == null) return;
            avatars ??= FindAnyObjectByType<PlayerAvatars>();
            string mine = avatars?.Local?.Export() ?? "";
            string theirs = Against && avatars?.Remote != null ? avatars.Remote.Export() : "";
            world.Enter(mySeat, mySeat == 0 ? mine : theirs, mySeat == 1 ? mine : theirs);
            if (avatars != null) avatars.HideRemote = true; // they're on the tower with you, life size
            var em = FindAnyObjectByType<EnvironmentManager>();
            if (em == null) return;
            if (fadedAway.Count == 0)
                foreach (var id in em.Registered)
                    if (id != EnvironmentId.TowerWorld && em.DissolveOf(id) < 0.5f) fadedAway.Add(id);
            foreach (var id in fadedAway) em.SetChannel(id, 0.998f);
            em.SetChannel(EnvironmentId.TowerWorld, 0f);
        }

        /// <summary>Back to the arcade the same gentle way: dim, swap, light up.</summary>
        void ExitWorld()
        {
            exitWorldAt = -1f;
            if (leaving) return;
            leaving = true;
            ComfortVeil.Swap(kit, SwapOut, 0.3f, 0.2f, 0.55f);
        }

        void SwapOut()
        {
            leaving = false;
            if (world == null || !world.Active) return;
            world.Exit();
            if (avatars != null) avatars.HideRemote = false;
            var em = FindAnyObjectByType<EnvironmentManager>();
            if (em != null)
            {
                foreach (var id in fadedAway) em.SetChannel(id, 0f);
                em.SetChannel(EnvironmentId.TowerWorld, 1f);
            }
            fadedAway.Clear();
        }

        /// <summary>The tower moves under you; the count-in, your lives and the clock float in front of you.</summary>
        void DrawWorld()
        {
            world.NextKind = nextKind;
            world.Render(Time.deltaTime, holdingHand >= 0 || world.BossHolding, throwPose);
            int t = Mathf.CeilToInt(timeLeft);
            string clock = $"{t / 60}:{t % 60:00}";
            string big = !playing ? scoreText.text : sim.state == ClimberState.Hit && mySeat == 0 ? "OUCH!" : "";
            if (IsOver) big = FinalText;
            string line = mySeat == 0
                ? $"<color=#FF5C8A>{new string('♥', Mathf.Max(0, sim.lives))}</color>   {clock}   SCORE {sim.score}"
                : $"HITS {sim.hits}   {clock}   CLIMBER ON FLOOR {sim.cGirder + 1}";
            string tip = !playing && !IsOver ? (mySeat == 0 ? "Climb to the trophy! March to walk, grip a ladder rail to climb, hop to jump. Lean and hold (or right stick) to turn round" : "Press BARREL (or a special) on the dispenser, grab it from the tray, let it go at the pink ring")
                : playing ? fpTip : "";
            world.Hud(big, line, tip);
        }

        // ---------------------------------------------------------------- two players

        const byte Channel = 7;
        const byte MsgHello = 1, MsgRestart = 2, MsgThrow = 3, MsgState = 4;
        bool hooked;

        void Hook()
        {
            if (hooked || ArcadeSession.Instance == null) return;
            ArcadeSession.Instance.DataReceived += OnData;
            hooked = true;
        }

        void OnDisable()
        {
            if (hooked && ArcadeSession.Instance != null) ArcadeSession.Instance.DataReceived -= OnData;
            hooked = false;
        }

        void Send(byte[] data) { if (Versus) ArcadeSession.Instance.SendData(Channel, data); }
        void SendHello() => Send(new[] { MsgHello, (byte)mySeat });

        /// <summary>The climber's headset runs the game and sends the tower 20 times a second.</summary>
        void SendState()
        {
            sendAt = Time.time + 0.05f;
            using var ms = new System.IO.MemoryStream(128);
            using var w = new System.IO.BinaryWriter(ms);
            w.Write(MsgState);
            w.Write((byte)mySeat);
            w.Write(sim.cx); w.Write(sim.cy); w.Write((byte)sim.state); w.Write((sbyte)sim.facing);
            w.Write(sim.walkPhase); w.Write(sim.stateTime); w.Write(sim.invulnerable);
            w.Write((byte)sim.lives); w.Write(sim.score); w.Write((byte)sim.hits);
            w.Write(timeLeft); w.Write(roundEnded);
            int ev = 0;
            foreach (var e in sim.events) ev |= 1 << (int)e;
            w.Write(ev);
            int n = 0;
            foreach (var d in sim.drums) if (d.alive) n++;
            w.Write((byte)n);
            foreach (var d in sim.drums)
                if (d.alive) { w.Write(d.x); w.Write(d.y); w.Write(d.spin); w.Write(d.kind); w.Write(d.hop); w.Write((sbyte)d.girder); w.Write((sbyte)d.ladder); }
            ArcadeSession.Instance.SendData(Channel, ms.ToArray());
        }

        void OnData(byte channel, byte[] data)
        {
            if (channel != Channel || data.Length < 1 || ctx == null) return;
            switch (data[0])
            {
                case MsgHello when data.Length >= 2:
                    bool fresh = friendSeat != data[1];
                    friendSeat = data[1];
                    if (fresh) { SendHello(); UpdateLooks(true); }
                    break;
                case MsgRestart:
                    if (IsOver || IsReady || playing) { base.StartCountdown(); ResetRound(); EnterWorld(); } // they pressed START: so do we (no echo back)
                    if (data.Length >= 5 && IsCountingDown) AdoptGo(System.BitConverter.ToSingle(data, 1));
                    break;
                case MsgThrow when data.Length >= 2:
                    if (authority && playing && sim.Spawn(data[1] / 255f, data.Length >= 3 ? data[2] : 0)) Thrown();
                    break;
                case MsgState:
                    if (!authority) ReadState(data);
                    break;
            }
        }

        void ReadState(byte[] data)
        {
            using var r = new System.IO.BinaryReader(new System.IO.MemoryStream(data, 1, data.Length - 1));
            try
            {
                friendSeat = r.ReadByte();
                sim.cx = r.ReadSingle(); sim.cy = r.ReadSingle(); sim.state = (ClimberState)r.ReadByte(); sim.facing = r.ReadSByte();
                sim.walkPhase = r.ReadSingle(); sim.stateTime = r.ReadSingle(); sim.invulnerable = r.ReadSingle();
                sim.lives = r.ReadByte(); sim.score = r.ReadInt32(); sim.hits = r.ReadByte();
                timeLeft = r.ReadSingle();
                bool ended = r.ReadBoolean();
                int ev = r.ReadInt32();
                sim.events.Clear();
                for (int k = 0; k < 16; k++) if ((ev & (1 << k)) != 0) sim.events.Add((TowerEvent)k);
                int n = r.ReadByte();
                sim.drums.Clear();
                for (int k = 0; k < n; k++)
                    sim.drums.Add(new Drum { x = r.ReadSingle(), y = r.ReadSingle(), spin = r.ReadSingle(), kind = r.ReadByte(), hop = r.ReadSingle(), girder = r.ReadSByte(), ladder = r.ReadSByte() });
                if (ended && playing && !roundEnded) { roundEnded = true; score = MyScore(); GameOver(); }
            }
            catch (System.IO.EndOfStreamException) { }
        }

        // ---------------------------------------------------------------- editor previews

        /// <summary>Editor stills: mid-game, the climber halfway up a ladder, drums on the way down, the boss throwing.</summary>
        public void PreviewPlaying()
        {
            sim.Reset();
            sim.drums.Clear();
            void D(int g, float x, float spin) => sim.drums.Add(new Drum { girder = g, x = x, y = sim.girders[g].Y(x), spin = spin });
            D(4, 0.1f, 1f); D(2, -0.25f, 2f); D(5, -0.2f, 0.5f); D(1, 0.35f, 3f);
            var l = sim.ladders[4];
            sim.cx = l.x; sim.cLadder = 4; sim.cGirder = l.lower;
            sim.cy = (sim.LadderBottom(l) + sim.LadderTop(l)) * 0.5f;
            sim.state = ClimberState.Climb; sim.walkPhase = 1.2f; sim.invulnerable = 0f;
            sim.lives = 2; sim.score = 450; sim.hits = 1;
            throwPose = 0.12f;
            riser.gameObject.SetActive(true);
            riser.localPosition = Vector3.Lerp(TubePath[2], TubePath[3], 0.55f);
            UpdateLooks(true);
            Render(0f);
            scoreText.text = "1:12";
            infoText.text = "YOU: CLIMBER  ·  VS FRIEND";
            statusText.text = "CONTROLS: BOARD";
            boardText.text = "BOARD: CONNECTED (Wi-Fi)  ·  march to walk, lean to steer, hop to jump";
            ShowSides();
            plates[0].sharedMaterial = plateOn;
        }
    }

    /// <summary>Tower Tumble's own music: an original bouncy square-wave tune in D minor that loops.</summary>
    public static class TowerAudio
    {
        /// <summary>A rolling drum: a low, rumbling loop (each drum plays its own, so you hear them coming).</summary>
        public static AudioClip Rumble() => MiniAudio.Make("DrumRumble", 0.8f, t =>
        {
            float wob = 0.6f + 0.4f * Mathf.Sin(2 * Mathf.PI * 5f * t);   // 5 Hz: a whole number of turns per loop
            return wob * (0.22f * (Mathf.PerlinNoise(t * 180f, 0.4f) - 0.5f) + 0.12f * Mathf.Sin(2 * Mathf.PI * 55f * t) + 0.06f * Mathf.Sin(2 * Mathf.PI * 82.5f * t));
        });

        public static AudioClip Music()
        {
            // Two 8-bar phrases (eighth notes, -1 = rest), a walking bass, and a hi-hat tick
            int[] lead =
            {
                74, -1, 77, 74, 81, -1, 79, 77,  76, -1, 72, 76, 79, -1, 77, 76,
                74, 77, 81, 84, 82, 81, 79, 77,  76, 79, 77, 76, 74, -1, -1, -1,
                69, 74, 77, 74, 72, 76, 79, 76,  70, 74, 77, 74, 72, 76, 81, 79,
                77, -1, 76, 74, 76, -1, 72, 73,  74, -1, 81, -1, 74, -1, -1, -1,
            };
            int[] bass = { 50, 53, 48, 52, 46, 50, 45, 49 };
            const float bpm = 140f;
            float step = 60f / bpm * 0.5f;
            float len = lead.Length * step;
            return MiniAudio.Make("TowerMusic", len, t =>
            {
                int i = Mathf.Min(lead.Length - 1, (int)(t / step));
                float lt = t - i * step, v = 0f;
                if (lead[i] > 0)
                {
                    float f = MiniAudio.Midi(lead[i]);
                    v += 0.13f * (Mathf.Repeat(f * t, 1f) < 0.25f ? 1f : -1f) * Mathf.Exp(-lt * 5f);
                }
                int bi = Mathf.Min(bass.Length - 1, (int)(t / (step * 8f)));
                int bnote = bass[bi] + ((int)(t / step) % 2 == 1 ? 12 : 0);
                float bf = MiniAudio.Midi(bnote);
                v += 0.12f * (2f * Mathf.Abs(2f * Mathf.Repeat(bf * t, 1f) - 1f) - 1f);
                float hat = Mathf.Repeat(t, step);
                v += 0.035f * (Mathf.PerlinNoise(t * 9000f, 0.7f) - 0.5f) * Mathf.Exp(-hat * 80f);
                return v;
            });
        }
    }
}
