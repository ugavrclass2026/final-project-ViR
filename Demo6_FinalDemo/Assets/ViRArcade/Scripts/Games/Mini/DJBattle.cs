using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace ViR.Mini
{
    /// <summary>
    /// DJ BATTLE: two DJ booths, one track, and you trade turns like a rap battle. The music is made right here (a
    /// 124 BPM dance track synthesized note by note and scheduled on the audio clock: kick, hats, claps, bass,
    /// chord stabs, and a lead when it drops). On your turn, notes slide down a low highway lined up with your
    /// decks: a lane for each FX pad (HORN, LASER, HEY!, BOOM) ending on that pad, so tap the pad as its note
    /// arrives over it; and a wide SCRATCH lane ending at the record. A scratch note is a wavy line: grab the
    /// record and turn it back and forth so its yellow dot follows the wave (it really scratches: the faster you move it, the higher the pitch,
    /// backwards plays it backwards). Hits hype up your half of the crowd. Eight four-bar turns, then the crowd
    /// picks a winner. Solo, a CPU DJ takes the other booth. No AI involved.
    /// </summary>
    public class DJBattle : VersusGame
    {
        const float Bpm = 124f, Bps = Bpm / 60f;
        const int IntroBeats = 8, TradeBeats = 16, Trades = 8, OutroBeats = 8;
        const int SongBeats = IntroBeats + Trades * TradeBeats + OutroBeats;
        const float BoothX = 0.62f, BoothZ = 0.2f, DeckY = 0.98f;
        const float PlatterR = 0.15f, PadSize = 0.095f;
        const float HwyY = 1.5f, HwyH = 0.62f, HwyW = 0.56f, HwyZ = 0.32f, BeatsShown = 3.5f;
        const float Latency = 0.045f;
        const byte EvPad = 1, EvMiss = 2;
        static readonly string[] PadNames = { "HORN", "LASER", "HEY!", "BOOM" };
        static readonly Color[] PadColors = { Palette.Pink, Palette.Cyan, Palette.Lemon, Palette.Mint };

        protected override byte Channel => 15;
        protected override float Duration => 0f;
        protected override string HowTo => "On your turn: tap each pad as its note arrives,\nand scratch the record to follow the wavy line!";
        protected override string[] HowToSteps => new[]
        {
            "You and your rival trade turns: four bars each, eight turns in all",
            "On your turn, notes slide down the highway to your pads: tap each pad as its note arrives over it",
            "A wavy SCRATCH line comes down to the record: grab it (grip, or press your palm on it) and turn it so the yellow dot follows the line",
            "Every hit hypes up your half of the crowd. Big combos, big hype",
            "Off your turn? Freestyle the pads all you like (it just doesn't score)",
        };
        protected override Vector3[] StartPosts => new[] { new Vector3(-1.3f, 0f, 0.55f), new Vector3(1.3f, 0f, 0.55f) };
        protected override bool UsesPlayerCount => true;   // 1 PLAYER (vs the CPU DJ) / 2 PLAYER (vs your friend)
        protected override Vector3[] SeatSpots => new[] { new Vector3(SeatX(0), 0f, 0.8f), new Vector3(SeatX(1), 0f, 0.8f) };

        class Note { public float beat, len; public int lane; public bool done; public Transform view; }

        class Booth
        {
            public Transform root, platter, highway, hitLine;
            public Transform[] pads = new Transform[4];
            public MeshRenderer[] padRenderers = new MeshRenderer[4];
            public float[] padFlash = new float[4];
            public TextMeshPro judge, turnText;
            public float judgeT, platterAngle, omega, hype, scratchGauge;
            public AudioSource scratchSrc;
            public bool holding;
            public float holdAngle;
            public int holdHand = -1;
            public readonly float[] tipYWas = { 9f, 9f };
            public readonly List<Note> notes = new List<Note>();
            public LineRenderer[] beams = new LineRenderer[2];
            public readonly List<Transform> frets = new List<Transform>();
            public Transform target;
            public Quaternion boardRot = Quaternion.identity;
        }

        /// <summary>A crowd member: legs and feet, a torso, neck and head all joined up, arms at the shoulders. Each one
        /// has its own dance (see <see cref="AnimateCrowd"/>).</summary>
        class Dancer { public Transform t, armL, armR, legL, legR, body; public float phase, height; public int side, dance; public Vector3 home; }
        const int Dances = 6;   // bounce, frat flick, sprinkler, kick step, fist pump, side shuffle
        /// <summary>After the song: which seat the crowd picked (-1 a tie) and how long they've been cheering.</summary>
        int crowdPick = -1;
        float cheerT = -1f;

        readonly Booth[] booths = { new Booth(), new Booth() };
        readonly List<Dancer> crowd = new List<Dancer>();
        readonly List<AudioSource> voices = new List<AudioSource>();
        int voiceNext;
        AudioSource dropSrc;
        AudioClip kick, clap, hat, openHat, scratchClip, drop;
        AudioClip[] bassClips, stabClips, leadClips, padClips;
        double startDsp, startReal;
        int scheduledStep;
        int combo, cpuScore, friendCombo;
        float songBeat, cpuHype;
        bool dropped;
        Transform meterKnob, screen;
        readonly List<(float beat, int lane, bool hit, float err)> cpuPlan = new List<(float, int, bool, float)>();
        int cpuPlanNext;
        TextMeshPro scoresText;

        int Me => Seat;
        int Other => 1 - Seat;
        bool CpuRival => !friendHere;

        // ---------------------------------------------------------------- sounds

        static float Saw(float f, float t, int harmonics)
        {
            float s = 0f;
            for (int k = 1; k <= harmonics; k++) s += Mathf.Sin(2 * Mathf.PI * k * f * t) / k;
            return s * 0.6f;
        }

        void MakeSounds()
        {
            kick = MiniAudio.Make("Kick", 0.4f, t => 0.9f * Mathf.Sin(2 * Mathf.PI * (45f * t + 105f / 30f * (1f - Mathf.Exp(-t * 30f)))) * Mathf.Exp(-t * 7f));
            clap = MiniAudio.Make("Clap", 0.3f, t =>
            {
                float env = Mathf.Exp(-t * 18f) + (t > 0.012f ? 0.6f * Mathf.Exp(-(t - 0.012f) * 30f) : 0f) + (t > 0.024f ? 0.5f * Mathf.Exp(-(t - 0.024f) * 14f) : 0f);
                return 0.35f * (Random.value * 2f - 1f) * env * (0.6f + 0.4f * Mathf.Sin(2 * Mathf.PI * 1200f * t));
            });
            hat = MiniAudio.Make("Hat", 0.06f, t => 0.18f * (Random.value * 2f - 1f) * Mathf.Exp(-t * 70f));
            openHat = MiniAudio.Make("OpenHat", 0.25f, t => 0.14f * (Random.value * 2f - 1f) * Mathf.Exp(-t * 12f));
            drop = MiniAudio.Make("Drop", 1.6f, t => 0.8f * Mathf.Sin(2 * Mathf.PI * (30f * t + 50f / 2.5f * (1f - Mathf.Exp(-t * 2.5f)))) * Mathf.Exp(-t * 1.6f)
                                                    + 0.3f * (Random.value * 2f - 1f) * Mathf.Exp(-t * 6f));
            // A vocal "aaah" to scratch (pulses through two resonances), looped
            scratchClip = MiniAudio.Make("ScratchVox", 1.2f, t =>
            {
                float f0 = 170f - 40f * t;
                float ph = (t * f0) % 1f;
                float pulse = Mathf.Exp(-ph * 9f);
                float s = pulse * (Mathf.Sin(2 * Mathf.PI * 760f * t) * 0.8f + Mathf.Sin(2 * Mathf.PI * 1250f * t) * 0.5f + Mathf.Sin(2 * Mathf.PI * 2600f * t) * 0.2f);
                return 0.55f * s * Mathf.Clamp01(t * 20f) * Mathf.Clamp01((1.2f - t) * 6f);
            });
            padClips = new[]
            {
                // HORN: three detuned brassy saws with a wobble
                MiniAudio.Make("Horn", 0.7f, t => 0.32f * (Saw(440f + 6f * Mathf.Sin(2 * Mathf.PI * 6f * t), t, 7) + Saw(443f, t, 7) + Saw(554f, t, 5)) / 2.2f * Mathf.Clamp01(t * 30f) * Mathf.Clamp01((0.7f - t) * 5f)),
                // LASER: a falling square sweep
                MiniAudio.Make("Laser", 0.45f, t => 0.25f * Mathf.Sign(Mathf.Sin(2 * Mathf.PI * (2400f * Mathf.Exp(-t * 7f) + 150f) * t)) * Mathf.Exp(-t * 5f)),
                // HEY!: a shouted vowel burst
                MiniAudio.Make("Hey", 0.3f, t =>
                {
                    float ph = (t * 220f) % 1f;
                    float v = Mathf.Exp(-ph * 7f) * (Mathf.Sin(2 * Mathf.PI * 600f * t) + 0.7f * Mathf.Sin(2 * Mathf.PI * 1900f * t));
                    float n = (Random.value * 2f - 1f) * Mathf.Exp(-t * 40f) * 0.6f;
                    return 0.45f * (v * Mathf.Clamp01(t * 25f) + n) * Mathf.Exp(-t * 7f);
                }),
                // BOOM: sub drop
                MiniAudio.Make("Boom", 0.9f, t => 0.9f * Mathf.Sin(2 * Mathf.PI * (38f * t + 80f / 12f * (1f - Mathf.Exp(-t * 12f)))) * Mathf.Exp(-t * 3.5f)),
            };
            // A minor: Am – F – C – G
            int[] roots = { 45, 41, 48, 43 };
            int[][] chords = { new[] { 57, 60, 64 }, new[] { 53, 57, 60 }, new[] { 55, 60, 64 }, new[] { 55, 59, 62 } };
            bassClips = new AudioClip[4];
            stabClips = new AudioClip[4];
            for (int i = 0; i < 4; i++)
            {
                float fb = MiniAudio.Midi(roots[i]);
                bassClips[i] = MiniAudio.Make("Bass", 0.22f, t => 0.5f * (Saw(fb, t, 5) * 0.7f + Mathf.Sin(2 * Mathf.PI * fb * 0.5f * t) * 0.6f) * Mathf.Clamp01(t * 80f) * Mathf.Exp(-t * 7f));
                var ch = chords[i];
                stabClips[i] = MiniAudio.Make("Stab", 0.3f, t =>
                {
                    float s = 0f;
                    foreach (int n in ch) { float f = MiniAudio.Midi(n + 12); s += Saw(f, t, 5) + Saw(f * 1.006f, t, 5); }
                    return 0.09f * s * Mathf.Clamp01(t * 100f) * Mathf.Exp(-t * 9f);
                });
            }
            int[] scale = { 69, 72, 74, 76, 79, 81, 84, 86 }; // A minor pentatonic
            leadClips = new AudioClip[scale.Length];
            for (int i = 0; i < scale.Length; i++)
            {
                float f = MiniAudio.Midi(scale[i]);
                leadClips[i] = MiniAudio.Make("Lead", 0.25f, t => 0.22f * (Mathf.Sin(2 * Mathf.PI * f * t) + 0.5f * Mathf.Sin(4 * Mathf.PI * f * t) * Mathf.Exp(-t * 20f) + 0.3f * Saw(f * 1.004f, t, 4)) * Mathf.Exp(-t * 10f));
            }
        }

        // ---------------------------------------------------------------- build

        protected override void BuildGame(Transform root)
        {
            Color a = cfg.primaryColor, b = cfg.secondaryColor;
            HideCounter();
            var post = root.Find("ScorePost");
            if (post != null) post.gameObject.SetActive(false);
            var mq = root.Find("Marquee");
            if (mq != null) mq.localPosition = new Vector3(0, 3.55f, -2.32f);
            MakeSounds();
            for (int i = 0; i < 20; i++)
            {
                var src = root.gameObject.AddComponent<AudioSource>();
                src.playOnAwake = false;
                src.spatialBlend = 0.45f;
                src.volume = 0.9f;
                voices.Add(src);
            }
            dropSrc = root.gameObject.AddComponent<AudioSource>();
            dropSrc.playOnAwake = false;
            dropSrc.spatialBlend = 0.3f;

            var dark = kit.Surface(Palette.Deep, Color.black, Env, 0.5f, b);
            var stage = kit.Surface(new Color(0.1f, 0.06f, 0.16f), Color.black, Env, 0.6f, a);
            VisualKit.Box(root, "Floor", new Vector3(0, 0.01f, -0.9f), new Vector3(3.4f, 0.02f, 2.8f), stage);
            // Checker dance floor lights
            for (int x = 0; x < 8; x++)
                for (int z = 0; z < 4; z++)
                    VisualKit.Box(root, "Tile", new Vector3(-1.4f + x * 0.4f, 0.022f, -0.9f - z * 0.4f), new Vector3(0.38f, 0.004f, 0.38f),
                        kit.Neon(((x + z) % 2 == 0 ? a : b) * 0.35f, Env, 0.6f));

            for (int s = 0; s < 2; s++) BuildBooth(root, s, s == 0 ? a : b);
            BuildScreen(root, a, b);
            BuildCrowd(root, a, b);
        }

        static float SeatX(int seat) => seat == 0 ? -BoothX : BoothX;

        void BuildBooth(Transform root, int seat, Color col)
        {
            var bo = booths[seat];
            // Local +X is the player's right, local -Z faces the player
            bo.root = VisualKit.Group(root, "Booth" + seat, new Vector3(SeatX(seat), 0, BoothZ), Quaternion.Euler(0, 180f, 0));
            var dark = kit.Surface(Palette.Deep, Color.black, Env, 0.5f, col);
            var metal = kit.Surface(new Color(0.18f, 0.18f, 0.24f), Color.black, Env, 0.9f, col);
            VisualKit.Box(bo.root, "Table", new Vector3(0, DeckY * 0.5f - 0.02f, 0), new Vector3(1.0f, DeckY - 0.04f, 0.5f), dark);
            VisualKit.Box(bo.root, "Top", new Vector3(0, DeckY - 0.02f, 0), new Vector3(1.04f, 0.04f, 0.54f), metal);
            kit.NeonTube(bo.root, new Vector3(-0.5f, DeckY - 0.04f, -0.27f), new Vector3(0.5f, DeckY - 0.04f, -0.27f), col, Env, 0.01f, halo: false);
            var front = VisualKit.Text(bo.root, seat == 0 ? "DJ ONE" : "DJ TWO", new Vector3(0, DeckY * 0.55f, -0.255f), 0.08f, col, 0.9f, true, col);
            front.transform.localRotation = Quaternion.identity;

            // Turntable on the left
            var tt = VisualKit.Group(bo.root, "Turntable", new Vector3(-0.24f, DeckY, 0.02f));
            VisualKit.Box(tt, "Plinth", new Vector3(0, 0.02f, 0), new Vector3(0.4f, 0.04f, 0.4f), metal);
            bo.platter = VisualKit.Group(tt, "Platter", new Vector3(0, 0.045f, 0));
            VisualKit.Primitive(PrimitiveType.Cylinder, bo.platter, "Vinyl", Vector3.zero, new Vector3(PlatterR * 2f, 0.006f, PlatterR * 2f), kit.Surface(new Color(0.04f, 0.04f, 0.05f), Color.black, Env, 1.2f, col));
            VisualKit.Primitive(PrimitiveType.Cylinder, bo.platter, "Label", new Vector3(0, 0.004f, 0), new Vector3(0.09f, 0.004f, 0.09f), kit.Neon(col, Env, 1.1f));
            VisualKit.Box(bo.platter, "Marker", new Vector3(0, 0.0075f, 0.09f), new Vector3(0.012f, 0.002f, 0.08f), kit.Neon(Palette.White, Env, 1.5f));
            // the dot you line up with the scratch wave
            VisualKit.Primitive(PrimitiveType.Sphere, bo.platter, "Dot", new Vector3(0, 0.012f, PlatterR * 0.86f), Vector3.one * 0.03f, kit.Neon(Palette.Lemon, Env, 2.4f));
            kit.Ring(tt, "Glow", new Vector3(0, 0.046f, 0), PlatterR + 0.01f, col, Env, 0.004f);
            var arm = VisualKit.Group(tt, "ToneArm", new Vector3(0.17f, 0.06f, -0.15f), Quaternion.Euler(0, -25f, 0));
            VisualKit.Box(arm, "Arm", new Vector3(0, 0, 0.1f), new Vector3(0.012f, 0.012f, 0.2f), kit.Surface(Palette.Cream, Color.black, Env, 0.8f, Color.white));
            var label = VisualKit.Text(tt, "SCRATCH", new Vector3(0, 0.001f, -0.215f), 0.022f, Palette.White, 0.3f, true, col);
            label.transform.localRotation = Quaternion.Euler(90, 0, 0);

            // Four FX pads in a row on the right
            for (int i = 0; i < 4; i++)
            {
                var p = new Vector3(0.02f + i * (PadSize + 0.02f), DeckY + 0.012f, 0.02f);
                VisualKit.Box(bo.root, "PadBase", p - new Vector3(0, 0.006f, 0), new Vector3(PadSize + 0.012f, 0.012f, PadSize + 0.012f), metal);
                var pad = VisualKit.Box(bo.root, "Pad", p, new Vector3(PadSize, 0.012f, PadSize), kit.Neon(PadColors[i] * 0.5f, Env, 0.7f));
                bo.pads[i] = pad.transform;
                bo.padRenderers[i] = pad.GetComponent<MeshRenderer>();
                var t = VisualKit.Text(bo.root, PadNames[i], p + new Vector3(0, 0.008f, -0.075f), 0.018f, PadColors[i], 0.12f, true);
                t.transform.localRotation = Quaternion.Euler(90, 0, 0);
            }

            // The judge and whose-turn text, standing up behind the far end of the highway
            bo.highway = VisualKit.Group(bo.root, "Sign", new Vector3(0, DeckY + 0.72f, BoardFarZ + 0.08f));
            bo.hitLine = VisualKit.Group(bo.highway, "Unused");
            bo.judge = VisualKit.Text(bo.highway, "", new Vector3(0, 0f, 0f), 0.05f, Palette.Lemon, 0.9f, true, Palette.Pink);
            bo.turnText = VisualKit.Text(bo.highway, "", new Vector3(0, 0.12f, 0f), 0.045f, Palette.White, 1.1f, true, col);
            BuildBoard(bo, col);

            bo.scratchSrc = bo.root.gameObject.AddComponent<AudioSource>();
            bo.scratchSrc.clip = scratchClip;
            bo.scratchSrc.loop = true;
            bo.scratchSrc.playOnAwake = false;
            bo.scratchSrc.spatialBlend = 0.6f;
            bo.scratchSrc.volume = 0f;

            // Two light beams over the booth that swing to the beat
            for (int k = 0; k < 2; k++)
            {
                var go = new GameObject("Beam");
                go.transform.SetParent(bo.root, false);
                var lr = go.AddComponent<LineRenderer>();
                lr.useWorldSpace = false;
                lr.positionCount = 2;
                lr.widthMultiplier = 0.06f;
                lr.material = kit.Additive(col, VisualKit.GlowShape.Beam, Env, 0.7f);
                bo.beams[k] = lr;
            }
        }

        const float HitY = -HwyH * 0.5f + 0.07f;
        static float LaneX(int lane) => -HwyW * 0.5f + 0.06f + lane * (HwyW - 0.12f) / 4f;

        void BuildScreen(Transform root, Color a, Color b)
        {
            var dark = kit.Surface(Palette.Deep, Color.black, Env, 0.5f, b);
            screen = VisualKit.Group(root, "Screen", new Vector3(0, 2.85f, -2.3f), Quaternion.Euler(0, 180f, 0));
            VisualKit.Box(screen, "Panel", new Vector3(0, 0, 0.03f), new Vector3(2.6f, 0.9f, 0.05f), dark);
            kit.NeonFrame(screen, Vector3.zero, 2.6f, 0.9f, a, Env, 0.012f);
            foreach (float sx in new[] { -1f, 1f })
                VisualKit.Box(root, "Leg", new Vector3(sx * 1.22f, 1.2f, -2.26f), new Vector3(0.08f, 2.4f, 0.08f), dark);
            scoreText = VisualKit.Text(screen, "", new Vector3(0, 0.22f, -0.01f), 0.12f, Palette.White, 2.4f, true, a);
            infoText = VisualKit.Text(screen, "", new Vector3(0, -0.3f, -0.01f), 0.04f, Palette.Cream, 2.4f, false);
            scoresText = VisualKit.Text(screen, "", new Vector3(0, 0.04f, -0.01f), 0.06f, Palette.White, 2.4f, true);
            // The hype meter: a tug of war between the two DJs (seat 0 on the player's right = local +X)
            VisualKit.Box(screen, "Meter", new Vector3(0, -0.13f, -0.005f), new Vector3(2.0f, 0.05f, 0.01f), kit.Surface(new Color(0.12f, 0.1f, 0.18f), Color.black, Env, 0.3f, Color.white));
            VisualKit.Box(screen, "MeterA", new Vector3(0.5f, -0.13f, -0.008f), new Vector3(1.0f, 0.03f, 0.008f), kit.Neon(a * 0.6f, Env, 0.8f));
            VisualKit.Box(screen, "MeterB", new Vector3(-0.5f, -0.13f, -0.008f), new Vector3(1.0f, 0.03f, 0.008f), kit.Neon(b * 0.6f, Env, 0.8f));
            meterKnob = VisualKit.Box(screen, "Knob", new Vector3(0, -0.13f, -0.015f), new Vector3(0.05f, 0.1f, 0.02f), kit.Neon(Palette.White, Env, 1.8f)).transform;
        }

        void BuildCrowd(Transform root, Color a, Color b)
        {
            var rng = new System.Random(5);
            Color[] shirts = { Palette.Pink, Palette.Cyan, Palette.Lemon, Palette.Mint, Palette.Purple, Palette.Warm };
            var skin = kit.Surface(new Color(0.3f, 0.2f, 0.45f), Color.black, Env, 0.8f, Palette.White);
            var pants = kit.Surface(new Color(0.12f, 0.1f, 0.22f), Color.black, Env, 0.6f, Palette.Purple);
            var shoes = kit.Surface(new Color(0.9f, 0.9f, 0.95f), Color.black, Env, 0.9f, Palette.White);
            for (int side = 0; side < 2; side++)
            {
                for (int i = 0; i < 12; i++)
                {
                    float sx = side == 0 ? -1f : 1f;
                    var pos = new Vector3(sx * (0.25f + (i % 4) * 0.36f + (float)rng.NextDouble() * 0.1f), 0.02f, -0.75f - (i / 4) * 0.42f - (float)rng.NextDouble() * 0.12f);
                    float h = 0.85f + (float)rng.NextDouble() * 0.25f;   // shoulder height
                    var d = new Dancer { side = side, phase = (float)rng.NextDouble() * 6.28f, height = h, dance = rng.Next(Dances), home = pos };
                    d.t = VisualKit.Group(root, "Dancer", pos, Quaternion.Euler(0, 180f + (float)(rng.NextDouble() * 40 - 20), 0));
                    var shirt = kit.Surface(shirts[rng.Next(shirts.Length)] * 0.8f, Color.black, Env, 0.9f, side == 0 ? a : b);
                    float hip = h * 0.5f;
                    // Legs from the hips down to the floor, with shoes pointing forward (the dancer faces its local -Z)
                    foreach (float lx in new[] { -0.065f, 0.065f })
                    {
                        var leg = VisualKit.Group(d.t, lx < 0 ? "LegL" : "LegR", new Vector3(lx, hip, 0));
                        VisualKit.Primitive(PrimitiveType.Capsule, leg, "Leg", new Vector3(0, -hip * 0.5f + 0.02f, 0), new Vector3(0.085f, hip * 0.5f, 0.085f), pants);
                        VisualKit.Box(leg, "Shoe", new Vector3(0, -hip + 0.025f, -0.035f), new Vector3(0.09f, 0.05f, 0.17f), shoes);
                        if (lx < 0) d.legL = leg; else d.legR = leg;
                    }
                    // Torso from the hips to the shoulders, a neck, and the head sitting on it
                    d.body = VisualKit.Group(d.t, "Upper", new Vector3(0, hip, 0));
                    float torso = h - hip;
                    VisualKit.Primitive(PrimitiveType.Capsule, d.body, "Torso", new Vector3(0, torso * 0.5f, 0), new Vector3(0.26f, torso * 0.5f + 0.06f, 0.19f), shirt);
                    VisualKit.Primitive(PrimitiveType.Cylinder, d.body, "Neck", new Vector3(0, torso + 0.05f, 0), new Vector3(0.07f, 0.04f, 0.07f), skin);
                    VisualKit.Primitive(PrimitiveType.Sphere, d.body, "Head", new Vector3(0, torso + 0.15f, 0), Vector3.one * 0.19f, skin);
                    VisualKit.Box(d.body, "Shades", new Vector3(0, torso + 0.17f, -0.09f), new Vector3(0.16f, 0.04f, 0.02f), kit.Neon(side == 0 ? a : b, Env, 1.5f));
                    // Arms hang from the shoulders (raised by turning about Z, swung forward about X)
                    d.armL = VisualKit.Group(d.body, "ArmL", new Vector3(-0.155f, torso - 0.02f, 0));
                    d.armR = VisualKit.Group(d.body, "ArmR", new Vector3(0.155f, torso - 0.02f, 0));
                    VisualKit.Primitive(PrimitiveType.Capsule, d.armL, "Arm", new Vector3(0, -0.16f, 0), new Vector3(0.07f, 0.17f, 0.07f), shirt);
                    VisualKit.Primitive(PrimitiveType.Capsule, d.armR, "Arm", new Vector3(0, -0.16f, 0), new Vector3(0.07f, 0.17f, 0.07f), shirt);
                    VisualKit.Primitive(PrimitiveType.Sphere, d.armL, "Hand", new Vector3(0, -0.33f, 0), Vector3.one * 0.06f, skin);
                    VisualKit.Primitive(PrimitiveType.Sphere, d.armR, "Hand", new Vector3(0, -0.33f, 0), Vector3.one * 0.06f, skin);
                    crowd.Add(d);
                }
            }
        }

        // ---------------------------------------------------------------- round

        protected override void OnRoundStart()
        {
            cheerT = -1f; crowdPick = -1;
            combo = 0;
            cpuScore = 0;
            cpuHype = 0f;
            dropped = false;
            foreach (var bo in booths)
            {
                bo.hype = 20f;
                bo.scratchGauge = 0f;
                ClearNotes(bo);
                bo.scratchSrc.volume = 0f;
                bo.scratchSrc.Play();
            }
            BuildCharts();
            startDsp = AudioSettings.dspTime + 0.25;
            startReal = Time.realtimeSinceStartupAsDouble + 0.25;
            scheduledStep = 0;
        }

        /// <summary>Who plays trade k (seat 0 opens).</summary>
        static int TradeOwner(int k) => k % 2;
        static float TradeStart(int k) => IntroBeats + k * TradeBeats;
        int TradeAt(float beat) => beat < IntroBeats ? -1 : Mathf.Min(Trades - 1, (int)((beat - IntroBeats) / TradeBeats));

        /// <summary>The notes for every turn (the same on both headsets), into each booth's list.</summary>
        void BuildCharts()
        {
            cpuPlan.Clear();
            cpuPlanNext = 0;
            for (int k = 0; k < Trades; k++)
            {
                var bo = booths[TradeOwner(k)];
                int d = Mathf.Min(3, k / 2);
                var rng = new System.Random(1000 + k);
                float t0 = TradeStart(k);
                var scratches = d switch
                {
                    0 => new[] { (12f, 2.5f) },
                    1 => new[] { (10f, 2f) },
                    2 => new[] { (6f, 1.5f), (13f, 2f) },
                    _ => new[] { (4f, 1.5f), (11f, 2f) },
                };
                foreach (var (b, len) in scratches) bo.notes.Add(new Note { beat = t0 + b, len = len, lane = 0 });
                float[] onP = { 0.55f, 0.8f, 0.9f, 1f }, offP = { 0f, 0.12f, 0.3f, 0.42f };
                int last = -1;
                for (float b = 0; b < 15.6f; b += 0.5f)
                {
                    bool inScratch = false;
                    foreach (var (sb, len) in scratches) if (b >= sb - 0.5f && b <= sb + len + 0.25f) inScratch = true;
                    if (inScratch) continue;
                    bool on = Mathf.Approximately(b % 1f, 0f);
                    if (rng.NextDouble() > (on ? onP[d] : offP[d])) continue;
                    int lane = 1 + rng.Next(4);
                    if (lane == last && rng.NextDouble() < 0.6) lane = 1 + (lane % 4);
                    last = lane;
                    bo.notes.Add(new Note { beat = t0 + b, lane = lane });
                    if (d >= 2 && on && rng.NextDouble() < 0.12) bo.notes.Add(new Note { beat = t0 + b, lane = 1 + (lane % 4) }); // a two-pad chord
                }
                if (d == 3) bo.notes.Add(new Note { beat = t0 + 15.5f, lane = 4 }); // BOOM to finish
            }
            foreach (var bo in booths) bo.notes.Sort((x, y) => x.beat.CompareTo(y.beat));
            // The CPU's plan for its notes (it misses some, and isn't always dead on)
            var cr = new System.Random(77);
            foreach (var n in booths[Other].notes)
                cpuPlan.Add((n.beat, n.lane, cr.NextDouble() < 0.84, (float)(cr.NextDouble() * 0.36 - 0.18)));
        }

        void ClearNotes(Booth bo)
        {
            foreach (var n in bo.notes) if (n.view != null) VisualKit.DestroySafe(n.view.gameObject);
            bo.notes.Clear();
        }

        protected override void OnRoundTick(float dt)
        {
            double now = Time.realtimeSinceStartupAsDouble;
            songBeat = (float)((now - startReal - Latency) * Bps);
            Schedule();
            int trade = TradeAt(songBeat);
            int owner = trade >= 0 ? TradeOwner(trade) : -1;

            for (int s = 0; s < 2; s++)
            {
                var bo = booths[s];
                bool mine = s == Me;
                bool cpu = !mine && CpuRival;
                if (mine) { HandleScratch(bo, dt, owner == s); HandlePads(bo, owner == s); }
                else if (cpu) CpuTick(bo, dt);
                else bo.platterAngle += bo.omega * Mathf.Rad2Deg * dt;
                if (mine || cpu) JudgeMisses(bo, s, mine);
                bo.platter.localRotation = Quaternion.Euler(0, bo.platterAngle, 0);
                for (int i = 0; i < 4; i++)
                {
                    bo.padFlash[i] = Mathf.Max(0f, bo.padFlash[i] - dt * 4f);
                    bo.padRenderers[i].sharedMaterial = kit.Neon(PadColors[i] * (0.45f + bo.padFlash[i] * 1.1f), Env, 0.7f + bo.padFlash[i]);
                    bo.pads[i].localScale = new Vector3(PadSize, 0.012f * (1f - bo.padFlash[i] * 0.5f), PadSize);
                }
                bo.hype = Mathf.Clamp(bo.hype - dt * 1.5f, 0f, 100f);
                if (bo.judgeT > 0f) { bo.judgeT -= dt; if (bo.judgeT <= 0f) bo.judge.text = ""; }
                DrawHighway(bo, s);
                string who = s == Me ? "YOU" : CpuRival ? "CPU" : "RIVAL";
                if (owner == s) bo.turnText.text = "<color=#FFE45C>" + (s == Me ? "YOUR TURN!" : who + "'S TURN") + "</color>";
                else
                {
                    int next = NextTradeOf(s, songBeat);
                    float inBeats = next >= 0 ? TradeStart(next) - songBeat : 99f;
                    bo.turnText.text = next < 0 ? "" : inBeats <= 4f ? $"{who}: GET READY… {Mathf.CeilToInt(inBeats)}" : $"{who}  ·  next turn in {Mathf.CeilToInt(inBeats / 4f)} bars";
                }
                AnimateBeams(bo, s);
            }
            if (CpuRival) booths[Other].hype = cpuHype = Mathf.Clamp(cpuHype - dt * 1.5f, 0, 100);
            AnimateCrowd(dt);
            SendState(false, booths[Me].hype, booths[Me].omega);
            // The last bar: the crowd has picked, and everyone cheers for the winner
            if (songBeat >= SongBeats - 4 && cheerT < 0f) { crowdPick = Leader(); cheerT = 0f; }
            if (songBeat >= SongBeats) GameOver();
        }

        int NextTradeOf(int seat, float beat)
        {
            for (int k = 0; k < Trades; k++) if (TradeOwner(k) == seat && TradeStart(k) > beat) return k;
            return -1;
        }

        // ---------------------------------------------------------------- music

        float EnergyAt(int bar)
        {
            float beat = bar * 4f;
            int k = TradeAt(beat);
            if (beat < IntroBeats) return -1;            // intro: kick and hats
            if (beat >= IntroBeats + Trades * TradeBeats) return 0; // outro
            return k < 2 ? 0 : k < 6 ? 1 : 2;
        }

        /// <summary>Schedules the next sixteenth notes on the audio clock (a little ahead, so they're exactly in time).</summary>
        void Schedule()
        {
            double horizon = AudioSettings.dspTime + 0.2;
            double stepLen = 0.25 / Bps;
            while (true)
            {
                double at = startDsp + scheduledStep * stepLen;
                if (at > horizon) break;
                int step = scheduledStep++;
                if (at < AudioSettings.dspTime - 0.02) continue; // too late (a hitch): skip it
                int bar = step / 16, s = step % 16;
                if (bar * 4 >= SongBeats) continue;
                float e = EnergyAt(bar);
                int chord = (bar - IntroBeats / 4 + 400) % 4;
                bool lastBar = bar * 4 >= SongBeats - 4;
                if (s % 4 == 0 && !(lastBar && s > 0)) Voice(kick, at, 1f);
                if (e >= 0 && s % 4 == 2) Voice(bassClips[chord], at, 0.8f);
                if (e >= 2 && s % 4 == 3) Voice(bassClips[chord], at, 0.45f);
                if (s % 4 == 2) Voice(e >= 2 ? openHat : hat, at, 0.7f);
                else if (e >= 1 && s % 2 == 1) Voice(hat, at, 0.35f);
                if (e >= 1 && (s == 4 || s == 12)) Voice(clap, at, 0.8f);
                if (e >= 1 && (s == 0 || s == 3 || s == 6 || s == 10)) Voice(stabClips[chord], at, 0.55f);
                if (e >= 2)
                {
                    int[] arp = { 0, 2, 4, 2, 5, 4, 2, 1, 0, 2, 4, 6, 5, 4, 2, 4 };
                    Voice(leadClips[(arp[s] + chord * 2) % leadClips.Length], at, 0.5f);
                }
                if (e >= 2 && !dropped && s == 0) { dropped = true; dropSrc.clip = drop; dropSrc.PlayScheduled(at); } // its own voice: it rings for a while
            }
        }

        void Voice(AudioClip clip, double at, float vol)
        {
            var v = voices[voiceNext];
            voiceNext = (voiceNext + 1) % voices.Count;
            v.Stop();
            v.clip = clip;
            v.volume = vol * 0.85f;
            v.PlayScheduled(at);
        }

        // ---------------------------------------------------------------- your hands

        Vector3 TipOf(int h, out bool ok)
        {
            var s = Hand(h);
            ok = s.tracked;
            if (!ok) return default;
            if (s.isController && HandTracking.Instance != null && HandTracking.Instance.TryGetPointer((HandSide)h, out var ray)) return ray.origin + ray.direction * 0.05f;
            return s.indexTip;
        }

        void HandlePads(Booth bo, bool myTurn)
        {
            for (int h = 0; h < 2; h++)
            {
                var tip = TipOf(h, out bool ok);
                if (!ok) { bo.tipYWas[h] = 9f; continue; }
                var p = bo.root.InverseTransformPoint(tip);
                float top = DeckY + 0.018f;
                for (int i = 0; i < 4; i++)
                {
                    var c = bo.pads[i].localPosition;
                    if (Mathf.Abs(p.x - c.x) > PadSize * 0.6f || Mathf.Abs(p.z - c.z) > PadSize * 0.6f) continue;
                    if (p.y < top + 0.015f && bo.tipYWas[h] >= top + 0.015f && p.y > top - 0.08f)
                    {
                        PadHit(bo, i, myTurn, true);
                        Buzz(h, 0.6f, 0.05f);
                    }
                }
                bo.tipYWas[h] = p.y;
            }
        }

        void PadHit(Booth bo, int pad, bool scoring, bool local)
        {
            bo.padFlash[pad] = 1f;
            Play(padClips[pad], pad == 3 ? 0.9f : 0.6f);
            if (local && Versus) SendEvent(EvPad, pad);
            if (!scoring) return;
            // The nearest note in that lane within a quarter beat
            Note best = null;
            float bestErr = 0.26f;
            foreach (var n in bo.notes)
            {
                if (n.done || n.lane != pad + 1) continue;
                float err = Mathf.Abs(songBeat - n.beat);
                if (err < bestErr) { bestErr = err; best = n; }
            }
            if (best == null) return;
            best.done = true;
            bool perfect = bestErr <= 0.12f;
            Award(bo, perfect ? 100 : 60, perfect ? "PERFECT!" : "GOOD", perfect ? Palette.Lemon : Palette.Cyan, perfect ? 6f : 4f, local);
        }

        void Award(Booth bo, int points, string text, Color col, float hype, bool mine)
        {
            if (mine)
            {
                combo++;
                score += Mathf.RoundToInt(points * (1f + Mathf.Min(combo, 20) / 20f));
                if (combo >= 5) text += $"  x{combo}";
                if (combo > 0 && combo % 10 == 0) { var ps = kit.Burst(bo.root, "Confetti", Palette.Pink, Palette.Lemon); ps.transform.localPosition = new Vector3(0, 1.9f, 0.2f); ps.Play(); Destroy(ps.gameObject, 2.5f); }
            }
            else cpuScore += Mathf.RoundToInt(points * 1.3f);
            bo.hype = Mathf.Min(100f, bo.hype + hype);
            if (!mine) cpuHype = bo.hype;
            bo.judge.text = text;
            bo.judge.color = col;
            bo.judgeT = 0.5f;
        }

        void JudgeMisses(Booth bo, int seat, bool mine)
        {
            foreach (var n in bo.notes)
            {
                if (n.done || n.lane == 0) continue;
                if (songBeat > n.beat + 0.26f)
                {
                    n.done = true;
                    if (mine) { combo = 0; if (Versus) SendEvent(EvMiss); }
                    bo.hype = Mathf.Max(0f, bo.hype - 5f);
                    if (!mine) cpuHype = bo.hype;
                    bo.judge.text = "MISS";
                    bo.judge.color = new Color(1f, 0.35f, 0.4f);
                    bo.judgeT = 0.4f;
                }
            }
        }

        void HandleScratch(Booth bo, float dt, bool myTurn)
        {
            var c = bo.platter.parent.localPosition + Vector3.up * 0.045f;
            float top = c.y;
            bool held = false;
            for (int h = 0; h < 2 && !held; h++)
            {
                var s = Hand(h);
                if (!s.tracked) continue;
                var p = bo.root.InverseTransformPoint(s.palm);
                var d = new Vector2(p.x - c.x, p.z - c.z);
                float above = p.y - top;
                bool onIt = d.magnitude < PlatterR + 0.04f && above > -0.04f && above < 0.12f && (Gripping(h) || above < 0.04f);
                if (!onIt) continue;
                held = true;
                float ang = Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg;
                if (!bo.holding || bo.holdHand != h) { bo.holding = true; bo.holdHand = h; bo.holdAngle = ang; }
                float delta = Mathf.DeltaAngle(bo.holdAngle, ang);
                bo.holdAngle = ang;
                // The record moves with your hand (opposite sense: we look at it from above in a turned frame)
                bo.platterAngle -= delta;
                float w = -delta * Mathf.Deg2Rad / Mathf.Max(dt, 1e-4f);
                bo.omega = Mathf.Lerp(bo.omega, w, 0.5f);
                // Scoring: keep the record's dot on the wave (where the line meets the record's edge) as it wiggles
                if (myTurn && ActiveScratch(bo, out float want, out _) && Mathf.Abs(Mathf.DeltaAngle(bo.platterAngle, want)) < ScratchTolerance)
                {
                    bo.scratchGauge += dt;
                    if (bo.scratchGauge > 0.45f)
                    {
                        bo.scratchGauge = 0f;
                        Award(bo, 30, "WICKA WICKA!", Palette.Mint, 2.5f, true);
                    }
                }
                if (Mathf.Abs(delta) > 4f) Buzz(h, Mathf.Clamp01(Mathf.Abs(delta) / 20f) * 0.5f, 0.03f);
            }
            if (!held)
            {
                bo.holding = false;
                bo.holdHand = -1;
                bo.omega = Mathf.Lerp(bo.omega, 3.46f, dt * 4f); // back to 33⅓
                bo.platterAngle += bo.omega * Mathf.Rad2Deg * dt;
            }
            ScratchSound(bo, held);
        }

        void ScratchSound(Booth bo, bool held)
        {
            float rate = bo.omega / 3.46f;
            if (held)
            {
                bo.scratchSrc.pitch = Mathf.Clamp(Mathf.Abs(rate) < 0.08f ? 0.01f : rate, -3f, 3f);
                bo.scratchSrc.volume = Mathf.MoveTowards(bo.scratchSrc.volume, Mathf.Clamp01(Mathf.Abs(rate) * 0.9f), 0.4f);
            }
            else bo.scratchSrc.volume = Mathf.MoveTowards(bo.scratchSrc.volume, 0f, 0.2f);
        }

        const float ScratchTolerance = 25f;

        bool InScratchWindow(Booth bo)
        {
            foreach (var n in bo.notes)
                if (n.lane == 0 && songBeat >= n.beat - 0.25f && songBeat <= n.beat + n.len + 0.25f) return true;
            return false;
        }

        // ---------------------------------------------------------------- the CPU DJ

        void CpuTick(Booth bo, float dt)
        {
            while (cpuPlanNext < cpuPlan.Count && songBeat >= cpuPlan[cpuPlanNext].beat + cpuPlan[cpuPlanNext].err)
            {
                var (beat, lane, hit, err) = cpuPlan[cpuPlanNext++];
                if (!hit) continue;
                if (lane == 0) continue;
                // Mark the note done and score it
                foreach (var n in bo.notes)
                    if (!n.done && n.lane == lane && Mathf.Abs(n.beat - beat) < 0.01f)
                    {
                        n.done = true;
                        bo.padFlash[lane - 1] = 1f;
                        Play(padClips[lane - 1], 0.45f);
                        bool perfect = Mathf.Abs(err) <= 0.12f;
                        Award(bo, perfect ? 100 : 60, perfect ? "PERFECT!" : "GOOD", perfect ? Palette.Lemon : Palette.Cyan, perfect ? 6f : 4f, false);
                        break;
                    }
            }
            // Scratching on its scratch bars
            if (InScratchWindow(bo) && TradeOwner(Mathf.Max(0, TradeAt(songBeat))) == Other)
            {
                bo.omega = Mathf.Sin(Time.time * 18f) * 9f;
                bo.scratchGauge += Mathf.Abs(bo.omega) * dt;
                if (bo.scratchGauge > 1.1f) { bo.scratchGauge = 0f; Award(bo, 30, "WICKA WICKA!", Palette.Mint, 2.5f, false); }
                bo.scratchSrc.pitch = Mathf.Clamp(bo.omega / 3.46f, -3f, 3f);
                bo.scratchSrc.volume = 0.6f;
            }
            else
            {
                bo.omega = Mathf.Lerp(bo.omega, 3.46f, dt * 4f);
                bo.scratchSrc.volume = Mathf.MoveTowards(bo.scratchSrc.volume, 0f, 0.2f);
            }
            bo.platterAngle += bo.omega * Mathf.Rad2Deg * dt;
        }

        // ---------------------------------------------------------------- friend

        protected override void OnFriendState(int seat, int theirScore, float theirTime, float[] extra)
        {
            var bo = booths[Other];
            if (extra.Length > 0) bo.hype = extra[0];
            if (extra.Length > 1)
            {
                bo.omega = extra[1];
                bool scratching = Mathf.Abs(extra[1] - 3.46f) > 1f;
                bo.scratchSrc.pitch = Mathf.Clamp(extra[1] / 3.46f, -3f, 3f);
                bo.scratchSrc.volume = scratching ? Mathf.Clamp01(Mathf.Abs(extra[1]) / 3.46f * 0.6f) : 0f;
            }
        }

        protected override void OnFriendEvent(int seat, byte code, float value)
        {
            var bo = booths[Other];
            if (code == EvPad)
            {
                int pad = Mathf.Clamp((int)value, 0, 3);
                bo.padFlash[pad] = 1f;
                Play(padClips[pad], 0.45f);
                // Their notes: the nearest one counts as hit (just for their screen)
                foreach (var n in bo.notes)
                    if (!n.done && n.lane == pad + 1 && Mathf.Abs(songBeat - n.beat) < 0.3f) { n.done = true; break; }
            }
        }

        // ---------------------------------------------------------------- visuals

        // ---------------------------------------------------------------- the highway (lined up with your decks)

        // A low board running back from the decks: one lane per FX pad, ending ON its pad, and a wide SCRATCH lane
        // ending at the record. Pad notes are tiles that arrive over their pad on the beat. A scratch note is a
        // wavy line: as it reaches the record, turn the record so its yellow dot sits where the line meets the edge.
        const float BoardFarZ = 1.1f, BoardFarRise = 0.38f, BoardStartZ = 0.21f, WaveAmp = 0.09f;
        static float BoardY(float z) => DeckY + 0.035f + BoardFarRise * Mathf.InverseLerp(BoardStartZ, BoardFarZ, z);

        /// <summary>Where lane <paramref name="lane"/>'s notes land (0 = the far edge of the record, 1-4 = over the pads).</summary>
        Vector3 LaneNear(Booth bo, int lane)
        {
            if (lane == 0)
            {
                var c = bo.platter.parent.localPosition;
                return new Vector3(c.x, DeckY + 0.06f, c.z + PlatterR);
            }
            return bo.pads[lane - 1].localPosition + Vector3.up * 0.02f;
        }

        Vector3 LaneFar(Booth bo, int lane)
        {
            var n = LaneNear(bo, lane);
            return new Vector3(n.x, BoardY(BoardFarZ), BoardFarZ);
        }

        /// <summary>A point u of the way up lane <paramref name="lane"/> (0 = where notes land, 1 = the far end), riding the board.</summary>
        Vector3 LanePoint(Booth bo, int lane, float u)
        {
            Vector3 a = LaneNear(bo, lane), b = LaneFar(bo, lane);
            Vector3 p = Vector3.LerpUnclamped(a, b, u);
            if (p.z >= BoardStartZ) p.y = BoardY(p.z) + 0.012f;   // on the board; over the deck it glides down to the pad
            return p;
        }

        void BuildBoard(Booth bo, Color col)
        {
            var g = VisualKit.Group(bo.root, "Highway3D");
            float x0 = LaneNear(bo, 0).x - 0.16f, x1 = LaneNear(bo, 4).x + 0.07f;
            Vector3 s0 = new Vector3((x0 + x1) * 0.5f, BoardY(BoardStartZ), BoardStartZ), s1 = new Vector3((x0 + x1) * 0.5f, BoardY(BoardFarZ), BoardFarZ);
            var rot = Quaternion.LookRotation(s1 - s0, Vector3.up);
            bo.boardRot = rot;
            Vector3 up = rot * Vector3.up;
            VisualKit.Box(g, "Board", (s0 + s1) * 0.5f - up * 0.008f, new Vector3(x1 - x0, 0.01f, (s1 - s0).magnitude), kit.Surface(new Color(0.03f, 0.015f, 0.07f), Color.black, Env, 0.3f, col), rot);
            for (int lane = 0; lane < 5; lane++)
            {
                float x = LaneNear(bo, lane).x, w = lane == 0 ? 0.26f : 0.09f;
                Color lc = lane == 0 ? Palette.White : PadColors[lane - 1];
                Vector3 a = new Vector3(x, BoardY(BoardStartZ), BoardStartZ), b = new Vector3(x, BoardY(BoardFarZ), BoardFarZ);
                VisualKit.Box(g, "Lane", (a + b) * 0.5f, new Vector3(w, 0.003f, (b - a).magnitude), kit.Neon(Color.Lerp(new Color(0.03f, 0.02f, 0.06f), lc, lane == 0 ? 0.18f : 0.3f), Env, 0.9f), rot);
                VisualKit.Box(g, "LaneEnd", a + up * 0.003f, new Vector3(w - 0.01f, 0.004f, 0.01f), kit.Neon(lc, Env, 1.6f), rot);
            }
            foreach (float x in new[] { x0, x1 })
                kit.NeonTube(g, new Vector3(x, BoardY(BoardStartZ) + 0.004f, BoardStartZ), new Vector3(x, BoardY(BoardFarZ) + 0.004f, BoardFarZ), col, Env, 0.008f, halo: false);
            for (int k = 0; k < 5; k++)
            {
                var f = VisualKit.Box(g, "Fret", Vector3.zero, new Vector3(x1 - x0 - 0.01f, 0.002f, 0.005f), kit.Neon(new Color(0.5f, 0.45f, 0.75f), Env, 0.6f), rot).transform;
                f.gameObject.SetActive(false);
                bo.frets.Add(f);
            }
            // where the wave meets the record: the target your dot has to sit on
            bo.target = VisualKit.Primitive(PrimitiveType.Sphere, bo.root, "ScratchTarget", Vector3.zero, Vector3.one * 0.04f, kit.Additive(Palette.White, VisualKit.GlowShape.SoftCircle, Env, 1.4f)).transform;
            kit.Ring(bo.target, "Ring", Vector3.zero, 0.6f, Palette.White, Env, 0.08f);
            bo.target.gameObject.SetActive(false);
        }

        /// <summary>A scratch note's wave: how far across (m) the line is at beat <paramref name="b"/>.</summary>
        static float Wave(Note n, float b) => WaveAmp * Mathf.Sin(2f * Mathf.PI * (n.len >= 3f ? 0.5f : 1f) * (b - n.beat));

        /// <summary>The scratch note playing right now, and the record angle its wave wants (degrees; 0 = the dot pointing up the lane).</summary>
        bool ActiveScratch(Booth bo, out float targetDeg, out float across)
        {
            targetDeg = 0f; across = 0f;
            foreach (var n in bo.notes)
                if (n.lane == 0 && songBeat >= n.beat && songBeat <= n.beat + n.len)
                {
                    across = Wave(n, songBeat);
                    targetDeg = Mathf.Atan2(across, PlatterR) * Mathf.Rad2Deg;
                    return true;
                }
            return false;
        }

        void DrawHighway(Booth bo, int seat)
        {
            foreach (var n in bo.notes)
            {
                float ahead = n.beat - songBeat;
                if (n.lane == 0)
                {
                    // the wave: from where the line is now (or the record's edge) up the lane to its end
                    float b0 = Mathf.Max(n.beat, songBeat), b1 = Mathf.Min(n.beat + n.len, songBeat + BeatsShown);
                    bool show = b1 > b0;
                    if (!show) { if (n.view != null) n.view.gameObject.SetActive(false); continue; }
                    if (n.view == null)
                    {
                        var go = new GameObject("ScratchWave");
                        go.transform.SetParent(bo.root, false);
                        var lr = go.AddComponent<LineRenderer>();
                        lr.useWorldSpace = false;
                        lr.widthMultiplier = 0.016f;
                        lr.numCornerVertices = 2;
                        lr.material = kit.Neon(Palette.White, Env, 2f);
                        lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                        n.view = go.transform;
                    }
                    n.view.gameObject.SetActive(true);
                    var line = n.view.GetComponent<LineRenderer>();
                    int count = Mathf.Clamp(Mathf.CeilToInt((b1 - b0) / 0.06f) + 1, 2, 80);
                    line.positionCount = count;
                    for (int k = 0; k < count; k++)
                    {
                        float b = Mathf.Lerp(b0, b1, k / (float)(count - 1));
                        line.SetPosition(k, LanePoint(bo, 0, (b - songBeat) / BeatsShown) + Vector3.right * Wave(n, b) + Vector3.up * 0.004f);
                    }
                    continue;
                }
                bool visible = !n.done && ahead <= BeatsShown && ahead > -0.3f;
                if (!visible) { if (n.view != null) n.view.gameObject.SetActive(false); continue; }
                if (n.view == null)
                {
                    n.view = VisualKit.Group(bo.root, "Note");   // (the tile is a child: the group's scale is free to animate)
                    VisualKit.Box(n.view, "Tile", Vector3.zero, new Vector3(0.08f, 0.022f, 0.06f), kit.Neon(PadColors[n.lane - 1], Env, 1.8f));
                }
                n.view.gameObject.SetActive(true);
                float u = Mathf.Max(ahead, -0.15f) / BeatsShown;
                n.view.localPosition = LanePoint(bo, n.lane, u);
                n.view.localRotation = u * (LaneFar(bo, n.lane) - LaneNear(bo, n.lane)).magnitude > 0.2f ? bo.boardRot : Quaternion.identity;
                // grows as it comes up the board; shrinks away if you miss it
                n.view.localScale = Vector3.one * (u < 0f ? Mathf.Max(0.2f, 1f + u * 6f) : Mathf.Lerp(1f, 0.5f, Mathf.InverseLerp(0.85f, 1f, u)));
            }
            // the scratch target on the record's edge while a wave is coming through
            bool scratching = ActiveScratch(bo, out float want, out _);
            if (bo.target.gameObject.activeSelf != scratching) bo.target.gameObject.SetActive(scratching);
            if (scratching)
            {
                var c = bo.platter.parent.localPosition;
                float r = PlatterR * 0.86f, a = want * Mathf.Deg2Rad;
                bo.target.localPosition = new Vector3(c.x + Mathf.Sin(a) * r, DeckY + 0.07f, c.z + Mathf.Cos(a) * r);
                bool lined = Mathf.Abs(Mathf.DeltaAngle(bo.platterAngle, want)) < ScratchTolerance;
                bo.target.localScale = Vector3.one * (lined ? 0.06f : 0.04f);
            }
            // beat bars down the board
            float frac = songBeat - Mathf.Floor(songBeat);
            for (int k = 0; k < bo.frets.Count; k++)
            {
                float u = (k + 1f - frac) / BeatsShown;
                bool on = u <= 1f;
                if (bo.frets[k].gameObject.activeSelf != on) bo.frets[k].gameObject.SetActive(on);
                if (on)
                {
                    float z = Mathf.Lerp(BoardStartZ, BoardFarZ, u);
                    bo.frets[k].localPosition = new Vector3((LaneNear(bo, 0).x - 0.16f + LaneNear(bo, 4).x + 0.07f) * 0.5f, BoardY(z) + 0.003f, z);
                }
            }
        }

        void AnimateBeams(Booth bo, int seat)
        {
            float beatPhase = songBeat % 1f;
            for (int k = 0; k < 2; k++)
            {
                float swing = Mathf.Sin((songBeat * 0.5f + k) * Mathf.PI) * 35f;
                var dir = Quaternion.Euler(38f + 10f * Mathf.Sin(songBeat * 0.25f), swing + (k == 0 ? -20f : 20f), 0) * Vector3.forward; // down onto the dance floor
                var origin = new Vector3(k == 0 ? -0.45f : 0.45f, 2.6f, 0.1f);
                bo.beams[k].SetPosition(0, origin);
                bo.beams[k].SetPosition(1, origin + dir * 2.4f);
                bo.beams[k].widthMultiplier = 0.04f + 0.05f * (1f - beatPhase) * (bo.hype / 100f);
            }
        }

        /// <summary>
        /// Each dancer does its own dance on the beat, bigger the more hyped its side is: a bounce with pumping arms,
        /// the frat flick (arms out front, flicking on the beat, swaying side to side), the sprinkler, a kick step,
        /// a fist pump, a side shuffle. Once the crowd has picked a winner, EVERYONE turns to that DJ and jumps with
        /// both arms up (a tie: everyone just jumps).
        /// </summary>
        void AnimateCrowd(float dt)
        {
            float beat = songBeat;
            bool cheering = cheerT >= 0f;
            foreach (var d in crowd)
            {
                float hype = Mathf.Clamp01(booths[d.side].hype / 100f);
                float ph = beat * Mathf.PI + d.phase * 0.15f;            // in time with the music, a touch loose
                float bounce = Mathf.Abs(Mathf.Sin(ph));
                float y = 0f, sway = 0f, yaw = 0f, lean = 0f;
                float upL = 15f, upR = 15f, fwdL = 0f, fwdR = 0f, kickL = 0f, kickR = 0f;
                if (cheering)
                {
                    // Everyone jumps for the winner, arms straight up, facing their booth
                    float j = Mathf.Abs(Mathf.Sin(cheerT * 6.5f + d.phase));
                    y = j * 0.28f;
                    upL = upR = 165f + 10f * Mathf.Sin(cheerT * 13f + d.phase);
                    kickL = kickR = -15f * j;
                    if (crowdPick >= 0)
                    {
                        Vector3 to = new Vector3(SeatX(crowdPick), 0, BoothZ) - d.home;
                        // turn toward the winner's decks (a dancer faces its local -Z; it's built turned 180°)
                        yaw = Mathf.Atan2(-to.x, -to.z) * Mathf.Rad2Deg - 180f;
                    }
                }
                else switch (d.dance)
                {
                    case 0: // bounce, arms pumping higher with the hype
                        y = bounce * (0.03f + 0.14f * hype);
                        upL = upR = Mathf.Lerp(20f, 150f, Mathf.Clamp01(hype * 1.3f)) + 20f * Mathf.Sin(ph);
                        break;
                    case 1: // frat flick: arms out in front, hands flicking down on every beat, swaying side to side
                        y = bounce * 0.03f;
                        fwdL = fwdR = 75f + 35f * Mathf.Pow(Mathf.Abs(Mathf.Sin(ph * 2f)), 4f);
                        upL = upR = 10f;
                        sway = Mathf.Sin(ph) * 0.07f;
                        yaw = Mathf.Sin(ph) * 25f;
                        break;
                    case 2: // the sprinkler: one arm out, the other tick-tocking across
                        upL = 90f;
                        upR = 30f + 60f * Mathf.Repeat(beat * 0.5f + d.phase, 1f);
                        yaw = Mathf.Lerp(-35f, 35f, Mathf.Repeat(beat * 0.5f + d.phase, 1f));
                        y = bounce * 0.02f;
                        break;
                    case 3: // kick step: kick a leg out on each beat, arms swinging the other way
                        float side = Mathf.Sin(ph * 0.5f);
                        kickL = side > 0 ? -55f * bounce : 0f;
                        kickR = side <= 0 ? -55f * bounce : 0f;
                        fwdL = 30f * side; fwdR = -30f * side;
                        y = bounce * 0.05f;
                        break;
                    case 4: // fist pump, one arm punching up on the beat
                        upR = 120f + 50f * bounce * (0.5f + hype);
                        upL = 25f;
                        y = bounce * (0.04f + 0.08f * hype);
                        lean = -6f * bounce;
                        break;
                    default: // side shuffle with a head bob and clapping arms
                        sway = Mathf.Sin(ph * 0.5f) * 0.12f;
                        fwdL = fwdR = 60f;
                        upL = upR = 25f + 15f * bounce;
                        lean = 8f * bounce;
                        y = bounce * 0.02f;
                        break;
                }
                d.t.localPosition = d.home + new Vector3(sway, y, 0);
                d.t.localRotation = Quaternion.Euler(0, 180f + yaw + (cheering ? 0f : 8f * Mathf.Sin(d.phase)), 0);
                d.body.localRotation = Quaternion.Euler(lean, 0, 0);
                d.armL.localRotation = Quaternion.Euler(-fwdL, 0, -upL);
                d.armR.localRotation = Quaternion.Euler(-fwdR, 0, upR);
                d.legL.localRotation = Quaternion.Euler(kickL, 0, 0);
                d.legR.localRotation = Quaternion.Euler(kickR, 0, 0);
            }
        }

        /// <summary>Who's ahead now (seat), or -1 for a tie.</summary>
        int Leader()
        {
            int them = CpuRival ? cpuScore : friendScore;
            return score > them ? Me : score < them ? Other : -1;
        }

        /// <summary>What the crowd calls a seat: you and the CPU solo, P1 and P2 with a friend.</summary>
        string SeatName(int seat) => CpuRival ? (seat == Me ? "YOU" : "THE CPU") : $"P{seat + 1}";

        string CrowdVerdict()
        {
            int w = Leader();
            return w < 0 ? "IT'S A TIE!" : $"{SeatName(w)}{(CpuRival && w == Me ? " WIN" : " WINS")}!";
        }

        protected override void ShowScore()
        {
            int them = CpuRival ? cpuScore : friendScore;
            int trade = TradeAt(songBeat);
            string who = trade < 0 ? "" : TradeOwner(trade) == Me ? "YOUR TURN!" : CpuRival ? "CPU'S TURN" : "RIVAL'S TURN";
            scoreText.text = songBeat < 0 ? "" : trade < 0 ? (songBeat < IntroBeats ? "DROP THE NEEDLE…" : "") : songBeat >= IntroBeats + Trades * TradeBeats ? (songBeat < SongBeats - 4 ? "AND THE CROWD SAYS…" : "<color=#FFE45C>" + CrowdVerdict() + "</color>") : who;
            string rival = CpuRival ? "CPU" : "RIVAL";
            scoresText.text = $"YOU <color=#FFE45C>{score}</color>     ·     <color=#FFE45C>{them}</color> {rival}";
            infoText.text = trade >= 0 && songBeat < IntroBeats + Trades * TradeBeats ? $"TURN {trade + 1} OF {Trades}" : "";
            float lead = (score - them) / (float)Mathf.Max(1, score + them);
            // My side of the meter: seat 0 is on the screen's local +X
            float sign = Me == 0 ? 1f : -1f;
            if (meterKnob != null) meterKnob.localPosition = new Vector3(Mathf.Clamp(lead * sign, -1f, 1f) * 0.95f, -0.13f, -0.015f);
        }

        protected override string FinalText => "<size=70%>THE CROWD SAYS…</size>\n<color=#FFE45C>" + CrowdVerdict() + "</color>";

        protected override string OverLine(bool best)
        {
            if (!CpuRival) return base.OverLine(best);
            string r = score > cpuScore ? "<color=#FFE45C>The crowd picks YOU!</color>" : score < cpuScore ? "The crowd picks THE CPU!" : "The crowd can't decide!";
            return $"{r}   {score} – {cpuScore}" + (best ? "\n<color=#FFE45C>NEW HIGH SCORE!</color>" : "");
        }

        protected override void OnRoundStop()
        {
            foreach (var v in voices) v.Stop();
            dropSrc.Stop();
            foreach (var bo in booths)
            {
                bo.scratchSrc.volume = 0f;
                bo.scratchSrc.Stop();
                bo.judge.text = "";
                bo.turnText.text = "";
                foreach (var n in bo.notes) if (n.view != null) n.view.gameObject.SetActive(false);
            }
        }

        protected override void ShowAttract()
        {
            base.ShowAttract();
            if (scoresText == null) return;
            scoreText.text = "DJ BATTLE";
            scoresText.text = "";
            infoText.text = "Trade turns on the decks. Scratch, tap, hype the crowd!";
        }

        /// <summary>The cheer keeps going for a few seconds after the song, then the crowd settles back down.</summary>
        protected override void LateUpdate()
        {
            base.LateUpdate();
            if (cheerT < 0f || playing) { if (playing && cheerT >= 0f) cheerT += Time.deltaTime; return; }
            cheerT += Time.deltaTime;
            songBeat += Time.deltaTime * Bps;
            AnimateCrowd(Time.deltaTime);
            if (cheerT > 9f) { cheerT = -1f; crowdPick = -1; }
        }

        protected override void AttractTick(float dt)
        {
            // The crowd idles and the records spin
            songBeat += dt * Bps * 0.5f;
            foreach (var bo in booths) { bo.hype = 15f; bo.platterAngle -= 200f * dt; bo.platter.localRotation = Quaternion.Euler(0, bo.platterAngle, 0); }
            AnimateCrowd(dt);
        }

        /// <summary>Editor stills: mid-battle, notes on the screens.</summary>
        public void PreviewPlaying()
        {
            BuildCharts();
            songBeat = TradeStart(2) + 2f;
            booths[0].hype = 80f;
            booths[1].hype = 45f;
            score = 2380;
            cpuScore = 1910;
            for (int s = 0; s < 2; s++) { DrawHighway(booths[s], s); AnimateBeams(booths[s], s); booths[s].turnText.text = s == 0 ? "<color=#FFE45C>YOUR TURN!</color>" : "CPU  ·  next turn in 3 bars"; }
            booths[0].judge.text = "PERFECT!  x12";
            AnimateCrowd(0f);
            ShowScore();
        }
    }
}
