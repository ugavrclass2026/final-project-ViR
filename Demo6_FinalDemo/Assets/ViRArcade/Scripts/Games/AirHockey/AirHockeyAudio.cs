using UnityEngine;

namespace ViR.AirHockey
{
    /// <summary>
    /// Every air hockey sound, synthesized (no audio files): impacts use modal synthesis (a few decaying
    /// resonances per material plus a contact click), the blower is a motor hum plus rushing air, and the
    /// puck's glide is band-passed air hiss. All sounds are 3D and play where they happen on the table.
    /// </summary>
    public class AirHockeyAudio : MonoBehaviour
    {
        const int SR = 44100;

        AudioClip[] malletHits, railHits, postHits;
        AudioClip goalDrop, goalHorn, beep, go, win, lose, click, grab, release, blowerLoop, hissLoop, airOn, airOff;
        AudioSource blower, hiss;
        AudioSource[] pool;
        int next;
        AirHockeyTableView view;
        float blowerTarget = 1f, blowerLevel;

        public void Init(AirHockeyTableView tableView)
        {
            view = tableView;
            var rng = new System.Random(5);
            malletHits = new AudioClip[4];
            railHits = new AudioClip[4];
            postHits = new AudioClip[2];
            for (int i = 0; i < 4; i++)
            {
                float j = 1f + ((float)rng.NextDouble() - 0.5f) * 0.12f;
                // Hard plastic mallet rim on a Lexan puck: bright, short, clicky.
                malletHits[i] = Impact("MalletHit", 0.22f, new[] { 1450f * j, 2380f * j, 3920f * j, 5650f * j }, new[] { 38f, 52f, 70f, 95f },
                    new[] { 1f, 0.55f, 0.38f, 0.2f }, click: 0.9f, thumpHz: 230f, thump: 0.35f, seed: i);
                // Puck into a rubber-cushioned rail: duller, woodier, with a low thud.
                railHits[i] = Impact("RailHit", 0.3f, new[] { 610f * j, 990f * j, 1720f * j }, new[] { 30f, 42f, 60f },
                    new[] { 0.7f, 0.45f, 0.2f }, click: 0.45f, thumpHz: 135f, thump: 0.9f, seed: 10 + i);
            }
            for (int i = 0; i < 2; i++)
                postHits[i] = Impact("PostHit", 0.7f, new[] { 2120f + i * 90, 3390f, 5180f }, new[] { 10f, 15f, 22f },
                    new[] { 0.8f, 0.5f, 0.3f }, click: 0.8f, thumpHz: 300f, thump: 0.3f, seed: 20 + i);
            goalDrop = GoalDrop();
            goalHorn = Horn();
            beep = Tone("Beep", 0.13f, 880f, 0f, 0.35f);
            go = Tone("Go", 0.45f, 1320f, 660f, 0.4f);
            win = Arpeggio("Win", new[] { 72, 76, 79, 84, 88 }, 0.11f, 0.35f);
            lose = Arpeggio("Lose", new[] { 76, 72, 67, 60 }, 0.16f, 0.3f);
            click = Impact("Click", 0.08f, new[] { 3200f, 5100f }, new[] { 120f, 160f }, new[] { 0.5f, 0.3f }, 0.6f, 0f, 0f, 30);
            grab = Impact("Grab", 0.1f, new[] { 900f, 1600f }, new[] { 70f, 90f }, new[] { 0.4f, 0.2f }, 0.3f, 180f, 0.4f, 31);
            release = Impact("Release", 0.08f, new[] { 1200f }, new[] { 90f }, new[] { 0.3f }, 0.2f, 0f, 0f, 32);
            blowerLoop = BlowerLoop();
            hissLoop = HissLoop();
            airOn = Sweep("AirOn", 0.9f, 60f, 118f, rising: true);
            airOff = Sweep("AirOff", 0.9f, 118f, 40f, rising: false);

            blower = MakeSource("Blower", view.transform, new Vector3(0, view.surfaceY - 0.3f, 0));
            blower.clip = blowerLoop;
            blower.loop = true;
            blower.volume = 0f;
            blower.minDistance = 0.8f;
            blower.Play();
            hiss = MakeSource("PuckHiss", view.puck, Vector3.zero);
            hiss.clip = hissLoop;
            hiss.loop = true;
            hiss.volume = 0f;
            hiss.Play();
            pool = new AudioSource[10];
            for (int i = 0; i < pool.Length; i++) pool[i] = MakeSource("Sfx", view.transform, Vector3.zero);
        }

        AudioSource MakeSource(string name, Transform parent, Vector3 local)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = local;
            var s = go.AddComponent<AudioSource>();
            s.playOnAwake = false;
            s.spatialBlend = 1f;
            s.rolloffMode = AudioRolloffMode.Logarithmic;
            s.minDistance = 0.35f;
            s.maxDistance = 10f;
            s.dopplerLevel = 0f;
            return s;
        }

        // ---------------------------------------------------------------- playback

        public void Contact(Contact c, Vector3 world)
        {
            float v = c.impactSpeed;
            if (v < 0.08f) return; // resting contact
            float level = Mathf.Pow(Mathf.Clamp01(v / 5f), 0.7f);
            AudioClip clip = c.kind switch
            {
                ContactKind.Mallet => malletHits[Random.Range(0, malletHits.Length)],
                ContactKind.Post => postHits[Random.Range(0, postHits.Length)],
                _ => railHits[Random.Range(0, railHits.Length)],
            };
            // Harder hits ring a touch higher (stiffer contact).
            Play(clip, world, 0.25f + 0.75f * level, 0.97f + 0.08f * level + Random.Range(-0.02f, 0.02f));
        }

        public void Goal(Vector3 world)
        {
            Play(goalDrop, world, 1f, 1f);
            Play(goalHorn, view.ToWorld(Vector2.zero, 0.7f), 0.7f, 1f, 0.35f);
        }

        public void Beep(bool final) => Play(final ? go : beep, view.ToWorld(Vector2.zero, 0.7f), 0.6f, 1f);
        public void Win(bool won) => Play(won ? win : lose, view.ToWorld(Vector2.zero, 0.7f), 0.7f, 1f);
        public void Click(Vector3 at) => Play(click, at, 0.6f, 1f);
        public void Grab(Vector3 at, bool down) => Play(down ? grab : release, at, 0.5f, Random.Range(0.95f, 1.05f));

        public void SetAir(bool on)
        {
            if (on == blowerTarget > 0.5f) return;
            blowerTarget = on ? 1f : 0f;
            Play(on ? airOn : airOff, blower.transform.position, 0.5f, 1f);
        }

        /// <summary>Call every frame with the puck's speed (m/s) and whether it's floating on air.</summary>
        public void Tick(float puckSpeed, bool puckOnTable)
        {
            blowerLevel = Mathf.MoveTowards(blowerLevel, blowerTarget, Time.deltaTime / 0.8f);
            blower.volume = 0.22f * blowerLevel;
            blower.pitch = 0.75f + 0.25f * blowerLevel;
            float target = puckOnTable ? Mathf.Clamp01(puckSpeed / 6f) * (0.25f + 0.75f * blowerLevel) : 0f;
            hiss.volume = Mathf.Lerp(hiss.volume, 0.45f * target, 1f - Mathf.Exp(-20f * Time.deltaTime));
            hiss.pitch = 0.85f + 0.35f * Mathf.Clamp01(puckSpeed / 8f);
        }

        void Play(AudioClip clip, Vector3 at, float volume, float pitch, float spatial = 1f)
        {
            var s = pool[next];
            next = (next + 1) % pool.Length;
            s.transform.position = at;
            s.spatialBlend = spatial;
            s.pitch = pitch;
            s.PlayOneShot(clip, volume);
        }

        // ---------------------------------------------------------------- synthesis

        delegate float Synth(float t, int i);

        static AudioClip Make(string name, float seconds, Synth f)
        {
            int n = Mathf.CeilToInt(SR * seconds);
            var data = new float[n];
            for (int i = 0; i < n; i++) data[i] = Mathf.Clamp(f(i / (float)SR, i), -1f, 1f);
            var clip = AudioClip.Create(name, n, 1, SR, false);
            clip.SetData(data, 0);
            return clip;
        }

        /// <summary>Modal impact: decaying resonances + a sub-millisecond contact click + a low body thump.</summary>
        static AudioClip Impact(string name, float seconds, float[] freqs, float[] decays, float[] amps, float click, float thumpHz, float thump, int seed)
        {
            var rng = new System.Random(seed);
            float[] phase = new float[freqs.Length];
            for (int k = 0; k < phase.Length; k++) phase[k] = (float)rng.NextDouble() * 6.283f;
            float hp = 0, prev = 0;
            return Make(name, seconds, (t, i) =>
            {
                float s = 0f;
                for (int k = 0; k < freqs.Length; k++) s += amps[k] * Mathf.Sin(6.2832f * freqs[k] * t + phase[k]) * Mathf.Exp(-decays[k] * t);
                if (thump > 0f) s += thump * Mathf.Sin(6.2832f * thumpHz * t) * Mathf.Exp(-45f * t);
                // Contact click: high-passed noise burst, ~1.5 ms
                float n = (float)rng.NextDouble() * 2f - 1f;
                hp = 0.75f * (hp + n - prev);
                prev = n;
                s += click * hp * Mathf.Exp(-t / 0.0015f);
                float attack = Mathf.Clamp01(t / 0.0004f);
                return s * attack * 0.45f;
            });
        }

        /// <summary>Puck drops into the slot (clunk) and rattles down the return chute.</summary>
        static AudioClip GoalDrop()
        {
            var rng = new System.Random(77);
            float[] hits = { 0f, 0.09f, 0.16f, 0.22f, 0.27f, 0.31f, 0.38f, 0.47f, 0.58f, 0.72f };
            float lp = 0;
            return Make("GoalDrop", 1.1f, (t, i) =>
            {
                float s = 0f;
                for (int k = 0; k < hits.Length; k++)
                {
                    float dt = t - hits[k];
                    if (dt < 0f) continue;
                    float a = k == 0 ? 1f : 0.45f * Mathf.Exp(-k * 0.25f);
                    s += a * (0.8f * Mathf.Sin(6.2832f * (k == 0 ? 170f : 420f + k * 37f) * dt) * Mathf.Exp(-(k == 0 ? 28f : 55f) * dt)
                              + 0.5f * Mathf.Sin(6.2832f * 1250f * dt) * Mathf.Exp(-90f * dt));
                }
                float n = (float)rng.NextDouble() * 2f - 1f;
                lp += 0.08f * (n - lp);
                s += lp * 0.6f * Mathf.Clamp01((t - 0.1f) * 4f) * Mathf.Exp(-3.5f * t); // rolling rumble
                return s * 0.5f;
            });
        }

        /// <summary>Arena goal horn: a detuned, slightly vibrato'd synth chord.</summary>
        static AudioClip Horn()
        {
            float[] f = { 233f, 293.7f, 349.2f, 466f };
            return Make("GoalHorn", 1.3f, (t, i) =>
            {
                float env = Mathf.Clamp01(t / 0.04f) * Mathf.Clamp01((1.3f - t) / 0.35f);
                float vib = 1f + 0.004f * Mathf.Sin(6.2832f * 5.5f * t);
                float s = 0f;
                foreach (var x in f)
                {
                    // band-limited-ish saw: a few harmonics
                    for (int h = 1; h <= 5; h++) s += Mathf.Sin(6.2832f * x * vib * h * t) / h;
                }
                return s * env * 0.07f;
            });
        }

        static AudioClip Tone(string name, float seconds, float f0, float f1, float vol) => Make(name, seconds, (t, i) =>
        {
            float f = f1 > 0 ? Mathf.Lerp(f0, f1, t / seconds) : f0;
            float env = Mathf.Clamp01(t / 0.005f) * Mathf.Clamp01((seconds - t) / 0.05f);
            return (Mathf.Sin(6.2832f * f * t) + 0.3f * Mathf.Sin(6.2832f * f * 2f * t)) * env * vol;
        });

        static AudioClip Arpeggio(string name, int[] notes, float step, float vol) => Make(name, notes.Length * step + 0.6f, (t, i) =>
        {
            float s = 0f;
            for (int k = 0; k < notes.Length; k++)
            {
                float dt = t - k * step;
                if (dt < 0) continue;
                float f = 440f * Mathf.Pow(2f, (notes[k] - 69) / 12f);
                s += (Mathf.Sin(6.2832f * f * dt) + 0.4f * Mathf.Sin(6.2832f * f * 2f * dt)) * Mathf.Exp(-4f * dt);
            }
            return s * vol * 0.5f;
        });

        /// <summary>Blower motor spinning up or down: hum glides between frequencies with rushing air.</summary>
        static AudioClip Sweep(string name, float seconds, float fromHz, float toHz, bool rising)
        {
            var rng = new System.Random(9);
            float phase = 0, lp = 0;
            return Make(name, seconds, (t, i) =>
            {
                float x = t / seconds;
                float f = Mathf.Lerp(fromHz, toHz, Mathf.SmoothStep(0, 1, x));
                phase += 6.2832f * f / SR;
                float n = (float)rng.NextDouble() * 2f - 1f;
                lp += 0.05f * (n - lp);
                float level = rising ? x : 1f - x;
                float env = Mathf.Clamp01(t / 0.05f) * Mathf.Clamp01((seconds - t) / 0.1f);
                return (0.3f * Mathf.Sin(phase) + 0.15f * Mathf.Sin(phase * 2f) + 0.8f * lp) * (0.3f + 0.7f * level) * env * 0.6f;
            });
        }

        /// <summary>Seamless blower loop: 118 Hz motor hum with harmonics + low rushing air.</summary>
        static AudioClip BlowerLoop()
        {
            const float L = 2f;
            var rng = new System.Random(11);
            float lp = 0, lp2 = 0;
            var clip = Make("BlowerLoop", L, (t, i) =>
            {
                float f = Mathf.Round(118f * L) / L; // whole cycles per loop
                float hum = 0.35f * Mathf.Sin(6.2832f * f * t) + 0.18f * Mathf.Sin(6.2832f * f * 2f * t) + 0.08f * Mathf.Sin(6.2832f * f * 3f * t);
                float n = (float)rng.NextDouble() * 2f - 1f;
                lp += 0.12f * (n - lp);
                lp2 += 0.03f * (n - lp2);
                return (hum * 0.6f + lp * 0.9f + lp2 * 0.8f) * 0.45f;
            });
            return Crossfaded(clip, 0.25f);
        }

        /// <summary>Seamless hiss loop: band-passed noise (air escaping under the puck).</summary>
        static AudioClip HissLoop()
        {
            var rng = new System.Random(13);
            float hp = 0, prev = 0, lp = 0;
            var clip = Make("HissLoop", 1.5f, (t, i) =>
            {
                float n = (float)rng.NextDouble() * 2f - 1f;
                hp = 0.92f * (hp + n - prev);
                prev = n;
                lp += 0.45f * (hp - lp);
                return lp * 0.5f;
            });
            return Crossfaded(clip, 0.2f);
        }

        /// <summary>Makes a noise clip loop without a click by crossfading its tail into its head.</summary>
        static AudioClip Crossfaded(AudioClip clip, float fadeSeconds)
        {
            int n = clip.samples, f = Mathf.Min(Mathf.CeilToInt(fadeSeconds * SR), n / 2);
            var d = new float[n];
            clip.GetData(d, 0);
            var o = new float[n - f];
            for (int i = 0; i < o.Length; i++) o[i] = d[i];
            for (int i = 0; i < f; i++)
            {
                float a = i / (float)f;
                o[i] = d[i] * a + d[n - f + i] * (1f - a);
            }
            var loop = AudioClip.Create(clip.name, o.Length, 1, SR, false);
            loop.SetData(o, 0);
            return loop;
        }
    }
}
