using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using ViR.Mini;

namespace ViR
{
    /// <summary>
    /// The start menu: its own place, not the arcade. A neon horizon with a striped sun, a grid floor rolling
    /// toward you, glowing rings flying past, gold tokens floating around you, and the ARCADIUM sign assembling
    /// letter by letter (a note per letter) before the synth music kicks in. The menu panel offers
    ///   JOIN ARCADE · VIEW FROM ABOVE · SETTINGS · WII BOARD
    /// JOIN warps the rings, scatters the letters and fades the arcade in around you.
    ///
    /// It lives in arcade-origin space (your real room) on its own dissolve channel (<see cref="EnvironmentId.Menu"/>),
    /// so the arcade and every game stay switched off underneath while it's up.
    /// </summary>
    public class TitleScreen : MonoBehaviour
    {
        public const EnvironmentId E = EnvironmentId.Menu;
        const string Word = "ARCADIUM";
        const float LogoZ = 7f, LogoY = 3.1f, LetterStep = 0.66f;
        const float RingGap = 5f, RingCount = 10, RingRadius = 3.6f, RingY = 1.7f;
        static readonly int[] LetterNotes = { 57, 60, 64, 67, 69, 72, 76, 79 };

        public PokeButton Join { get; private set; }
        public PokeButton Spectate { get; private set; }
        public PokeButton Settings { get; private set; }
        public PokeButton Board { get; private set; }
        public bool Shown => root != null && root.gameObject.activeSelf;

        Transform root, scenery, floor;
        readonly List<Transform> rings = new List<Transform>();
        readonly List<TextMeshPro> letters = new List<TextMeshPro>();
        readonly List<Vector3> letterHome = new List<Vector3>();
        readonly List<Vector3> letterFrom = new List<Vector3>();
        readonly List<Material> letterMats = new List<Material>();
        TextMeshPro subtitle, statusText;
        WorldPanel panel;
        AudioSource music, sfx;
        AudioClip[] letterClips;
        AudioClip stinger, rise;
        Camera cam;

        float shownAt;
        bool intro, introDone, wantPanel, leaving;
        float leaveAt, leaveFor, warp = 1f;
        int landed;

        // ---------------------------------------------------------------- build

        public void Build(VisualKit kit, Transform origin, Camera camera)
        {
            cam = camera;
            root = new GameObject("TitleScreen").transform;
            root.SetParent(origin, false);
            scenery = VisualKit.Group(root, "Scenery");

            // Grid floor out to the horizon (rolls toward you)
            floor = VisualKit.Primitive(PrimitiveType.Plane, scenery, "Floor", new Vector3(0, -0.01f, 0), Vector3.one * 10f,
                kit.Grid(Palette.Pink, Palette.Cyan, Palette.WithAlpha(new Color(0.05f, 0.01f, 0.1f), 1f), 48f, 1.5f, E)).transform;

            BuildSun(kit);
            BuildMountains(kit);
            BuildRings(kit);
            BuildTokens(kit);
            kit.Sparkles(scenery, new Vector3(0, 2.5f, 8f), new Vector3(24f, 6f, 24f), Palette.Pink, Palette.Cyan, E, 140);

            // Stars
            var rng = new System.Random(11);
            float R() => (float)rng.NextDouble();
            var star = kit.Neon(Color.white, E, 1.4f);
            for (int i = 0; i < 70; i++)
            {
                var d = new Vector3(R() * 2f - 1f, 0.15f + R() * 0.9f, R() * 1.6f - 0.3f).normalized * (60f + R() * 15f);
                VisualKit.Primitive(PrimitiveType.Sphere, scenery, "Star", d, Vector3.one * (0.12f + R() * 0.2f), star);
            }

            BuildLogo(kit);
            BuildPanel(kit);

            sfx = root.gameObject.AddComponent<AudioSource>();
            sfx.playOnAwake = false;
            music = root.gameObject.AddComponent<AudioSource>();
            music.playOnAwake = false;
            music.loop = true;
            if (Application.isPlaying)
            {
                music.clip = Music();
                letterClips = new AudioClip[LetterNotes.Length];
                for (int i = 0; i < LetterNotes.Length; i++) letterClips[i] = MiniAudio.Tone(LetterNotes[i], 0.6f, 4.5f);
                stinger = MiniAudio.Arp(new[] { 57, 64, 69, 72, 76, 81 }, 0.05f);
                rise = Rise();
            }
            root.gameObject.SetActive(false);
        }

        void BuildSun(VisualKit kit)
        {
            // A striped sunset disc on the horizon: horizontal slices, the gaps widening toward the bottom
            var sun = VisualKit.Group(scenery, "Sun", new Vector3(0, 22f, 62f)); // rising over the sign
            const float r = 13f;
            int slices = 22;
            for (int i = 0; i < slices; i++)
            {
                float y0 = -r + 2f * r * i / slices, y1 = -r + 2f * r * (i + 1) / slices;
                float lower = (float)i / slices;                       // 0 bottom .. 1 top
                float gap = Mathf.Lerp(0.55f, 0.02f, Mathf.Clamp01(lower * 1.8f)) * (y1 - y0);
                float ym = (y0 + y1 + gap) * 0.5f, h = (y1 - y0) - gap;
                float w = 2f * Mathf.Sqrt(Mathf.Max(0f, r * r - ym * ym));
                if (w < 0.2f || h < 0.05f) continue;
                var col = Color.Lerp(Palette.Pink, Palette.Lemon, lower);
                VisualKit.Box(sun, "SunSlice", new Vector3(0, ym, 0), new Vector3(w, h, 0.2f), kit.Neon(col, E, 1.3f));
            }
            kit.Halo(sun, new Vector3(0, 0, 0.5f), r * 3.2f, Palette.Pink, E, 0.3f);
        }

        void BuildMountains(VisualKit kit)
        {
            var rock = kit.Surface(new Color(0.06f, 0.02f, 0.12f), new Color(0.02f, 0f, 0.05f), E, 1.2f, Palette.Purple);
            var rng = new System.Random(7);
            float R() => (float)rng.NextDouble();
            for (int i = 0; i < 26; i++)
            {
                float a = Mathf.Lerp(-80f, 80f, i / 25f) + (R() - 0.5f) * 6f;
                float dist = 44f + R() * 10f, size = 6f + R() * 9f;
                var p = Quaternion.Euler(0, a, 0) * new Vector3(0, 0, dist);
                // Half-buried cubes turned onto a corner read as peaks; the rim light outlines them in neon
                VisualKit.Box(scenery, "Peak", new Vector3(p.x, -size * 0.2f, p.z), Vector3.one * size,
                    rock, Quaternion.Euler(0, a, 0) * Quaternion.Euler(0, 0, 45f) * Quaternion.Euler(R() * 20f, 0, 0));
            }
        }

        void BuildRings(VisualKit kit)
        {
            var cols = new[] { Palette.Pink, Palette.Cyan, Palette.Purple, Palette.Lemon };
            for (int i = 0; i < RingCount; i++)
            {
                var ring = kit.Ring(scenery, "TunnelRing", new Vector3(0, RingY, 3f + i * RingGap), RingRadius, cols[i % cols.Length], E, 0.035f);
                ring.transform.localRotation = Quaternion.Euler(90f, 0, 0);
                rings.Add(ring.transform);
            }
        }

        void BuildTokens(VisualKit kit)
        {
            var gold = kit.Surface(new Color(1f, 0.75f, 0.2f), new Color(0.45f, 0.28f, 0.02f), E, 1f, Palette.Lemon);
            var rim = kit.Neon(Palette.Lemon, E, 1.2f);
            var rng = new System.Random(5);
            float R() => (float)rng.NextDouble();
            int made = 0;
            // Gold tokens circle you slowly (you stand still; the world stays still; only they move)
            for (int tries = 0; made < 18 && tries < 200; tries++)
            {
                float dist = 3.2f + R() * 3.5f;
                // Low (under the menu) or high (over the sign), never across the middle where you read
                float y = (made % 3 == 0) ? 4.6f + R() * 1.4f : 0.35f + R() * 0.6f;
                var g = VisualKit.Group(scenery, "Token", Vector3.zero);
                VisualKit.Primitive(PrimitiveType.Cylinder, g, "Coin", Vector3.zero, new Vector3(0.16f, 0.008f, 0.16f), gold, Quaternion.Euler(90, 0, 0));
                kit.Ring(g, "Rim", Vector3.zero, 0.062f, Palette.Lemon, E, 0.006f).transform.localRotation = Quaternion.Euler(90, 0, 0);
                VisualKit.Box(g, "Star", new Vector3(0, 0, -0.006f), new Vector3(0.05f, 0.05f, 0.004f), rim, Quaternion.Euler(0, 0, 45));
                g.gameObject.AddComponent<Spinner>().degreesPerSecond = new Vector3(0, 60f + R() * 60f, 0);
                var orb = g.gameObject.AddComponent<Orbiter>();
                orb.radius = dist; orb.height = y; orb.phase = R() * 360f;
                orb.degreesPerSecond = (made % 2 == 0 ? 1f : -1f) * (8f + R() * 8f);
                orb.bob = 0.08f; orb.bobSpeed = 0.8f + R() * 0.6f;
                made++;
            }

            // Comets: glowing orbs with neon tails looping around you on tilted paths
            var cols = new[] { Palette.Pink, Palette.Cyan, Palette.Lemon, Palette.Purple, Palette.Mint };
            for (int i = 0; i < 7; i++)
            {
                var col = cols[i % cols.Length];
                var g = VisualKit.Group(scenery, "Comet", Vector3.zero);
                VisualKit.Primitive(PrimitiveType.Sphere, g, "Head", Vector3.zero, Vector3.one * 0.09f, kit.Neon(col, E, 2f));
                var trail = g.gameObject.AddComponent<TrailRenderer>();
                trail.time = 0.9f;
                trail.widthCurve = AnimationCurve.Linear(0, 0.07f, 1, 0f);
                trail.sharedMaterial = kit.Neon(col, E, 1.4f);
                trail.numCapVertices = 2;
                trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                var orb = g.gameObject.AddComponent<Orbiter>();
                orb.radius = 4.2f + i * 0.55f;
                orb.height = 2.2f + (i % 3) * 0.5f;
                orb.tilt = (i % 2 == 0 ? 1f : -1f) * (14f + i * 3f);
                orb.phase = i * 51f;
                orb.degreesPerSecond = (i % 2 == 0 ? 1f : -1f) * (22f + i * 3f);
                orb.bob = 0.15f; orb.bobSpeed = 0.6f + i * 0.1f;
            }
        }

        void BuildLogo(VisualKit kit)
        {
            var cols = new[] { Palette.Pink, Palette.Cyan, Palette.Lemon, Palette.Pink, Palette.Cyan, Palette.Lemon, Palette.Pink, Palette.Cyan };
            // Spaced by each letter's width (a narrow I, a wide M)
            float Wd(char ch) => ch == 'I' ? 0.34f : ch == 'M' ? 0.86f : LetterStep;
            float total = 0f;
            foreach (char ch in Word) total += Wd(ch);
            float cursor = -total * 0.5f;
            for (int i = 0; i < Word.Length; i++)
            {
                float x = cursor + Wd(Word[i]) * 0.5f;
                cursor += Wd(Word[i]);
                // On a gentle arc around you
                var home = new Vector3(x, LogoY, LogoZ - x * x * 0.04f);
                var t = VisualKit.Text(root, Word[i].ToString(), home, 0.78f, Palette.White, 1.2f, true, cols[i]);
                t.textWrappingMode = TextWrappingModes.NoWrap;
                t.transform.localRotation = Quaternion.LookRotation(new Vector3(home.x, 0, home.z).normalized);
                letters.Add(t);
                letterHome.Add(home);
                var rnd = new Vector3(Mathf.Sin(i * 2.3f) * 9f, Mathf.Cos(i * 1.7f) * 3f + 4f, -1.5f - (i % 3)); // swoop in from the sides
                letterFrom.Add(home + rnd);
                letterMats.Add(t.font != null ? t.fontMaterial : null);
            }
            // A dark marquee board behind the sign, so the sunset never washes the letters out
            var board = kit.Surface(new Color(0.04f, 0.01f, 0.08f), Color.black, E, 0.6f, Palette.Purple);
            VisualKit.Box(root, "Marquee", new Vector3(0, LogoY - 0.12f, LogoZ + 0.3f), new Vector3(total + 0.7f, 1.75f, 0.08f), board);
            kit.NeonFrame(root, new Vector3(0, LogoY - 0.12f, LogoZ + 0.24f), total + 0.7f, 1.75f, Palette.Cyan, E, 0.03f);
            // Underline and subtitle
            kit.NeonTube(root, new Vector3(-2.6f, LogoY - 0.62f, LogoZ - 0.1f), new Vector3(2.6f, LogoY - 0.62f, LogoZ - 0.1f), Palette.Pink, E, 0.025f);
            subtitle = VisualKit.Text(root, "A NEON VR ARCADE  ·  18 GAMES  ·  PLAY WITH A FRIEND", new Vector3(0, LogoY - 0.9f, LogoZ - 0.1f), 0.16f, Palette.Cyan, 7f, true, Palette.Purple);
        }

        void BuildPanel(VisualKit kit)
        {
            panel = WorldPanel.Create(kit, root, "TitleMenu", Palette.Purple, 0.86f, 0.66f);
            panel.Set("PRESS JOIN TO PLAY", "", $"{ArcadeUIManager.Select}  Join");
            panel.body.gameObject.SetActive(false);
            var p = panel.transform;
            statusText = VisualKit.Text(p, "", new Vector3(0, 0.165f, -0.005f), 0.026f, Palette.Cream, 0.8f, false);
            statusText.rectTransform.sizeDelta = new Vector2(0.8f, 0.08f);
            Join = Pill(kit, p, "JOIN ARCADE", new Vector2(0, 0.065f), Palette.Lemon, 0.6f, 0.085f, 0.044f);
            Spectate = Pill(kit, p, "VIEW FROM ABOVE", new Vector2(0, -0.055f), Palette.Cyan, 0.6f, 0.07f, 0.034f);
            Settings = Pill(kit, p, "SETTINGS", new Vector2(-0.155f, -0.165f), Palette.Pink, 0.29f, 0.07f, 0.032f);
            Board = Pill(kit, p, "WII BOARD", new Vector2(0.155f, -0.165f), Palette.Mint, 0.29f, 0.07f, 0.032f);
            panel.hints.transform.localPosition = new Vector3(0, -0.26f, -0.005f);
            panel.hints.fontSize *= 0.8f;
        }

        static PokeButton Pill(VisualKit kit, Transform parent, string text, Vector2 at, Color col, float width, float height, float textH)
        {
            var go = VisualKit.Primitive(PrimitiveType.Cylinder, parent, "Btn_" + text, new Vector3(at.x, at.y, -0.008f), new Vector3(width, 0.006f, height),
                kit.Neon(col, EnvironmentId.UI, 0.9f), Quaternion.Euler(90, 0, 0));
            var b = go.AddComponent<PokeButton>();
            b.radius = 0.06f;
            b.label = VisualKit.Text(parent, text, new Vector3(at.x, at.y, -0.02f), textH, Palette.Deep, width, true);
            return b;
        }

        // ---------------------------------------------------------------- show / hide

        /// <summary>
        /// Put the menu up around you, facing the way you look. With intro, the sign assembles letter by letter
        /// first (the panel appears once it's done). The caller fades the <see cref="E"/> channel in.
        /// </summary>
        public void Show(bool playIntro)
        {
            PlaceAroundHead();
            root.gameObject.SetActive(true);
            intro = playIntro;
            introDone = !playIntro;
            leaving = false;
            warp = 1f;
            landed = playIntro ? 0 : letters.Count;
            shownAt = Time.time;
            for (int i = 0; i < letters.Count; i++)
            {
                letters[i].transform.localPosition = playIntro ? letterFrom[i] : letterHome[i];
                letters[i].transform.localScale = playIntro ? Vector3.zero : Vector3.one;
                letters[i].alpha = 1f;
            }
            subtitle.alpha = playIntro ? 0f : 1f;
            if (music.clip != null)
            {
                music.volume = 0f;
                if (!playIntro) music.Play();
            }
            panel.HideImmediate();
        }

        /// <summary>Editor previews: everything in place, the panel up.</summary>
        public void ShowImmediate()
        {
            root.gameObject.SetActive(true);
            PlaceAroundHead();
            introDone = true;
            for (int i = 0; i < letters.Count; i++)
            {
                letters[i].transform.localPosition = letterHome[i];
                letters[i].transform.localScale = Vector3.one;
            }
            subtitle.alpha = 1f;
            SetStatus("<color=#FFE45C>Wii Board:</color> not connected", "Looking for friends on this Wi-Fi…");
            panel.ShowImmediate();
        }

        public void HideImmediate()
        {
            panel.HideImmediate();
            if (music != null) music.Stop();
            root.gameObject.SetActive(false);
            leaving = false;
            Orbiter.Spread = 1f;
        }

        /// <summary>The menu panel shows when wanted and the intro has finished (hidden under the board / settings screens).</summary>
        public void PanelVisible(bool on)
        {
            wantPanel = on;
            bool show = on && introDone && !leaving && Shown;
            if (show) panel.Show(); else panel.Hide();
        }

        public void SetStatus(string board, string friends)
        {
            string s = board + "\n<size=85%><color=#9BE7FF>" + friends + "</color></size>";
            if (statusText != null && statusText.text != s) statusText.text = s;
        }

        /// <summary>JOIN / VIEW FROM ABOVE: the rings warp, the letters fly apart and everything fades. The caller fades the channel.</summary>
        public IEnumerator Leave(float seconds)
        {
            if (!Shown) yield break;
            leaving = true;
            panel.Hide();
            leaveAt = Time.time;
            leaveFor = seconds;
            if (rise != null) sfx.PlayOneShot(rise, 0.55f);
            float startVol = music.volume;
            for (float t = 0; t < seconds; t += Time.deltaTime)
            {
                music.volume = Mathf.Lerp(startVol, 0f, t / seconds);
                yield return null;
            }
            HideImmediate();
        }

        void PlaceAroundHead()
        {
            if (cam == null) cam = Camera.main;
            if (cam == null || root.parent == null) return;
            var parent = root.parent;
            Vector3 h = parent.InverseTransformPoint(cam.transform.position);
            Vector3 f = parent.InverseTransformDirection(cam.transform.forward); f.y = 0;
            if (f.sqrMagnitude < 1e-4f) f = Vector3.forward;
            root.localPosition = new Vector3(h.x, 0, h.z);
            root.localRotation = Quaternion.LookRotation(f.normalized);
            // The panel at a comfortable reach, just under eye height
            float eye = Mathf.Clamp(h.y, 1.0f, 1.95f);
            panel.transform.localPosition = new Vector3(0, eye - 0.3f, 0.95f);
            panel.transform.localRotation = Quaternion.Euler(12f, 0, 0); // tipped back a little toward your eyes
        }

        // ---------------------------------------------------------------- animation

        void Update()
        {
            if (!Shown) return;
            float now = Time.time, t = now - shownAt;
            float dt = Time.deltaTime;

            // The rings stand still (a calm tunnel to look down, nothing rushing at you): a slow glow ripples
            // along them instead. Leaving, they open outward and the orbiting things spin out wide.
            float leaveE = leaving ? Mathf.SmoothStep(0, 1, (now - leaveAt) / Mathf.Max(0.1f, leaveFor)) : 0f;
            for (int i = 0; i < rings.Count; i++)
            {
                float ripple = 0.5f + 0.5f * Mathf.Sin(now * 1.4f - i * 0.7f);
                rings[i].localScale = Vector3.one * RingRadius * (1f + 0.025f * ripple + leaveE * leaveE * 2.5f);
            }
            Orbiter.Spread = 1f + leaveE * leaveE * 3f;
            floor.localPosition = new Vector3(0, -0.01f, 0);

            // The sign: letters fly in one by one, a note each, then a flash and a gentle wave
            const float first = 0.6f, gap = 0.17f, fly = 0.55f;
            for (int i = 0; i < letters.Count; i++)
            {
                var lt = letters[i].transform;
                if (leaving)
                {
                    float e = Mathf.Clamp01((now - leaveAt) / Mathf.Max(0.1f, leaveFor));
                    Vector3 away = (letterHome[i] - new Vector3(0, LogoY - 1f, 0)).normalized;
                    lt.localPosition = letterHome[i] + away * (e * e * 14f) + Vector3.back * (e * e * 4f);
                    letters[i].alpha = 1f - e;
                    continue;
                }
                float k = intro ? Mathf.Clamp01((t - first - i * gap) / fly) : 1f;
                if (k < 1f)
                {
                    float e = EaseOutBack(k);
                    lt.localPosition = Vector3.LerpUnclamped(letterFrom[i], letterHome[i], e);
                    lt.localScale = Vector3.one * Mathf.Clamp01(k * 1.6f);
                    lt.localRotation = Quaternion.LookRotation(new Vector3(letterHome[i].x, 0, letterHome[i].z).normalized) * Quaternion.Euler(0, (1f - e) * 540f, 0);
                    continue;
                }
                if (i >= landed)
                {
                    landed = i + 1;
                    if (letterClips != null && intro) sfx.PlayOneShot(letterClips[i], 0.45f);
                }
                lt.localScale = Vector3.one;
                lt.localRotation = Quaternion.LookRotation(new Vector3(letterHome[i].x, 0, letterHome[i].z).normalized);
                float wave = Mathf.Sin(now * 2.2f - i * 0.55f);
                lt.localPosition = letterHome[i] + Vector3.up * (wave * 0.06f);
                // Neon flicker-pulse in the glow
                var m = letterMats[i];
                if (m != null)
                {
                    float flash = introDone ? Mathf.Clamp01(1f - (t - (first + letters.Count * gap + fly)) * 1.5f) : 0f;
                    m.SetFloat(ShaderUtilities.ID_GlowPower, 0.45f + 0.25f * (0.5f + 0.5f * wave) + flash * 0.5f);
                }
            }

            float done = first + (letters.Count - 1) * gap + fly;
            if (!introDone && t >= done)
            {
                introDone = true;
                if (stinger != null) sfx.PlayOneShot(stinger, 0.5f);
                if (music.clip != null && !music.isPlaying) music.Play();
                if (wantPanel) PanelVisible(true);
            }
            if (!leaving)
            {
                if (introDone) subtitle.alpha = Mathf.Clamp01(subtitle.alpha + dt * 1.5f);
                const float target = 0.32f; // the master volume (Settings) applies on top
                if (music.isPlaying) music.volume = Mathf.MoveTowards(music.volume, target, dt * 0.15f);
            }
        }

        static float EaseOutBack(float x)
        {
            const float c1 = 1.70158f, c3 = c1 + 1f;
            return 1f + c3 * Mathf.Pow(x - 1f, 3f) + c1 * Mathf.Pow(x - 1f, 2f);
        }

        // ---------------------------------------------------------------- sound

        /// <summary>A rising sweep for JOIN.</summary>
        static AudioClip Rise() => MiniAudio.Make("TitleRise", 1.4f, t =>
        {
            float f = 180f * Mathf.Pow(9f, t / 1.4f);
            float env = Mathf.Clamp01(t * 6f) * Mathf.Clamp01((1.4f - t) * 3f);
            return 0.22f * env * (Mathf.Sin(2 * Mathf.PI * f * t) + 0.4f * (Mathf.PerlinNoise(t * 6000f, 0.3f) - 0.5f));
        });

        /// <summary>
        /// The title loop: slow synthwave in A minor. Am / F / C / G, two bars each, a sixteenth-note arpeggio,
        /// a pulsing bass, a soft pad, kick on every beat and a clap on 2 and 4.
        /// </summary>
        public static AudioClip Music()
        {
            const float bpm = 96f;
            float beat = 60f / bpm, six = beat / 4f, bar = beat * 4f;
            int[][] chords = { new[] { 57, 60, 64 }, new[] { 53, 57, 60 }, new[] { 48, 52, 55 }, new[] { 55, 59, 62 } };
            int[] arp = { 0, 1, 2, 1, 0, 1, 2, 3 };
            float len = bar * 8f;
            // Pre-compute frequencies
            var freq = new float[4][];
            for (int c = 0; c < 4; c++)
            {
                freq[c] = new float[4];
                for (int n = 0; n < 3; n++) freq[c][n] = MiniAudio.Midi(chords[c][n] + 12);
                freq[c][3] = MiniAudio.Midi(chords[c][0] + 24);
            }
            const float TwoPi = 2f * Mathf.PI;
            return MiniAudio.Make("TitleMusic", len, t =>
            {
                int ci = Mathf.Min(3, (int)(t / (bar * 2f)));
                var f = freq[ci];
                // Arpeggio: bright square-ish blips
                int si = (int)(t / six);
                float st = t - si * six;
                float af = f[arp[si % arp.Length]];
                float sq = Mathf.Sin(TwoPi * af * t);
                float v = 0.075f * (sq + 0.3f * Mathf.Sin(3f * TwoPi * af * t)) * Mathf.Exp(-st * 9f);
                // Pad: the chord, soft, swelling across each bar
                float swell = 0.6f + 0.4f * Mathf.Sin(TwoPi * t / bar);
                v += 0.03f * swell * (Mathf.Sin(TwoPi * f[0] * 0.5f * t) + Mathf.Sin(TwoPi * f[1] * 0.5f * t) + Mathf.Sin(TwoPi * f[2] * 0.5f * t));
                // Bass: root, eighth-note pulse, ducked by the kick
                float bt = Mathf.Repeat(t, beat);
                float duck = Mathf.Clamp01(bt * 6f);
                float bf = MiniAudio.Midi(chords[ci][0] - 12);
                float et = Mathf.Repeat(t, beat * 0.5f);
                float saw = 2f * Mathf.Repeat(bf * t, 1f) - 1f;
                v += 0.09f * duck * (0.6f * saw + 0.6f * Mathf.Sin(TwoPi * bf * t)) * Mathf.Exp(-et * 3f);
                // Kick on the beat
                v += 0.28f * Mathf.Sin(TwoPi * (45f + 90f * Mathf.Exp(-bt * 30f)) * bt) * Mathf.Exp(-bt * 9f);
                // Clap on 2 and 4
                int bi = (int)(t / beat);
                if (bi % 2 == 1) v += 0.09f * (Mathf.PerlinNoise(t * 7000f, 1.3f) - 0.5f) * 2f * Mathf.Exp(-bt * 22f);
                // Hats on the off-beats
                float ht = Mathf.Repeat(t + beat * 0.5f, beat);
                v += 0.03f * (Mathf.PerlinNoise(t * 11000f, 4.1f) - 0.5f) * 2f * Mathf.Exp(-ht * 60f);
                return v;
            });
        }
    }
}
