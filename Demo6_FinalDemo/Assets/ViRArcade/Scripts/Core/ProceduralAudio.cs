using UnityEngine;

namespace ViR
{
    /// <summary>
    /// Original placeholder sounds generated in code, so there are no copyright or asset issues.
    /// Swap any of these for real AudioClips later by assigning clips on ArcadeAudio.
    /// </summary>
    public static class ProceduralAudio
    {
        const int SR = 22050;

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

        static float Sine(float f, float t) => Mathf.Sin(2f * Mathf.PI * f * t);
        static float Pluck(float f, float t, float decay) => t < 0 ? 0 : (Sine(f, t) + 0.3f * Sine(f * 2f, t)) * Mathf.Exp(-t * decay);
        static float Midi(int note) => 440f * Mathf.Pow(2f, (note - 69) / 12f);
        // Snap a frequency so it completes a whole number of cycles in `loop` seconds (seamless loops).
        static float Loopable(float f, float loop) => Mathf.Round(f * loop) / loop;

        /// <summary>Soft two-note chime: a machine got focus.</summary>
        public static AudioClip Chime() => Make("Chime", 0.6f, (t, i) =>
            0.25f * (Pluck(Midi(84), t, 7f) + Pluck(Midi(91), t - 0.07f, 6f)));

        /// <summary>Rising arpeggio: confirm.</summary>
        public static AudioClip Confirm() => Make("Confirm", 0.6f, (t, i) =>
        {
            int[] notes = { 72, 76, 79, 84 };
            float s = 0;
            for (int k = 0; k < notes.Length; k++) s += Pluck(Midi(notes[k]), t - k * 0.07f, 9f);
            return s * 0.2f;
        });

        /// <summary>Falling two notes: cancel / back.</summary>
        public static AudioClip Back() => Make("Back", 0.4f, (t, i) =>
            0.22f * (Pluck(Midi(79), t, 10f) + Pluck(Midi(72), t - 0.09f, 9f)));

        /// <summary>Filtered-noise sweep used during environment transitions.</summary>
        public static AudioClip Whoosh(float seconds = 2.2f)
        {
            var rng = new System.Random(7);
            float lp = 0, lp2 = 0;
            return Make("Whoosh", seconds, (t, i) =>
            {
                float x = t / seconds;
                float env = Mathf.Sin(Mathf.PI * x);
                float cutoff = Mathf.Lerp(0.02f, 0.35f, Mathf.Sin(Mathf.PI * x)); // opens then closes
                float noise = (float)rng.NextDouble() * 2f - 1f;
                lp += cutoff * (noise - lp);
                lp2 += cutoff * (lp - lp2);
                float shimmer = 0.15f * Sine(Mathf.Lerp(300f, 1200f, x), t) * env;
                return (lp2 * 1.6f + shimmer) * env * 0.5f;
            });
        }

        /// <summary>8-second seamless ambient pad with soft plucks: the main arcade.</summary>
        public static AudioClip ArcadeAmbience()
        {
            const float L = 8f;
            int[] chordA = { 57, 64, 69, 72 }; // A minor-ish
            int[] chordB = { 53, 60, 65, 69 }; // F major-ish
            int[] arp = { 76, 79, 81, 84, 81, 79, 76, 72 };
            return Make("ArcadeAmbience", L, (t, i) =>
            {
                float xfade = Mathf.SmoothStep(0, 1, Mathf.PingPong(t / (L / 2), 1f));
                float pad = 0;
                for (int k = 0; k < 4; k++)
                {
                    float a = Sine(Loopable(Midi(chordA[k]), L), t);
                    float b = Sine(Loopable(Midi(chordB[k]), L), t);
                    pad += Mathf.Lerp(a, b, xfade);
                }
                pad *= 0.045f * (0.8f + 0.2f * Sine(0.25f, t));
                float step = 0.5f;
                int idx = Mathf.FloorToInt(t / step);
                float local = t - idx * step;
                float pl = Pluck(Midi(arp[idx % arp.Length]), local, 6f) * 0.06f;
                return pad + pl;
            });
        }

        /// <summary>4-second 120 BPM beat loop: dance stage.</summary>
        public static AudioClip DanceBeat()
        {
            var rng = new System.Random(3);
            const float beat = 0.5f;
            int[] bass = { 45, 45, 48, 43 };
            return Make("DanceBeat", 4f, (t, i) =>
            {
                float bt = t % beat;
                float kick = Sine(50f + 110f * Mathf.Exp(-bt * 30f), bt) * Mathf.Exp(-bt * 9f);
                float ht = (t + beat * 0.5f) % beat;
                float hat = ((float)rng.NextDouble() * 2f - 1f) * Mathf.Exp(-ht * 60f) * 0.25f;
                int bar = Mathf.FloorToInt(t / 1f) % bass.Length;
                float bassNote = Sine(Midi(bass[bar]), t) * 0.18f * (0.6f + 0.4f * Mathf.Exp(-bt * 6f));
                return (kick * 0.5f + hat + bassNote) * 0.6f;
            });
        }

        /// <summary>6-second music-box loop: claw machine / prize room.</summary>
        public static AudioClip ClawMusic()
        {
            int[] melody = { 79, 84, 88, 86, 84, 79, 81, 84, 83, 79, 76, 77 };
            return Make("ClawMusic", 6f, (t, i) =>
            {
                const float step = 0.5f;
                int idx = Mathf.FloorToInt(t / step);
                float local = t - idx * step;
                float note = Pluck(Midi(melody[idx % melody.Length]), local, 5f);
                float bell = 0.3f * Sine(Midi(melody[idx % melody.Length]) * 3f, local) * Mathf.Exp(-local * 12f);
                return (note + bell) * 0.12f;
            });
        }
    }
}
