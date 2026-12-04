using TMPro;
using UnityEngine;

namespace ViR.Mini
{
    /// <summary>
    /// Shared frame for the quick single-player booth games (whack-a-mole, hoop shot, blaster, memory):
    /// a counter with a score screen, a 3-2-1 countdown, a timer, a saved high score, and "trigger to play
    /// again". Everything lives on the machine itself (they play in place, in the arcade's own channel), so
    /// a friend walking by sees you play. B / the palm EXIT leaves.
    /// </summary>
    public abstract class MiniGame : MonoBehaviour, IArcadeGame, IStartable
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

        enum Phase { Idle, Ready, Countdown, Playing, Over }
        Phase phase = Phase.Idle;
        float countdown;
        bool paused;
        readonly bool[] trigWas = new bool[2];
        AudioClip startClip, overClip;
        PokeButton exitButton;

        /// <summary>Height of the counter you stand at (Skee-Ball's is low: its lane starts at knee height).</summary>
        protected virtual float CounterHeight => 0.84f;

        /// <summary>Seconds per round; 0 = no timer (the game ends itself with <see cref="GameOver"/>).</summary>
        protected virtual float Duration => 45f;
        protected virtual string HowTo => "";
        string HiKey => "ViR.Mini." + cfg.id;
        protected int HighScore { get => PlayerPrefs.GetInt(HiKey, 0); set { PlayerPrefs.SetInt(HiKey, value); PlayerPrefs.Save(); } }

        public static bool IsMini(CabinetStyle s) => s == CabinetStyle.HoopShot || s == CabinetStyle.TargetBlaster || s == CabinetStyle.SkeeBall;

        /// <summary>Builds the booth and its game onto a machine root (local +Z faces the player).</summary>
        public static MiniGame Create(VisualKit kit, Transform root, MachineConfig cfg, CabinetParts parts)
        {
            MiniGame g = cfg.style switch
            {
                CabinetStyle.HoopShot => root.gameObject.AddComponent<HoopShot>(),
                CabinetStyle.SkeeBall => root.gameObject.AddComponent<SkeeBall>(),
                _ => root.gameObject.AddComponent<TargetBlaster>(),
            };
            g.kit = kit;
            g.cfg = cfg;
            g.audioSrc = root.gameObject.AddComponent<AudioSource>();
            g.audioSrc.playOnAwake = false;
            g.audioSrc.spatialBlend = 0.8f;
            g.startClip = MiniAudio.Arp(new[] { 72, 76, 79, 84 }, 0.08f);
            g.overClip = MiniAudio.Arp(new[] { 79, 76, 72, 67 }, 0.12f);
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

            // EXIT button on a post at your right hand (the arcade's PLAY console is at your left)
            var exitPos = new Vector3(-0.68f, 0.95f, 0.45f);
            VisualKit.Box(root, "ExitPost", new Vector3(exitPos.x, exitPos.y * 0.5f, exitPos.z), new Vector3(0.04f, exitPos.y, 0.04f), dark);
            var exitPanel = VisualKit.Group(root, "ExitConsole", exitPos, Quaternion.Euler(30f, 0f, 0f));   // tilted toward you
            VisualKit.Box(exitPanel, "Panel", Vector3.zero, new Vector3(0.16f, 0.02f, 0.17f), dark);
            var exitGo = VisualKit.Primitive(PrimitiveType.Cylinder, exitPanel, "Button_EXIT", new Vector3(0, 0.015f, -0.015f), new Vector3(0.09f, 0.008f, 0.09f), kit.Neon(Palette.Warm, Env, 0.9f));
            exitButton = exitGo.AddComponent<PokeButton>();
            var exitLabel = VisualKit.Text(exitPanel, "EXIT", new Vector3(0, 0.022f, 0.06f), 0.024f, Palette.White, 0.3f, true, Palette.Warm);
            exitLabel.transform.localRotation = Quaternion.Euler(90, 180, 0);   // reads the right way up from where you stand
            exitButton.label = exitLabel;
            exitButton.Pressed += () => ctx?.requestExit?.Invoke();
            exitButton.Show(false);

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
            mq.gameObject.AddComponent<Bobber>().amplitude = 0.025f;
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
            paused = false;
            exitButton?.Show(true);
            OnEnter();
            EnterReady();
        }

        /// <summary>You just walked up and pressed PLAY (before START).</summary>
        protected virtual void OnEnter() { }

        /// <summary>START (on the podium): a round only ever begins when you press it.</summary>
        public void StartPressed()
        {
            if (ctx == null || paused) return;
            if (phase == Phase.Ready || phase == Phase.Over) StartCountdown();
        }

        /// <summary>Waiting for START.</summary>
        protected void EnterReady()
        {
            if (playing) OnRoundStop();
            playing = false;
            phase = Phase.Ready;
            scoreText.text = "READY";
            infoText.text = HowTo + "\n<color=#FFE45C>Press START</color>";
        }

        protected bool IsReady => phase == Phase.Ready;

        public void Tick()
        {
            if (paused || ctx == null) return;
            if (ctx.nav.BackPressed) { ctx.requestExit?.Invoke(); return; }
            float dt = Time.deltaTime;
            switch (phase)
            {
                case Phase.Countdown:
                    countdown -= dt;
                    scoreText.text = countdown > 0.5f ? Mathf.CeilToInt(countdown - 0.5f).ToString() : "GO!";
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
                        timeLeft -= dt;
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

        /// <summary>Editor previews: show the in-game EXIT button.</summary>
        public void PreviewExit(bool on) => exitButton?.Show(on);

        public void End()
        {
            if (playing) OnRoundStop();
            playing = false;
            phase = Phase.Idle;
            ctx = null;
            exitButton?.Show(false);
            ShowAttract();
        }

        // ---------------------------------------------------------------- flow helpers

        protected virtual void StartCountdown()
        {
            if (playing) OnRoundStop();
            playing = false;
            phase = Phase.Countdown;
            countdown = 3.5f;
            infoText.text = HowTo;
        }

        /// <summary>End the round now (timer ran out, or the game decided).</summary>
        protected void GameOver()
        {
            if (phase != Phase.Playing) return;
            playing = false;
            phase = Phase.Over;
            OnRoundStop();
            audioSrc.PlayOneShot(overClip, 0.6f);
            bool best = score > HighScore;
            if (best) HighScore = score;
            scoreText.text = score.ToString();
            infoText.text = OverLine(best) + "\nSTART: play again  ·  EXIT: leave";
        }

        protected virtual string OverLine(bool best) => best ? "<color=#FFE45C>NEW HIGH SCORE!</color>" : $"HIGH SCORE {HighScore}";
        protected bool IsOver => phase == Phase.Over;

        protected virtual void ShowScore()
        {
            scoreText.text = score.ToString();
            infoText.text = Duration > 0f ? $"TIME {Mathf.CeilToInt(timeLeft)}   ·   HIGH {HighScore}" : $"HIGH {HighScore}";
        }

        void ShowAttract()
        {
            if (scoreText == null) return;
            scoreText.text = "PLAY!";
            infoText.text = HighScore > 0 ? $"HIGH SCORE {HighScore}" : "Press PLAY on the console";
        }

        void Update()
        {
            if (phase == Phase.Idle) AttractTick(Time.deltaTime);
        }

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
        static float Midi(int n) => 440f * Mathf.Pow(2f, (n - 69) / 12f);

        static AudioClip Make(string name, float seconds, System.Func<float, float> f)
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
