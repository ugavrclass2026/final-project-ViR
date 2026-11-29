using UnityEngine;

namespace ViR.Zorb
{
    /// <summary>Cartoon sounds for ZAP-A-ZORB, all synthesized: boings, goo squishes, plops, giggles, bombs, music.</summary>
    public class ZorbAudio : MonoBehaviour
    {
        const int SR = 44100;
        AudioClip[] boings, squishes, plops, giggles;
        AudioClip bubblePop, bombBuzz, boom, chime, beep, go, fanfare, music, whoosh;
        AudioSource[] pool;
        AudioSource musicSource;
        int next;

        public void Init(Transform at)
        {
            boings = new AudioClip[3];
            squishes = new AudioClip[3];
            plops = new AudioClip[3];
            giggles = new AudioClip[2];
            for (int i = 0; i < 3; i++)
            {
                boings[i] = Boing(420f + i * 60f);
                squishes[i] = Squish(i);
                plops[i] = Plop(260f + i * 70f);
            }
            giggles[0] = Giggle(0);
            giggles[1] = Giggle(1);
            bubblePop = Pop();
            bombBuzz = Buzz();
            boom = Boom();
            chime = Chime();
            beep = Tone(0.12f, 988f, 0f);
            go = Tone(0.4f, 1318f, 1975f);
            fanfare = Fanfare();
            whoosh = Whoosh();
            music = Music();

            pool = new AudioSource[10];
            for (int i = 0; i < pool.Length; i++) pool[i] = Source(at, 1f);
            musicSource = Source(at, 0.5f);
            musicSource.clip = music;
            musicSource.loop = true;
            musicSource.volume = 0.28f;
        }

        static AudioSource Source(Transform at, float spatial)
        {
            var s = new GameObject("ZorbSfx").AddComponent<AudioSource>();
            s.transform.SetParent(at, false);
            s.playOnAwake = false;
            s.spatialBlend = spatial;
            s.minDistance = 0.4f;
            s.maxDistance = 8f;
            s.rolloffMode = AudioRolloffMode.Logarithmic;
            s.dopplerLevel = 0;
            return s;
        }

        void Play(AudioClip c, Vector3 at, float vol, float pitch = 1f)
        {
            var s = pool[next];
            next = (next + 1) % pool.Length;
            s.transform.position = at;
            s.pitch = pitch;
            s.PlayOneShot(c, vol);
        }

        public void Bonk(Vector3 at, float strength)
        {
            Play(boings[Random.Range(0, 3)], at, 0.5f + 0.5f * strength, 1.1f - 0.25f * strength);
            Play(squishes[Random.Range(0, 3)], at, 0.4f + 0.5f * strength);
        }
        public void Plop(Vector3 at) => Play(plops[Random.Range(0, 3)], at, 0.35f, Random.Range(0.9f, 1.15f));
        public void Giggle(Vector3 at) => Play(giggles[Random.Range(0, 2)], at, 0.45f, Random.Range(0.95f, 1.15f));
        public void BubblePop(Vector3 at) => Play(bubblePop, at, 0.7f);
        public void Bomb(Vector3 at) { Play(bombBuzz, at, 0.6f); Play(boom, at, 0.9f); }
        public void Chime(Vector3 at) => Play(chime, at, 0.7f);
        public void Beep(Vector3 at, bool final) => Play(final ? go : beep, at, 0.6f);
        public void Fanfare(Vector3 at) => Play(fanfare, at, 0.7f);
        public void Whoosh(Vector3 at, float speed) => Play(whoosh, at, Mathf.Clamp01(speed / 4f) * 0.35f, 0.8f + speed * 0.1f);

        public void Music(bool on)
        {
            if (on && !musicSource.isPlaying) { musicSource.pitch = 1f; musicSource.Play(); }
            if (!on) musicSource.Stop();
        }

        /// <summary>The tune speeds up (and rises) as the clock runs out.</summary>
        public void Hurry(float timeLeft) => musicSource.pitch = timeLeft < 15f ? Mathf.Lerp(1.18f, 1f, timeLeft / 15f) : 1f;

        // ---------------------------------------------------------------- synthesis

        delegate float Synth(float t);

        static AudioClip Make(string name, float seconds, Synth f)
        {
            int n = Mathf.CeilToInt(SR * seconds);
            var d = new float[n];
            for (int i = 0; i < n; i++) d[i] = Mathf.Clamp(f(i / (float)SR), -1f, 1f);
            var c = AudioClip.Create(name, n, 1, SR, false);
            c.SetData(d, 0);
            return c;
        }

        static float Sin(float ph) => Mathf.Sin(ph * 6.2832f);

        /// <summary>Rubbery boing: pitch drops with a wobble, like a spring.</summary>
        static AudioClip Boing(float f0)
        {
            float ph = 0;
            return Make("Boing", 0.45f, t =>
            {
                float f = f0 * (0.45f + 0.55f * Mathf.Exp(-t * 9f)) * (1f + 0.06f * Mathf.Sin(t * 70f) * Mathf.Exp(-t * 4f));
                ph += f / SR;
                return (Sin(ph) + 0.25f * Sin(ph * 2f)) * Mathf.Exp(-t * 6f) * Mathf.Clamp01(t / 0.003f) * 0.5f;
            });
        }

        /// <summary>Goo squish: filtered noise burst over a soft thud.</summary>
        static AudioClip Squish(int seed)
        {
            var rng = new System.Random(seed + 3);
            float lp = 0;
            return Make("Squish", 0.25f, t =>
            {
                float n = (float)rng.NextDouble() * 2f - 1f;
                lp += Mathf.Lerp(0.5f, 0.05f, t / 0.25f) * (n - lp);
                return (lp * 0.9f + 0.5f * Sin(t * 110f) * Mathf.Exp(-t * 30f)) * Mathf.Exp(-t * 14f) * 0.6f;
            });
        }

        /// <summary>Pop-up plop: quick rising blip.</summary>
        static AudioClip Plop(float f0)
        {
            float ph = 0;
            return Make("Plop", 0.12f, t =>
            {
                ph += f0 * (1f + t * 18f) / SR;
                return Sin(ph) * Mathf.Exp(-t * 28f) * 0.5f;
            });
        }

        /// <summary>Alien giggle: a few quick FM chirps.</summary>
        static AudioClip Giggle(int v)
        {
            return Make("Giggle", 0.5f, t =>
            {
                int k = Mathf.FloorToInt(t / 0.09f);
                float lt = t - k * 0.09f;
                float f = (v == 0 ? 1200f : 1500f) - k * 60f;
                float mod = Sin(lt * 37f) * 2.5f;
                return Mathf.Sin(6.2832f * f * lt + mod) * Mathf.Exp(-lt * 30f) * (k < 5 ? 0.35f : 0f);
            });
        }

        static AudioClip Pop()
        {
            var rng = new System.Random(8);
            return Make("BubblePop", 0.15f, t =>
                ((float)rng.NextDouble() * 2f - 1f) * Mathf.Exp(-t * 90f) * 0.8f + Sin(t * 1800f * (1f + t * 4f)) * Mathf.Exp(-t * 35f) * 0.4f);
        }

        static AudioClip Buzz() => Make("BombBuzz", 0.5f, t =>
            (Mathf.Sign(Sin(t * 110f)) * 0.5f + Mathf.Sign(Sin(t * 116f)) * 0.5f) * 0.25f * Mathf.Clamp01((0.5f - t) / 0.1f));

        static AudioClip Boom()
        {
            var rng = new System.Random(4);
            float lp = 0;
            return Make("Boom", 1.0f, t =>
            {
                float n = (float)rng.NextDouble() * 2f - 1f;
                lp += 0.06f * (n - lp);
                return (lp * 1.6f + Sin(t * (55f + 60f * Mathf.Exp(-t * 6f))) * 0.6f) * Mathf.Exp(-t * 3.5f) * Mathf.Clamp01(t / 0.005f) * 0.7f;
            });
        }

        static AudioClip Chime() => Make("Chime", 1.0f, t =>
        {
            float s = 0;
            float[] f = { 1568f, 2093f, 2637f, 3136f };
            for (int k = 0; k < f.Length; k++)
            {
                float lt = t - k * 0.06f;
                if (lt > 0) s += Sin(lt * f[k]) * Mathf.Exp(-lt * 4f);
            }
            return s * 0.18f;
        });

        static AudioClip Tone(float sec, float f0, float f1) => Make("Beep", sec, t =>
            Sin(t * (f1 > 0 ? Mathf.Lerp(f0, f1, t / sec) : f0)) * Mathf.Clamp01(t / 0.005f) * Mathf.Clamp01((sec - t) / 0.04f) * 0.4f);

        static AudioClip Fanfare() => Make("Fanfare", 1.6f, t =>
        {
            int[] notes = { 72, 76, 79, 84, 79, 84, 88 };
            float s = 0;
            for (int k = 0; k < notes.Length; k++)
            {
                float lt = t - k * 0.12f;
                if (lt < 0) continue;
                float f = 440f * Mathf.Pow(2f, (notes[k] - 69) / 12f);
                s += (Sin(lt * f) + 0.3f * Mathf.Sign(Sin(lt * f))) * Mathf.Exp(-lt * (k == notes.Length - 1 ? 1.5f : 6f));
            }
            return s * 0.15f;
        });

        static AudioClip Whoosh()
        {
            var rng = new System.Random(12);
            float lp = 0;
            return Make("Whoosh", 0.25f, t =>
            {
                float n = (float)rng.NextDouble() * 2f - 1f;
                lp += 0.2f * (n - lp);
                return lp * Mathf.Sin(Mathf.PI * t / 0.25f) * 0.5f;
            });
        }

        /// <summary>A 4-second spacey loop: bouncy bass + twinkly arpeggio (seamless: whole beats).</summary>
        static AudioClip Music()
        {
            const float L = 4f, beat = 0.25f;
            int[] arp = { 76, 79, 83, 86, 83, 79, 76, 72, 74, 77, 81, 84, 81, 77, 74, 71 };
            int[] bass = { 40, 40, 43, 45 };
            return Make("ZorbMusic", L, t =>
            {
                int step = Mathf.FloorToInt(t / beat);
                float lt = t - step * beat;
                float fa = 440f * Mathf.Pow(2f, (arp[step % arp.Length] - 69) / 12f);
                float arpS = (Sin(lt * fa) + 0.5f * Sin(lt * fa * 2.01f)) * Mathf.Exp(-lt * 10f) * 0.18f;
                int bar = Mathf.FloorToInt(t) % bass.Length;
                float fb = 440f * Mathf.Pow(2f, (bass[bar] - 69) / 12f);
                float bt = t % 0.5f;
                float bassS = Mathf.Sign(Sin(t * fb)) * 0.08f * Mathf.Exp(-bt * 5f);
                float hat = (Mathf.PerlinNoise(t * 4000f, 0) - 0.5f) * Mathf.Exp(-((t + 0.25f) % 0.5f) * 60f) * 0.15f;
                return arpS + bassS + hat;
            });
        }
    }
}
