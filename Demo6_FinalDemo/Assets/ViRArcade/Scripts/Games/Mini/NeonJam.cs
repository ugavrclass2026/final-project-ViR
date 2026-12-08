using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ViR.Mini
{
    /// <summary>
    /// NEON JAM: a rock show booth laid out like the dance stage. Pick a song, a level and your instrument on the
    /// setlist console, press START, and the console sinks into the stage while your instrument rises up in front
    /// of the big screen. Like Guitar Hero, a glowing note highway runs from your instrument off toward the
    /// screen, one lane per drum pad or key (lined up with them): notes scroll down it toward you, and you hit
    /// the pad or key as its note crosses the hit line at your end.
    ///  • DRUMS: four pads (HI-HAT, SNARE, TOM, CRASH), tilted toward you. Strike the pad as its note hits the line.
    ///  • KEYS: four big glowing keys. Press the key as its note hits the line.
    /// Every song is an original rock track with its own guitar and bass (no drums or keys in it: that's you).
    /// Whatever you hit is what you hear, so a wrong pad or key sounds wrong and a missed note is silence.
    /// Streaks light up the stage: lasers sweep, the crowd cheers, sparks fly. Solo, a robot plays the other
    /// part; with a friend you take one part each and share a BAND SCORE.
    /// </summary>
    public class NeonJam : VersusGame
    {
        // ---------------------------------------------------------------- songs

        class SongDef
        {
            public string title, mood;
            public float bpm;
            public int bars, style;
            public int[][] chords;   // MIDI triads (root, third, fifth), one per bar, repeating
            public Color accent;
            public float Beat => 60f / bpm;
            public float Length => Lead + bars * 4f * Beat + 2.5f;
        }

        static readonly SongDef[] Songs =
        {
            new SongDef { title = "NEON THUNDER", mood = "driving rock", bpm = 138f, bars = 36, style = 0, accent = Palette.Pink,
                chords = new[] { new[] { 40, 43, 47 }, new[] { 36, 40, 43 }, new[] { 43, 47, 50 }, new[] { 38, 42, 45 } } },     // Em C G D
            new SongDef { title = "ARCADE ANTHEM", mood = "stadium stomp", bpm = 112f, bars = 28, style = 1, accent = Palette.Lemon,
                chords = new[] { new[] { 45, 49, 52 }, new[] { 38, 42, 45 }, new[] { 45, 49, 52 }, new[] { 40, 44, 47 } } },     // A D A E
            new SongDef { title = "RIFF RACER", mood = "fast punk", bpm = 172f, bars = 44, style = 2, accent = Palette.Cyan,
                chords = new[] { new[] { 40, 44, 47 }, new[] { 45, 49, 52 }, new[] { 47, 51, 54 }, new[] { 45, 49, 52 } } },     // E A B A
        };
        static readonly string[] Levels = { "EASY", "NORMAL", "HARD" };
        static readonly float[] TravelFor = { 1.8f, 1.45f, 1.15f };

        const float Lead = 2.2f, Window = 0.14f, Great = 0.085f, Perfect = 0.045f;
        const byte EvHit = 1, EvPick = 2;
        static readonly string[] DrumNames = { "HI-HAT", "SNARE", "TOM", "CRASH" };
        static readonly Color[] DrumCols = { Palette.Cyan, Palette.Pink, Palette.Lemon, Palette.Mint };
        static readonly string[] KeyNames = { "LOW", "MID", "HIGH", "TOP" };
        static readonly Color[] KeyCols = { Palette.Purple, Palette.Warm, Palette.Blue, Palette.Pink };
        /// <summary>Lane i sits this far to your LEFT (machine +x is your left; lane 0 is the leftmost on the screen).</summary>
        static float LaneX(int i, int n, float gap) => ((n - 1) * 0.5f - i) * gap;

        // the big screen (its own space: +x your right, +y up, content toward you)
        const float ScrW = 2.0f, ScrH = 1.15f, TopY = 0.27f, HitY = -0.33f, DrumX = -0.45f, KeyX = 0.45f, LaneW = 0.12f;

        class Note { public float time; public int lane, part; public bool done, hit; }

        protected override byte Channel => 11;
        protected override bool TeamGame => true;
        protected override float Duration => Song.Length;
        protected override string HowTo => Part == 0 ? "DRUMS: hit the pad as its note crosses the line" : "KEYS: press the key as its note crosses the line";
        protected override string[] HowToSteps => new[]
        {
            "On the console: pick a SONG, a LEVEL and DRUMS or KEYS, then START.",
            "Notes scroll down the glowing highway toward you, one lane per pad or key.",
            "Hit the pad or key in that lane as its note crosses the hit line.",
            "The colours match: the pink lane is the pink pad.",
            "Wrong pad = wrong sound! Streaks multiply your score (x2, x3, x4).",
        };
        protected override Vector3[] StartPosts => new[] { new Vector3(-1.15f, 0f, 0.6f), new Vector3(1.15f, 0f, 0.6f) };
        protected override bool UsesPlayerCount => true;   // 1 PLAYER (a robot plays the other part) / 2 PLAYER (one part each)
        /// <summary>P1 plays the drums (on your left), P2 the keys (on your right).</summary>
        protected override Vector3[] SeatSpots => new[] { new Vector3(0.62f, 0f, 0.62f), new Vector3(-0.62f, 0f, 0.62f) };
        /// <summary>The START post opens the setlist first (pick a song, level and part, then START on the console).</summary>
        public override bool StartsOnEnter => false;
        protected override float ResetSeconds => 1.6f;

        SongDef Song => Songs[songIdx];
        int songIdx, level = 1, soloPart;
        int Part => Versus ? Seat : soloPart;   // 0 drums, 1 keys
        float Travel => TravelFor[level];

        readonly List<Note> notes = new List<Note>();
        static readonly Dictionary<int, AudioClip> songClips = new Dictionary<int, AudioClip>();

        // instruments
        Transform drumsRoot, keyRoot;
        readonly Transform[] drumPads = new Transform[4], keys = new Transform[4];
        /// <summary>Editor previews: the middle of the drum pads / the keys, in world space.</summary>
        public Vector3 DrumsCentre => (drumPads[0].position + drumPads[1].position + drumPads[2].position + drumPads[3].position) * 0.25f;
        public Vector3 KeysCentre => (keys[0].position + keys[1].position + keys[2].position + keys[3].position) * 0.25f;
        readonly float[] padFlash = new float[4], keyFlash = new float[4], padCool = new float[4], keyCool = new float[4];
        readonly Transform[] sticks = new Transform[2], fingers = new Transform[2];
        readonly Vector3[] tipPrev = new Vector3[2];
        readonly bool[] tipHad = new bool[2];
        float kitY = -1.2f, consoleY = -1.2f;
        bool wantConsole, wantKit = true;
        // screen
        Transform screen, progressBar, meterFill;
        readonly List<Transform>[] gemPool = { new List<Transform>(), new List<Transform>() };
        Material[] drumGemMat, keyGemMat;
        readonly Transform[][] targets = { new Transform[4], new Transform[4] };
        readonly TextMeshPro[] partLabel = new TextMeshPro[2], partScore = new TextMeshPro[2], partCombo = new TextMeshPro[2], partJudge = new TextMeshPro[2];
        readonly float[] judgeT = new float[2];
        TextMeshPro songLine, fireText;
        float rock = 0.5f;
        // show
        readonly List<Transform> laserPivots = new List<Transform>();
        readonly List<Transform> lamps = new List<Transform>();
        ParticleSystem[] pyro;
        float lampFlash;
        int lastCheer;
        // console
        Transform console;
        TextMeshPro consoleInfo;
        readonly List<PokeButton> songButtons = new List<PokeButton>(), levelButtons = new List<PokeButton>(), partButtons = new List<PokeButton>();
        readonly Dictionary<PokeButton, (Material on, Material off)> pillMats = new Dictionary<PokeButton, (Material, Material)>();
        PokeButton startPill;
        // sound
        AudioSource music;
        AudioClip[] drumClips;
        AudioClip menuClick, cheerClip, booClip;
        readonly Dictionary<int, AudioClip> keyCache = new Dictionary<int, AudioClip>();

        float songT;
        int streak, friendCombo;
        bool performing;

        // ---------------------------------------------------------------- build

        protected override void BuildGame(Transform root)
        {
            HideCounter();
            Color a = cfg.primaryColor, b = cfg.secondaryColor;
            var dark = kit.Surface(Palette.Deep, Color.black, Env, 0.5f, b);

            // The score post's two lines move onto the big screen; the post itself goes
            var post = root.Find("ScorePost");
            BuildScreen(root, a, b, dark);
            scoreText.transform.SetParent(screen, false);
            scoreText.transform.SetLocalPositionAndRotation(new Vector3(0, 0.47f, -0.012f), Quaternion.identity);
            scoreText.fontSize *= 0.75f;
            scoreText.textWrappingMode = TextWrappingModes.NoWrap;
            scoreText.rectTransform.sizeDelta = new Vector2(1.6f, 0.12f);
            infoText.transform.SetParent(screen, false);
            infoText.transform.SetLocalPositionAndRotation(new Vector3(0, 0.36f, -0.012f), Quaternion.identity);
            infoText.rectTransform.sizeDelta = new Vector2(1.3f, 0.1f);
            if (post != null) post.gameObject.SetActive(false);
            var mq = root.Find("Marquee");
            if (mq != null) mq.localPosition = new Vector3(0, 2.95f, -1.05f);

            // A low stage under it all, with a front edge light
            VisualKit.Box(root, "Stage", new Vector3(0, 0.03f, -0.35f), new Vector3(2.7f, 0.06f, 1.5f), kit.Surface(new Color(0.08f, 0.03f, 0.14f), Color.black, Env, 0.6f, a));
            kit.NeonTube(root, new Vector3(-1.35f, 0.065f, 0.4f), new Vector3(1.35f, 0.065f, 0.4f), a, Env, 0.01f, halo: false);
            // Amp stacks either side of the screen (the backing band's)
            foreach (float s in new[] { -1f, 1f })
            {
                var amp = VisualKit.Group(root, "Amp", new Vector3(s * 1.22f, 0.06f, -0.95f));
                VisualKit.Box(amp, "Cab", new Vector3(0, 0.42f, 0), new Vector3(0.46f, 0.84f, 0.32f), dark);
                VisualKit.Box(amp, "Grille", new Vector3(0, 0.36f, 0.162f), new Vector3(0.4f, 0.62f, 0.005f), kit.Surface(new Color(0.12f, 0.1f, 0.14f), Color.black, Env, 0.3f, b));
                VisualKit.Box(amp, "Head", new Vector3(0, 0.93f, 0), new Vector3(0.48f, 0.18f, 0.3f), dark);
                kit.NeonTube(amp, new Vector3(-0.2f, 0.93f, 0.155f), new Vector3(0.2f, 0.93f, 0.155f), s < 0 ? a : b, Env, 0.008f, halo: false);
            }
            BuildLights(root, a, b, dark);

            BuildDrums(root, dark);
            BuildKeys(root, dark);
            BuildConsole(root, dark);

            for (int h = 0; h < 2; h++)
            {
                var st = VisualKit.Group(root, "Stick");
                VisualKit.Primitive(PrimitiveType.Cylinder, st, "Shaft", new Vector3(0, 0, 0.17f), new Vector3(0.016f, 0.17f, 0.016f), kit.Surface(new Color(0.9f, 0.8f, 0.6f), Color.black, Env, 0.5f, Color.white), Quaternion.Euler(90, 0, 0));
                VisualKit.Primitive(PrimitiveType.Sphere, st, "Tip", new Vector3(0, 0, 0.34f), Vector3.one * 0.03f, kit.Neon(h == 0 ? a : b, Env, 1.8f));
                st.gameObject.SetActive(false);
                sticks[h] = st;
                var f = VisualKit.Primitive(PrimitiveType.Sphere, root, "Finger", Vector3.zero, Vector3.one * 0.03f, kit.Neon(h == 0 ? a : b, Env, 1.8f)).transform;
                f.gameObject.SetActive(false);
                fingers[h] = f;
            }

            music = root.gameObject.AddComponent<AudioSource>();
            music.playOnAwake = false;
            music.spatialBlend = 0.4f;
            if (Application.isPlaying)
            {
                drumClips = new[]
                {
                    MiniAudio.Make("HiHat", 0.12f, t => 0.25f * (Mathf.PerlinNoise(t * 9000f, 0.1f) - 0.5f) * 2f * Mathf.Exp(-t * 40f)),
                    MiniAudio.Make("Snare", 0.3f, t => (0.36f * (Mathf.PerlinNoise(t * 6000f, 0.6f) - 0.5f) * 2f + 0.22f * Mathf.Sin(2 * Mathf.PI * 190f * t)) * Mathf.Exp(-t * 15f)),
                    MiniAudio.Make("Tom", 0.45f, t => 0.5f * Mathf.Sin(2 * Mathf.PI * (100f + 90f * Mathf.Exp(-t * 15f)) * t) * Mathf.Exp(-t * 7f)),
                    MiniAudio.Make("Crash", 1.4f, t => 0.24f * (Mathf.PerlinNoise(t * 11000f, 2.4f) - 0.5f) * 2f * Mathf.Exp(-t * 2.6f)),
                };
                menuClick = MiniAudio.Tone(84, 0.08f, 30f);
                // A crowd: lots of noisy "voices" swelling and fading, with a whoop on top
                cheerClip = MiniAudio.Make("Cheer", 2.2f, t =>
                {
                    float env = Mathf.Clamp01(t * 4f) * Mathf.Clamp01((2.2f - t) / 1.2f);
                    float n = (Mathf.PerlinNoise(t * 2400f, 0.3f) - 0.5f) + 0.6f * (Mathf.PerlinNoise(t * 900f, 4.1f) - 0.5f);
                    float whoo = 0.08f * Mathf.Sin(2 * Mathf.PI * (520f + 120f * Mathf.Sin(t * 3f)) * t) * Mathf.Clamp01(1.2f - t);
                    return (0.5f * n + whoo) * env;
                });
                booClip = MiniAudio.Make("Aww", 0.9f, t => 0.14f * Mathf.Sin(2 * Mathf.PI * (260f - 90f * t) * t) * Mathf.Exp(-t * 2.5f) * Mathf.Clamp01(t * 12f));
            }
            BuildChart();
            Arrange(attract: true);
            kitY = 0f; consoleY = -1.2f;
            PlaceRisers();
            RefreshMenu();
        }

        void BuildScreen(Transform root, Color a, Color b, Material dark)
        {
            foreach (float s in new[] { -1f, 1f })
                VisualKit.Box(root, "ScreenLeg", new Vector3(s * 0.85f, 0.6f, -1.08f), new Vector3(0.07f, 1.2f, 0.07f), dark);
            screen = VisualKit.Group(root, "JamScreen", new Vector3(0, 1.78f, -1.05f), Quaternion.Euler(0, 180, 0));
            VisualKit.Box(screen, "Back", new Vector3(0, 0, 0.03f), new Vector3(ScrW + 0.1f, ScrH + 0.1f, 0.05f), dark);
            VisualKit.Box(screen, "Glass", new Vector3(0, 0, 0.0f), new Vector3(ScrW, ScrH, 0.01f), kit.Surface(new Color(0.03f, 0.015f, 0.07f), Color.black, Env, 0.3f, a));
            kit.NeonFrame(screen, new Vector3(0, 0, -0.008f), ScrW, ScrH, a, Env, 0.014f);

            drumGemMat = new Material[4];
            keyGemMat = new Material[4];
            for (int i = 0; i < 4; i++) drumGemMat[i] = kit.Neon(DrumCols[i], Env, 2.4f);
            for (int j = 0; j < 4; j++) keyGemMat[j] = kit.Neon(KeyCols[j], Env, 2.4f);
            Highway(0, DrumX, DrumCols, DrumNames);
            Highway(1, KeyX, KeyCols, KeyNames);

            // Per-part score columns on the outer sides, judgement over each highway
            for (int p = 0; p < 2; p++)
            {
                float x = p == 0 ? -0.86f : 0.86f, hx = p == 0 ? DrumX : KeyX;
                partLabel[p] = ScreenText(new Vector3(x, 0.2f, -0.012f), 0.042f, Palette.White, 0.26f, null);
                partScore[p] = ScreenText(new Vector3(x, 0.08f, -0.012f), 0.055f, Palette.Lemon, 0.26f, Palette.Purple);
                partCombo[p] = ScreenText(new Vector3(x, -0.03f, -0.012f), 0.032f, Palette.Cream, 0.26f, null);
                partJudge[p] = ScreenText(new Vector3(hx, -0.02f, -0.02f), 0.06f, Palette.White, 0.5f, Palette.Purple);
            }
            fireText = ScreenText(new Vector3(0, 0.16f, -0.02f), 0.05f, Palette.Warm, 0.5f, Palette.Pink);
            songLine = ScreenText(new Vector3(0, -0.5f, -0.012f), 0.032f, Palette.Cream, 1.6f, null);
            // ROCK METER between the highways: up with every hit, down with every miss
            VisualKit.Box(screen, "MeterBack", new Vector3(0, -0.03f, -0.005f), new Vector3(0.05f, 0.5f, 0.004f), kit.Surface(new Color(0.12f, 0.08f, 0.2f), Color.black, Env, 0.3f, b));
            meterFill = VisualKit.Box(screen, "MeterFill", new Vector3(0, -0.28f, -0.008f), new Vector3(0.036f, 0.25f, 0.004f), kit.Neon(Palette.Mint, Env, 1.8f)).transform;
            var ml = ScreenText(new Vector3(0, -0.3f, -0.014f), 0.018f, Palette.Cream, 0.12f, null);
            ml.text = "ROCK";
            // Song progress along the bottom edge
            VisualKit.Box(screen, "ProgressTrack", new Vector3(0, -0.545f, -0.006f), new Vector3(ScrW - 0.1f, 0.012f, 0.004f), kit.Surface(new Color(0.15f, 0.1f, 0.25f), Color.black, Env, 0.3f, b));
            progressBar = VisualKit.Box(screen, "Progress", new Vector3(-(ScrW - 0.1f) * 0.5f, -0.545f, -0.009f), new Vector3(0.001f, 0.014f, 0.004f), kit.Neon(a, Env, 1.6f)).transform;
        }

        TextMeshPro ScreenText(Vector3 p, float size, Color c, float width, Color? glow)
        {
            var t = VisualKit.Text(screen, "", p, size, c, width, true, glow);
            t.textWrappingMode = TextWrappingModes.NoWrap;
            return t;
        }

        /// <summary>One part's lanes on the screen: clear coloured lanes, bright edges, a ring on the hit line.</summary>
        void Highway(int part, float cx, Color[] cols, string[] names)
        {
            int n = cols.Length;
            float h = TopY - HitY + 0.08f, midY = (TopY + HitY - 0.08f) * 0.5f;
            VisualKit.Box(screen, "HighwayBack", new Vector3(cx, midY, -0.001f), new Vector3(LaneW * n + 0.03f, h + 0.02f, 0.002f), kit.Surface(new Color(0.01f, 0.01f, 0.02f), Color.black, Env, 0.1f, Color.black));
            for (int i = 0; i < n; i++)
            {
                float x = cx + (i - (n - 1) * 0.5f) * LaneW;
                VisualKit.Box(screen, "Lane", new Vector3(x, midY, -0.002f), new Vector3(LaneW - 0.012f, h, 0.002f),
                    kit.Neon(Color.Lerp(new Color(0.03f, 0.02f, 0.06f), cols[i], 0.38f), Env, 1.0f));
                VisualKit.Box(screen, "LaneEdge", new Vector3(x - LaneW * 0.5f, midY, -0.003f), new Vector3(0.004f, h, 0.002f), kit.Neon(Color.Lerp(cols[i], Color.white, 0.3f), Env, 1.2f));
                var ring = kit.Ring(screen, "Target", new Vector3(x, HitY, -0.008f), LaneW * 0.4f, cols[i], Env, 0.009f).transform;
                ring.localRotation = Quaternion.Euler(90, 0, 0);
                targets[part][i] = ring;
                var lbl = ScreenText(new Vector3(x, HitY - 0.07f, -0.012f), 0.02f, cols[i], LaneW, null);
                lbl.text = names[i];
                for (int g = 0; g < 10; g++)
                {
                    Transform gem = part == 0
                        ? VisualKit.Primitive(PrimitiveType.Cylinder, screen, "Gem", Vector3.zero, new Vector3(LaneW * 0.78f, 0.004f, 0.05f), drumGemMat[0], Quaternion.Euler(90, 0, 0)).transform
                        : VisualKit.Box(screen, "Gem", Vector3.zero, new Vector3(LaneW * 0.8f, 0.04f, 0.008f), keyGemMat[0]).transform;
                    gem.gameObject.SetActive(false);
                    gemPool[part].Add(gem);
                }
            }
            float w = LaneW * n;
            VisualKit.Box(screen, "HitLine", new Vector3(cx, HitY, -0.005f), new Vector3(w + 0.02f, 0.007f, 0.002f), kit.Neon(Palette.White, Env, 1.6f));
        }

        /// <summary>A truss over the stage: lamps that flash with your hits and lasers that sweep on streaks.</summary>
        void BuildLights(Transform root, Color a, Color b, Material dark)
        {
            var chrome = kit.Surface(new Color(0.6f, 0.62f, 0.68f), new Color(0.05f, 0.05f, 0.07f), Env, 1.1f, Color.white);
            VisualKit.Box(root, "Truss", new Vector3(0, 2.55f, -0.55f), new Vector3(2.6f, 0.06f, 0.06f), chrome);
            foreach (float s in new[] { -1.3f, 1.3f })
                VisualKit.Box(root, "TrussLeg", new Vector3(s, 1.3f, -0.55f), new Vector3(0.05f, 2.5f, 0.05f), chrome);
            var cols = new[] { a, b, Palette.Lemon, Palette.Cyan, Palette.Pink, Palette.Mint };
            for (int i = 0; i < 6; i++)
            {
                float x = -1.05f + i * 0.42f;
                var can = VisualKit.Group(root, "Lamp", new Vector3(x, 2.46f, -0.55f), Quaternion.Euler(35f, 0, 0));
                VisualKit.Primitive(PrimitiveType.Cylinder, can, "Can", Vector3.zero, new Vector3(0.1f, 0.07f, 0.1f), dark);
                var lens = VisualKit.Primitive(PrimitiveType.Sphere, can, "Lens", new Vector3(0, -0.07f, 0), new Vector3(0.085f, 0.02f, 0.085f), kit.Neon(cols[i], Env, 2f)).transform;
                lamps.Add(lens);
                // a laser from every other lamp, sweeping slowly up over your head
                if (i % 2 == 0) continue;
                var pivot = VisualKit.Group(root, "LaserPivot", new Vector3(x, 2.46f, -0.55f));
                VisualKit.Box(pivot, "Beam", new Vector3(0, 0, 1.6f), new Vector3(0.006f, 0.006f, 3.2f), kit.Neon(cols[i], Env, 2.4f));
                pivot.gameObject.SetActive(false);
                laserPivots.Add(pivot);
            }
            pyro = new ParticleSystem[2];
            for (int s = 0; s < 2; s++)
            {
                pyro[s] = kit.Burst(root, "Pyro", Palette.Warm, Palette.Lemon);
                pyro[s].transform.localPosition = new Vector3(s == 0 ? 1.22f : -1.22f, 1.1f, -0.95f);
            }
        }

        /// <summary>The drum kit: four pads in a row in front of you, tilted toward you; the kick drum's face to the screen.</summary>
        void BuildDrums(Transform root, Material dark)
        {
            drumsRoot = VisualKit.Group(root, "Drums");
            var chrome = kit.Surface(new Color(0.8f, 0.82f, 0.88f), new Color(0.1f, 0.1f, 0.14f), Env, 1.3f, Color.white);
            // Bass drum on its side under the pads, its painted face toward the screen (you're the drummer, behind it)
            VisualKit.Primitive(PrimitiveType.Cylinder, drumsRoot, "Kick", new Vector3(0, 0.3f, 0.1f), new Vector3(0.44f, 0.12f, 0.44f), dark, Quaternion.Euler(90, 0, 0));
            kit.Ring(drumsRoot, "KickRim", new Vector3(0, 0.3f, -0.022f), 0.21f, cfg.primaryColor, Env, 0.01f).transform.localRotation = Quaternion.Euler(90, 0, 0);
            VisualKit.Text(drumsRoot, "NEON JAM", new Vector3(0, 0.3f, -0.026f), 0.06f, Palette.White, 0.36f, true, cfg.primaryColor);
            // A rail holding the pads
            VisualKit.Box(drumsRoot, "Rail", new Vector3(0, 0.72f, 0.36f), new Vector3(1.0f, 0.03f, 0.03f), chrome);
            foreach (float s in new[] { -0.46f, 0.46f })
                VisualKit.Box(drumsRoot, "RailLeg", new Vector3(s, 0.37f, 0.36f), new Vector3(0.03f, 0.72f, 0.03f), chrome);
            for (int i = 0; i < 4; i++)
            {
                Vector3 p = new Vector3(LaneX(i, 4, 0.25f), 0.82f + (i == 0 || i == 3 ? 0.04f : 0f), 0.36f);
                var pad = VisualKit.Group(drumsRoot, "Pad", p, Quaternion.Euler(24f, 0, 0));   // face tipped toward you
                VisualKit.Primitive(PrimitiveType.Cylinder, pad, "Shell", new Vector3(0, -0.04f, 0), new Vector3(0.21f, 0.04f, 0.21f), dark);
                VisualKit.Primitive(PrimitiveType.Cylinder, pad, "Skin", Vector3.zero, new Vector3(0.195f, 0.004f, 0.195f), kit.Neon(DrumCols[i], Env, 1.3f));
                kit.Ring(pad, "Rim", new Vector3(0, 0.004f, 0), 0.1f, Palette.White, Env, 0.006f);
                // its name printed on the skin, the right way up from where you stand
                var lbl = VisualKit.Text(pad, DrumNames[i], new Vector3(0, 0.008f, 0.045f), 0.026f, Palette.Deep, 0.19f, true);
                lbl.transform.localRotation = Quaternion.Euler(90, 180, 0);
                VisualKit.Box(drumsRoot, "Clamp", new Vector3(p.x, 0.76f, 0.36f), new Vector3(0.03f, 0.08f, 0.03f), chrome);
                drumPads[i] = pad;
            }
        }

        /// <summary>The keyboard: four big glowing keys in a row (one per lane) on a stand, tipped toward you.</summary>
        void BuildKeys(Transform root, Material dark)
        {
            keyRoot = VisualKit.Group(root, "Keys");
            var chrome = kit.Surface(new Color(0.8f, 0.82f, 0.88f), new Color(0.1f, 0.1f, 0.14f), Env, 1.3f, Color.white);
            // X stand
            foreach (float s in new[] { -0.32f, 0.32f })
            {
                VisualKit.Box(keyRoot, "Leg", new Vector3(s, 0.4f, 0.36f), new Vector3(0.025f, 0.86f, 0.025f), chrome, Quaternion.Euler(28, 0, 0));
                VisualKit.Box(keyRoot, "Leg", new Vector3(s, 0.4f, 0.36f), new Vector3(0.025f, 0.86f, 0.025f), chrome, Quaternion.Euler(-28, 0, 0));
            }
            var deck = VisualKit.Group(keyRoot, "Deck", new Vector3(0, 0.84f, 0.36f), Quaternion.Euler(14f, 0, 0));
            VisualKit.Box(deck, "Body", new Vector3(0, -0.02f, 0), new Vector3(1.04f, 0.05f, 0.3f), kit.Surface(new Color(0.12f, 0.05f, 0.2f), Color.black, Env, 0.8f, cfg.primaryColor));
            kit.NeonTube(deck, new Vector3(-0.52f, 0.006f, 0.152f), new Vector3(0.52f, 0.006f, 0.152f), cfg.primaryColor, Env, 0.006f, halo: false);
            // a strip of little piano keys along the back (it's a keyboard!)
            var white = kit.Surface(Color.white, Color.black, Env, 0.3f, Color.white);
            for (int k = 0; k < 24; k++)
            {
                float x = -0.46f + k * 0.04f;
                VisualKit.Box(deck, "Mini", new Vector3(x, 0.008f, -0.1f), new Vector3(0.036f, 0.01f, 0.07f), white);
                if (k % 7 != 2 && k % 7 != 6 && k < 23) VisualKit.Box(deck, "MiniBlack", new Vector3(x + 0.02f, 0.016f, -0.115f), new Vector3(0.02f, 0.012f, 0.04f), dark);
            }
            for (int j = 0; j < 4; j++)
            {
                var key = VisualKit.Group(deck, "Key", new Vector3(LaneX(j, 4, 0.245f), 0.012f, 0.04f));
                VisualKit.Box(key, "Cap", Vector3.zero, new Vector3(0.22f, 0.03f, 0.16f), kit.Neon(KeyCols[j], Env, 1.3f));
                var lbl = VisualKit.Text(key, KeyNames[j], new Vector3(0, 0.017f, 0.03f), 0.03f, Palette.White, 0.2f, true);
                lbl.transform.localRotation = Quaternion.Euler(90, 180, 0);
                keys[j] = key;
            }
        }

        /// <summary>The setlist console in front of you (only there between songs): big glowing buttons on a sloped top.</summary>
        void BuildConsole(Transform root, Material dark)
        {
            console = VisualKit.Group(root, "Console", new Vector3(0, 0, 0.3f));
            VisualKit.Box(console, "Pedestal", new Vector3(0, 0.45f, -0.06f), new Vector3(0.5f, 0.9f, 0.24f), dark);
            kit.NeonTube(console, new Vector3(-0.25f, 0.88f, 0.062f), new Vector3(0.25f, 0.88f, 0.062f), cfg.primaryColor, Env, 0.008f, halo: false);
            var top = VisualKit.Group(console, "Top", new Vector3(0, 0.98f, 0), Quaternion.Euler(32f, 0, 0));
            VisualKit.Box(top, "Board", new Vector3(0, -0.012f, 0), new Vector3(1.0f, 0.024f, 0.5f), kit.Surface(new Color(0.06f, 0.03f, 0.11f), Color.black, Env, 0.6f, cfg.primaryColor));
            var flat = VisualKit.Group(top, "Frame", new Vector3(0, 0.002f, 0), Quaternion.Euler(90, 0, 0));   // a neon edge, laid flat on the board
            kit.NeonFrame(flat, Vector3.zero, 1.0f, 0.5f, cfg.secondaryColor, Env, 0.006f);

            Label(top, "SETLIST", new Vector3(0, 0, -0.2f), 0.038f, Palette.Cyan, 0.6f);
            consoleInfo = Label(top, "", new Vector3(0, 0, -0.155f), 0.02f, Palette.Cream, 0.9f);
            Label(top, "SONG", new Vector3(0.43f, 0, -0.085f), 0.018f, Palette.Lemon, 0.12f);
            Label(top, "LEVEL", new Vector3(0.43f, 0, 0.0f), 0.018f, Palette.Lemon, 0.12f);
            Label(top, "PLAY", new Vector3(0.43f, 0, 0.085f), 0.018f, Palette.Lemon, 0.12f);
            for (int i = 0; i < Songs.Length; i++)
            {
                int idx = i;
                var bt = Pill(top, Songs[i].title, new Vector3(LaneX(i, 3, 0.25f) - 0.04f, 0, -0.085f), Songs[i].accent, 0.23f);
                bt.Pressed += () => Pick(idx, level, true);
                songButtons.Add(bt);
            }
            for (int i = 0; i < 3; i++)
            {
                int lv = i;
                var bt = Pill(top, Levels[i], new Vector3(LaneX(i, 3, 0.25f) - 0.04f, 0, 0.0f), i == 0 ? Palette.Mint : i == 1 ? Palette.Lemon : Palette.Pink, 0.23f);
                bt.Pressed += () => Pick(songIdx, lv, true);
                levelButtons.Add(bt);
            }
            for (int i = 0; i < 2; i++)
            {
                int part = i;
                var bt = Pill(top, i == 0 ? "DRUMS" : "KEYS", new Vector3(LaneX(i, 2, 0.3f) - 0.04f, 0, 0.085f), i == 0 ? Palette.Cyan : Palette.Purple, 0.28f);
                bt.Pressed += () => { if (CanPick && !Versus) { soloPart = part; Click(); RefreshMenu(); EnterReadyText(); } };
                partButtons.Add(bt);
            }
            startPill = Pill(top, "START", new Vector3(-0.04f, 0, 0.18f), Palette.Mint, 0.4f);
            startPill.Pressed += () => { if (CanPick) StartPressed(); };
        }

        TextMeshPro Label(Transform parent, string text, Vector3 at, float size, Color c, float width)
        {
            var t = VisualKit.Text(parent, text, at + new Vector3(0, 0.003f, 0), size, c, width, true);
            t.transform.localRotation = Quaternion.Euler(90, 180, 0);
            t.textWrappingMode = TextWrappingModes.NoWrap;
            return t;
        }

        /// <summary>A flat glowing button on the console top, its label printed on it.</summary>
        PokeButton Pill(Transform top, string text, Vector3 at, Color col, float width)
        {
            var on = kit.Neon(col, Env, 1.4f);
            var off = kit.Neon(Color.Lerp(col, new Color(0.08f, 0.05f, 0.12f), 0.65f), Env, 0.6f);
            var go = VisualKit.Box(top, "Btn_" + text, at + new Vector3(0, 0.008f, 0), new Vector3(width, 0.016f, 0.065f), off);
            var b = go.AddComponent<PokeButton>();
            b.radius = 0.05f;
            b.label = Label(top, text, at + new Vector3(0, 0.024f, 0), 0.024f, Palette.White, width);   // above the pill even when it pops up lit
            pillMats[b] = (on, off);
            return b;
        }

        void LightPill(PokeButton b, bool on)
        {
            var mr = b.GetComponent<MeshRenderer>();
            var m = on ? pillMats[b].on : pillMats[b].off;
            if (mr.sharedMaterial != m) mr.sharedMaterial = m;
            var p = b.transform.localPosition;
            b.transform.localPosition = new Vector3(p.x, on ? 0.012f : 0.008f, p.z);
            b.label.color = on ? Color.black : Palette.White;   // dark on a lit pill, so the words still read
        }

        bool CanPick => ctx != null && !performing && !Resetting;

        void Click() { if (menuClick != null) Play(menuClick, 0.4f); }

        void Pick(int song, int lv, bool share)
        {
            if (performing || (share && !CanPick)) return;
            bool changed = song != songIdx || lv != level;
            songIdx = song; level = lv;
            if (changed) BuildChart();
            Click();
            RefreshMenu();
            EnterReadyText();
            if (share && Versus) SendEvent(EvPick, song * 10 + lv);
        }

        void RefreshMenu()
        {
            for (int i = 0; i < songButtons.Count; i++) LightPill(songButtons[i], i == songIdx);
            for (int i = 0; i < levelButtons.Count; i++) LightPill(levelButtons[i], i == level);
            for (int i = 0; i < partButtons.Count; i++)
            {
                LightPill(partButtons[i], i == Part);
                bool show = !Versus && wantConsole;
                partButtons[i].gameObject.SetActive(show);
                partButtons[i].label.gameObject.SetActive(show);
            }
            LightPill(startPill, true);
            if (consoleInfo != null)
                consoleInfo.text = Versus ? $"{Song.title}  ·  {Song.mood}  ·  you're on {(Part == 0 ? "DRUMS" : "KEYS")}"
                                          : $"{Song.title}  ·  {Song.mood}  ·  {Song.bpm:0} BPM";
            songLine.text = $"{Song.title}  ·  {Song.mood}  ·  {Song.bpm:0} BPM  ·  {Levels[level]}";
        }

        /// <summary>What the top of the screen says while you're choosing.</summary>
        void EnterReadyText()
        {
            if (ctx == null || performing) return;
            scoreText.text = Song.title;
            infoText.text = "Pick on the console, then <color=#FFE45C>START</color>";
        }

        /// <summary>Instruments up while a song plays, the console up between songs (they rise and sink through the stage).</summary>
        void Arrange(bool attract = false)
        {
            bool playMode = performing;
            wantConsole = !playMode && !attract;
            foreach (var b in songButtons) b.Show(wantConsole);
            foreach (var b in levelButtons) b.Show(wantConsole);
            foreach (var b in partButtons) b.Show(wantConsole && !Versus);
            startPill.Show(wantConsole);
            wantKit = playMode || attract;
            if (attract || Versus)
            {
                // Side by side: drums on your left, keys on your right
                drumsRoot.localPosition = new Vector3(0.62f, drumsRoot.localPosition.y, -0.05f);
                keyRoot.localPosition = new Vector3(-0.62f, keyRoot.localPosition.y, -0.05f);
                drumsRoot.localScale = keyRoot.localScale = Vector3.one * 0.85f;
            }
            else if (Part == 0)
            {
                drumsRoot.localPosition = new Vector3(0, drumsRoot.localPosition.y, 0);
                keyRoot.localPosition = new Vector3(-1.05f, keyRoot.localPosition.y, -0.6f);   // the robot's, off to your right
                drumsRoot.localScale = Vector3.one; keyRoot.localScale = Vector3.one * 0.7f;
            }
            else
            {
                keyRoot.localPosition = new Vector3(0, keyRoot.localPosition.y, 0);
                drumsRoot.localPosition = new Vector3(1.05f, drumsRoot.localPosition.y, -0.6f);
                keyRoot.localScale = Vector3.one; drumsRoot.localScale = Vector3.one * 0.7f;
            }
            ResetBoards();
        }

        /// <summary>The stage lift: whatever's wanted rises out of the stage floor, the rest sinks into it.</summary>
        void PlaceRisers()
        {
            console.localPosition = new Vector3(0, consoleY, 0.3f);
            bool cOn = consoleY > -1.15f;
            if (console.gameObject.activeSelf != cOn) console.gameObject.SetActive(cOn);
            foreach (var r in new[] { drumsRoot, keyRoot })
            {
                var p = r.localPosition;
                r.localPosition = new Vector3(p.x, kitY, p.z);
                bool on = kitY > -1.15f;
                if (r.gameObject.activeSelf != on) r.gameObject.SetActive(on);
            }
        }

        // ---------------------------------------------------------------- the chart

        /// <summary>
        /// The notes for the song and level. The song is cut into 4-bar sections and each one gets its own groove
        /// (picked from a few drum beats and key riffs, never the same one twice in a row), so the pattern keeps
        /// changing. Phrase starts, choruses and accents ask for two pads or two keys at once (NORMAL and HARD).
        /// </summary>
        void BuildChart()
        {
            notes.Clear();
            var s = Song;
            var rng = new System.Random(songIdx * 31 + level * 7 + 5);
            float beat = s.Beat;
            bool fast = s.bpm > 150f;
            bool doubles = level >= 1;
            int keyLane = 0, drumGroove = -1, keyRiff = -1;
            for (int bar = 0; bar < s.bars; bar++)
            {
                float t0 = Lead + bar * 4f * beat;
                bool fill = bar % 4 == 3 && level >= 1;
                bool chorus = (bar / 8) % 2 == 1;
                if (bar % 4 == 0)
                {
                    // A new section: a different groove and riff from the last one
                    int g = rng.Next(4); if (g == drumGroove) g = (g + 1) % 4; drumGroove = g;
                    int k = rng.Next(4); if (k == keyRiff) k = (k + 1) % 4; keyRiff = k;
                }
                int[] chord = s.chords[bar % s.chords.Length];
                for (int e = 0; e < 8; e++)
                {
                    float t = t0 + e * beat * 0.5f;
                    bool onBeat = e % 2 == 0;
                    // ---- drums
                    bool crash = e == 0 && bar % (level == 2 ? 2 : 4) == 0;
                    if (crash)
                    {
                        Add(t, 3, 0);
                        if (doubles) Add(t, 1, 0);                                   // crash + snare together to open the phrase
                    }
                    else if (fill && e >= (level == 2 ? 4 : 6))
                    {
                        Add(t, e % 4 == 0 ? 1 : 2, 0);                               // snare-tom fill
                        if (level == 2 && !fast) Add(t + beat * 0.25f, 2, 0);
                    }
                    else
                    {
                        bool backbeat = s.style == 1 ? e == 4 : (e == 2 || e == 6);
                        switch (drumGroove)
                        {
                            case 0: // straight rock: hats, snare on 2 and 4
                                if (backbeat) { Add(t, 1, 0); if (level == 2) Add(t, 0, 0); }
                                else if (level == 0 ? (e == 0 || e == 4) : level == 1 ? onBeat : (!fast || onBeat)) Add(t, 0, 0);
                                break;
                            case 1: // tom gallop: toms on the beat, snare on the backbeat
                                if (backbeat) Add(t, 1, 0);
                                else if (onBeat) Add(t, 2, 0);
                                else if (level == 2 && !fast) Add(t, 0, 0);
                                break;
                            case 2: // half-time: big snare on 3 with a crash accent, hats on every beat
                                if (e == 4) { Add(t, 1, 0); if (doubles && bar % 2 == 1) Add(t, 3, 0); }
                                else if (onBeat || (level == 2 && !fast)) Add(t, 0, 0);
                                break;
                            default: // driving: hat on the beat, snare on the "and" of 2 and 4
                                if (e == 3 || e == 7) Add(t, 1, 0);
                                else if (onBeat) { Add(t, 0, 0); if (level == 2 && e == 0) Add(t, 2, 0); }
                                break;
                        }
                    }
                    // ---- keys
                    bool play = level == 0 ? (e == 0 || e == 4) : level == 1 ? onBeat && (chorus || rng.NextDouble() < 0.8) : onBeat || (!fast && rng.NextDouble() < 0.45);
                    if (!play) continue;
                    if (chorus && e == 0)
                    {
                        keyLane = bar % 4;
                        Add(t, keyLane, 1);
                        if (doubles) Add(t, (keyLane + 2) % 4, 1);                   // a two-key chord on the downbeat
                        continue;
                    }
                    switch (keyRiff)
                    {
                        case 0: keyLane = Mathf.Clamp(keyLane + rng.Next(-1, 2), 0, 3); break;   // wandering melody
                        case 1: keyLane = (e / 2) % 4; break;                                     // climbing arpeggio
                        case 2: keyLane = 3 - (e / 2) % 4; break;                                 // falling arpeggio
                        default: keyLane = e % 4 == 0 ? (chord[0] % 2) : 2 + (e / 2) % 2; break;  // bass note then stabs
                    }
                    Add(t, keyLane, 1);
                    if (level == 2 && keyRiff == 3 && e % 4 == 2) Add(t, keyLane == 3 ? 2 : 3, 1); // stab doubled on HARD
                }
            }
            notes.Sort((x, y) => x.time.CompareTo(y.time));

            void Add(float t, int lane, int part)
            {
                // Keep it playable: nothing too close in the same lane, at most two at once, and nothing
                // squeezed in just before or after a hit in another lane
                float gap = level == 2 ? 0.1f : 0.16f;
                int together = 0;
                foreach (var n in notes)
                {
                    if (n.part != part) continue;
                    float d = Mathf.Abs(n.time - t);
                    if (d < 0.01f) { if (n.lane == lane) return; together++; continue; }
                    if (d < gap) return;
                }
                if (together >= 2) return;
                notes.Add(new Note { time = t, lane = lane, part = part });
            }
        }

        int ChordAt(float t) => Mathf.Max(0, (int)((t - Lead) / (4f * Song.Beat))) % Song.chords.Length;

        static float Saw(float ph) => 2f * (ph - Mathf.Floor(ph)) - 1f;
        static float Clip(float x) => x / (1f + Mathf.Abs(x));

        /// <summary>The backing track for a song: distorted rhythm guitar and bass. The drums and the keys are yours.</summary>
        static AudioClip Backing(SongDef s)
        {
            float len = s.Length, beat = s.Beat;
            const float TwoPi = Mathf.PI * 2f;
            int nc = s.chords.Length;
            var root = new float[nc];
            for (int c = 0; c < nc; c++) root[c] = MiniAudio.Midi(s.chords[c][0]);
            return MiniAudio.Make(s.title, len, t =>
            {
                if (t < Lead - beat * 4f) return 0f;
                float bt = Mathf.Repeat(t - Lead, beat);
                if (t < Lead) return 0.25f * (Mathf.PerlinNoise(t * 7000f, 0.5f) - 0.5f) * Mathf.Exp(-bt * 50f);   // sticks click the count-in
                float st = t - Lead;
                int beatNo = (int)(st / beat);
                int c = (beatNo / 4) % nc;
                float f = root[c];
                // A power chord: root, fifth, octave and a detuned double, driven hard into a soft clip
                float chord = Clip(4.5f * (Saw(f * t) + Saw(f * 1.4983f * t) + 0.6f * Saw(f * 2f * t) + 0.5f * Saw(f * 1.006f * t)));
                float v = 0f;
                switch (s.style)
                {
                    case 0: // driving rock: palm-muted eighth chugs, an open ring on beat one of each bar
                    {
                        float et = Mathf.Repeat(st, beat * 0.5f);
                        float barT = st - (beatNo - beatNo % 4) * beat;
                        bool open = barT < beat;
                        float env = open ? Mathf.Exp(-barT * 1.5f) : Mathf.Exp(-et * 14f);
                        v += 0.12f * chord * env * Mathf.Clamp01(et * 400f);
                        v += 0.16f * Clip(2f * Saw(f * 0.5f * t)) * Mathf.Exp(-et * 6f) * Mathf.Clamp01(et * 300f);
                        break;
                    }
                    case 1: // stadium stomp: big sustained chords on 1 and 3, bass on the beat
                    {
                        float ht = Mathf.Repeat(st, beat * 2f);
                        v += 0.13f * chord * (0.35f + 0.65f * Mathf.Exp(-ht * 1.6f)) * Mathf.Clamp01(ht * 300f);
                        v += 0.17f * Mathf.Sin(TwoPi * f * 0.5f * t) * Mathf.Exp(-bt * 3f) * Mathf.Clamp01(bt * 300f);
                        break;
                    }
                    default: // fast punk: relentless down-strummed eighths, bass doubling the root
                    {
                        float et = Mathf.Repeat(st, beat * 0.5f);
                        v += 0.12f * chord * (0.55f + 0.45f * Mathf.Exp(-et * 10f)) * Mathf.Clamp01(et * 500f);
                        v += 0.15f * Clip(3f * Saw(f * 0.5f * t)) * Mathf.Exp(-et * 5f) * Mathf.Clamp01(et * 300f);
                        break;
                    }
                }
                if (t > len - 2.5f) v *= Mathf.Clamp01((len - t) / 2.5f);
                return v;
            });
        }

        AudioClip SongClip()
        {
            if (!Application.isPlaying) return null;
            if (!songClips.TryGetValue(songIdx, out var c)) songClips[songIdx] = c = Backing(Song);
            return c;
        }

        /// <summary>A rock organ note: the chord's root, third, fifth or octave (by key) for the chord playing now.</summary>
        AudioClip KeyClip(int lane, int chord)
        {
            int k = songIdx * 100 + chord * 4 + lane;
            if (!keyCache.TryGetValue(k, out var c))
            {
                var ch = Song.chords[chord];
                int note = lane < 3 ? ch[lane] + 24 : ch[0] + 36;
                float f = MiniAudio.Midi(note);
                keyCache[k] = c = MiniAudio.Make("Key", 0.5f, t =>
                {
                    float wob = 1f + 0.004f * Mathf.Sin(t * 38f);
                    float s = Mathf.Sin(2 * Mathf.PI * f * wob * t) + 0.5f * Mathf.Sin(4 * Mathf.PI * f * wob * t) + 0.3f * Mathf.Sin(6 * Mathf.PI * f * t) + 0.2f * Saw(f * 0.5f * t);
                    return 0.17f * Clip(1.6f * s) * Mathf.Exp(-t * 3.5f) * Mathf.Clamp01(t * 400f);
                });
            }
            return c;
        }

        // ---------------------------------------------------------------- flow

        protected override void OnEnter()
        {
            base.OnEnter();
            performing = false;
            Arrange();
            RefreshMenu();
            SongClip();
        }

        protected override void StartCountdown()
        {
            base.StartCountdown();
            performing = true;
            Arrange();
            foreach (var n in notes) n.done = n.hit = false;
            songT = 0f;
            rock = 0.5f;
            lastCheer = 0;
            PoseNotes(-10f);
            ClearHud();
        }

        protected override void OnRoundStart()
        {
            foreach (var n in notes) n.done = n.hit = false;
            streak = 0; friendCombo = 0; lastCheer = 0;
            songT = 0f;
            music.clip = SongClip();
            if (music.clip != null) { music.time = 0f; music.Play(); }
        }

        protected override void OnRoundTick(float dt)
        {
            songT = music.isPlaying ? music.time : songT + dt;
            int mine = Part;
            Instrument(mine, dt);
            foreach (var n in notes)
            {
                if (n.done) continue;
                if (n.time > songT + Window) break;
                if (n.part != mine && !Versus && songT >= n.time) { n.done = n.hit = true; PlayPart(n.part, n.lane, 0.7f); Flash(n.part, n.lane); continue; }   // the robot
                if (songT > n.time + Window)
                {
                    n.done = true;
                    if (n.part == mine) Miss();
                    else Judge(n.part, "MISS", Palette.Pink);
                }
            }
            PoseNotes(songT);
            SendState(false, streak);
        }

        int Mult => streak >= 30 ? 4 : streak >= 20 ? 3 : streak >= 10 ? 2 : 1;

        void Miss()
        {
            if (streak >= 10 && booClip != null) Play(booClip, 0.35f);
            streak = 0;
            lastCheer = 0;
            rock = Mathf.Max(0f, rock - 0.06f);
            Judge(Part, "MISS", Palette.Pink);
        }

        /// <summary>You played lane <paramref name="lane"/>: you already heard it; does it match a note?</summary>
        bool TryHit(int lane)
        {
            Note best = null;
            float bestD = Window;
            foreach (var n in notes)
            {
                if (n.time > songT + Window) break;
                if (n.done || n.part != Part || n.lane != lane) continue;
                float d = Mathf.Abs(n.time - songT);
                if (d <= bestD) { bestD = d; best = n; }
            }
            if (best == null) { Miss(); return false; }
            best.done = best.hit = true;
            streak++;
            rock = Mathf.Min(1f, rock + 0.025f);
            lampFlash = 1f;
            if (bestD < Perfect) { score += 100 * Mult; Judge(Part, "PERFECT!", Palette.Lemon); }
            else if (bestD < Great) { score += 70 * Mult; Judge(Part, "GREAT", Palette.Mint); }
            else { score += 40 * Mult; Judge(Part, "GOOD", Palette.Cyan); }
            // Every ten in a row: the crowd goes wild and the pyro fires
            if (streak / 10 > lastCheer) { lastCheer = streak / 10; Cheer(); }
            return true;
        }

        void Cheer()
        {
            if (cheerClip != null) Play(cheerClip, 0.55f);
            if (pyro != null) foreach (var p in pyro) if (p != null) p.Play();
        }

        /// <summary>Your instrument: a stick tip or fingertip crossing down through a pad's or key's surface.</summary>
        void Instrument(int part, float dt)
        {
            var cool = part == 0 ? padCool : keyCool;
            var hitTargets = part == 0 ? drumPads : keys;
            for (int i = 0; i < 4; i++) cool[i] -= dt;
            for (int h = 0; h < 2; h++)
            {
                if (!Tip(h, part, out var tip)) { tipHad[h] = false; continue; }
                if (tipHad[h] && dt > 0f)
                {
                    Vector3 v = (tip - tipPrev[h]) / dt;
                    for (int i = 0; i < 4; i++)
                    {
                        Vector3 rel = hitTargets[i].InverseTransformPoint(World(tip));
                        Vector3 relPrev = hitTargets[i].InverseTransformPoint(World(tipPrev[h]));
                        bool inside = part == 0 ? new Vector2(rel.x, rel.z).magnitude < 0.13f : Mathf.Abs(rel.x) < 0.12f && Mathf.Abs(rel.z) < 0.1f;
                        float top = part == 0 ? 0.01f : 0.02f;
                        bool crossed = relPrev.y > top && rel.y <= top && inside;
                        if (crossed && v.y < (part == 0 ? -0.4f : -0.2f) && cool[i] <= 0f) { cool[i] = 0.09f; Buzz(h, 0.6f, 0.04f); Strike(part, i); }
                    }
                }
                tipPrev[h] = tip;
                tipHad[h] = true;
            }
            var kb = Keyboard.current;
            if (kb != null)
            {
                var k = new[] { kb.dKey, kb.fKey, kb.jKey, kb.kKey };
                for (int i = 0; i < 4; i++) if (k[i].wasPressedThisFrame) Strike(part, i);
            }
        }

        /// <summary>A hit on your instrument: it always sounds (right or wrong), then it's judged.</summary>
        void Strike(int part, int lane)
        {
            PlayPart(part, lane, 1f);
            Flash(part, lane);
            TryHit(lane);
            if (Versus) SendEvent(EvHit, lane);
        }

        /// <summary>Where hand h plays from: a drumstick's tip (drums, controllers), else your fingertip.</summary>
        bool Tip(int h, int part, out Vector3 tip)
        {
            tip = default;
            var s = Hand(h);
            if (!s.tracked) return false;
            if (part == 0 && s.isController && HandTracking.Instance != null && HandTracking.Instance.TryGetPointer((HandSide)h, out var ray)) { tip = Local(ray.origin + ray.direction * 0.34f); return true; }
            tip = Local(s.indexTip);
            return true;
        }

        void PlayPart(int part, int lane, float vol)
        {
            if (drumClips == null) return;
            if (part == 0) Play(drumClips[lane], (lane == 3 ? 0.55f : 0.8f) * vol);
            else Play(KeyClip(lane, ChordAt(songT)), 0.65f * vol);
        }

        void Flash(int part, int lane)
        {
            if (part == 0) padFlash[lane] = 1f; else keyFlash[lane] = 1f;
            targets[part][lane].localScale = Vector3.one * LaneW * 0.4f * 1.5f;
        }

        void Judge(int part, string s, Color c)
        {
            partJudge[part].text = s;
            partJudge[part].color = c;
            judgeT[part] = 0.45f;
        }

        protected override void OnFriendState(int seat, int theirScore, float theirTime, float[] extra)
        {
            if (extra.Length > 0) friendCombo = (int)extra[0];
        }

        protected override void OnFriendEvent(int seat, byte code, float value)
        {
            if (code == EvPick)
            {
                int v = (int)value;
                Pick(v / 10, v % 10, false);
                return;
            }
            if (code != EvHit) return;
            int part = 1 - Part, lane = (int)value;
            PlayPart(part, lane, 1f);
            Flash(part, lane);
            foreach (var n in notes)
                if (!n.done && n.part == part && n.lane == lane && Mathf.Abs(n.time - songT) < Window * 1.5f) { n.done = n.hit = true; Judge(part, "GREAT", Palette.Mint); break; }
        }

        protected override void OnFriendJoined() { Arrange(); RefreshMenu(); }
        protected override void OnFriendLeft() { Arrange(); RefreshMenu(); }

        // ---------------------------------------------------------------- the screen

        // The note highway: the notes come OUT of the bottom of the big screen as coloured disks (squares for the
        // keys) and slide down a low, gently sloping board to your instrument, one lane per pad / key, each lane
        // ending ON its pad / key. A note arrives right over its pad on the beat: that's when you hit it. Built in
        // the instrument's own space (so it rises and sinks with it) and rebuilt when the instruments move.
        class Highway3D
        {
            public Transform group;
            public Vector3[] near = new Vector3[4], far = new Vector3[4];   // near = just over the pad / key; far = at the screen
            public Quaternion rot;
            public float uStop;
            public Material[] glow;
            public readonly List<Transform> gems = new List<Transform>();
            public readonly List<Transform> frets = new List<Transform>();
        }
        readonly Highway3D[] boards = new Highway3D[2];
        const int GemsPerBoard = 28, Frets = 10;
        const float PadClear = 0.12f;

        void BuildBoard(int part, Transform inst, float gap, Color[] cols, Material[] gemMats, Transform[] pads)
        {
            var hw = new Highway3D { group = VisualKit.Group(inst, "Highway") };
            boards[part] = hw;
            var g0 = hw.group;
            // Where the screen's bottom edge is, in the instrument's space (with the instrument up at its playing height)
            float sc = Mathf.Max(0.01f, inst.localScale.x);
            Vector3 sp = screen.localPosition;
            float farY = (sp.y - ScrH * 0.5f + 0.03f) / sc, farZ = (sp.z + 0.06f - inst.localPosition.z) / sc;
            Vector3 nearC = Vector3.zero, farC = Vector3.zero;
            for (int i = 0; i < 4; i++)
            {
                var t = pads[i];
                hw.near[i] = inst.InverseTransformPoint(t.position + t.up * 0.035f * inst.lossyScale.y);
                hw.far[i] = new Vector3(hw.near[i].x, farY, farZ);
                nearC += hw.near[i] * 0.25f; farC += hw.far[i] * 0.25f;
            }
            hw.rot = Quaternion.LookRotation(farC - nearC, Vector3.up);
            Vector3 up = hw.rot * Vector3.up;
            float laneLen = (farC - nearC).magnitude;
            hw.uStop = Mathf.Clamp01(PadClear / laneLen);
            Vector3 stopC = Vector3.Lerp(nearC, farC, hw.uStop);
            // No board, lanes or frets: only the notes themselves come down, each with a glow so it stands out
            hw.glow = new Material[4];
            for (int i = 0; i < 4; i++) hw.glow[i] = kit.Additive(cols[i], VisualKit.GlowShape.SoftCircle, Env, 0.9f);
            // the notes: plain coloured disks for the drums, square tiles for the keys
            for (int g = 0; g < GemsPerBoard; g++)
            {
                var gem = VisualKit.Group(g0, "Gem");
                gem.localRotation = hw.rot;
                if (part == 0) VisualKit.Primitive(PrimitiveType.Cylinder, gem, "Body", Vector3.zero, new Vector3(gap * 0.6f, 0.02f, gap * 0.6f), gemMats[0]);
                else VisualKit.Box(gem, "Body", Vector3.zero, new Vector3(gap * 0.6f, 0.035f, gap * 0.6f), gemMats[0]);
                kit.Halo(gem, Vector3.zero, gap * 1.5f, cols[0], Env, 0.9f);   // a soft glow behind it (recoloured per note)
                gem.gameObject.SetActive(false);
                hw.gems.Add(gem);
            }
        }

        /// <summary>The instruments moved (solo / with a friend / drums or keys): rebuild the highways next frame.</summary>
        void ResetBoards()
        {
            for (int p = 0; p < 2; p++)
            {
                if (boards[p]?.group != null) VisualKit.DestroySafe(boards[p].group.gameObject);
                boards[p] = null;
            }
        }

        /// <summary>The old falling notes on the big screen are off: the highway in front of you has them now.</summary>
        void HideScreenLanes()
        {
            foreach (Transform t in screen)
            {
                string n = t.name;
                if (n == "HighwayBack" || n == "Lane" || n == "LaneEdge" || n == "Target" || n == "HitLine") t.gameObject.SetActive(false);
                var tm = t.GetComponent<TextMeshPro>();
                if (tm != null && (System.Array.IndexOf(DrumNames, tm.text) >= 0 || System.Array.IndexOf(KeyNames, tm.text) >= 0)) t.gameObject.SetActive(false);
            }
        }

        void PoseNotes(float now)
        {
            if ((boards[0] == null || boards[1] == null) && drumsRoot != null && screen != null)
            {
                BuildBoard(0, drumsRoot, 0.25f, DrumCols, drumGemMat, drumPads);
                BuildBoard(1, keyRoot, 0.245f, KeyCols, keyGemMat, keys);
                HideScreenLanes();
            }
            int[] used = { 0, 0 };
            foreach (var n in notes)
            {
                float ahead = n.time - now;
                if (ahead > Travel) break;
                if (n.done || ahead < -Window) continue;
                var hw = boards[n.part];
                if (used[n.part] >= hw.gems.Count) continue;
                var g = hw.gems[used[n.part]++];
                // down the lane toward you: the far end when it appears, right over its pad / key on the beat
                float u = Mathf.Max(ahead, -0.06f) / Travel;
                g.localPosition = Vector3.LerpUnclamped(hw.near[n.lane], hw.far[n.lane], u) + hw.rot * Vector3.up * 0.012f;
                // grows as it comes out of the screen; shrinks away if you miss it
                g.localScale = Vector3.one * (u < 0f ? Mathf.Max(0.2f, 1f + u * 8f) : Mathf.Lerp(1f, 0.35f, Mathf.InverseLerp(0.85f, 1f, u)));
                var mr = g.GetChild(0).GetComponent<MeshRenderer>();
                var m = n.part == 0 ? drumGemMat[n.lane] : keyGemMat[n.lane];
                if (mr.sharedMaterial != m) mr.sharedMaterial = m;
                if (g.childCount > 1)
                {
                    var gr = g.GetChild(1).GetComponent<MeshRenderer>();
                    if (gr != null && gr.sharedMaterial != hw.glow[n.lane]) gr.sharedMaterial = hw.glow[n.lane];
                }
                if (!g.gameObject.activeSelf) g.gameObject.SetActive(true);
            }
            for (int p = 0; p < 2; p++)
            {
                var hw = boards[p];
                if (hw == null) continue;
                for (int i = used[p]; i < hw.gems.Count; i++)
                    if (hw.gems[i].gameObject.activeSelf) hw.gems[i].gameObject.SetActive(false);
                foreach (var gm in gemPool[p]) if (gm.gameObject.activeSelf) gm.gameObject.SetActive(false);
                // fret bars every beat, scrolling with the song (still between songs)
                float beat = Song.Beat;
                float first = Mathf.Ceil(now / beat) * beat;
                for (int k = 0; k < hw.frets.Count; k++)
                {
                    float ahead = first + k * beat - now;
                    float fu = ahead / Travel;
                    bool on = now > 0f && fu <= 1f && fu >= hw.uStop;   // only on the board (not over the pads)
                    if (hw.frets[k].gameObject.activeSelf != on) hw.frets[k].gameObject.SetActive(on);
                    if (on)
                    {
                        Vector3 nc = (hw.near[0] + hw.near[1] + hw.near[2] + hw.near[3]) * 0.25f, fc = (hw.far[0] + hw.far[1] + hw.far[2] + hw.far[3]) * 0.25f;
                        hw.frets[k].localPosition = Vector3.Lerp(nc, fc, fu) + hw.rot * Vector3.up * 0.003f;
                    }
                }
            }
            float frac = Mathf.Clamp01(now / Song.Length);
            float full = ScrW - 0.1f;
            progressBar.localScale = new Vector3(Mathf.Max(0.001f, full * frac), 0.014f, 0.004f);
            progressBar.localPosition = new Vector3(-full * 0.5f + full * frac * 0.5f, -0.545f, -0.009f);
            float mh = Mathf.Max(0.005f, 0.5f * rock);
            meterFill.localScale = new Vector3(0.036f, mh, 0.004f);
            meterFill.localPosition = new Vector3(0, -0.28f + mh * 0.5f, -0.008f);
        }

        void ClearHud()
        {
            for (int p = 0; p < 2; p++) { partJudge[p].text = ""; partCombo[p].text = ""; }
            fireText.text = "";
            UpdatePartHud();
        }

        void UpdatePartHud()
        {
            for (int p = 0; p < 2; p++)
            {
                bool me = p == Part;
                string who = me ? "YOU" : Versus ? "FRIEND" : "ROBOT";
                partLabel[p].text = $"{(p == 0 ? "DRUMS" : "KEYS")}\n<size=65%><color=#{ColorUtility.ToHtmlStringRGB(me ? Palette.Lemon : Palette.Cream)}>{who}</color></size>";
                int sc = me ? score : Versus ? friendScore : -1;
                int combo = me ? streak : Versus ? friendCombo : 0;
                partScore[p].text = sc >= 0 ? sc.ToString("N0") : "AUTO";
                partCombo[p].text = combo >= 5 ? $"{combo} COMBO" + (me && Mult > 1 ? $"\nx{Mult}" : "") : "";
            }
            fireText.text = performing && Mult >= 4 ? "ON FIRE!" : performing && Mult == 3 ? "ROCKING!" : "";
        }

        protected override void OnRoundStop()
        {
            music.Stop();
            bool wasOn = performing;
            performing = false;
            PoseNotes(-10f);
            Arrange();
            RefreshMenu();
            if (wasOn && rock > 0.6f) Cheer();
            foreach (var l in laserPivots) l.gameObject.SetActive(false);
        }

        protected override void LateUpdate()
        {
            base.LateUpdate();
            float dt = Time.deltaTime;
            // The stage lift: the console and the instruments rise and sink through the stage floor
            consoleY = Mathf.MoveTowards(consoleY, wantConsole ? 0f : -1.2f, dt * 1.6f);
            kitY = Mathf.MoveTowards(kitY, wantKit ? 0f : -1.2f, dt * 1.6f);
            PlaceRisers();

            for (int i = 0; i < 4; i++)
            {
                padFlash[i] = Mathf.Max(0f, padFlash[i] - dt * 5f);
                drumPads[i].localScale = Vector3.one * (1f + padFlash[i] * 0.12f);
                keyFlash[i] = Mathf.Max(0f, keyFlash[i] - dt * 6f);
                var kp = keys[i].localPosition;
                keys[i].localPosition = new Vector3(kp.x, 0.012f - keyFlash[i] * 0.018f, kp.z);   // pressed down
            }
            for (int p = 0; p < 2; p++)
            {
                float rest = LaneW * 0.4f;
                foreach (var t in targets[p]) if (t != null) t.localScale = Vector3.Lerp(t.localScale, Vector3.one * rest, Mathf.Clamp01(dt * 10f));
                if (judgeT[p] > 0f) { judgeT[p] -= dt; if (judgeT[p] <= 0f) partJudge[p].text = ""; }
            }
            // Lights: lamps pulse with the beat and flash on hits; lasers sweep over your head once you're on a streak
            float beatPh = performing ? Mathf.Repeat(songT / Song.Beat, 1f) : Mathf.Repeat(Time.time * 1.6f, 1f);
            lampFlash = Mathf.Max(0f, lampFlash - dt * 4f);
            for (int i = 0; i < lamps.Count; i++)
            {
                float k = 0.6f + 0.4f * Mathf.Exp(-beatPh * 5f) + lampFlash * (i % 2 == streak % 2 ? 0.6f : 0.2f);
                lamps[i].localScale = new Vector3(0.085f * k, 0.02f, 0.085f * k);
            }
            bool lasers = performing && streak >= 10;
            for (int i = 0; i < laserPivots.Count; i++)
            {
                var lp = laserPivots[i];
                if (lp.gameObject.activeSelf != lasers) lp.gameObject.SetActive(lasers);
                if (!lasers) continue;
                float sw = Mathf.Sin(Time.time * (0.9f + i * 0.25f) + i * 2f);
                lp.localRotation = Quaternion.Euler(-18f + 8f * Mathf.Sin(Time.time * 1.3f + i), sw * 40f, 0);
            }

            int part = Part;
            bool me = ctx != null && performing;
            for (int h = 0; h < 2; h++)
            {
                Ray r = default;
                bool stick = me && part == 0 && Hand(h).isController && HandTracking.Instance != null && HandTracking.Instance.TryGetPointer((HandSide)h, out r);
                if (stick) { sticks[h].position = r.origin; sticks[h].rotation = Quaternion.LookRotation(r.direction, transform.up); }
                if (sticks[h].gameObject.activeSelf != stick) sticks[h].gameObject.SetActive(stick);
                // Playing keys with controllers: a glowing fingertip shows exactly where you press from
                bool finger = me && part == 1 && Hand(h).tracked && Hand(h).isController;
                if (finger) fingers[h].position = Hand(h).indexTip;
                if (fingers[h].gameObject.activeSelf != finger) fingers[h].gameObject.SetActive(finger);
            }
        }

        protected override void ShowScore()
        {
            scoreText.text = Versus ? $"BAND  {score + friendScore:N0}" : score.ToString("N0");
            infoText.text = $"{Song.title}  ·  {Levels[level]}";
            UpdatePartHud();
        }

        protected override string FinalText => Versus ? $"BAND  {score + friendScore:N0}" : score.ToString("N0");
        protected override string OverLine(bool best) => (rock > 0.6f ? "<color=#7CFFB2>THE CROWD LOVED IT!</color>  " : "") + base.OverLine(best);

        protected override void ShowAttract()
        {
            if (scoreText == null) return;
            performing = false;
            if (console != null) Arrange(attract: true);
            scoreText.text = "NEON JAM";
            infoText.text = "Drums or keys  ·  three rock songs  ·  play with a friend";
            if (partLabel[0] != null)
            {
                for (int p = 0; p < 2; p++) { partLabel[p].text = p == 0 ? "DRUMS" : "KEYS"; partScore[p].text = partCombo[p].text = partJudge[p].text = ""; }
                fireText.text = "";
                PoseNotes(-10f);
            }
        }

        /// <summary>Editor stills: mid-song on the drums, notes falling on both highways.</summary>
        public void PreviewPlaying()
        {
            soloPart = 0;
            performing = true;
            Arrange();
            kitY = 0f; consoleY = -1.2f;
            PlaceRisers();
            float t = Lead + 9.3f;
            foreach (var n in notes) n.done = n.time < t - 0.05f;
            rock = 0.8f;
            PoseNotes(t);
            padFlash[1] = 1f; drumPads[1].localScale = Vector3.one * 1.12f;
            score = 7300; streak = 24;
            UpdatePartHud();
            scoreText.text = "7,300";
            infoText.text = $"{Song.title}  ·  {Levels[level]}";
            Judge(0, "PERFECT!", Palette.Lemon);
            Judge(1, "GREAT", Palette.Mint);
            for (int i = 0; i < laserPivots.Count; i++) { laserPivots[i].gameObject.SetActive(true); laserPivots[i].localRotation = Quaternion.Euler(-15f, -30f + i * 30f, 0); }
        }

        /// <summary>Editor stills: the setlist console.</summary>
        public void PreviewSelect()
        {
            performing = false;
            Arrange();
            consoleY = 0f; kitY = -1.2f;
            PlaceRisers();
            RefreshMenu();
            scoreText.text = Song.title;
            infoText.text = "Pick on the console, then <color=#FFE45C>START</color>";
            for (int p = 0; p < 2; p++) { partLabel[p].text = p == 0 ? "DRUMS" : "KEYS"; partScore[p].text = partCombo[p].text = partJudge[p].text = ""; }
        }
    }
}
