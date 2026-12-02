using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace ViR.Dance
{
    /// <summary>
    /// DANCE REVOLUTION. Pick a song and a level on the panel in front of you, then dance with your hands:
    /// arrows fly out of the big screen toward four glowing targets around you (left, right, high, low).
    /// Punch into a target as its arrow arrives. PERFECT / GREAT / GOOD by timing, combos, a 1,000,000-point
    /// scale, a grade, and a best score per song and level. B leaves.
    ///
    /// Moves come through <see cref="IDanceInput"/> (hands now; the balance board can plug in later).
    /// Lives on the dance stage; local space = the stage pad (you stand at its centre facing -Z).
    /// </summary>
    public class DanceGame : MonoBehaviour, IArcadeGame
    {
        const EnvironmentId Env = EnvironmentId.Dance;
        const EnvironmentId UI = EnvironmentId.UI;
        const float AudioLatency = 0.04f;           // what you hear lags the sample clock a little on Quest
        static readonly float[] TravelTime = { 1.9f, 1.55f, 1.25f };
        static readonly Color[] LaneCol = { Palette.Pink, Palette.Cyan, Palette.Lemon, Palette.Pink };
        static readonly Quaternion FaceYou = Quaternion.Euler(0, 180, 0);

        /// <summary>Targets around your head (field space: origin at eye height, you face -Z).</summary>
        static readonly Vector3[] TargetAt =
        {
            new Vector3(-0.52f, -0.32f, -0.42f), // left
            new Vector3(0f, -0.82f, -0.40f),     // low
            new Vector3(0f, 0.14f, -0.45f),      // high
            new Vector3(0.52f, -0.32f, -0.42f),  // right
        };

        public IDanceInput input = new HandDanceInput();

        // ---- built once
        VisualKit kit;
        Transform pad, field;
        WorldPanel menu;
        Vector3 bodyPos;
        readonly List<PokeButton> songButtons = new List<PokeButton>();
        readonly PokeButton[] levelButtons = new PokeButton[3];
        PokeButton startButton, againButton, songsButton;
        readonly Transform[] receptors = new Transform[4];
        readonly Renderer[] receptorArrows = new Renderer[4];
        readonly Material[] receptorDim = new Material[4], receptorLit = new Material[4];
        readonly float[] receptorFlash = new float[4];
        readonly List<Transform>[] pool = { new List<Transform>(), new List<Transform>(), new List<Transform>(), new List<Transform>() };
        TextMeshPro judgeText, comboText, hudTitle, hudScore;
        AudioSource music, preview, sfx;
        AudioClip tick, cheer, menuMove;
        List<DanceSong> songs;

        // ---- per play
        enum Phase { Idle, Select, Playing, Results }
        Phase phase = Phase.Idle;
        GameContext ctx;
        bool paused;
        int songIndex, level = 1;
        DanceSong song;
        DanceChart chart;
        float songTime;
        int nextSpawn;                       // next chart index to give an arrow
        readonly List<Active> live = new List<Active>();
        readonly List<bool> judged = new List<bool>();
        float points;
        int combo, maxCombo;
        readonly int[] counts = new int[4];
        float judgeShow;
        float previewUntil;
        readonly float[] rumbleUntil = new float[2];
        readonly Dictionary<Pulse, float> pulseSpeeds = new Dictionary<Pulse, float>();
        float ambienceWas;

        struct Active { public int index; public Transform t; public Lane lane; public float time; }

        static int Selected(int count, int i) => Mathf.Clamp(i, 0, Mathf.Max(0, count - 1));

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

            field = VisualKit.Group(pad, "DanceField");
            BuildPlayfield();
            BuildMenu();
            BuildHud();
            field.gameObject.SetActive(false);
        }

        void BuildPlayfield()
        {
            var arrow = MeshFactory.Arrow();
            var guide = kit.Additive(Palette.Purple, VisualKit.GlowShape.Trail, Env, 0.5f);
            for (int l = 0; l < 4; l++)
            {
                Color c = LaneCol[l];
                // Target: a ring with a dim arrow that lights up when your hand is in it
                var r = VisualKit.Group(field, "Target_" + (Lane)l, TargetAt[l]);
                var ring = kit.Ring(r, "Ring", Vector3.zero, 0.15f, c, Env, 0.012f);
                ring.transform.localRotation = Quaternion.Euler(90, 0, 0);
                receptorDim[l] = kit.Neon(c * 0.4f, Env, 0.6f);
                receptorLit[l] = kit.Neon(c, Env, 2.2f);
                receptorArrows[l] = VisualKit.MeshObject(r, "Arrow", arrow, receptorDim[l], Vector3.zero, LaneRot((Lane)l), Vector3.one * 0.17f).GetComponent<Renderer>();
                receptors[l] = r;

                // Faint guide line from the screen to the target
                var lr = new GameObject("Guide").AddComponent<LineRenderer>();
                lr.transform.SetParent(field, false);
                lr.useWorldSpace = false;
                lr.positionCount = 2;
                lr.SetPosition(0, SpawnAt(l));
                lr.SetPosition(1, TargetAt[l]);
                lr.widthMultiplier = 0.02f;
                lr.sharedMaterial = guide;
                lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

                // Arrow pool
                var mat = kit.Neon(c, Env, 1.8f);
                for (int i = 0; i < 18; i++)
                {
                    var n = VisualKit.MeshObject(field, "Note", arrow, mat, Vector3.zero, LaneRot((Lane)l), Vector3.one * 0.19f);
                    kit.Halo(n.transform, Vector3.zero, 1.6f, c, Env, 0.5f);
                    n.SetActive(false);
                    pool[l].Add(n.transform);
                }
            }
            judgeText = VisualKit.Text(field, "", new Vector3(0, -0.28f, -0.8f), 0.07f, Palette.White, 0.8f, true, Palette.Purple);
            judgeText.transform.localRotation = FaceYou;
            comboText = VisualKit.Text(field, "", new Vector3(0, -0.4f, -0.8f), 0.05f, Palette.Lemon, 0.8f, true);
            comboText.transform.localRotation = FaceYou;
        }

        /// <summary>Arrows stand facing you, pointing their lane's way.</summary>
        static Quaternion LaneRot(Lane l)
        {
            // The arrow mesh lies flat pointing +Z; standing it up (normal toward you) points it down, then roll.
            float roll = l switch { Lane.Left => -90f, Lane.Right => 90f, Lane.Up => 180f, _ => 0f };
            return Quaternion.Euler(0, 0, roll) * Quaternion.Euler(90, 0, 0);
        }

        /// <summary>Where a lane's arrows come out of the big screen.</summary>
        static Vector3 SpawnAt(int l)
        {
            var t = TargetAt[l];
            return new Vector3(t.x * 2.2f, (t.y + 0.32f) * 1.25f + 0.05f, -2.05f);
        }

        void BuildMenu()
        {
            menu = WorldPanel.Create(kit, field, "SongSelect", Palette.Pink, 1.15f, 0.8f);
            menu.transform.localPosition = new Vector3(0, -0.28f, -0.72f);
            menu.transform.localRotation = FaceYou * Quaternion.Euler(12, 0, 0); // panel content faces its -Z: turn it to you, tipped back a little
            for (int i = 0; i < songs.Count && i < 6; i++)
            {
                int idx = i;
                float x = (i % 2 == 0 ? -0.27f : 0.27f), y = 0.2f - (i / 2) * 0.095f;
                var b = Pill(songs[i].title, x, y, songs[i].Accent, 0.5f);
                b.Pressed += () => { if (phase == Phase.Select) Choose(idx); };
                songButtons.Add(b);
            }
            bodyPos = new Vector3(0, 0.2f - Mathf.CeilToInt(songs.Count / 2f) * 0.095f - 0.03f, -0.005f);
            menu.body.transform.localPosition = bodyPos;
            for (int i = 0; i < 3; i++)
            {
                int lv = i;
                levelButtons[i] = Pill(DanceSong.LevelNames[i], -0.34f + i * 0.34f, -0.2f, i == 0 ? Palette.Mint : i == 1 ? Palette.Lemon : Palette.Pink, 0.3f);
                levelButtons[i].Pressed += () => { if (phase == Phase.Select) { level = lv; sfx.PlayOneShot(menuMove, 0.5f); RefreshMenu(); } };
            }
            startButton = Pill("START", 0, -0.31f, Palette.Cyan, 0.5f);
            startButton.Pressed += () => { if (phase == Phase.Select) StartSong(); };
            againButton = Pill("PLAY AGAIN", -0.22f, -0.31f, Palette.Cyan, 0.4f);
            againButton.Pressed += () => { if (phase == Phase.Results) StartSong(); };
            songsButton = Pill("SONGS", 0.22f, -0.31f, Palette.Pink, 0.3f);
            songsButton.Pressed += () => { if (phase == Phase.Results) ShowSelect(); };
        }

        PokeButton Pill(string text, float x, float y, Color col, float width)
        {
            var go = VisualKit.Primitive(PrimitiveType.Cylinder, menu.transform, "Btn_" + text, new Vector3(x, y, -0.008f), new Vector3(width, 0.006f, 0.07f),
                kit.Neon(col, UI, 0.9f), Quaternion.Euler(90, 0, 0));
            var b = go.AddComponent<PokeButton>();
            b.radius = 0.05f;
            b.label = VisualKit.Text(menu.transform, text, new Vector3(x, y, -0.02f), 0.03f, Palette.Deep, width, true);
            b.label.textWrappingMode = TextWrappingModes.NoWrap;
            return b;
        }

        void BuildHud()
        {
            // On the big screen behind the stage (pad space: the backdrop is ~2.2 m ahead)
            hudTitle = VisualKit.Text(pad, "", new Vector3(0, 1.98f, -2.17f), 0.11f, Palette.White, 2.8f, true, Palette.Pink);
            hudTitle.transform.localRotation = FaceYou;
            hudScore = VisualKit.Text(pad, "", new Vector3(0, 1.72f, -2.17f), 0.16f, Palette.Lemon, 2.8f, true, Palette.Purple);
            hudScore.transform.localRotation = FaceYou;
        }

        // ---------------------------------------------------------------- IArcadeGame

        public void Begin(GameContext c)
        {
            ctx = c;
            paused = false;
            // Fit the targets to you: the field sits at your eye height, centred on the pad
            var cam = Camera.main;
            float eye = cam != null ? Mathf.Clamp(pad.InverseTransformPoint(cam.transform.position).y, 1.0f, 2.0f) : 1.6f;
            field.localPosition = new Vector3(0, eye, 0);
            field.gameObject.SetActive(true);
            if (ctx.environment != null && ctx.environment.ambience != null)
            {
                ambienceWas = ctx.environment.ambienceVolume;
                ctx.environment.ambienceVolume = 0f;
                ctx.environment.ambience.volume = 0f; // the songs are the music now
            }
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

        public void End()
        {
            StopSong();
            preview.Stop();
            menu.HideImmediate();
            field.gameObject.SetActive(false);
            hudTitle.text = hudScore.text = "";
            if (ctx?.environment != null) ctx.environment.ambienceVolume = ambienceWas;
            phase = Phase.Idle;
            ctx = null;
        }

        public void Tick()
        {
            if (paused || ctx == null) return;
            if (ctx.nav.BackPressed) { ctx.requestExit?.Invoke(); return; }
            float dt = Time.deltaTime;
            switch (phase)
            {
                case Phase.Select:
                    if (song != null && preview.isPlaying && preview.time > previewUntil) preview.time = song.preview;
                    break;
                case Phase.Playing:
                    PlayTick(dt);
                    break;
            }
            for (int l = 0; l < 4; l++)
            {
                receptorFlash[l] = Mathf.MoveTowards(receptorFlash[l], 0f, dt * 5f);
                receptors[l].localScale = Vector3.one * (1f + receptorFlash[l] * 0.35f);
            }
            if (judgeShow > 0) { judgeShow -= dt; if (judgeShow <= 0) judgeText.text = ""; }
            for (int h = 0; h < 2; h++)
                if (rumbleUntil[h] > 0 && Time.time > rumbleUntil[h])
                {
                    rumbleUntil[h] = 0;
                    OVRInput.SetControllerVibration(0, 0, h == 0 ? OVRInput.Controller.LTouch : OVRInput.Controller.RTouch);
                }
        }

        // ---------------------------------------------------------------- song select

        void ShowSelect()
        {
            StopSong();
            phase = Phase.Select;
            foreach (var b in songButtons) SetShown(b, true);
            foreach (var b in levelButtons) SetShown(b, true);
            menu.body.transform.localPosition = bodyPos;
            SetShown(startButton, true); SetShown(againButton, false); SetShown(songsButton, false);
            menu.Show();
            judgeText.text = comboText.text = "";
            ShowTargets(false);
            hudTitle.text = "";
            hudScore.text = "";
            if (songs.Count == 0) { menu.Set("NO SONGS", "Run Tools/dance_music/make_songs.py", "B: back"); return; }
            Choose(Selected(songs.Count, songIndex));
        }

        void SetShown(PokeButton b, bool on)
        {
            b.gameObject.SetActive(on);
            if (b.label != null) b.label.gameObject.SetActive(on);
        }

        void Choose(int i)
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
        }

        void RefreshMenu()
        {
            if (song == null) return;
            for (int i = 0; i < songButtons.Count; i++) songButtons[i].transform.localScale = new Vector3(i == songIndex ? 0.56f : 0.5f, 0.006f, i == songIndex ? 0.085f : 0.07f);
            for (int i = 0; i < 3; i++) levelButtons[i].transform.localScale = new Vector3(i == level ? 0.34f : 0.3f, 0.006f, i == level ? 0.085f : 0.07f);
            int best = song.Best(level);
            menu.Set("PICK A SONG",
                $"<b>{song.title}</b>  ·  {song.bpm:0} BPM  ·  LEVEL {song.Rating(level)}\n" +
                $"<size=80%>{song.Chart(level).Count} arrows  ·  " + (best > 0 ? $"BEST {best:N0} ({song.BestGrade(level)})" : "not played yet") + "</size>",
                "Punch the targets as the arrows arrive  ·  B: exit");
        }

        void ShowTargets(bool on) { foreach (var r in receptors) r.gameObject.SetActive(on); }

        // ---------------------------------------------------------------- playing

        void StartSong()
        {
            if (song == null) return;
            preview.Stop();
            menu.Hide();
            ShowTargets(true);
            chart = song.Chart(level);
            judged.Clear();
            for (int i = 0; i < chart.Count; i++) judged.Add(false);
            nextSpawn = 0;
            points = 0; combo = maxCombo = 0;
            for (int i = 0; i < 4; i++) counts[i] = 0;
            songTime = 0f;
            Vector3[] targets = new Vector3[4];
            for (int l = 0; l < 4; l++) targets[l] = field.localPosition + TargetAt[l];
            input.Begin(pad, targets);
            music.clip = song.clip;
            music.volume = 1f;
            music.time = 0f;
            music.Play();
            SetBeat(song.bpm);
            hudTitle.text = song.title + "  ·  " + DanceSong.LevelNames[level];
            hudScore.text = "0";
            phase = Phase.Playing;
        }

        void PlayTick(float dt)
        {
            // Song clock: smooth, but locked to the audio
            float audioT = music.timeSamples / (float)Mathf.Max(1, music.clip.frequency) - AudioLatency;
            songTime += dt;
            if (Mathf.Abs(audioT - songTime) > 0.06f) songTime = audioT;
            else songTime += (audioT - songTime) * 0.1f;

            input.Tick();
            float travel = TravelTime[level];

            // Spawn arrows that are now within reach
            while (nextSpawn < chart.Count && chart.t[nextSpawn] - songTime <= travel)
            {
                var lane = (Lane)Mathf.Clamp(chart.l[nextSpawn], 0, 3);
                var t = Take(lane);
                if (t != null) live.Add(new Active { index = nextSpawn, t = t, lane = lane, time = chart.t[nextSpawn] });
                nextSpawn++;
            }

            // Hits
            for (int l = 0; l < 4; l++)
            {
                var lane = (Lane)l;
                receptorArrows[l].sharedMaterial = input.Held(lane) ? receptorLit[l] : receptorDim[l];
                if (!input.Pressed(lane)) continue;
                int best = -1; float bestErr = 99f;
                for (int i = 0; i < live.Count; i++)
                {
                    var a = live[i];
                    if (a.lane != lane || judged[a.index]) continue;
                    float err = songTime - a.time;
                    if (Mathf.Abs(err) < Mathf.Abs(bestErr)) { bestErr = err; best = i; }
                }
                if (best < 0) continue;
                var j = DanceRules.Judge(bestErr);
                if (j == DanceRules.Judgement.None) continue; // too early: no penalty, just nothing
                Hit(best, j, input.PressedBy(lane));
            }

            // Move arrows; late ones are misses
            for (int i = live.Count - 1; i >= 0; i--)
            {
                var a = live[i];
                float u = 1f - (a.time - songTime) / travel;           // 0 at the screen, 1 at the target
                int l = (int)a.lane;
                Vector3 p = u <= 1f ? Vector3.LerpUnclamped(SpawnAt(l), TargetAt[l], u)
                                    : TargetAt[l] + (TargetAt[l] - SpawnAt(l)).normalized * (u - 1f) * 1.2f; // sail past
                a.t.localPosition = p;
                a.t.localScale = Vector3.one * 0.19f * Mathf.Lerp(0.6f, 1f, Mathf.Clamp01(u));
                if (!judged[a.index] && songTime - a.time > DanceRules.Good)
                {
                    judged[a.index] = true;
                    combo = 0;
                    counts[(int)DanceRules.Judgement.Miss]++;
                    ShowJudge("MISS", new Color(0.6f, 0.5f, 0.8f));
                }
                if (songTime - a.time > 0.45f) { Give(a); live.RemoveAt(i); }
            }

            hudScore.text = Mathf.RoundToInt(points).ToString("N0");
            comboText.text = combo >= 4 ? combo + " COMBO" : "";

            if (nextSpawn >= chart.Count && live.Count == 0 && (songTime > song.length - 0.5f || !music.isPlaying || songTime > chart.t[chart.Count - 1] + 2.5f))
                Results();
        }

        void Hit(int liveIndex, DanceRules.Judgement j, int hand)
        {
            var a = live[liveIndex];
            judged[a.index] = true;
            points += DanceRules.Points(j, chart.Count);
            combo++;
            maxCombo = Mathf.Max(maxCombo, combo);
            counts[(int)j]++;
            receptorFlash[(int)a.lane] = 1f;
            Give(a);
            live.RemoveAt(liveIndex);
            ShowJudge(j == DanceRules.Judgement.Perfect ? "PERFECT!" : j == DanceRules.Judgement.Great ? "GREAT" : "GOOD",
                j == DanceRules.Judgement.Perfect ? Palette.Lemon : j == DanceRules.Judgement.Great ? Palette.Mint : Palette.Cyan);
            sfx.PlayOneShot(tick, j == DanceRules.Judgement.Perfect ? 0.35f : 0.2f);
            if (hand >= 0 && Hand(hand).isController)
            {
                OVRInput.SetControllerVibration(0.6f, j == DanceRules.Judgement.Perfect ? 0.8f : 0.45f, hand == 0 ? OVRInput.Controller.LTouch : OVRInput.Controller.RTouch);
                rumbleUntil[hand] = Time.time + 0.06f;
            }
        }

        static HandSample Hand(int i) => HandTracking.Instance != null ? HandTracking.Instance.Get((HandSide)i) : default;

        void ShowJudge(string text, Color c)
        {
            judgeText.text = text;
            judgeText.color = c;
            judgeShow = 0.5f;
        }

        Transform Take(Lane lane)
        {
            foreach (var t in pool[(int)lane])
                if (!t.gameObject.activeSelf) { t.gameObject.SetActive(true); return t; }
            return null;
        }

        static void Give(Active a) => a.t.gameObject.SetActive(false);

        void StopSong()
        {
            music.Stop();
            foreach (var a in live) Give(a);
            live.Clear();
            input.End();
            RestoreBeat();
            for (int h = 0; h < 2; h++) OVRInput.SetControllerVibration(0, 0, h == 0 ? OVRInput.Controller.LTouch : OVRInput.Controller.RTouch);
            for (int l = 0; l < 4; l++) receptorArrows[l].sharedMaterial = receptorDim[l];
        }

        // ---------------------------------------------------------------- results

        void Results()
        {
            StopSong();
            phase = Phase.Results;
            ShowTargets(false);
            int score = Mathf.RoundToInt(points);
            if (counts[0] == chart.Count) score = 1_000_000; // rounding: a perfect run is exactly a million
            string grade = DanceRules.Grade(score);
            bool best = song.SaveBest(level, score, grade);
            sfx.PlayOneShot(cheer, 0.7f);
            foreach (var b in songButtons) { b.gameObject.SetActive(false); if (b.label) b.label.gameObject.SetActive(false); }
            foreach (var b in levelButtons) { b.gameObject.SetActive(false); if (b.label) b.label.gameObject.SetActive(false); }
            SetShown(startButton, false); SetShown(againButton, true); SetShown(songsButton, true);
            menu.body.transform.localPosition = new Vector3(0, 0.05f, -0.005f);
            menu.Set($"GRADE {grade}   ·   {score:N0}",
                (best ? "<color=#FFE45C>NEW BEST!</color>\n" : "") +
                $"PERFECT {counts[0]}   GREAT {counts[1]}   GOOD {counts[2]}   MISS {counts[3]}\nMAX COMBO {maxCombo}",
                "B: exit");
            menu.Show();
            hudScore.text = $"{score:N0}  ·  {grade}";
            judgeText.text = comboText.text = "";
        }

        // ---------------------------------------------------------------- editor previews

        public Transform Pad => pad;

        /// <summary>Editor stills: the song select as you'd see it.</summary>
        public void PreviewSelect(float eye)
        {
            field.localPosition = new Vector3(0, eye, 0);
            field.gameObject.SetActive(true);
            phase = Phase.Select;
            foreach (var b in songButtons) SetShown(b, true);
            foreach (var b in levelButtons) SetShown(b, true);
            SetShown(startButton, true); SetShown(againButton, false); SetShown(songsButton, false);
            if (songs.Count > 0) { songIndex = 1 % songs.Count; song = songs[songIndex]; RefreshMenu(); }
            ShowTargets(false);
            menu.ShowImmediate();
        }

        /// <summary>Editor stills: mid-song, arrows on the way in.</summary>
        public void PreviewPlay(float eye)
        {
            field.localPosition = new Vector3(0, eye, 0);
            field.gameObject.SetActive(true);
            menu.HideImmediate();
            ShowTargets(true);
            (int lane, float u)[] arrows = { (0, 0.93f), (3, 0.62f), (2, 0.4f), (1, 0.2f), (0, 0.08f), (3, 0.05f) };
            int[] used = new int[4];
            foreach (var (lane, u) in arrows)
            {
                var t = pool[lane][used[lane]++];
                t.gameObject.SetActive(true);
                t.localPosition = Vector3.LerpUnclamped(SpawnAt(lane), TargetAt[lane], u);
                t.localScale = Vector3.one * 0.19f * Mathf.Lerp(0.6f, 1f, u);
            }
            receptorArrows[3].sharedMaterial = receptorLit[3];
            receptors[3].localScale = Vector3.one * 1.25f;
            judgeText.text = "PERFECT!"; judgeText.color = Palette.Lemon;
            comboText.text = "23 COMBO";
            hudTitle.text = (songs.Count > 1 ? songs[1].title : "SONG") + "  ·  NORMAL";
            hudScore.text = "412,550";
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
