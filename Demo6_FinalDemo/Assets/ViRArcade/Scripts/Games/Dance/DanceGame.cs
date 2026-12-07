using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace ViR.Dance
{
    /// <summary>
    /// DANCE REVOLUTION, Just Dance style, for one or two players. Walk up to the song-select kiosk at the
    /// front of the stage and press P1 START (or P2 START): pick a song and a level on the kiosk's screen,
    /// press START again, and step onto your platform's balance board. Copy the dancer on the big screen:
    /// they groove on the beat (disco points, rolls, raise-the-roof) and mirror you like a dance mirror.
    /// Each move lands on a beat; you're judged on how close both hands get to the move and whether your
    /// weight's on the right side of the board. PERFECT / GREAT / GOOD, combos, a 1,000,000-point scale,
    /// a grade and a best per song and level. Both players' scores are on the screen.
    ///
    /// Two players: the other player presses the other START. Whoever presses START on the song select
    /// starts the song for both of you.
    ///
    /// Steps come through <see cref="IStepInput"/> (the headset now; the balance board can plug in later).
    /// Lives on the dance stage; local space = the stage (the play spot between the two platforms; you face -Z).
    /// </summary>
    public class DanceGame : MonoBehaviour, IArcadeGame, IStartable, IHasStartButtons, ISharedGame
    {
        /// <summary>Each platform's centre is this far to the side of the stage centre (P1 on +X, your left).</summary>
        public const float PadX = 1.0f;
        const EnvironmentId Env = EnvironmentId.Dance;
        const EnvironmentId UI = EnvironmentId.UI;
        const float AudioLatency = 0.04f;           // what you hear lags the sample clock a little on Quest
        const float ShowAhead = 1.3f;               // rings appear this long before a move
        const float CoachLead = 0.12f;              // the dancer hits each pose this much before the beat
        const float CoachHeadY = 1.55f, WeightShift = 0.1f, BoardTop = 0.055f;
        const float ScreenZ = -2.17f;               // just in front of the big screen (stage space)
        static readonly Vector3 CoachAt = new Vector3(0, 0.86f, -2.15f);
        static readonly Vector3 CoachScale = new Vector3(0.75f, 0.75f, 0.3f); // flat, like a figure on the screen
        static readonly Vector3 KioskAt = new Vector3(0, 0, -0.85f);
        static readonly Color[] HandCol = { Palette.Pink, Palette.Lemon }; // your left, your right
        static readonly Color[] SeatCol = { Palette.Pink, Palette.Cyan };
        static readonly Quaternion FaceYou = Quaternion.Euler(0, 180, 0);

        public IStepInput steps = new HeadStepInput();
        readonly IStepInput headSteps = new HeadStepInput();

        // ---- built once
        VisualKit kit;
        Transform pad;
        WorldPanel menu;
        Vector3 bodyPos;
        readonly List<PokeButton> songButtons = new List<PokeButton>();
        readonly PokeButton[] levelButtons = new PokeButton[3];
        PokeButton startButton, againButton, songsButton;
        readonly PokeButton[] seatStart = new PokeButton[2];
        public PokeButton[] StartButtons => seatStart;
        public bool StartsOnEnter => false; // the first START opens the song select
        TextMeshPro hudTitle, hudMove;
        readonly TextMeshPro[] seatLabel = new TextMeshPro[2], seatScore = new TextMeshPro[2], seatCombo = new TextMeshPro[2], seatJudge = new TextMeshPro[2];
        readonly float[] judgeShow = new float[2];
        AudioSource music, preview, sfx;
        AudioClip tick, cheer, menuMove;
        List<DanceSong> songs;
        // the dancer (on the big screen, standing on a balance board)
        Transform coach, coachHead;
        Transform spine, shoulders, hips, upperL, foreL, upperR, foreR, thighL, shinL, thighR, shinR;
        Transform gloveL, gloveR;
        readonly Renderer[] coachPlate = new Renderer[2];
        // your hand rings and the balance boards' foot plates
        readonly Transform[] ring = new Transform[2], approach = new Transform[2];
        Vector3 approachScale;
        readonly Renderer[] ringR = new Renderer[2];
        readonly Material[] ringDim = new Material[2], ringLit = new Material[2];
        readonly Renderer[][] boardPlate = new Renderer[2][];
        Material plateOff, plateHere, plateWant, plateBoth;

        // ---- per play
        enum Phase { Idle, Select, WaitBoard, Playing, Results }
        Phase phase = Phase.Idle;
        GameContext ctx;
        bool paused;
        int songIndex, level = 1;
        DanceSong song;
        List<MoveCue> cues = new List<MoveCue>();
        readonly List<float> best = new List<float>();
        readonly List<bool> judged = new List<bool>();
        float songTime;
        float points;
        int combo, maxCombo;
        readonly int[] counts = new int[4];
        float ringFlash;
        float previewUntil;
        readonly float[] rumbleUntil = new float[2];
        readonly Dictionary<Pulse, float> pulseSpeeds = new Dictionary<Pulse, float>();
        float ambienceWas = -1f;
        Vector3 centre;     // where you stand on your board (stage space)
        bool calibrated;
        float eye = 1.6f, bodyScale = 1f;
        int mySeat;
        // your friend (two players)
        bool friendPlaying;
        int friendScore, friendSeat = 1;
        float sendAt;

        static int Selected(int count, int i) => Mathf.Clamp(i, 0, Mathf.Max(0, count - 1));
        static float SeatX(int seat) => seat == 0 ? PadX : -PadX;

        // ---------------------------------------------------------------- build

        public void Build(VisualKit k, Transform stagePad)
        {
            kit = k;
            pad = stagePad;
            songs = DanceSong.LoadAll();

            music = gameObject.AddComponent<AudioSource>();
            music.playOnAwake = false;
            preview = gameObject.AddComponent<AudioSource>();
            preview.playOnAwake = false;
            preview.loop = true;
            sfx = gameObject.AddComponent<AudioSource>();
            sfx.playOnAwake = false;
            tick = Mini.MiniAudio.Tone(84, 0.12f, 20f);
            menuMove = Mini.MiniAudio.Tone(76, 0.1f, 25f);
            cheer = Mini.MiniAudio.Arp(new[] { 72, 76, 79, 84, 88 }, 0.07f);

            plateOff = kit.Surface(new Color(0.75f, 0.76f, 0.8f), Color.black, Env, 0.5f, Color.white);
            plateHere = kit.Neon(Palette.Cyan * 0.7f, Env, 0.9f);
            plateWant = kit.Neon(Palette.Lemon, Env, 2f);
            plateBoth = kit.Neon(Palette.Mint, Env, 2.2f);

            BuildCoach();
            BuildPlayfield();
            BuildKiosk();
            BuildHud();
            ShowAttract();
            PoseCoach(DanceMoves.Rest.left, DanceMoves.Rest.right, 0f, 0f);
        }

        // ---------------------------------------------------------------- balance boards

        /// <summary>
        /// A balance-board replica: a white rounded board with a grey plate for each foot. The plates light up
        /// to show where your weight goes (left plate, right plate, or both for the centre).
        /// </summary>
        Renderer[] BuildBoard(Transform parent, string name, Vector3 pos) =>
            BalanceBoardModel.Build(kit, parent, name, pos, Env, plateOff); // plate 0 on +X (your left), plate 1 on -X (your right)

        /// <summary>Light a board's plates: where you should be (want) and where you are (here). -1 left, 0 both, +1 right; 99 = none.</summary>
        void LightBoard(Renderer[] plates, int want, int here)
        {
            for (int p = 0; p < 2; p++)
            {
                int side = p == 0 ? -1 : 1;
                bool w = want == 0 || want == side, h = here == 0 || here == side;
                if (want == 99) w = false;
                if (here == 99) h = false;
                plates[p].sharedMaterial = w && h ? plateBoth : w ? plateWant : h ? plateHere : plateOff;
            }
        }

        // ---------------------------------------------------------------- the dancer

        void BuildCoach()
        {
            coach = VisualKit.Group(pad, "Coach", CoachAt);
            coach.localScale = CoachScale;
            var body = kit.Neon(Palette.Cyan, Env, 1.5f);
            var joint = kit.Neon(Palette.Purple, Env, 1.2f);
            Transform Limb(string n, float thick, Material m) =>
                VisualKit.Primitive(PrimitiveType.Cylinder, coach, n, Vector3.zero, new Vector3(thick, 0.1f, thick), m).transform;
            spine = Limb("Spine", 0.1f, body);
            shoulders = Limb("Shoulders", 0.07f, body);
            hips = Limb("Hips", 0.07f, body);
            upperL = Limb("UpperArmL", 0.065f, body); foreL = Limb("ForearmL", 0.055f, body);
            upperR = Limb("UpperArmR", 0.065f, body); foreR = Limb("ForearmR", 0.055f, body);
            thighL = Limb("ThighL", 0.08f, body); shinL = Limb("ShinL", 0.07f, body);
            thighR = Limb("ThighR", 0.08f, body); shinR = Limb("ShinR", 0.07f, body);
            coachHead = VisualKit.Primitive(PrimitiveType.Sphere, coach, "Head", Vector3.zero, Vector3.one * 0.24f, joint).transform;
            kit.Halo(coachHead, Vector3.zero, 2.2f, Palette.Cyan, Env, 0.5f);
            // Gloves in your hand colours: the one on your left of the screen is the hand you use on your left
            gloveL = VisualKit.Primitive(PrimitiveType.Sphere, coach, "GloveL", Vector3.zero, Vector3.one * 0.12f, kit.Neon(HandCol[0], Env, 2f)).transform;
            gloveR = VisualKit.Primitive(PrimitiveType.Sphere, coach, "GloveR", Vector3.zero, Vector3.one * 0.12f, kit.Neon(HandCol[1], Env, 2f)).transform;
            kit.Halo(gloveL, Vector3.zero, 2.5f, HandCol[0], Env, 0.7f);
            kit.Halo(gloveR, Vector3.zero, 2.5f, HandCol[1], Env, 0.7f);
            // The dancer stands on a balance board too, so you can see where their weight goes
            var plates = BuildBoard(coach, "CoachBoard", Vector3.zero);
            coachPlate[0] = plates[0];
            coachPlate[1] = plates[1];
        }

        static void SetLimb(Transform t, Vector3 a, Vector3 b)
        {
            Vector3 d = b - a;
            float len = d.magnitude;
            t.localPosition = (a + b) * 0.5f;
            t.localRotation = len > 1e-4f ? Quaternion.FromToRotation(Vector3.up, d / len) : Quaternion.identity;
            var s = t.localScale;
            t.localScale = new Vector3(s.x, len * 0.5f, s.z);
        }

        /// <summary>
        /// Pose the dancer. They face you and mirror you, so a point in your frame (x = your right) goes to the
        /// same side of the screen as you see it: x flips (you face -Z, they face +Z), forward stays toward you.
        /// stepX shifts their weight over one foot (-1 your left, +1 your right); bob dips their knees.
        /// </summary>
        void PoseCoach(Vector3 left, Vector3 right, float stepX, float bob)
        {
            float shift = -stepX * WeightShift;
            Vector3 headC = new Vector3(shift * 1.3f, CoachHeadY - bob, 0f);
            Vector3 C(Vector3 v) => headC + new Vector3(-v.x, v.y, v.z);
            Vector3 neck = C(new Vector3(0, -0.2f, 0));
            Vector3 pelvis = new Vector3(shift, CoachHeadY - 0.78f - bob, 0f);
            Vector3 sL = C(new Vector3(-0.19f, -0.27f, 0)), sR = C(new Vector3(0.19f, -0.27f, 0));
            Vector3 hL = pelvis + new Vector3(0.11f, -0.02f, 0), hR = pelvis + new Vector3(-0.11f, -0.02f, 0);
            // Feet on the board's plates; the foot your weight leaves lifts a little
            Vector3 fL = new Vector3(0.17f, BoardTop + Mathf.Max(0f, stepX) * 0.06f, 0f);
            Vector3 fR = new Vector3(-0.17f, BoardTop + Mathf.Max(0f, -stepX) * 0.06f, 0f);
            coachHead.localPosition = headC;
            SetLimb(spine, neck, pelvis);
            SetLimb(shoulders, sL, sR);
            SetLimb(hips, hL, hR);
            Arm(sL, C(left), -1f, upperL, foreL, gloveL);
            Arm(sR, C(right), 1f, upperR, foreR, gloveR);
            Leg(hL, fL, thighL, shinL);
            Leg(hR, fR, thighR, shinR);
        }

        void Arm(Vector3 shoulder, Vector3 hand, float side, Transform upper, Transform fore, Transform glove)
        {
            const float seg = 0.31f;
            Vector3 d = hand - shoulder;
            if (d.magnitude > seg * 2f * 0.98f) { d = d.normalized * seg * 2f * 0.98f; hand = shoulder + d; }
            // Elbow bends down and out (out = away from the body, which is -x for your right side on the dancer)
            Vector3 bend = Vector3.ProjectOnPlane(new Vector3(-side * 0.7f, -1f, -0.2f), d.normalized).normalized;
            float h = Mathf.Sqrt(Mathf.Max(0f, seg * seg - d.sqrMagnitude * 0.25f));
            Vector3 elbow = shoulder + d * 0.5f + bend * h;
            SetLimb(upper, shoulder, elbow);
            SetLimb(fore, elbow, hand);
            glove.localPosition = hand;
        }

        static void Leg(Vector3 hip, Vector3 foot, Transform thigh, Transform shin)
        {
            const float seg = 0.42f;
            Vector3 d = foot - hip;
            if (d.magnitude > seg * 2f * 0.995f) { d = d.normalized * seg * 2f * 0.995f; foot = hip + d; }
            float h = Mathf.Sqrt(Mathf.Max(0f, seg * seg - d.sqrMagnitude * 0.25f));
            Vector3 knee = hip + d * 0.5f + Vector3.forward * h; // knees bend toward you
            SetLimb(thigh, hip, knee);
            SetLimb(shin, knee, foot);
        }

        // ---------------------------------------------------------------- rings + boards

        void BuildPlayfield()
        {
            for (int h = 0; h < 2; h++)
            {
                ringDim[h] = kit.Neon(HandCol[h] * 0.55f, Env, 0.8f);
                ringLit[h] = kit.Neon(HandCol[h], Env, 2.4f);
                ring[h] = VisualKit.Group(pad, h == 0 ? "RingL" : "RingR");
                var r = kit.Ring(ring[h], "Ring", Vector3.zero, 0.11f, HandCol[h], Env, 0.012f);
                r.transform.localRotation = Quaternion.Euler(90, 0, 0);
                ringR[h] = r.GetComponent<Renderer>();
                kit.Halo(ring[h], Vector3.zero, 0.3f, HandCol[h], Env, 0.6f);
                var ap = kit.Ring(ring[h], "Approach", Vector3.zero, 0.11f, Palette.White, Env, 0.006f);
                ap.transform.localRotation = Quaternion.Euler(90, 0, 0);
                approach[h] = ap.transform;
                approachScale = ap.transform.localScale;
                ring[h].gameObject.SetActive(false);
            }
            for (int s = 0; s < 2; s++)
            {
                boardPlate[s] = BuildBoard(pad, "BalanceBoard_P" + (s + 1), new Vector3(SeatX(s), 0.02f, 0));
                LightBoard(boardPlate[s], 99, 99);
            }
        }

        /// <summary>A point in your frame (relative to your head, x = your right) in stage space.</summary>
        Vector3 YouToPad(Vector3 head, Vector3 v) => new Vector3(head.x - v.x * bodyScale, eye + v.y * bodyScale, head.z - v.z * bodyScale);

        Vector3 HeadOnPad()
        {
            var cam = Camera.main;
            return cam != null ? pad.InverseTransformPoint(cam.transform.position) : new Vector3(centre.x, eye, centre.z);
        }

        // ---------------------------------------------------------------- the kiosk

        /// <summary>
        /// The song-select kiosk at the front of the stage, between the platforms: a waist-high console with a
        /// tilted touch screen (songs, levels, START) and the two players' START buttons on its wings.
        /// </summary>
        void BuildKiosk()
        {
            var kiosk = VisualKit.Group(pad, "Kiosk", KioskAt);
            var dark = kit.Surface(new Color(0.08f, 0.04f, 0.14f), Color.black, Env, 0.7f, Palette.Pink);
            VisualKit.Box(kiosk, "Pedestal", new Vector3(0, 0.45f, -0.02f), new Vector3(0.5f, 0.9f, 0.3f), dark);
            VisualKit.Box(kiosk, "Foot", new Vector3(0, 0.02f, 0), new Vector3(0.7f, 0.04f, 0.42f), dark);
            VisualKit.Box(kiosk, "Deck", new Vector3(0, 0.925f, 0), new Vector3(1.6f, 0.05f, 0.36f), dark);
            kit.NeonTube(kiosk, new Vector3(-0.8f, 0.952f, 0.18f), new Vector3(0.8f, 0.952f, 0.18f), Palette.Cyan, Env, 0.01f, halo: false);
            kit.NeonTube(kiosk, new Vector3(0, 0.06f, 0.136f), new Vector3(0, 0.88f, 0.136f), Palette.Pink, Env, 0.01f, halo: false);

            // The touch screen, tilted back like an arcade console
            var holder = VisualKit.Group(kiosk, "ScreenHolder", new Vector3(0, 1.17f, -0.02f), FaceYou * Quaternion.Euler(40, 0, 0));
            holder.localScale = Vector3.one * 0.8f;
            VisualKit.Box(holder, "Bezel", new Vector3(0, 0, 0.035f), new Vector3(1.25f, 0.9f, 0.04f), dark);
            menu = WorldPanel.Create(kit, holder, "SongSelect", Palette.Pink, 1.15f, 0.8f);
            for (int i = 0; i < songs.Count && i < 6; i++)
            {
                int idx = i;
                float x = (i % 2 == 0 ? -0.27f : 0.27f), y = 0.2f - (i / 2) * 0.095f;
                var b = Pill(songs[i].title, x, y, songs[i].Accent, 0.5f);
                b.Pressed += () => { if (phase == Phase.Select) Choose(idx, true); };
                songButtons.Add(b);
            }
            bodyPos = new Vector3(0, 0.2f - Mathf.CeilToInt(songs.Count / 2f) * 0.095f - 0.03f, -0.005f);
            menu.body.transform.localPosition = bodyPos;
            for (int i = 0; i < 3; i++)
            {
                int lv = i;
                levelButtons[i] = Pill(DanceSong.LevelNames[i], -0.34f + i * 0.34f, -0.2f, i == 0 ? Palette.Mint : i == 1 ? Palette.Lemon : Palette.Pink, 0.3f);
                levelButtons[i].Pressed += () => { if (phase == Phase.Select) { level = lv; sfx.PlayOneShot(menuMove, 0.5f); RefreshMenu(); SendPick(); } };
            }
            startButton = Pill("START", 0, -0.31f, Palette.Cyan, 0.5f);
            startButton.Pressed += () => { if (phase == Phase.Select) StartSong(true); };
            againButton = Pill("PLAY AGAIN", -0.22f, -0.31f, Palette.Cyan, 0.4f);
            againButton.Pressed += () => { if (phase == Phase.Results) StartSong(true); };
            songsButton = Pill("SONGS", 0.22f, -0.31f, Palette.Pink, 0.3f);
            songsButton.Pressed += () => { if (phase == Phase.Results) ShowSelect(); };

            // P1 START on your left wing, P2 START on your right
            for (int s = 0; s < 2; s++)
                seatStart[s] = StartButton.Build(kit, kiosk, new Vector3(s == 0 ? 0.64f : -0.64f, 0.97f, 0.02f), Quaternion.identity, Env, SeatCol[s], s == 0 ? "P1 START" : "P2 START");
            // HOW TO PLAY on the pedestal's front, its sign standing off the kiosk's left wing
            HowToPlay.AttachAt(kit, kiosk, kiosk, new Vector3(0.16f, 0.78f, 0.137f), Quaternion.identity,
                new Vector3(1.25f, 1.45f, 0.05f), new Vector3(0, 0, 1.5f), Env, Palette.Pink, "DANCE", () => new[]
                {
                    "Pick a song and a level on the screen, then press START",
                    "Copy the dancer: reach your hands to the glowing targets and move the way the trails show",
                    "Moves are judged by your arm positions and swings, so big clear moves score best",
                    "On a Wii board: step left / right when the floor arrows light (it calibrates first)",
                    "On the beat = PERFECT; keep it up for a combo",
                    "A friend can join with P2 START on the other wing",
                });
        }

        PokeButton Pill(string text, float x, float y, Color col, float width)
        {
            var go = VisualKit.Primitive(PrimitiveType.Cylinder, menu.transform, "Btn_" + text, new Vector3(x, y, -0.008f), new Vector3(width, 0.006f, 0.07f),
                kit.Neon(col, UI, 0.9f), Quaternion.Euler(90, 0, 0));
            var b = go.AddComponent<PokeButton>();
            b.radius = 0.04f;
            b.label = VisualKit.Text(menu.transform, text, new Vector3(x, y, -0.02f), 0.03f, Palette.Deep, width, true);
            b.label.textWrappingMode = TextWrappingModes.NoWrap;
            return b;
        }

        void SetShown(PokeButton b, bool on)
        {
            b.gameObject.SetActive(on);
            if (b.label != null) b.label.gameObject.SetActive(on);
        }

        void ShowButtons(bool select, bool results)
        {
            foreach (var b in songButtons) SetShown(b, select);
            foreach (var b in levelButtons) SetShown(b, select);
            SetShown(startButton, select);
            SetShown(againButton, results);
            SetShown(songsButton, results);
        }

        /// <summary>The kiosk between games.</summary>
        void ShowAttract()
        {
            ShowButtons(false, false);
            menu.body.transform.localPosition = new Vector3(0, 0.02f, -0.005f);
            menu.Set("DANCE REVOLUTION", "One or two players\n\nPress <color=#FF7AD9>P1 START</color> or <color=#5CE1FF>P2 START</color>", "Copy the dancer on the big screen");
            menu.ShowImmediate();
            for (int s = 0; s < 2; s++) { seatLabel[s].text = ""; seatScore[s].text = ""; seatCombo[s].text = ""; seatJudge[s].text = ""; }
            hudTitle.text = hudMove.text = "";
        }

        // ---------------------------------------------------------------- the big screen

        void BuildHud()
        {
            TextMeshPro T(string n, Vector3 p, float size, Color c, float w, Color? glow = null)
            {
                var t = VisualKit.Text(pad, "", p, size, c, w, true, glow);
                t.name = n;
                t.transform.localRotation = FaceYou;
                return t;
            }
            hudTitle = T("SongTitle", new Vector3(0, 2.48f, ScreenZ), 0.05f, Palette.Cream, 1.6f);
            hudMove = T("MoveName", new Vector3(0, 2.38f, ScreenZ), 0.07f, Palette.White, 2.2f, Palette.Cyan);
            hudMove.textWrappingMode = TextWrappingModes.NoWrap;
            hudTitle.textWrappingMode = TextWrappingModes.NoWrap;
            for (int s = 0; s < 2; s++)
            {
                float x = SeatX(s) * 1.05f;
                seatLabel[s] = T("Label_P" + (s + 1), new Vector3(x, 2.36f, ScreenZ), 0.07f, SeatCol[s], 0.8f);
                seatScore[s] = T("Score_P" + (s + 1), new Vector3(x, 2.2f, ScreenZ), 0.1f, Palette.Lemon, 0.8f, Palette.Purple);
                seatCombo[s] = T("Combo_P" + (s + 1), new Vector3(x, 2.06f, ScreenZ), 0.05f, Palette.Lemon, 0.8f);
                seatJudge[s] = T("Judge_P" + (s + 1), new Vector3(x, 1.65f, ScreenZ), 0.085f, Palette.White, 0.8f, Palette.Purple);
            }
        }

        void ShowSeats()
        {
            for (int s = 0; s < 2; s++)
            {
                bool me = s == mySeat, them = !me && Versus;
                seatLabel[s].text = me ? $"P{s + 1}  <size=70%>YOU</size>" : them ? $"P{s + 1}" : "";
                if (!me && !them) { seatScore[s].text = seatCombo[s].text = seatJudge[s].text = ""; }
            }
        }

        // ---------------------------------------------------------------- IArcadeGame

        public void Begin(GameContext c)
        {
            ctx = c;
            paused = false;
            mySeat = ctx.secondPlayer ? 1 : 0;
            friendSeat = 1 - mySeat;
            friendPlaying = false;
            var cam = Camera.main;
            eye = cam != null ? Mathf.Clamp(pad.InverseTransformPoint(cam.transform.position).y, 1.0f, 2.0f) : 1.6f;
            if (ctx.environment != null && ctx.environment.ambience != null)
            {
                ambienceWas = ctx.environment.ambienceVolume;
                ctx.environment.ambienceVolume = 0f;
                ctx.environment.ambience.volume = 0f; // the songs are the music now
            }
            Hook();
            ShowSelect();
        }

        public void SetPaused(bool p)
        {
            paused = p;
            if (p) { music.Pause(); preview.Pause(); }
            else
            {
                if (phase == Phase.Playing) music.UnPause();
                else if (phase == Phase.Select) preview.UnPause();
            }
        }

        /// <summary>A START on the kiosk: start the chosen song (or play it again from the results).</summary>
        public void StartPressed()
        {
            if (paused || ctx == null) return;
            if (phase == Phase.Select || phase == Phase.Results) StartSong(true);
            else if (phase == Phase.WaitBoard) { boardSkip = true; StartSong(true); }   // START again: dance without the board
        }

        bool boardSkip;

        /// <summary>A Wii board is connected but you're not on it (or it hasn't been calibrated to you yet).</summary>
        bool MustWaitForBoard()
        {
            var b = BalanceBoard.Instance;
            if (boardSkip || b == null || b.Status != BalanceBoard.State.Connected || !b.Live) return false;
            var m = b.Motion;
            return !m.OnBoard || !m.Calibrated || m.Calibrating || m.NewRider;
        }

        /// <summary>Waiting for you on the board: the kiosk walks you through calibrating it, then the song starts.</summary>
        void WaitBoardTick()
        {
            var b = BalanceBoard.Instance;
            if (b == null || !b.Live) { StartSong(true); return; }
            var m = b.Motion;
            if (m.OnBoard && (!m.Calibrated || m.NewRider) && !m.Calibrating) m.BeginCalibration();
            if (m.Calibrating)
            {
                int bars = Mathf.RoundToInt(m.CalibProgress * 10f);
                menu.Set($"CALIBRATING  {Mathf.Clamp(m.CalibStep, 1, 4)}/4",
                    $"<color=#FFE45C>{m.CalibPrompt}</color>\n<color=#7CFFB2>{new string('|', bars)}</color><color=#555577>{new string('|', 10 - bars)}</color>",
                    "Press START to dance without the board");
                return;
            }
            if (!m.OnBoard)
            {
                menu.Set("WAITING…", $"Waiting for player to stand on board…\n<size=80%>Step onto the P{mySeat + 1} board</size>", "Press START to dance without the board");
                return;
            }
            StartSong(true);
        }

        public void End()
        {
            StopSong();
            preview.Stop();
            for (int s = 0; s < 2; s++) LightBoard(boardPlate[s], 99, 99);
            LightBoard(coachPlate, 99, 99);
            PoseCoach(DanceMoves.Rest.left, DanceMoves.Rest.right, 0f, 0f);
            if (ctx?.environment != null && ambienceWas >= 0f)
            {
                ctx.environment.ambienceVolume = ambienceWas;
                if (ctx.environment.ambience != null) ctx.environment.ambience.volume = ambienceWas;
            }
            Unhook();
            phase = Phase.Idle;
            ctx = null;
            ShowAttract();
        }

        public void Tick()
        {
            if (paused || ctx == null) return;
            float dt = Time.deltaTime;
            switch (phase)
            {
                case Phase.Select:
                    if (song != null && preview.isPlaying && preview.time > previewUntil) preview.time = song.preview;
                    break;
                case Phase.Playing:
                    PlayTick(dt);
                    break;
                case Phase.WaitBoard:
                    WaitBoardTick();
                    break;
            }
            if (phase == Phase.Select || phase == Phase.Results)
            {
                // The dancer grooves to the preview while you choose: a little bounce and sway
                float beat = song != null ? Time.time * song.bpm / 60f : Time.time * 2f;
                DanceMoves.HandsAt(new DanceMove("", Motion.Swing, new Vector3(-0.24f, -0.68f, 0.1f), new Vector3(0.2f, -0.72f, 0.1f),
                    new Vector3(-0.2f, -0.72f, 0.1f), new Vector3(0.24f, -0.68f, 0.1f), 0), beat, out var l, out var r);
                PoseCoach(l, r, Mathf.Sin(beat * Mathf.PI * 0.5f) * 0.3f, Mathf.Abs(Mathf.Sin(beat * Mathf.PI)) * 0.04f);
            }
            for (int s = 0; s < 2; s++)
                if (judgeShow[s] > 0) { judgeShow[s] -= dt; if (judgeShow[s] <= 0) seatJudge[s].text = ""; }
            for (int h = 0; h < 2; h++)
                if (rumbleUntil[h] > 0 && Time.time > rumbleUntil[h])
                {
                    rumbleUntil[h] = 0;
                    OVRInput.SetControllerVibration(0, 0, h == 0 ? OVRInput.Controller.LTouch : OVRInput.Controller.RTouch);
                }
            if (Versus && Time.time > sendAt) SendScore(4);
        }

        // ---------------------------------------------------------------- song select

        void ShowSelect()
        {
            StopSong();
            phase = Phase.Select;
            ShowButtons(true, false);
            menu.body.transform.localPosition = bodyPos;
            menu.ShowImmediate();
            ShowTargets(false);
            ShowSeats();
            for (int s = 0; s < 2; s++) { seatScore[s].text = seatCombo[s].text = seatJudge[s].text = ""; }
            hudTitle.text = hudMove.text = "";
            if (songs.Count == 0) { menu.Set("NO SONGS", "Run Tools/dance_music/make_songs.py", ""); return; }
            Choose(Selected(songs.Count, songIndex), false);
        }

        void Choose(int i, bool share)
        {
            songIndex = i;
            song = songs[i];
            sfx.PlayOneShot(menuMove, 0.5f);
            preview.clip = song.clip;
            preview.time = song.preview;
            preview.volume = 0.8f;
            preview.Play();
            previewUntil = song.preview + 12f;
            RefreshMenu();
            if (share) SendPick();
        }

        void RefreshMenu()
        {
            if (song == null) return;
            for (int i = 0; i < songButtons.Count; i++) songButtons[i].transform.localScale = new Vector3(i == songIndex ? 0.56f : 0.5f, 0.006f, i == songIndex ? 0.085f : 0.07f);
            for (int i = 0; i < 3; i++) levelButtons[i].transform.localScale = new Vector3(i == level ? 0.34f : 0.3f, 0.006f, i == level ? 0.085f : 0.07f);
            int top = song.Best(level);
            menu.Set("PICK A SONG",
                $"<b>{song.title}</b>  ·  {song.bpm:0} BPM  ·  LEVEL {song.Rating(level)}\n" +
                $"<size=80%>{DanceMoves.Cues(song.Chart(level), level).Count} moves  ·  " + (top > 0 ? $"BEST {top:N0} ({song.BestGrade(level)})" : "not played yet") + "</size>\n" +
                "<size=75%><color=#5CE1FF>" + (Versus ? "Either player's START starts it for both of you" : $"Press START, then step onto the P{mySeat + 1} board") + "</color></size>",
                ""); // (the hint line would sit under the START pill)
        }

        void ShowTargets(bool on)
        {
            if (!on) foreach (var r in ring) r.gameObject.SetActive(false);
        }

        // ---------------------------------------------------------------- playing

        void StartSong(bool share)
        {
            if (song == null) return;
            if (share && MustWaitForBoard())
            {
                ShowButtons(false, false);
                phase = Phase.WaitBoard;
                WaitBoardTick();
                return;
            }
            boardSkip = false;
            preview.Stop();
            ShowButtons(false, false);
            menu.body.transform.localPosition = new Vector3(0, 0.02f, -0.005f);
            menu.Set("NOW PLAYING", $"<b>{song.title}</b>\n{DanceSong.LevelNames[level]}", $"Dance on the P{mySeat + 1} board!");
            if (share && Versus) Send(new[] { MsgStart, (byte)songIndex, (byte)level });
            cues = DanceMoves.Cues(song.Chart(level), level);
            judged.Clear(); best.Clear();
            for (int i = 0; i < cues.Count; i++) { judged.Add(false); best.Add(0f); }
            points = 0; combo = maxCombo = 0;
            for (int i = 0; i < 4; i++) counts[i] = 0;
            songTime = 0f;
            // Your board is the centre spot until you're standing on it (checked just before the first move)
            Vector3 head = HeadOnPad();
            eye = Mathf.Clamp(head.y, 1.0f, 2.0f);
            bodyScale = Mathf.Clamp(eye / 1.6f, 0.8f, 1.15f);
            centre = new Vector3(SeatX(mySeat), 0, 0);
            calibrated = false;
            steps = BoardStepInput.Best(headSteps); // the balance board when it's connected, else the headset
            steps.Begin(pad, centre);
            ShowTargets(true);
            ShowSeats();
            seatScore[mySeat].text = "0";
            if (Versus) seatScore[friendSeat].text = "0";
            music.clip = song.clip;
            music.volume = 1f;
            music.time = 0f;
            music.Play();
            SetBeat(song.bpm);
            hudTitle.text = song.title + "  ·  " + DanceSong.LevelNames[level];
            phase = Phase.Playing;
        }

        float Beats(float seconds) => seconds * song.bpm / 60f;

        void PlayTick(float dt)
        {
            // Song clock: smooth, but locked to the audio
            float audioT = music.timeSamples / (float)Mathf.Max(1, music.clip.frequency) - AudioLatency;
            songTime += dt;
            if (Mathf.Abs(audioT - songTime) > 0.06f) songTime = audioT;
            else songTime += (audioT - songTime) * 0.1f;

            Vector3 head = HeadOnPad();
            // Just before the first move: centre the steps on where you're standing, if you're on your board
            if (!calibrated && cues.Count > 0 && songTime > cues[0].t - 1.0f)
            {
                calibrated = true;
                Vector3 board = new Vector3(SeatX(mySeat), 0, 0);
                if (new Vector2(head.x - board.x, head.z - board.z).magnitude < 0.5f) centre = new Vector3(head.x, 0, head.z);
                steps.Begin(pad, centre);
            }
            steps.Tick();
            var hand = new Vector3[2];
            var tracked = new bool[2];
            for (int h = 0; h < 2; h++)
            {
                var s = Hand(h);
                tracked[h] = s.tracked;
                hand[h] = s.tracked ? pad.InverseTransformPoint(s.palm) : Vector3.zero;
                // How your hand is moving (smoothed): the Wii-remote part of the judging
                if (s.tracked && handHad[h] && dt > 0f) handVel[h] = Vector3.Lerp(handVel[h], (hand[h] - handPrev[h]) / dt, Mathf.Clamp01(dt * 12f));
                handPrev[h] = hand[h];
                handHad[h] = s.tracked;
            }

            // Judge: your best pose inside each move's window (the target moves with the move)
            int focus = -1;
            for (int i = 0; i < cues.Count; i++)
            {
                if (judged[i]) continue;
                float dtc = songTime - cues[i].t;
                if (dtc < -ShowAhead) break;
                if (focus < 0) focus = i;
                if (dtc < -DanceMoves.Early) continue;
                var m = DanceMoves.All[cues[i].move];
                DanceMoves.HandsAt(m, Beats(dtc), out var tl, out var tr);
                DanceMoves.HandsAt(m, Beats(dtc + 0.06f), out var tl2, out var tr2);
                float q = DanceMoves.Quality(
                    Score(0, hand[0], tracked[0], head, tl, (YouToPad(head, tl2) - YouToPad(head, tl)) / 0.06f, m.motion),
                    Score(1, hand[1], tracked[1], head, tr, (YouToPad(head, tr2) - YouToPad(head, tr)) / 0.06f, m.motion),
                    steps.Step == m.step);
                best[i] = Mathf.Max(best[i], q);
                // A clean pose near the beat counts right away; otherwise you get your best when the window closes
                if ((best[i] >= 0.8f && dtc > -0.2f) || dtc > DanceMoves.Late) Judge(i);
            }

            ShowGuides(focus, head, hand, tracked);
            AnimateCoach();

            seatScore[mySeat].text = Mathf.RoundToInt(points).ToString("N0");
            seatCombo[mySeat].text = combo >= 4 ? combo + " COMBO" : "";

            bool allDone = cues.Count == 0 || judged[cues.Count - 1];
            if (allDone && (songTime > song.length - 0.5f || !music.isPlaying || songTime > (cues.Count > 0 ? cues[cues.Count - 1].t : 0f) + 2.5f))
                Results();
        }

        readonly Vector3[] handPrev = new Vector3[2], handVel = new Vector3[2];
        readonly bool[] handHad = new bool[2];

        /// <summary>
        /// How well one hand matches the move, judged like a Wii remote: the <b>direction</b> your arm points from
        /// your shoulder (not how far you reach, so short arms and long arms score the same), and for moving moves
        /// the <b>way your hand is moving</b>. Being right on the spot still counts too.
        /// </summary>
        float Score(int h, Vector3 handPad, bool tracked, Vector3 head, Vector3 target, Vector3 targetVel, Motion motion)
        {
            if (!tracked) return 0f;
            Vector3 tPad = YouToPad(head, target);
            float near = DanceMoves.HandScore(Vector3.Distance(handPad, tPad));
            Vector3 shoulder = YouToPad(head, new Vector3(h == 0 ? -0.17f : 0.17f, -0.24f, 0f));
            Vector3 want = tPad - shoulder, got = handPad - shoulder;
            float dir = 0f;
            if (want.sqrMagnitude > 0.004f && got.sqrMagnitude > 0.004f)
            {
                float ang = Vector3.Angle(want, got);
                dir = 1f - Mathf.Clamp01((ang - 22f) / 40f);
                // a hand tucked right in at your chest when the move wants it out isn't the move
                if (got.magnitude < want.magnitude * 0.35f) dir *= 0.5f;
            }
            else dir = near;
            float score = Mathf.Max(near, dir);
            if (motion != Motion.Hold && targetVel.magnitude > 0.25f)
            {
                Vector3 v = handVel[h];
                float moveOk = v.magnitude > 0.2f ? Mathf.Clamp01((Vector3.Dot(v.normalized, targetVel.normalized) - 0.2f) / 0.6f) : 0f;
                score = Mathf.Max(score * 0.85f, 0.45f * dir + 0.55f * moveOk);
            }
            return score;
        }

        void Judge(int i)
        {
            judged[i] = true;
            var j = DanceMoves.Judge(best[i]);
            counts[(int)j]++;
            points += DanceRules.Points(j, cues.Count);
            ShowJudge(mySeat, (int)j);
            SendScore((byte)j);
            if (j == DanceRules.Judgement.Miss) { combo = 0; return; }
            combo++;
            maxCombo = Mathf.Max(maxCombo, combo);
            ringFlash = 0.3f;
            sfx.PlayOneShot(tick, j == DanceRules.Judgement.Perfect ? 0.35f : 0.2f);
            for (int h = 0; h < 2; h++)
                if (Hand(h).isController)
                {
                    OVRInput.SetControllerVibration(0.6f, j == DanceRules.Judgement.Perfect ? 0.8f : 0.45f, h == 0 ? OVRInput.Controller.LTouch : OVRInput.Controller.RTouch);
                    rumbleUntil[h] = Time.time + 0.06f;
                }
        }

        /// <summary>Rings where your hands go (following the move), a shrinking ring for timing, the board's plates, the move names.</summary>
        void ShowGuides(int focus, Vector3 head, Vector3[] hand, bool[] tracked)
        {
            ringFlash = Mathf.Max(0f, ringFlash - Time.deltaTime);
            bool show = focus >= 0;
            DanceMove m = show ? DanceMoves.All[cues[focus].move] : DanceMoves.Rest;
            float until = show ? cues[focus].t - songTime : 0f;
            DanceMoves.HandsAt(m, Beats(Mathf.Max(0f, -until)), out var tl, out var tr);
            for (int h = 0; h < 2; h++)
            {
                ring[h].gameObject.SetActive(show);
                if (!show) continue;
                Vector3 target = YouToPad(head, h == 0 ? tl : tr);
                ring[h].localPosition = target;
                bool on = tracked[h] && Vector3.Distance(hand[h], target) < 0.15f;
                ringR[h].sharedMaterial = on ? ringLit[h] : ringDim[h];
                approach[h].localScale = approachScale * Mathf.Lerp(1f, 3.2f, Mathf.Clamp01(until / ShowAhead));
                approach[h].gameObject.SetActive(until > 0f);
                ring[h].localScale = Vector3.one * (1f + Mathf.Max(0f, -until) * 0.6f);
            }

            int want = show && until < ShowAhead ? m.step : 99;
            LightBoard(boardPlate[mySeat], want, steps.Step);
            LightBoard(coachPlate, want, 99);

            if (show)
            {
                string Step(int st) => st < 0 ? "  <size=70%>LEAN LEFT</size>" : st > 0 ? "  <size=70%>LEAN RIGHT</size>" : "";
                int after = focus + 1;
                string next = after < cues.Count ? $"   <size=60%><color=#B9A6FF>next: {DanceMoves.All[cues[after].move].name}</color></size>" : "";
                hudMove.text = m.name + Step(m.step) + next;
            }
            else hudMove.text = "";
        }

        /// <summary>
        /// The dancer flows through the routine: each move keeps moving on the beat (swinging, rolling) and
        /// glides into the next one, landing it just before its beat.
        /// </summary>
        void AnimateCoach()
        {
            float t = songTime + CoachLead;
            int cur = -1;
            while (cur + 1 < cues.Count && cues[cur + 1].t <= t) cur++;
            Vector3 l, r;
            float stepX;
            if (cur < 0) { l = DanceMoves.Rest.left; r = DanceMoves.Rest.right; stepX = 0f; }
            else
            {
                var m = DanceMoves.All[cues[cur].move];
                DanceMoves.HandsAt(m, Beats(t - cues[cur].t), out l, out r);
                stepX = m.step;
            }
            if (cur + 1 < cues.Count)
            {
                var to = DanceMoves.All[cues[cur + 1].move];
                float toT = cues[cur + 1].t;
                float fromT = cur >= 0 ? cues[cur].t : 0f;
                float trans = Mathf.Min(0.35f, (toT - fromT) * 0.6f);
                float u = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(toT - trans, toT, t));
                if (u > 0f)
                {
                    DanceMoves.HandsAt(to, 0f, out var tl, out var tr);
                    l = Vector3.Lerp(l, tl, u);
                    r = Vector3.Lerp(r, tr, u);
                    stepX = Mathf.Lerp(stepX, to.step, u);
                }
            }
            float beat = Beats(songTime);
            PoseCoach(l, r, stepX, Mathf.Abs(Mathf.Sin(beat * Mathf.PI)) * 0.05f);
        }

        static HandSample Hand(int i) => HandTracking.Instance != null ? HandTracking.Instance.Get((HandSide)i) : default;

        static readonly string[] JudgeName = { "PERFECT!", "GREAT", "GOOD", "MISS" };
        static readonly Color[] JudgeCol = { Palette.Lemon, Palette.Mint, Palette.Cyan, new Color(0.6f, 0.5f, 0.8f) };

        void ShowJudge(int seat, int j)
        {
            if (j < 0 || j > 3) return;
            seatJudge[seat].text = JudgeName[j];
            seatJudge[seat].color = JudgeCol[j];
            judgeShow[seat] = 0.5f;
        }

        void StopSong()
        {
            music.Stop();
            steps.End();
            RestoreBeat();
            for (int h = 0; h < 2; h++) OVRInput.SetControllerVibration(0, 0, h == 0 ? OVRInput.Controller.LTouch : OVRInput.Controller.RTouch);
            foreach (var r in ring) r.gameObject.SetActive(false);
            if (hudMove != null) hudMove.text = "";
        }

        // ---------------------------------------------------------------- results

        void Results()
        {
            StopSong();
            phase = Phase.Results;
            ShowTargets(false);
            LightBoard(boardPlate[mySeat], 99, 99);
            LightBoard(coachPlate, 99, 99);
            int score = Mathf.RoundToInt(points);
            if (counts[0] == cues.Count) score = 1_000_000; // rounding: a perfect run is exactly a million
            string grade = DanceRules.Grade(score);
            bool newBest = song.SaveBest(level, score, grade);
            sfx.PlayOneShot(cheer, 0.7f);
            SendScore(4, done: true);
            ShowButtons(false, true);
            menu.body.transform.localPosition = new Vector3(0, 0.05f, -0.005f);
            string versus = "";
            if (Versus && friendPlaying)
                versus = score > friendScore ? $"\n<color=#7CFFB2>YOU WIN!</color>  {score:N0} vs {friendScore:N0}" :
                         score < friendScore ? $"\n<color=#5CE1FF>P{friendSeat + 1} WINS</color>  {friendScore:N0} vs {score:N0}" : "\nA TIE!";
            menu.Set($"GRADE {grade}   ·   {score:N0}",
                (newBest ? "<color=#FFE45C>NEW BEST!</color>\n" : "") +
                $"PERFECT {counts[0]}   GREAT {counts[1]}   GOOD {counts[2]}   MISS {counts[3]}\nMAX COMBO {maxCombo}" + versus,
                "");
            seatScore[mySeat].text = $"{score:N0}  ·  {grade}";
            seatCombo[mySeat].text = "";
            hudTitle.text = "";
        }

        // ---------------------------------------------------------------- two players

        const byte Channel = 6;
        const byte MsgPick = 1, MsgStart = 2, MsgScore = 3;
        static ArcadeSession Session => ArcadeSession.Instance;
        bool Versus => Session != null && Session.Connected && ctx != null && ctx.friendHere();
        bool hooked;

        public void FriendJoined()
        {
            Hook();
            ShowSeats();
            if (phase == Phase.Select) { RefreshMenu(); SendPick(); }
        }

        public void FriendLeft()
        {
            friendPlaying = false;
            seatLabel[friendSeat].text = seatScore[friendSeat].text = seatCombo[friendSeat].text = seatJudge[friendSeat].text = "";
            if (phase == Phase.Select) RefreshMenu();
        }

        void Hook()
        {
            if (hooked || Session == null) return;
            Session.DataReceived += OnData;
            hooked = true;
        }

        void Unhook()
        {
            if (!hooked || Session == null) return;
            Session.DataReceived -= OnData;
            hooked = false;
        }

        void OnDisable() => Unhook();

        void Send(byte[] data)
        {
            if (Versus) Session.SendData(Channel, data);
        }

        void SendPick() => Send(new[] { MsgPick, (byte)songIndex, (byte)level });

        /// <summary>Your score, combo and latest judgement (4 = none) for your friend's screen.</summary>
        void SendScore(byte judgement, bool done = false)
        {
            sendAt = Time.time + 0.5f;
            if (!Versus) return;
            int score = Mathf.RoundToInt(points);
            var d = new byte[10];
            d[0] = MsgScore;
            d[1] = (byte)mySeat;
            System.BitConverter.GetBytes(score).CopyTo(d, 2);
            System.BitConverter.GetBytes((short)Mathf.Min(combo, short.MaxValue)).CopyTo(d, 6);
            d[8] = judgement;
            d[9] = (byte)((phase == Phase.Playing ? 1 : 0) | (done ? 2 : 0));
            Session.SendData(Channel, d);
        }

        void OnData(byte channel, byte[] data)
        {
            if (channel != Channel || data.Length < 1 || ctx == null) return;
            switch (data[0])
            {
                case MsgPick when data.Length >= 3:
                    if (phase != Phase.Select || data[1] >= songs.Count) return;
                    level = Mathf.Clamp(data[2], 0, 2);
                    if (data[1] != songIndex) Choose(data[1], false); else RefreshMenu();
                    break;
                case MsgStart when data.Length >= 3:
                    if ((phase != Phase.Select && phase != Phase.Results) || data[1] >= songs.Count) return;
                    songIndex = data[1];
                    song = songs[songIndex];
                    level = Mathf.Clamp(data[2], 0, 2);
                    StartSong(false); // they pressed START: so do we (no echo back)
                    break;
                case MsgScore when data.Length >= 10:
                    friendSeat = data[1] == mySeat ? 1 - mySeat : data[1]; // both on the same seat: show them on the other side
                    friendScore = System.BitConverter.ToInt32(data, 2);
                    int friendCombo = System.BitConverter.ToInt16(data, 6);
                    friendPlaying = (data[9] & 1) != 0 || (data[9] & 2) != 0;
                    seatLabel[friendSeat].text = $"P{friendSeat + 1}";
                    seatScore[friendSeat].text = friendScore.ToString("N0");
                    seatCombo[friendSeat].text = friendCombo >= 4 ? friendCombo + " COMBO" : "";
                    if (data[8] < 4) ShowJudge(friendSeat, data[8]);
                    break;
            }
        }

        // ---------------------------------------------------------------- editor previews

        public Transform Pad => pad;

        /// <summary>Editor stills: the song select as you'd see it.</summary>
        public void PreviewSelect(float eye)
        {
            phase = Phase.Select;
            ShowButtons(true, false);
            menu.body.transform.localPosition = bodyPos;
            if (songs.Count > 0) { songIndex = 1 % songs.Count; song = songs[songIndex]; RefreshMenu(); }
            ShowTargets(false);
            menu.ShowImmediate();
        }

        /// <summary>Editor stills: mid-song, two players, the dancer in a disco point and your rings and board lit.</summary>
        public void PreviewPlay(float eye)
        {
            this.eye = eye;
            bodyScale = eye / 1.6f;
            mySeat = 0;
            ShowButtons(false, false);
            menu.body.transform.localPosition = new Vector3(0, 0.02f, -0.005f);
            menu.Set("NOW PLAYING", "<b>" + (songs.Count > 1 ? songs[1].title : "SONG") + "</b>\nNORMAL", "Dance on the P1 board!");
            menu.ShowImmediate();
            var m = System.Array.Find(DanceMoves.All, x => x.name == "DISCO RIGHT");
            DanceMoves.HandsAt(m, 0.3f, out var l, out var r);
            PoseCoach(l, r, m.step, 0.02f);
            Vector3 head = new Vector3(PadX, eye, 0);
            DanceMoves.HandsAt(m, 0f, out var tl, out var tr);
            for (int h = 0; h < 2; h++)
            {
                ring[h].gameObject.SetActive(true);
                ring[h].localPosition = YouToPad(head, h == 0 ? tl : tr);
                ringR[h].sharedMaterial = h == 1 ? ringLit[h] : ringDim[h];
                approach[h].localScale = approachScale * 1.6f;
            }
            LightBoard(boardPlate[0], 1, 0);
            LightBoard(coachPlate, 1, 99);
            LightBoard(boardPlate[1], 99, -1);
            hudTitle.text = (songs.Count > 1 ? songs[1].title : "SONG") + "  ·  NORMAL";
            hudMove.text = "DISCO RIGHT  <size=70%>LEAN RIGHT</size>   <size=60%><color=#B9A6FF>next: RAISE THE ROOF</color></size>";
            seatLabel[0].text = "P1  <size=70%>YOU</size>"; seatScore[0].text = "412,550"; seatCombo[0].text = "23 COMBO";
            seatJudge[0].text = "PERFECT!"; seatJudge[0].color = Palette.Lemon;
            seatLabel[1].text = "P2"; seatScore[1].text = "388,120"; seatCombo[1].text = "";
            seatJudge[1].text = "GREAT"; seatJudge[1].color = Palette.Mint;
        }

        // ---------------------------------------------------------------- stage

        void SetBeat(float bpm)
        {
            if (ctx?.environment == null) return;
            float speed = 2f * Mathf.PI * bpm / 60f;
            foreach (var p in ctx.environment.GetComponentsInChildren<Pulse>(true))
            {
                if (!pulseSpeeds.ContainsKey(p)) pulseSpeeds[p] = p.speed;
                if (Mathf.Abs(pulseSpeeds[p] - 12.566f) < 0.01f) p.speed = speed; // the stage's beat-synced pulses
            }
            foreach (var eq in ctx.environment.GetComponentsInChildren<EqualizerBar>(true)) eq.bpm = bpm;
        }

        void RestoreBeat()
        {
            foreach (var kv in pulseSpeeds) if (kv.Key != null) kv.Key.speed = kv.Value;
        }
    }
}
