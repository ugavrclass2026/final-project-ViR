using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using TMPro;
using UnityEngine;

namespace ViR.Mini
{
    /// <summary>
    /// BOSS FORGE: each player builds a boss in secret, then the bosses battle, turn by turn.
    /// FORGE: at your own console the AI (VelChat) asks five questions: what creature, how it looks, its power, its
    /// weakness, its personality. For each it offers four ideas to tap (NEW IDEAS for four more, SURPRISE ME to let
    /// it finish for you). Your friend's console only ever says TOP SECRET. From your answers the AI writes the boss
    /// (name, element, stats and four moves), and as soon as you've said what it looks like it starts sculpting a real
    /// 3D model of it (a stand-in made of parts takes its place if that's slow or there's no network).
    /// BATTLE: the bosses rise on their pedestals. Each turn you both secretly pick a move; the faster boss strikes
    /// first. Elements matter (Water beats Fire…), and moves can burn, stun, heal, shield, boost or drain.
    /// Solo, the computer forges a boss too. The fight's maths is in <see cref="BossRules"/>: both headsets play the
    /// same turns from the same seed and picks.
    /// </summary>
    public class BossForge : VersusGame
    {
        const float ConsoleX = 0.72f, ConsoleY = 1.0f, ConsoleZ = 0.14f;
        const float PedestalX = 0.9f, PedestalZ = -1.75f, PedestalH = 0.4f, BossSize = 1.55f;
        const float ScreenY = 2.6f, ScreenZ = -2.85f, PickSeconds = 25f;
        const byte MsgStatus = 20, MsgSheet = 21, MsgModel = 22;

        enum Stage { Choose, Build, Forge, Wait, Reveal, Pick, Play, Done }

        protected override byte Channel => 14;
        protected override float Duration => 0f;
        protected override string HowTo => "Answer the AI's questions in secret to forge a boss.\nThen battle: pick a move each turn!";
        protected override string[] HowToSteps => new[]
        {
            "At your console the AI asks about your boss: tap one of its four ideas (NEW IDEAS for more)",
            "Five questions: creature, looks, power, weakness, personality (SURPRISE ME finishes it for you)",
            "The AI writes your boss and sculpts a 3D model of it. Your rival can't see yours!",
            "Battle: each turn pick a move in secret. Faster bosses go first",
            "Water beats Fire, Fire beats Nature, Nature beats Water and Electric… use your element!",
        };
        protected override Vector3[] StartPosts => new[] { new Vector3(-1.3f, 0f, 0.5f), new Vector3(1.3f, 0f, 0.5f) };
        protected override bool UsesPlayerCount => true;   // 1 PLAYER (vs a CPU boss) / 2 PLAYER (vs your friend's boss)
        protected override Vector3[] SeatSpots => new[] { new Vector3(SeatX(0), 0f, 0.72f), new Vector3(SeatX(1), 0f, 0.72f) };

        // ---------------------------------------------------------------- per-seat pieces

        class Console
        {
            public Transform root;
            public TextMeshPro header, question, status, stamp;
            public PokeButton[] options = new PokeButton[4];
            public TextMeshPro[] optionText = new TextMeshPro[4];
            public MeshRenderer[] optionPill = new MeshRenderer[4];
            public PokeButton reroll, surprise;
            public TextMeshPro rerollText, surpriseText;
        }

        /// <summary>A boss on its pedestal (seat 0 or 1) and what's known about it.</summary>
        class Slot
        {
            public Transform pedestal, mover, body;   // mover: lunges / sinks; body: holds the model or stand-in
            public BossSheet sheet;
            public string modelUrl;
            public BossModel.Loaded model;
            public GameObject standIn, shield;
            public bool modelLoading, modelFailed;
            public float shown;                       // HP bar, animated
            public TextMeshPro nameText, elementText, hpText, statusText;
            public Transform plaque;                  // the name plate in front of the pedestal (power, personality, weakness)
            public TextMeshPro plaqueText;
            public ParticleSystem aura;               // its power: a glow of its element's colour around it
            public int mood;                          // its personality, in how it moves (see AnimateBosses)
            public Transform hpFill;
            public MeshRenderer hpFillRenderer;
        }

        readonly Console[] consoles = new Console[2];
        readonly Slot[] slots = { new Slot(), new Slot() };
        Stage stage;
        int mySeat, round, friendRound = -1, seed, turn;
        bool rivalIsCpu, isHost, friendHasMine, friendHasMyModel, haveFriendSeed;
        int question;
        string[] answers = new string[5], options = new string[4], cpuAnswers;
        int optionsToken;
        bool optionsReady;
        float stageTime, nextStatus, nextSheet, nextModel, modelAskedAt = -1f;
        string modelState = "";
        Fighter[] fighters;
        int mySide;                                  // 0 = A (host / solo player), 1 = B
        readonly int[] sideSeat = new int[2];
        readonly Dictionary<int, int> friendPicks = new Dictionary<int, int>();
        int myPick = -1, cpuPick = -1, winnerSide = -1;
        float cpuPickAt;
        int friendStage, friendSeat = -1, friendTurn, friendPickNow = -1;
        Transform screen, attractA, attractB;
        AudioClip selectClip, hitClip, bigHitClip, missClip, healClip, shieldClip, roarClip, faintClip, whooshClip, revealClip;
        bool hookedData, friendSculpting;
        string myJson = "", rivalJson = "";
        int rivalModelRound = -1;

        static ushort Hash(string s)
        {
            if (string.IsNullOrEmpty(s)) return 0;
            uint h = 2166136261;
            foreach (char c in s) { h ^= c; h *= 16777619; }
            return (ushort)(h ^ (h >> 16) | 1);
        }

        int RivalSeat => 1 - mySeat;
        Slot Mine => slots[mySeat];
        Slot Rival => slots[RivalSeat];

        // ---------------------------------------------------------------- build

        protected override void BuildGame(Transform root)
        {
            Color a = cfg.primaryColor, b = cfg.secondaryColor;
            HideCounter();
            var post = root.Find("ScorePost");
            if (post != null) post.gameObject.SetActive(false);
            var mq = root.Find("Marquee");
            if (mq != null) mq.localPosition = new Vector3(0, ScreenY + 0.78f, ScreenZ + 0.02f);

            selectClip = MiniAudio.Tone(76, 0.15f, 14f);
            whooshClip = MiniAudio.Swish();
            hitClip = MiniAudio.Make("Hit", 0.4f, t => 0.6f * Mathf.Sin(2 * Mathf.PI * (110f + 320f * Mathf.Exp(-t * 25f)) * t) * Mathf.Exp(-t * 9f)
                                                       + 0.25f * (Mathf.PerlinNoise(t * 3000f, 0.2f) - 0.5f) * Mathf.Exp(-t * 18f));
            bigHitClip = MiniAudio.Make("BigHit", 0.7f, t => 0.7f * Mathf.Sin(2 * Mathf.PI * (70f + 400f * Mathf.Exp(-t * 18f)) * t) * Mathf.Exp(-t * 5f)
                                                       + 0.35f * (Mathf.PerlinNoise(t * 2200f, 0.7f) - 0.5f) * Mathf.Exp(-t * 7f));
            missClip = MiniAudio.Make("Miss", 0.5f, t => 0.25f * Mathf.Sin(2 * Mathf.PI * (900f - 1200f * t) * t) * Mathf.Exp(-t * 4f));
            healClip = MiniAudio.Arp(new[] { 67, 72, 76, 79, 84 }, 0.07f);
            shieldClip = MiniAudio.Make("Shield", 0.8f, t => 0.2f * (Mathf.Sin(2 * Mathf.PI * 660f * t) + Mathf.Sin(2 * Mathf.PI * 990f * t)) * Mathf.Exp(-t * 3f) * (0.6f + 0.4f * Mathf.Sin(2 * Mathf.PI * 18f * t)));
            roarClip = MiniAudio.Make("Roar", 1.4f, t =>
            {
                float f = 85f + 25f * Mathf.Sin(2 * Mathf.PI * 7f * t);
                float saw = 2f * (t * f - Mathf.Floor(t * f + 0.5f));
                return (0.35f * saw + 0.3f * (Mathf.PerlinNoise(t * 700f, 0.4f) - 0.5f)) * Mathf.Clamp01(t * 6f) * Mathf.Clamp01((1.4f - t) * 2f);
            });
            faintClip = MiniAudio.Make("Faint", 1.3f, t => 0.3f * Mathf.Sin(2 * Mathf.PI * (300f * Mathf.Exp(-t * 1.6f)) * t) * Mathf.Clamp01((1.3f - t) * 2f));
            revealClip = MiniAudio.Arp(new[] { 55, 62, 67, 74, 79, 86 }, 0.11f);

            var dark = kit.Surface(Palette.Deep, Color.black, Env, 0.5f, b);
            var metal = kit.Surface(new Color(0.22f, 0.2f, 0.3f), new Color(0.02f, 0.01f, 0.04f), Env, 0.9f, a);

            // Arena floor between the pedestals
            VisualKit.Box(root, "ArenaFloor", new Vector3(0, 0.01f, PedestalZ), new Vector3(3.0f, 0.02f, 2.0f), dark);
            kit.NeonFrame(VisualKit.Group(root, "ArenaLines", new Vector3(0, 0.025f, PedestalZ), Quaternion.Euler(90, 0, 0)), Vector3.zero, 2.9f, 1.9f, a, Env, 0.012f);
            kit.Ring(root, "CenterRing", new Vector3(0, 0.03f, PedestalZ), 0.35f, b, Env, 0.01f);

            for (int s = 0; s < 2; s++)
            {
                float x = SeatX(s) * PedestalX / ConsoleX;
                Color col = s == 0 ? a : b;
                var sl = slots[s];
                sl.pedestal = VisualKit.Group(root, "Pedestal" + s, new Vector3(x, 0, PedestalZ), Quaternion.Euler(0, s == 0 ? 60f : -60f, 0));
                VisualKit.Primitive(PrimitiveType.Cylinder, sl.pedestal, "Base", new Vector3(0, PedestalH * 0.5f, 0), new Vector3(0.95f, PedestalH * 0.5f, 0.95f), metal);
                kit.Ring(sl.pedestal, "Rim", new Vector3(0, PedestalH + 0.005f, 0), 0.47f, col, Env, 0.014f);
                kit.Ring(sl.pedestal, "Foot", new Vector3(0, 0.03f, 0), 0.5f, col, Env, 0.01f);
                sl.mover = VisualKit.Group(sl.pedestal, "Mover", new Vector3(0, PedestalH, 0));
                sl.body = VisualKit.Group(sl.mover, "Body", Vector3.zero);
                BuildPlaque(root, sl, x, col, dark);
                consoles[s] = BuildConsole(root, s, col);
            }
            BuildScreen(root, a, b);

            // Two demo bosses idle on the pedestals while nobody plays
            attractA = BossModel.StandIn(kit, slots[0].body, BossBrain.OfflineSheet(new[] { "A volcano turtle", "Glowing cracks of magma all over", "Summons meteors", "Very slow", "Grumpy" }), Env, BossSize).transform;
            attractB = BossModel.StandIn(kit, slots[1].body, BossBrain.OfflineSheet(new[] { "A crystal moth queen", "Huge bat wings and glowing eyes", "Controls lightning storms", "Glass tail", "Dramatic" }), Env, BossSize).transform;
            foreach (var c in consoles) ShowConsoleIdle(c);
        }

        /// <summary>Machine x of a seat's console (seat 0 is the player's right, machine -X).</summary>
        static float SeatX(int seat) => seat == 0 ? -ConsoleX : ConsoleX;

        Console BuildConsole(Transform root, int seat, Color col)
        {
            var c = new Console();
            var stand = VisualKit.Group(root, "ConsoleStand" + seat, new Vector3(SeatX(seat), 0, ConsoleZ - 0.12f));
            var dark = kit.Surface(Palette.Deep, Color.black, Env, 0.5f, col);
            VisualKit.Box(stand, "Pillar", new Vector3(0, 0.53f, 0), new Vector3(0.22f, 1.06f, 0.16f), dark);
            VisualKit.Box(stand, "Foot", new Vector3(0, 0.02f, 0), new Vector3(0.5f, 0.04f, 0.4f), dark);
            kit.NeonTube(stand, new Vector3(-0.112f, 0.05f, 0.082f), new Vector3(-0.112f, 0.95f, 0.082f), col, Env, 0.006f, halo: false);
            kit.NeonTube(stand, new Vector3(0.112f, 0.05f, 0.082f), new Vector3(0.112f, 0.95f, 0.082f), col, Env, 0.006f, halo: false);

            // The tilted screen: local +X is the player's right, local -Z faces the player (text needs no turning)
            c.root = VisualKit.Group(root, "Console" + seat, new Vector3(SeatX(seat), ConsoleY, ConsoleZ), Quaternion.Euler(45f, 180f, 0f));
            // Solid (not see-through: the pedestals behind it made the words hard to read)
            VisualKit.Box(c.root, "Panel", new Vector3(0, 0, 0.015f), new Vector3(0.74f, 0.52f, 0.025f), kit.Surface(new Color(0.05f, 0.03f, 0.1f), Color.black, Env, 0.4f, col));
            kit.NeonFrame(c.root, Vector3.zero, 0.74f, 0.52f, col, Env, 0.008f);
            c.header = VisualKit.Text(c.root, "", new Vector3(0, 0.215f, -0.005f), 0.024f, Palette.Lemon, 0.68f, true);
            c.header.textWrappingMode = TextWrappingModes.NoWrap; // one line: long ones shrink
            c.header.enableAutoSizing = true;
            c.header.fontSizeMax = c.header.fontSize;
            c.header.fontSizeMin = c.header.fontSize * 0.5f;
            c.header.rectTransform.sizeDelta = new Vector2(0.68f, 0.035f);
            c.question = VisualKit.Text(c.root, "", new Vector3(0, 0.155f, -0.005f), 0.032f, Palette.White, 0.68f, true, col);
            c.question.textWrappingMode = TextWrappingModes.NoWrap;
            c.question.enableAutoSizing = true;
            c.question.fontSizeMax = c.question.fontSize;
            c.question.fontSizeMin = c.question.fontSize * 0.55f;
            c.question.rectTransform.sizeDelta = new Vector2(0.68f, 0.05f);
            c.status = VisualKit.Text(c.root, "", new Vector3(0, -0.02f, -0.005f), 0.028f, Palette.White, 0.68f, true);
            c.status.rectTransform.sizeDelta = new Vector2(0.68f, 0.4f);
            c.status.alignment = TextAlignmentOptions.Top;
            c.status.transform.localPosition = new Vector3(0, -0.0f, -0.005f);
            c.stamp = VisualKit.Text(c.root, "TOP SECRET", new Vector3(0, -0.02f, -0.012f), 0.07f, new Color(1f, 0.25f, 0.35f), 0.7f, true, new Color(1f, 0.1f, 0.2f));
            c.stamp.transform.localRotation = Quaternion.Euler(0, 0, 12f);
            for (int i = 0; i < 4; i++)
            {
                var pos = new Vector3(i % 2 == 0 ? -0.175f : 0.175f, i < 2 ? 0.06f : -0.06f, -0.01f);
                c.options[i] = Pill(c.root, pos, 0.33f, 0.1f, Palette.Cyan, out c.optionText[i], out c.optionPill[i]);
                int idx = i;
                c.options[i].Pressed += () => OnOption(seat, idx);
            }
            c.reroll = Pill(c.root, new Vector3(-0.175f, -0.19f, -0.01f), 0.26f, 0.07f, Palette.Lemon, out c.rerollText, out _);
            c.rerollText.text = "NEW IDEAS";
            c.reroll.Pressed += () => OnReroll(seat);
            c.surprise = Pill(c.root, new Vector3(0.175f, -0.19f, -0.01f), 0.26f, 0.07f, Palette.Pink, out c.surpriseText, out _);
            c.surpriseText.text = "SURPRISE ME";
            c.surprise.Pressed += () => OnSurprise(seat);
            return c;
        }

        PokeButton Pill(Transform parent, Vector3 pos, float w, float h, Color col, out TextMeshPro label, out MeshRenderer pill)
        {
            var go = VisualKit.Primitive(PrimitiveType.Cylinder, parent, "Pill", pos, new Vector3(w, 0.006f, h), kit.Neon(col, Env, 0.9f), Quaternion.Euler(90, 0, 0));
            pill = go.GetComponent<MeshRenderer>();
            var b = go.AddComponent<PokeButton>();
            b.radius = 0.065f;
            label = VisualKit.Text(parent, "", pos + new Vector3(0, 0, -0.008f), 0.019f, Palette.Deep, w * 0.88f, true);
            label.rectTransform.sizeDelta = new Vector2(w * 0.88f, h * 0.95f);
            label.enableAutoSizing = true;
            label.fontSizeMax = label.fontSize;
            label.fontSizeMin = label.fontSize * 0.55f;
            label.alignment = TextAlignmentOptions.Center;
            b.label = label;
            b.Show(false);
            return b;
        }

        void BuildScreen(Transform root, Color a, Color b)
        {
            var dark = kit.Surface(Palette.Deep, Color.black, Env, 0.5f, b);
            // Local +X is the player's right, -Z faces the player
            screen = VisualKit.Group(root, "BattleScreen", new Vector3(0, ScreenY, ScreenZ), Quaternion.Euler(0, 180f, 0));
            VisualKit.Box(screen, "Panel", new Vector3(0, 0, 0.03f), new Vector3(2.7f, 0.98f, 0.05f), dark);
            kit.NeonFrame(screen, Vector3.zero, 2.7f, 0.98f, a, Env, 0.012f);
            foreach (float sx in new[] { -1f, 1f })
                VisualKit.Box(root, "ScreenLeg", new Vector3(sx * 1.25f, (ScreenY - 0.49f) * 0.5f, ScreenZ + 0.04f), new Vector3(0.08f, ScreenY - 0.49f, 0.08f), dark);
            // Big, bold text: the screen is a few metres away
            scoreText = VisualKit.Text(screen, "", new Vector3(0, 0.22f, -0.01f), 0.14f, Palette.White, 0.9f, true, a);
            infoText = VisualKit.Text(screen, "", new Vector3(0, -0.27f, -0.01f), 0.07f, Palette.White, 2.5f, true);
            infoText.rectTransform.sizeDelta = new Vector2(2.5f, 0.36f);
            infoText.enableAutoSizing = true;
            infoText.fontSizeMax = infoText.fontSize;
            infoText.fontSizeMin = infoText.fontSize * 0.6f;
            for (int s = 0; s < 2; s++)
            {
                var sl = slots[s];
                float x = s == 0 ? 0.78f : -0.78f;   // seat 0 stands on the player's right
                Color col = s == 0 ? a : b;
                sl.nameText = VisualKit.Text(screen, "", new Vector3(x, 0.37f, -0.01f), 0.085f, Palette.White, 1.1f, true, col);
                sl.elementText = VisualKit.Text(screen, "", new Vector3(x, 0.27f, -0.01f), 0.048f, Color.Lerp(col, Palette.White, 0.5f), 1.1f, true);
                VisualKit.Box(screen, "HpBack", new Vector3(x, 0.17f, -0.005f), new Vector3(1.0f, 0.07f, 0.01f), kit.Surface(new Color(0.1f, 0.08f, 0.14f), Color.black, Env, 0.3f, Color.white));
                sl.hpFill = VisualKit.Group(screen, "HpFill", new Vector3(x - 0.49f, 0.17f, -0.012f));
                var fill = VisualKit.Box(sl.hpFill, "Fill", new Vector3(0.49f, 0, 0), new Vector3(0.98f, 0.055f, 0.01f), kit.Neon(Palette.Mint, Env, 1.2f));
                sl.hpFillRenderer = fill.GetComponent<MeshRenderer>();
                sl.hpText = VisualKit.Text(screen, "", new Vector3(x, 0.085f, -0.01f), 0.05f, Palette.White, 1.1f, true);
                sl.statusText = VisualKit.Text(screen, "", new Vector3(x, 0.0f, -0.01f), 0.044f, Palette.Lemon, 1.1f, true);
                sl.hpFill.gameObject.SetActive(false);
            }
        }

        // ---------------------------------------------------------------- round flow

        protected override void OnEnter()
        {
            base.OnEnter();
            if (!hookedData && ArcadeSession.Instance != null) { ArcadeSession.Instance.DataReceived += OnLinkData; hookedData = true; }
        }

        void OnDestroy()
        {
            if (hookedData && ArcadeSession.Instance != null) ArcadeSession.Instance.DataReceived -= OnLinkData;
        }

        protected override void CountdownTick(float t01) => SendStatus(false);

        protected override void OnRoundStart()
        {
            StopAllCoroutines();
            round = (round + 1) & 0xFF;
            rivalIsCpu = !Versus;
            isHost = ArcadeSession.Instance != null && ArcadeSession.Instance.IsHost;
            // Both standing at the same START? The host takes seat 0's console
            mySeat = Seat;
            if (!rivalIsCpu && friendSeat == Seat) mySeat = isHost ? 0 : 1;
            mySide = rivalIsCpu || isHost ? 0 : 1;
            sideSeat[mySide] = mySeat;
            sideSeat[1 - mySide] = RivalSeat;
            if (rivalIsCpu || isHost) { seed = UnityEngine.Random.Range(1, int.MaxValue); haveFriendSeed = true; }
            else haveFriendSeed = false;
            friendHasMine = friendHasMyModel = false;
            friendPicks.Clear();
            fighters = null;
            turn = 0;
            myPick = cpuPick = winnerSide = -1;
            score = 0;
            attractA.gameObject.SetActive(false);
            attractB.gameObject.SetActive(false);
            foreach (var sl in slots) ResetPose(sl);
            ClearRival();
            if (Mine.sheet != null) EnterStage(Stage.Choose);
            else BeginBuild();
            if (rivalIsCpu) StartCpuForge();
            ShowRivalConsole();
            ShowScreenIdle();
        }

        void ClearRival()
        {
            var r = Rival;
            if (rivalIsCpu) { DropModel(r); r.modelUrl = null; r.modelFailed = false; rivalJson = ""; }
            r.sheet = null; // a friend's boss is sent again each round (rematch or new)
            HideBody(r);
            HideBody(Mine);
        }

        void EnterStage(Stage s)
        {
            stage = s;
            stageTime = 0f;
            var c = consoles[mySeat];
            switch (s)
            {
                case Stage.Choose:
                    SetHeader(c, "YOUR BOSS IS BACK", $"Keep <color=#{Hex(Mine.sheet.Tint)}>{Mine.sheet.name}</color>?");
                    c.status.text = "";
                    SetOptions(c, new[] { "REMATCH\n(keep my boss)", "FORGE A NEW BOSS", null, null }, Palette.Mint);
                    ShowExtras(c, false);
                    break;
                case Stage.Build:
                    ShowExtras(c, true);
                    break;
                case Stage.Forge:
                    SetHeader(c, "THE FORGE", "Forging your boss…");
                    SetOptions(c, new string[4], Palette.Cyan);
                    ShowExtras(c, false);
                    break;
                case Stage.Wait:
                    ShowCard(c, Mine.sheet, rivalIsCpu ? "Waiting for the CPU to finish…" : "Waiting for your rival to finish…");
                    break;
                case Stage.Pick:
                    myPick = -1;
                    cpuPick = -1;
                    cpuPickAt = UnityEngine.Random.Range(1.5f, 4f);
                    ShowMoves(c);
                    break;
            }
        }

        // ---------------------------------------------------------------- forging (questions)

        void BeginBuild()
        {
            answers = new string[5];
            question = 0;
            DropModel(Mine);
            Mine.sheet = null;
            Mine.modelUrl = null;
            Mine.modelFailed = false;
            modelAskedAt = -1f;
            modelState = "";
            EnterStage(Stage.Build);
            LoadOptions(null);
        }

        async void LoadOptions(string[] avoid)
        {
            int token = ++optionsToken;
            optionsReady = false;
            var c = consoles[mySeat];
            SetHeader(c, $"QUESTION {question + 1} OF 5  ·  {BossBrain.Short[question]}", BossBrain.Questions[question]);
            SetOptions(c, new[] { "…", "…", "…", "…" }, new Color(0.35f, 0.3f, 0.5f));
            c.status.text = "";
            string[] got = null;
            if (VelChat.Available)
            {
                try
                {
                    var ask = BossBrain.AskOptions(question, answers, avoid);
                    if (await Task.WhenAny(ask, Task.Delay(9000)) == ask) got = await ask;
                    else VelChat.MarkDown(30f); // too slow: the offline ideas for a while
                }
                catch (Exception e) { Debug.Log("[BossForge] options from the offline list: " + e.Message); }
            }
            if (this == null || token != optionsToken || stage != Stage.Build) return;
            options = got ?? BossBrain.OfflineOptions(question, new System.Random(), avoid);
            BossBrain.Remember(options);
            optionsReady = true;
            SetOptions(c, options, Palette.Cyan);
        }

        void OnOption(int seat, int i)
        {
            if (seat != mySeat || !playing) return;
            if (stage == Stage.Choose)
            {
                Play(selectClip);
                if (i == 0) { EnterStage(Stage.Wait); friendHasMine = false; }
                else if (i == 1) BeginBuild();
                return;
            }
            if (stage == Stage.Pick) { PickMove(i); return; }
            if (stage != Stage.Build || !optionsReady || string.IsNullOrEmpty(options[i])) return;
            Play(selectClip);
            Answer(options[i]);
        }

        void Answer(string a)
        {
            answers[question] = a;
            question++;
            if (question == 2) StartModel();   // creature + looks: enough to start sculpting
            if (question < 5) LoadOptions(null);
            else Forge();
        }

        void OnReroll(int seat)
        {
            if (seat != mySeat || !playing || stage != Stage.Build || !optionsReady) return;
            Play(selectClip, 0.4f);
            LoadOptions(options);
        }

        /// <summary>SURPRISE ME: a random pick for this question and every one after it, then forge.</summary>
        void OnSurprise(int seat)
        {
            if (seat != mySeat || !playing || stage != Stage.Build) return;
            Play(selectClip, 0.4f);
            optionsToken++;
            var rng = new System.Random();
            var rest = BossBrain.RandomAnswers(rng);
            for (int q = question; q < 5; q++)
                answers[q] = q == question && optionsReady ? options[rng.Next(4)] : rest[q];
            if (question < 2) { question = 5; StartModel(); }
            question = 5;
            Forge();
        }

        async void Forge()
        {
            EnterStage(Stage.Forge);
            int myRound = round;
            BossSheet sheet = null;
            if (VelChat.Available)
            {
                try
                {
                    var ask = BossBrain.AskSheet(answers);
                    if (await Task.WhenAny(ask, Task.Delay(22000)) == ask) sheet = await ask;
                }
                catch (Exception e) { Debug.Log("[BossForge] offline boss: " + e.Message); }
            }
            if (this == null || myRound != round || stage != Stage.Forge) return;
            Mine.sheet = sheet ?? BossBrain.OfflineSheet(answers);
            if (Mine.sheet.look == null || Mine.sheet.look.Length < 3) Mine.sheet.look = $"{answers[0]}, {answers[1]}";
            Play(revealClip, 0.5f);
            friendHasMine = false;
            EnterStage(Stage.Wait);
        }

        // ---------------------------------------------------------------- 3D models

        async void StartModel()
        {
            var slot = Mine;
            if (!VelChat.Available) { modelState = "stand-in (no AI link)"; slot.modelFailed = true; return; }
            int myRound = round;
            modelAskedAt = Time.time;
            modelState = "sculpting";
            string url = null;
            try { url = await VelChat.MakeModel(BossBrain.ModelDescription(answers), 120f); }
            catch (Exception e) { Debug.Log("[BossForge] no model: " + e.Message); }
            if (this == null || myRound != round) return;
            if (string.IsNullOrEmpty(url)) { modelState = "stand-in (sculptor busy)"; slot.modelFailed = true; return; }
            slot.modelUrl = url;
            friendHasMyModel = false;
            await LoadModel(slot, url);
            modelState = slot.model != null ? "ready" : "stand-in";
        }

        async Task LoadModel(Slot slot, string url)
        {
            if (slot.modelLoading || slot.model != null) return;
            slot.modelLoading = true;
            BossModel.Loaded loaded = null;
            try
            {
                var bytes = await VelChat.Download(url);
                if (this != null) loaded = await BossModel.FromGlb(bytes, kit, slot.body, Env, BossSize);
            }
            catch (Exception e) { Debug.Log("[BossForge] model download failed: " + e.Message); }
            slot.modelLoading = false;
            if (this == null) { loaded?.Dispose(); return; }
            if (loaded == null || slot.modelUrl != url) { loaded?.Dispose(); slot.modelFailed = loaded == null; return; }
            slot.model = loaded;
            bool onStage = slot.standIn != null && slot.standIn.activeSelf;
            if (onStage)
            {
                // The real model takes the stand-in's place, with a flash
                VisualKit.DestroySafe(slot.standIn);
                slot.standIn = null;
                Flash(slot, BossRules.ElementColor(slot.sheet != null ? slot.sheet.Element : BossElement.Cosmic));
            }
            else loaded.root.SetActive(stage >= Stage.Reveal && stage != Stage.Done && slot.sheet != null && slot.mover.localRotation == Quaternion.identity);
        }

        void DropModel(Slot s)
        {
            s.model?.Dispose();
            s.model = null;
            if (s.standIn != null) VisualKit.DestroySafe(s.standIn);
            s.standIn = null;
        }

        void HideBody(Slot s)
        {
            if (s.model?.root != null) s.model.root.SetActive(false);
            if (s.standIn != null) s.standIn.SetActive(false);
            if (s.shield != null) s.shield.SetActive(false);
            s.hpFill.gameObject.SetActive(false);
            s.nameText.text = s.elementText.text = s.hpText.text = s.statusText.text = "";
            if (s.plaque != null) s.plaque.gameObject.SetActive(false);
            if (s.aura != null) { Destroy(s.aura.gameObject); s.aura = null; }
        }

        /// <summary>Puts the boss on its pedestal: the AI model if it's here, else the stand-in.</summary>
        void ShowBody(Slot s)
        {
            if (s.model?.root != null) s.model.root.SetActive(true);
            else
            {
                if (s.standIn == null) s.standIn = BossModel.StandIn(kit, s.body, s.sheet, Env, BossSize);
                s.standIn.SetActive(true);
            }
            ShowTraits(s);
        }

        // ---------------------------------------------------------------- the computer's boss

        async void StartCpuForge()
        {
            int myRound = round;
            var rng = new System.Random();
            cpuAnswers = BossBrain.RandomAnswers(rng);
            var r = Rival;
            BossSheet sheet = null;
            Task<string> model = null;
            if (VelChat.Available)
            {
                model = VelChat.MakeModel(BossBrain.ModelDescription(cpuAnswers), 120f);
                try
                {
                    var ask = BossBrain.AskSheet(cpuAnswers);
                    if (await Task.WhenAny(ask, Task.Delay(22000)) == ask) sheet = await ask;
                }
                catch (Exception) { }
            }
            await Task.Delay(UnityEngine.Random.Range(6000, 12000)); // it "thinks" a while
            if (this == null || myRound != round || !rivalIsCpu) return;
            r.sheet = sheet ?? BossBrain.OfflineSheet(cpuAnswers);
            if (model == null) { r.modelFailed = true; return; }
            string url = null;
            try { url = await model; } catch (Exception) { }
            if (this == null || myRound != round || !rivalIsCpu) return;
            if (string.IsNullOrEmpty(url)) { r.modelFailed = true; return; }
            r.modelUrl = url;
            await LoadModel(r, url);
        }

        // ---------------------------------------------------------------- tick

        protected override void OnRoundTick(float dt)
        {
            stageTime += dt;
            SendStatus(false);
            SendSheets();
            var c = consoles[mySeat];

            switch (stage)
            {
                case Stage.Build:
                    // (The answer buttons fill the panel: progress goes on the header line)
                    c.header.text = $"QUESTION {question + 1} OF 5  ·  {BossBrain.Short[question]}" + ModelTag()
                        + (optionsReady ? "" : "  ·  <color=#7FE8FF>Thinking up ideas" + new string('.', 1 + (int)(Time.time * 3f) % 3) + "</color>");
                    break;
                case Stage.Forge:
                    c.status.text = "\n\n<color=#FFE45C><size=130%>Building Boss" + new string('.', 1 + (int)(Time.time * 3f) % 3) + "</size></color>\n" + ModelLine();
                    break;
                case Stage.Wait:
                    if (Mine.sheet != null && RivalReady && (rivalIsCpu || haveFriendSeed)) BeginReveal();
                    else ShowCard(c, Mine.sheet, (rivalIsCpu ? "Waiting for the CPU" : "Waiting for your rival") + new string('.', 1 + (int)(Time.time * 2f) % 3) + "\n" + ModelLine());
                    break;
                case Stage.Pick:
                    PickTick(dt);
                    break;
            }
            ShowRivalConsole();
            AnimateBosses(dt);
            AnimateHp(dt);
        }

        bool RivalReady => Rival.sheet != null;

        string ModelLine()
        {
            if (modelAskedAt < 0f && string.IsNullOrEmpty(modelState)) return "";
            if (modelState == "sculpting") return $"<size=80%><color=#B98CFF>Building Boss… {Mathf.FloorToInt(Time.time - modelAskedAt)}s</color></size>";
            if (modelState == "ready") return "<size=80%><color=#7CFFB2>Boss built ✓</color></size>";
            return $"<size=80%><color=#999999>3D model: {modelState}</color></size>";
        }

        string ModelTag()
        {
            if (modelState == "sculpting") return $"  ·  <color=#B98CFF>Building Boss… {Mathf.FloorToInt(Time.time - modelAskedAt)}s</color>";
            if (modelState == "ready") return "  ·  <color=#7CFFB2>Boss built ✓</color>";
            return "";
        }

        void ShowRivalConsole()
        {
            var c = consoles[RivalSeat];
            foreach (var b in c.options) b.Show(false);
            ShowExtras(c, false);
            c.stamp.gameObject.SetActive(stage < Stage.Reveal);
            string who = rivalIsCpu ? "CPU" : "RIVAL";
            if (stage < Stage.Reveal)
            {
                SetHeader(c, who + "'S CONSOLE", "");
                string progress;
                if (rivalIsCpu) progress = Rival.sheet != null ? "Boss forged!" : $"Forging… {Mathf.Min(5, 1 + (int)(stageTime / 3f))}/5";
                else progress = Rival.sheet != null ? "Boss forged!" : friendStage == (int)Stage.Build ? "Answering questions…" : friendStage == (int)Stage.Forge ? "Forging…" : "…";
                c.status.text = "\n\n\n\n<color=#999999>" + progress + "</color>";
            }
            else if (stage == Stage.Pick)
            {
                bool ready = rivalIsCpu ? cpuPick >= 0 : friendPicks.ContainsKey(turn);
                SetHeader(c, who + "'S CONSOLE", ready ? "<color=#7CFFB2>READY ✓</color>" : "Choosing a move…");
                c.status.text = "";
            }
            else if (stage == Stage.Play) { SetHeader(c, who + "'S CONSOLE", "…"); c.status.text = ""; }
        }

        void ShowConsoleIdle(Console c)
        {
            foreach (var b in c.options) b.Show(false);
            ShowExtras(c, false);
            c.stamp.gameObject.SetActive(false);
            SetHeader(c, "BOSS FORGE", "Press START to forge a boss");
            c.status.text = "\n\n<color=#C9C3E6>Answer five questions in secret.\nTap an idea for each one.\nThen your boss is built and you battle!</color>";
        }

        // ---------------------------------------------------------------- reveal & battle

        void BeginReveal()
        {
            EnterStage(Stage.Reveal);
            var sheets = new BossSheet[2];
            sheets[mySide] = Mine.sheet;
            sheets[1 - mySide] = Rival.sheet;
            fighters = new[] { new Fighter(sheets[0]), new Fighter(sheets[1]) };
            StartCoroutine(Reveal());
        }

        IEnumerator Reveal()
        {
            var c = consoles[mySeat];
            ShowCard(c, Mine.sheet, "<color=#FFE45C>Your boss enters the arena!</color>");
            // A few seconds' grace for a model that's nearly done
            float wait = 0f;
            while (wait < 12f && (Mine.modelLoading || modelState == "sculpting" || Rival.modelLoading || (!rivalIsCpu && friendSculpting)
                                  || (!Rival.modelFailed && Rival.model == null && !string.IsNullOrEmpty(Rival.modelUrl))))
            {
                scoreText.text = "<size=60%>BUILDING BOSS…</size>";
                infoText.text = "The bosses are almost ready…";
                wait += Time.deltaTime;
                yield return null;
            }
            scoreText.text = "VS";
            Play(revealClip, 0.6f);
            for (int side = 0; side < 2; side++)
            {
                var sl = slots[sideSeat[side]];
                ShowBody(sl);
                sl.shown = 1f;
                sl.hpFill.gameObject.SetActive(true);
                UpdateHud(side);
                // Rise out of the pedestal
                for (float t = 0; t < 1f; t += Time.deltaTime / 1.2f)
                {
                    sl.mover.localPosition = new Vector3(0, PedestalH - BossSize * (1f - Smooth(t)), 0);
                    yield return null;
                }
                sl.mover.localPosition = new Vector3(0, PedestalH, 0);
                Burst(sl, BossRules.ElementColor(sl.sheet.Element));
                Play(roarClip, 0.7f);
                infoText.text = $"<b>{sl.sheet.name}</b>, {sl.sheet.title}";
                Say(sl, sl.sheet.intro, 3.2f);
                yield return new WaitForSeconds(2.4f);
            }
            turn = 1;
            scoreText.text = "TURN 1";
            infoText.text = "Pick your move!";
            EnterStage(Stage.Pick);
        }

        void PickTick(float dt)
        {
            var c = consoles[mySeat];
            float left = PickSeconds - stageTime;
            if (myPick < 0)
            {
                c.header.text = $"TURN {turn}  ·  PICK A MOVE  ·  {Mathf.CeilToInt(Mathf.Max(0, left))}";
                if (left <= 0f) PickMove(BossRules.CpuPick(fighters[mySide], fighters[1 - mySide], seed + 31, turn)); // too slow: the AI picks for you
            }
            if (rivalIsCpu && cpuPick < 0 && stageTime > cpuPickAt)
                cpuPick = BossRules.CpuPick(fighters[1 - mySide], fighters[mySide], seed, turn);
            int theirs = rivalIsCpu ? cpuPick : friendPicks.TryGetValue(turn, out var p) ? p : -1;
            if (myPick >= 0 && theirs >= 0)
            {
                int pa = mySide == 0 ? myPick : theirs, pb = mySide == 0 ? theirs : myPick;
                var beats = BossRules.PlayTurn(fighters[0], fighters[1], pa, pb, seed, turn);
                stage = Stage.Play;
                stageTime = 0f;
                SetHeader(c, $"TURN {turn}", "");
                foreach (var b in c.options) b.Show(false);
                StartCoroutine(PlayBeats(beats));
            }
        }

        void PickMove(int i)
        {
            if (stage != Stage.Pick || myPick >= 0 || fighters == null) return;
            var me = fighters[mySide];
            if (i < 0 || i > 3 || me.usesLeft[i] <= 0) return;
            Play(selectClip);
            myPick = i;
            SendStatus(true);
            var c = consoles[mySeat];
            foreach (var b in c.options) b.Show(false);
            ShowExtras(c, false);
            var m = me.sheet.moves[i];
            c.status.text = $"\n\n<size=120%><b>{m.name}</b></size>\n<color=#7CFFB2>Locked in!</color>\n\n" + (rivalIsCpu ? "" : "Waiting for your rival…");
        }

        IEnumerator PlayBeats(List<BattleBeat> beats)
        {
            yield return new WaitForSeconds(0.4f);
            foreach (var bt in beats)
            {
                var actor = slots[sideSeat[bt.actor]];
                var foe = slots[sideSeat[1 - bt.actor]];
                var move = bt.move >= 0 ? actor.sheet.moves[bt.move] : null;
                infoText.text = bt.line;
                switch (bt.kind)
                {
                    case BattleBeat.Kind.Attack:
                    case BattleBeat.Kind.Miss:
                        yield return Attack(actor, foe, move, bt);
                        break;
                    case BattleBeat.Kind.Stunned:
                        Play(missClip, 0.5f);
                        yield return Shake(actor, 0.5f, 0.03f);
                        break;
                    case BattleBeat.Kind.Heal:
                        Play(healClip, 0.6f);
                        Burst(actor, Palette.Mint);
                        Popup(actor, "+" + bt.amount, Palette.Mint);
                        yield return Pulse(actor, 1.08f, 0.6f);
                        break;
                    case BattleBeat.Kind.Shield:
                        Play(shieldClip, 0.6f);
                        ShowShield(actor, true);
                        yield return new WaitForSeconds(0.6f);
                        break;
                    case BattleBeat.Kind.Boost:
                        Play(roarClip, 0.5f);
                        Burst(actor, Palette.Warm);
                        Popup(actor, "ATK UP", Palette.Warm);
                        yield return Pulse(actor, 1.15f, 0.7f);
                        break;
                    case BattleBeat.Kind.Burned:
                        Play(hitClip, 0.4f);
                        Burst(actor, new Color(1f, 0.4f, 0.1f));
                        Popup(actor, "-" + bt.amount, new Color(1f, 0.5f, 0.2f));
                        yield return Shake(actor, 0.4f, 0.02f);
                        break;
                    case BattleBeat.Kind.Faint:
                        Play(faintClip, 0.7f);
                        yield return Faint(actor);
                        break;
                }
                for (int s = 0; s < 2; s++) UpdateHud(s);
                yield return new WaitForSeconds(1.1f);
            }
            for (int s = 0; s < 2; s++) if (fighters[s].shielded == false) ShowShield(slots[sideSeat[s]], false);
            if (fighters[0].Down || fighters[1].Down)
            {
                winnerSide = fighters[0].Down ? 1 : 0;
                yield return Victory();
                yield break;
            }
            turn++;
            scoreText.text = "TURN " + turn;
            EnterStage(Stage.Pick);
        }

        IEnumerator Attack(Slot actor, Slot foe, BossMove move, BattleBeat bt)
        {
            Color col = BossRules.ElementColor(move.Element);
            Vector3 home = actor.mover.localPosition;
            Vector3 toFoe = actor.pedestal.InverseTransformDirection((foe.pedestal.position - actor.pedestal.position).normalized);
            // Lunge
            Play(whooshClip, 0.5f);
            for (float t = 0; t < 1f; t += Time.deltaTime / 0.35f)
            {
                actor.mover.localPosition = home + toFoe * 0.35f * Mathf.Sin(t * Mathf.PI);
                yield return null;
            }
            actor.mover.localPosition = home;
            // The blast flies over (an arc), in the move's element colour
            var from = Chest(actor);
            var to = Chest(foe) + (bt.kind == BattleBeat.Kind.Miss ? Vector3.up * 0.9f + transform.forward * 0.3f : Vector3.zero);
            var orb = VisualKit.Primitive(PrimitiveType.Sphere, transform, "Blast", Local(from), Vector3.one * 0.18f, kit.Neon(col, Env, 2.2f));
            kit.Halo(orb.transform, Vector3.zero, 3.2f, col, Env, 0.9f);
            var trail = orb.AddComponent<TrailRenderer>();
            trail.time = 0.25f;
            trail.widthMultiplier = 0.14f;
            trail.material = kit.Additive(col, VisualKit.GlowShape.Trail, Env, 1.2f);
            float dur = bt.typeMult > 1.5f ? 0.45f : 0.6f;
            for (float t = 0; t < 1f; t += Time.deltaTime / dur)
            {
                orb.transform.position = Vector3.Lerp(from, to, t) + Vector3.up * Mathf.Sin(t * Mathf.PI) * 0.35f;
                orb.transform.localScale = Vector3.one * (0.18f + 0.08f * Mathf.Sin(t * 20f));
                yield return null;
            }
            VisualKit.DestroySafe(orb);
            if (bt.kind == BattleBeat.Kind.Miss)
            {
                Play(missClip, 0.5f);
                Popup(foe, "MISS", Palette.Cream);
                yield return Dodge(foe);
                yield break;
            }
            bool big = bt.typeMult > 1.5f;
            Play(big ? bigHitClip : hitClip, big ? 0.8f : 0.6f);
            Burst(foe, col);
            Popup(foe, "-" + bt.amount + (big ? "!" : ""), big ? Palette.Lemon : Palette.White);
            if (foe.shield != null && foe.shield.activeSelf) ShowShield(foe, false);
            yield return Shake(foe, big ? 0.6f : 0.4f, big ? 0.06f : 0.035f);
        }

        IEnumerator Victory()
        {
            var win = slots[sideSeat[winnerSide]];
            bool iWon = winnerSide == mySide;
            score = iWon ? 1 : 0;
            friendScore = iWon ? 0 : 1;
            scoreText.text = iWon ? "<color=#FFE45C>YOU WIN!</color>" : rivalIsCpu ? "CPU WINS" : "RIVAL WINS";
            infoText.text = $"<b>{win.sheet.name}</b> is the champion!";
            Play(roarClip, 0.9f);
            Burst(win, BossRules.ElementColor(win.sheet.Element));
            Say(win, Pick(new[] { "VICTORY IS MINE!", "Too easy!", "Who's next?!", "Bow before me!", "That's how it's done!" }, win.sheet.name + turn), 3f);
            yield return Pulse(win, 1.2f, 1.2f);
            Play(revealClip, 0.6f);
            yield return new WaitForSeconds(1.2f);
            stage = Stage.Done;
            var c = consoles[mySeat];
            SetHeader(c, iWon ? "VICTORY!" : "DEFEAT", "");
            c.status.text = $"\n\n<b>{win.sheet.name}</b> wins!\n\nPress START for a rematch\n(keep your boss or forge a new one)";
            GameOver();
        }

        protected override string FinalText => winnerSide < 0 ? "OVER" : winnerSide == mySide ? "<color=#FFE45C>YOU WIN!</color>" : rivalIsCpu ? "CPU WINS" : "RIVAL WINS";
        protected override string OverLine(bool best) => winnerSide < 0 ? "" : $"<b>{slots[sideSeat[winnerSide]].sheet.name}</b> is the champion!";
        protected override void ShowScore() { }

        protected override void OnRoundStop()
        {
            StopAllCoroutines();
            optionsToken++;
            foreach (var sl in slots) ResetPose(sl);
            if (stage != Stage.Done)
            {
                // Left mid-round: an unfinished boss is thrown away (a finished one is kept for a rematch)
                stage = Stage.Done;
            }
        }

        protected override void ShowAttract()
        {
            base.ShowAttract();
            if (scoreText == null) return;
            scoreText.text = "BOSS FORGE";
            infoText.text = "Build a boss with the AI, in secret. Then battle!";
            foreach (var sl in slots) { HideBody(sl); ResetPose(sl); }
            if (attractA != null) { attractA.gameObject.SetActive(true); attractB.gameObject.SetActive(true); }
            foreach (var c in consoles) if (c != null) ShowConsoleIdle(c);
        }

        protected override void AttractTick(float dt)
        {
            float t = Time.time;
            if (attractA != null) attractA.localPosition = new Vector3(0, 0.03f * Mathf.Sin(t * 1.7f), 0);
            if (attractB != null) attractB.localPosition = new Vector3(0, 0.03f * Mathf.Sin(t * 1.7f + 2f), 0);
        }

        protected override void OnFriendLeft()
        {
            if (!playing) return;
            // Your rival left: the computer takes over their boss (or builds one, if theirs wasn't done)
            rivalIsCpu = true;
            haveFriendSeed = true;
            if (Rival.sheet == null) StartCpuForge();
            else if (stage == Stage.Pick) cpuPickAt = stageTime + 1.5f;
            infoText.text = "Your rival left: the CPU takes over!";
        }

        // ---------------------------------------------------------------- the link

        void SendStatus(bool force)
        {
            if (!Versus || (!force && Time.unscaledTime < nextStatus)) return;
            nextStatus = Time.unscaledTime + 0.25f;
            using var ms = new MemoryStream(24);
            using var w = new BinaryWriter(ms);
            w.Write(MsgStatus);
            w.Write((byte)round);
            w.Write((byte)stage);
            w.Write((byte)Seat);
            byte flags = 0;
            if (modelState == "sculpting") flags |= 4;
            w.Write(flags);
            w.Write(rivalIsCpu ? (ushort)0 : Hash(rivalJson));
            w.Write(rivalIsCpu ? (ushort)0 : Hash(Rival.modelUrl));
            w.Write((ushort)turn);
            w.Write((sbyte)(stage == Stage.Pick || stage == Stage.Play ? myPick : -1));
            ArcadeSession.Instance.SendData(Channel, ms.ToArray());
        }

        void SendSheets()
        {
            if (!Versus || !playing) return;
            if (Mine.sheet != null && !friendHasMine && Time.unscaledTime >= nextSheet && stage >= Stage.Wait)
            {
                nextSheet = Time.unscaledTime + 0.6f;
                using var ms = new MemoryStream(1024);
                using var w = new BinaryWriter(ms);
                w.Write(MsgSheet);
                w.Write((byte)round);
                w.Write(isHost ? seed : 0);
                myJson = JsonUtility.ToJson(Mine.sheet);
                w.Write(Encoding.UTF8.GetBytes(myJson));
                ArcadeSession.Instance.SendData(Channel, ms.ToArray());
            }
            if (!string.IsNullOrEmpty(Mine.modelUrl) && !friendHasMyModel && Time.unscaledTime >= nextModel && stage >= Stage.Wait)
            {
                nextModel = Time.unscaledTime + 0.8f;
                using var ms = new MemoryStream(256);
                using var w = new BinaryWriter(ms);
                w.Write(MsgModel);
                w.Write((byte)round);
                w.Write(Encoding.UTF8.GetBytes(Mine.modelUrl));
                ArcadeSession.Instance.SendData(Channel, ms.ToArray());
            }
        }

        void OnLinkData(byte channel, byte[] data)
        {
            if (this == null || channel != Channel || data.Length < 2 || ctx == null) return;
            byte kind = data[0];
            if (kind != MsgStatus && kind != MsgSheet && kind != MsgModel) return;
            int theirRound = data[1];
            if (theirRound != friendRound)
            {
                if (friendRound >= 0 && (sbyte)(theirRound - friendRound) < 0) return; // an old round's packet
                friendRound = theirRound;
                // Their new round: forget their old picks (and their boss, unless it's a rematch: it's re-sent)
                friendPicks.Clear();
                if (!rivalIsCpu && playing && stage < Stage.Reveal) { Rival.sheet = null; }
            }
            if (rivalIsCpu || !playing) { if (kind == MsgStatus && data.Length >= 4) friendSeat = data[3]; return; }
            try
            {
                using var r = new BinaryReader(new MemoryStream(data, 2, data.Length - 2));
                switch (kind)
                {
                    case MsgStatus:
                        friendStage = r.ReadByte();
                        friendSeat = r.ReadByte();
                        byte flags = r.ReadByte();
                        friendSculpting = (flags & 4) != 0;
                        ushort hasSheet = r.ReadUInt16(), hasModel = r.ReadUInt16();
                        friendHasMine = Mine.sheet != null && hasSheet == Hash(myJson);
                        friendHasMyModel = !string.IsNullOrEmpty(Mine.modelUrl) && hasModel == Hash(Mine.modelUrl);
                        friendTurn = r.ReadUInt16();
                        friendPickNow = r.ReadSByte();
                        if (friendPickNow >= 0 && friendTurn > 0 && !friendPicks.ContainsKey(friendTurn)) friendPicks[friendTurn] = friendPickNow;
                        break;
                    case MsgSheet:
                    {
                        int theirSeed = r.ReadInt32();
                        var json = Encoding.UTF8.GetString(data, 6, data.Length - 6);
                        if (!isHost) { seed = theirSeed; haveFriendSeed = true; }
                        if (Rival.sheet == null && stage < Stage.Reveal)
                        {
                            var sheet = JsonUtility.FromJson<BossSheet>(json);
                            if (sheet == null) break;
                            // A different boss than last time: an old round's model isn't its body
                            if (json != rivalJson && rivalModelRound != friendRound) { DropModelOnly(Rival); Rival.modelUrl = null; }
                            rivalJson = json;
                            Rival.sheet = BossRules.Normalize(sheet);
                            if (Rival.modelUrl != null && Rival.model == null && !Rival.modelLoading) _ = LoadModel(Rival, Rival.modelUrl);
                        }
                        break;
                    }
                    case MsgModel:
                    {
                        var url = Encoding.UTF8.GetString(data, 2, data.Length - 2);
                        rivalModelRound = friendRound;
                        if (Rival.modelUrl != url)
                        {
                            DropModelOnly(Rival);
                            Rival.modelUrl = url;
                            Rival.modelFailed = false;
                            _ = LoadModel(Rival, url);
                        }
                        break;
                    }
                }
            }
            catch (EndOfStreamException) { }
            catch (Exception e) { Debug.LogWarning("[BossForge] bad packet: " + e.Message); }
        }

        void DropModelOnly(Slot s)
        {
            s.model?.Dispose();
            s.model = null;
        }

        // ---------------------------------------------------------------- console helpers

        static string Hex(Color c) => ColorUtility.ToHtmlStringRGB(c);

        static void SetHeader(Console c, string header, string question)
        {
            c.header.text = header;
            c.question.text = question;
        }

        void SetOptions(Console c, string[] labels, Color col)
        {
            c.status.text = "";
            for (int i = 0; i < 4; i++)
            {
                bool on = labels != null && i < labels.Length && labels[i] != null;
                c.options[i].Show(on);
                if (!on) continue;
                c.optionText[i].text = labels[i];
                c.optionPill[i].sharedMaterial = kit.Neon(col, Env, 0.9f);
            }
        }

        static void ShowExtras(Console c, bool on)
        {
            c.reroll.Show(on);
            c.surprise.Show(on);
        }

        void ShowCard(Console c, BossSheet s, string footer)
        {
            foreach (var b in c.options) b.Show(false);
            ShowExtras(c, false);
            if (s == null) { c.status.text = footer; return; }
            var el = s.Element;
            SetHeader(c, $"YOUR BOSS  ·  <color=#{Hex(BossRules.ElementColor(el))}>{BossRules.ElementIcon(el)}</color>", $"<color=#{Hex(s.Tint)}>{s.name}</color>");
            var sb = new StringBuilder();
            sb.Append($"<i>{s.title}</i>\n");
            sb.Append($"<size=85%>HP {s.MaxHp}   ATK {s.atk}   DEF {s.def}   SPD {s.spd}</size>\n");
            foreach (var m in s.moves)
                sb.Append($"<size=80%><color=#{Hex(BossRules.ElementColor(m.Element))}>■</color> {m.name}  <color=#999999>{MoveInfo(m)}</color></size>\n");
            sb.Append("\n").Append(footer);
            c.status.text = sb.ToString();
        }

        static string MoveInfo(BossMove m) => m.Support ? m.Effect.ToString().ToUpperInvariant() + $" ×{BossRules.SupportUses}"
            : $"{m.power} PWR · {m.accuracy}%" + (m.Effect != MoveEffect.None ? " · " + m.Effect.ToString().ToUpperInvariant() : "");

        void ShowMoves(Console c)
        {
            var me = fighters[mySide];
            var foe = fighters[1 - mySide];
            SetHeader(c, $"TURN {turn}  ·  PICK A MOVE", $"vs <color=#{Hex(BossRules.ElementColor(foe.sheet.Element))}>{foe.sheet.name}</color> ({BossRules.ElementIcon(foe.sheet.Element)})");
            c.status.text = "";
            ShowExtras(c, false);
            for (int i = 0; i < 4; i++)
            {
                var m = me.sheet.moves[i];
                bool usable = me.usesLeft[i] > 0;
                c.options[i].Show(usable);
                if (!usable) continue;
                float tm = m.Support ? 1f : BossRules.TypeMultiplier(m.Element, foe.sheet.Element);
                string hint = tm > 1.5f ? "  <color=#B00040>SUPER!</color>" : tm < 0.75f ? "  <color=#444466>weak</color>" : "";
                string uses = m.Support ? $" ({me.usesLeft[i]} left)" : "";
                c.optionText[i].text = $"<b>{m.name}</b>{hint}\n<size=75%>{BossRules.ElementIcon(m.Element)} · {MoveInfo(m)}{uses}</size>";
                c.optionPill[i].sharedMaterial = kit.Neon(BossRules.ElementColor(m.Element), Env, 0.9f);
            }
        }

        void ShowScreenIdle()
        {
            scoreText.text = "FORGE!";
            infoText.text = rivalIsCpu ? "Build your boss at your console. The CPU is building one too…" : "Build your boss in secret. No peeking at your rival's console!";
        }

        void UpdateHud(int side)
        {
            var sl = slots[sideSeat[side]];
            var f = fighters[side];
            var el = f.sheet.Element;
            sl.nameText.text = $"<color=#{Hex(f.sheet.Tint)}>{f.sheet.name}</color>";
            sl.elementText.text = $"{BossRules.ElementIcon(el)}  ·  {(side == mySide ? "YOU" : rivalIsCpu ? "CPU" : "RIVAL")}";
            sl.elementText.color = BossRules.ElementColor(el);
            sl.hpText.text = $"{f.hp} / {f.sheet.MaxHp}";
            var st = new List<string>();
            if (f.burnTurns > 0) st.Add("<color=#FF7A30>BURNING</color>");
            if (f.stunned) st.Add("<color=#FFE45C>STUNNED</color>");
            if (f.shielded) st.Add("<color=#7FE8FF>SHIELD</color>");
            if (f.boosts > 0) st.Add($"<color=#FF9A40>ATK +{f.boosts}</color>");
            sl.statusText.text = string.Join("  ", st);
        }

        void AnimateHp(float dt)
        {
            if (fighters == null) return;
            for (int side = 0; side < 2; side++)
            {
                var sl = slots[sideSeat[side]];
                float target = Mathf.Clamp01(fighters[side].hp / (float)fighters[side].sheet.MaxHp);
                sl.shown = Mathf.MoveTowards(sl.shown, target, dt * 0.6f);
                sl.hpFill.localScale = new Vector3(Mathf.Max(0.001f, sl.shown), 1, 1);
                Color c = sl.shown > 0.5f ? Palette.Mint : sl.shown > 0.2f ? Palette.Lemon : new Color(1f, 0.25f, 0.3f);
                sl.hpFillRenderer.sharedMaterial = kit.Neon(c, Env, 1.2f);
            }
        }

        // ---------------------------------------------------------------- arena effects

        void AnimateBosses(float dt)
        {
            float t = Time.time;
            for (int s = 0; s < 2; s++)
            {
                var sl = slots[s];
                // Breathing, in its own personality's way
                float ph = t + s * 2f;
                Vector3 pos = new Vector3(0, 0.025f * Mathf.Sin(ph * 1.8f), 0);
                Quaternion rot = Quaternion.identity;
                float swell = 0.015f * Mathf.Sin(ph * 1.8f + 0.5f);
                bool alive = stage >= Stage.Reveal && sl.sheet != null;
                switch (alive ? sl.mood : 0)
                {
                    case 1: // hyper: can't keep still, bouncing and wiggling
                        pos = new Vector3(0, 0.07f * Mathf.Abs(Mathf.Sin(ph * 6.5f)), 0);
                        rot = Quaternion.Euler(0, 10f * Mathf.Sin(ph * 9f), 6f * Mathf.Sin(ph * 6.5f));
                        break;
                    case 2: // grumpy / sleepy: slumped forward, slow heavy breaths
                        pos = new Vector3(0, 0.012f * Mathf.Sin(ph * 0.8f), 0);
                        rot = Quaternion.Euler(10f + 3f * Mathf.Sin(ph * 0.8f), 0, 4f * Mathf.Sin(ph * 0.4f));
                        swell = 0.03f * Mathf.Sin(ph * 0.8f);
                        break;
                    case 3: // show-off: turning to show its best side, puffed up
                        rot = Quaternion.Euler(-4f, 28f * Mathf.Sin(ph * 0.7f), 0);
                        swell = 0.04f + 0.02f * Mathf.Sin(ph * 1.4f);
                        break;
                    case 4: // sneaky: slinking side to side, low
                        pos = new Vector3(0.08f * Mathf.Sin(ph * 1.3f), -0.02f, 0);
                        rot = Quaternion.Euler(6f, 15f * Mathf.Sin(ph * 1.3f + 1f), -5f * Mathf.Sin(ph * 1.3f));
                        break;
                    case 5: // fierce: leaning in, stomping
                        float stomp = Mathf.Pow(Mathf.Abs(Mathf.Sin(ph * 2.2f)), 8f);
                        pos = new Vector3(0, -0.03f * stomp, 0);
                        rot = Quaternion.Euler(8f, 0, 3f * Mathf.Sin(ph * 1.1f));
                        swell = 0.03f * stomp;
                        break;
                }
                sl.body.localPosition = pos;
                sl.body.localRotation = rot;
                sl.body.localScale = new Vector3(1f, 1f + swell, 1f) * bodyPulse[s];
                if (sl.shield != null && sl.shield.activeSelf) sl.shield.transform.Rotate(0, dt * 40f, 0, Space.Self);
            }
        }

        readonly float[] bodyPulse = { 1f, 1f };

        void ResetPose(Slot sl)
        {
            sl.mover.localPosition = new Vector3(0, PedestalH, 0);
            sl.mover.localRotation = Quaternion.identity;
            int s = Array.IndexOf(slots, sl);
            if (s >= 0) bodyPulse[s] = 1f;
            if (sl.shield != null) sl.shield.SetActive(false);
        }

        Vector3 Chest(Slot s) => s.mover.position + Vector3.up * BossSize * 0.55f * transform.lossyScale.y;

        IEnumerator Shake(Slot s, float seconds, float amount)
        {
            Vector3 home = new Vector3(0, PedestalH, 0);
            for (float t = 0; t < seconds; t += Time.deltaTime)
            {
                s.mover.localPosition = home + new Vector3(UnityEngine.Random.Range(-1f, 1f), 0, UnityEngine.Random.Range(-1f, 1f)) * amount * (1f - t / seconds);
                yield return null;
            }
            s.mover.localPosition = home;
        }

        IEnumerator Dodge(Slot s)
        {
            Vector3 home = new Vector3(0, PedestalH, 0);
            for (float t = 0; t < 1f; t += Time.deltaTime / 0.4f)
            {
                s.mover.localPosition = home + Vector3.right * 0.25f * Mathf.Sin(t * Mathf.PI);
                yield return null;
            }
            s.mover.localPosition = home;
        }

        IEnumerator Pulse(Slot s, float peak, float seconds)
        {
            int i = Array.IndexOf(slots, s);
            for (float t = 0; t < 1f; t += Time.deltaTime / seconds)
            {
                bodyPulse[i] = 1f + (peak - 1f) * Mathf.Sin(t * Mathf.PI);
                yield return null;
            }
            bodyPulse[i] = 1f;
        }

        /// <summary>
        /// The K.O.: it staggers as sparks burst off it, swells up with one last roar, then blows apart in a
        /// shockwave, spinning over and sinking into its pedestal in a final flash.
        /// </summary>
        IEnumerator Faint(Slot s)
        {
            int i = Array.IndexOf(slots, s);
            Color col = s.sheet != null ? BossRules.ElementColor(s.sheet.Element) : Palette.Warm;
            string name = s.sheet != null ? s.sheet.name : "THE BOSS";
            scoreText.text = "<color=#FF5A6E>K.O.!</color>";
            infoText.text = $"<b>{name}</b> is going down!";
            Say(s, Pick(new[] { "NOOOOO!", "This… can't be…", "I'll be back!", "Impossible!", "Not like this!" }, name), 2.2f);
            // 1. stagger, sparks bursting off it
            for (int k = 0; k < 5; k++)
            {
                Burst(s, k % 2 == 0 ? Palette.White : col);
                Play(hitClip, 0.45f);
                yield return Shake(s, 0.22f, 0.08f + k * 0.012f);
            }
            // 2. one last roar, swelling up
            Play(roarClip, 0.9f);
            yield return Pulse(s, 1.35f, 0.7f);
            // 3. it blows: bursts, a shockwave across the arena, and it spins over and sinks away
            Play(bigHitClip, 1f);
            for (int k = 0; k < 3; k++) Burst(s, k == 1 ? Palette.Warm : col);
            StartCoroutine(Shockwave(s, col));
            for (float t = 0; t < 1f; t += Time.deltaTime / 1.8f)
            {
                float e = Smooth(t);
                s.mover.localRotation = Quaternion.Euler(-85f * e, 300f * e, 0);
                s.mover.localPosition = new Vector3(0, PedestalH + 0.3f * Mathf.Sin(t * Mathf.PI) - BossSize * 0.8f * t * t, 0);
                bodyPulse[i] = Mathf.Lerp(1.35f, 0.15f, t * t);
                if (UnityEngine.Random.value < 0.15f) Burst(s, col);
                yield return null;
            }
            Play(faintClip, 0.9f);
            Burst(s, Palette.Cream);
            infoText.text = $"<b>{name}</b> is defeated!";
            HideBody(s);
            bodyPulse[i] = 1f;
            s.hpFill.gameObject.SetActive(true);
            s.mover.localRotation = Quaternion.identity;
            s.mover.localPosition = new Vector3(0, PedestalH, 0);
        }

        static string Pick(string[] lines, string seed) => lines[Mathf.Abs((seed ?? "").GetHashCode()) % lines.Length];

        /// <summary>A ring of the boss's colour racing out across the arena floor.</summary>
        IEnumerator Shockwave(Slot s, Color col)
        {
            var ring = kit.Ring(transform, "Shockwave", Local(s.pedestal.position) + Vector3.up * 0.05f, 0.3f, col, Env, 0.03f).transform;
            for (float t = 0; t < 1f; t += Time.deltaTime / 0.9f)
            {
                if (ring == null) yield break;
                ring.localScale = Vector3.one * (1f + 9f * Smooth(t));
                yield return null;
            }
            if (ring != null) Destroy(ring.gameObject);
        }

        // ---------------------------------------------------------------- what it is: power, personality, weakness

        /// <summary>A name plate standing in front of a pedestal, tilted up toward you.</summary>
        void BuildPlaque(Transform root, Slot sl, float x, Color col, Material dark)
        {
            // Toward the middle, so your own console doesn't hide your boss's plate
            x = Mathf.Sign(x) * 0.46f;
            sl.plaque = VisualKit.Group(root, "Plaque", new Vector3(x, 0.36f, PedestalZ + 0.78f), Quaternion.Euler(38f, 180f, 0));
            VisualKit.Box(sl.plaque, "Board", new Vector3(0, 0, 0.012f), new Vector3(0.86f, 0.4f, 0.02f), dark);
            kit.NeonFrame(sl.plaque, Vector3.zero, 0.86f, 0.4f, col, Env, 0.007f);
            VisualKit.Box(root, "PlaqueLeg", new Vector3(x, 0.09f, PedestalZ + 0.84f), new Vector3(0.05f, 0.18f, 0.05f), dark);
            sl.plaqueText = VisualKit.Text(sl.plaque, "", new Vector3(0, 0, -0.004f), 0.05f, Palette.White, 0.8f, true);
            sl.plaqueText.rectTransform.sizeDelta = new Vector2(0.8f, 0.37f);
            sl.plaqueText.enableAutoSizing = true;
            sl.plaqueText.fontSizeMax = sl.plaqueText.fontSize;
            sl.plaqueText.fontSizeMin = sl.plaqueText.fontSize * 0.45f;
            sl.plaque.gameObject.SetActive(false);
        }

        /// <summary>Shows what the boss IS: its name plate, a power aura in its element's colour, and how it moves.</summary>
        void ShowTraits(Slot s)
        {
            var sh = s.sheet;
            if (sh == null) return;
            Color col = BossRules.ElementColor(sh.Element);
            string hex = ColorUtility.ToHtmlStringRGB(Color.Lerp(col, Color.white, 0.35f));
            if (s.plaqueText != null)
            {
                string Line(string label, string v) => string.IsNullOrEmpty(v) ? "" : $"\n<size=70%><color=#FFE45C>{label}</color></size>  {v}";
                s.plaqueText.text = $"<size=125%><color=#{hex}>{sh.name}</color></size>  <size=70%>{sh.element.ToUpperInvariant()}</size>"
                    + Line("POWER", sh.power) + Line("PERSONALITY", sh.personality) + Line("WEAKNESS", sh.weakness);
                s.plaque.gameObject.SetActive(true);
            }
            if (s.aura == null)
            {
                s.aura = kit.Sparkles(s.mover, new Vector3(0, BossSize * 0.5f, 0), new Vector3(BossSize * 0.7f, BossSize, BossSize * 0.7f), col, Color.white, Env, 70);
                var m = s.aura.main;
                m.startSize = new ParticleSystem.MinMaxCurve(0.02f, 0.06f);
                m.startSpeed = new ParticleSystem.MinMaxCurve(0.05f, 0.25f);
            }
            s.mood = MoodOf(sh.personality);
        }

        /// <summary>Its personality as a way of moving: 0 calm, 1 hyper, 2 grumpy/sleepy, 3 show-off, 4 sneaky, 5 fierce.</summary>
        static int MoodOf(string p)
        {
            p = (p ?? "").ToLowerInvariant();
            bool Has(params string[] w) { foreach (var x in w) if (p.Contains(x)) return true; return false; }
            if (Has("hyper", "giggl", "chaotic", "unpredictable", "friend", "hungry", "excit", "silly", "playful")) return 1;
            if (Has("grump", "nap", "sleep", "lazy", "shy", "sore", "tired", "bored")) return 2;
            if (Has("dramatic", "show", "pop star", "overconfident", "monologue", "gentleman", "fancy", "vain", "diva")) return 3;
            if (Has("sneak", "prank", "trick", "mysterious", "wise", "sly", "pirate")) return 4;
            if (Has("brave", "warrior", "competitive", "honor", "angry", "fierce", "gamer", "rage")) return 5;
            return 0;
        }

        /// <summary>A speech bubble over the boss's head for a few seconds (its battle cry, its last words).</summary>
        void Say(Slot s, string text, float seconds)
        {
            if (string.IsNullOrEmpty(text)) return;
            var at = Local(s.mover.position) + new Vector3(0, BossSize + 0.35f, 0.1f);
            var g = VisualKit.Group(transform, "Speech", at, Quaternion.Euler(0, 180f, 0));
            VisualKit.Box(g, "Bubble", new Vector3(0, 0, 0.01f), new Vector3(1.1f, 0.26f, 0.01f), kit.Surface(Palette.White, Color.black, Env, 0.3f, Palette.White));
            var t = VisualKit.Text(g, "\u201C" + text + "\u201D", Vector3.zero, 0.06f, Palette.Deep, 1.02f, true);
            t.rectTransform.sizeDelta = new Vector2(1.02f, 0.24f);
            t.enableAutoSizing = true;
            t.fontSizeMax = t.fontSize;
            t.fontSizeMin = t.fontSize * 0.5f;
            Destroy(g.gameObject, seconds);
        }

        void ShowShield(Slot s, bool on)
        {
            if (on && s.shield == null)
            {
                s.shield = VisualKit.Primitive(PrimitiveType.Sphere, s.mover, "Shield", new Vector3(0, BossSize * 0.5f, 0), Vector3.one * BossSize * 1.1f,
                    kit.Glass(Palette.WithAlpha(Palette.Cyan, 0.18f), Palette.Cyan, Env, 1.6f));
            }
            if (s.shield != null) s.shield.SetActive(on);
        }

        void Burst(Slot s, Color col)
        {
            var ps = kit.Burst(transform, "BossBurst", col, Color.white);
            ps.transform.position = Chest(s);
            ps.Play();
            Destroy(ps.gameObject, 2.5f);
        }

        void Flash(Slot s, Color col)
        {
            Burst(s, col);
            Play(revealClip, 0.4f);
            if (s.sheet != null) infoText.text = $"<b>{s.sheet.name}</b>'s real form appears!";
        }

        void Popup(Slot s, string text, Color col)
        {
            var t = VisualKit.Text(transform, text, Local(Chest(s)) + new Vector3(0, 0.6f, 0.2f), 0.12f, col, 1f, true, col);
            t.transform.localRotation = Quaternion.Euler(0, 180f, 0);
            Destroy(t.gameObject, 1.3f);
            StartCoroutine(Rise(t));
        }

        IEnumerator Rise(TextMeshPro t)
        {
            Vector3 p = t.transform.localPosition;
            Color c = t.color;
            for (float k = 0; k < 1f; k += Time.deltaTime / 1.2f)
            {
                if (t == null) yield break;
                t.transform.localPosition = p + Vector3.up * 0.4f * k;
                t.color = new Color(c.r, c.g, c.b, 1f - k * k);
                yield return null;
            }
            if (t != null) Destroy(t.gameObject);
        }

        static float Smooth(float t) { t = Mathf.Clamp01(t); return t * t * (3f - 2f * t); }

        // ---------------------------------------------------------------- editor stills

        /// <summary>Editor stills: turn 3 of a battle, moves on your console.</summary>
        public void PreviewPlaying()
        {
            mySeat = 0; mySide = 0; sideSeat[0] = 0; sideSeat[1] = 1; rivalIsCpu = true;
            slots[0].sheet = BossBrain.OfflineSheet(new[] { "A clockwork dragon", "Chrome armor with pink neon stripes", "Shoots laser beams from its eyes", "Has a tiny off switch", "Overconfident show-off" });
            slots[1].sheet = BossBrain.OfflineSheet(new[] { "A swamp hydra", "Vines, leaves and blooming flowers", "Grows giant thorny vines", "Allergic to glitter", "Grumpy, wants a nap" });
            fighters = new[] { new Fighter(slots[0].sheet), new Fighter(slots[1].sheet) };
            fighters[0].hp = fighters[0].sheet.MaxHp * 72 / 100;
            fighters[1].hp = fighters[1].sheet.MaxHp * 38 / 100;
            fighters[1].burnTurns = 2;
            fighters[0].boosts = 1;
            attractA.gameObject.SetActive(false);
            attractB.gameObject.SetActive(false);
            for (int side = 0; side < 2; side++)
            {
                var sl = slots[sideSeat[side]];
                ShowBody(sl);
                sl.hpFill.gameObject.SetActive(true);
                sl.shown = fighters[side].hp / (float)fighters[side].sheet.MaxHp;
                UpdateHud(side);
            }
            AnimateHp(0f);
            turn = 3;
            stage = Stage.Pick;
            ShowMoves(consoles[0]);
            ShowRivalConsole();
            scoreText.text = "TURN 3";
            infoText.text = $"{slots[0].sheet.name} used {slots[0].sheet.moves[1].name}! It's super effective!";
        }

        /// <summary>Editor stills: answering question 2 at your console.</summary>
        public void PreviewBuilding()
        {
            mySeat = 0; rivalIsCpu = true;
            stage = Stage.Build;
            question = 1;
            answers = new[] { "A clockwork magma squid", null, null, null, null };
            options = new[] { "Brass gears dripping molten gold", "Sooty pistons with lava tentacles", "A giant ticking magma toaster", "Steam-powered ink of liquid fire" };
            optionsReady = true;
            var c = consoles[0];
            SetHeader(c, $"QUESTION 2 OF 5  ·  {BossBrain.Short[1]}", BossBrain.Questions[1]);
            SetOptions(c, options, Palette.Cyan);
            ShowExtras(c, true);
            modelAskedAt = Time.time - 7f;
            modelState = "";
            c.status.text = "";
            ShowRivalConsole();
            scoreText.text = "FORGE!";
            infoText.text = "Build your boss at your console. The CPU is building one too…";
        }
    }
}
