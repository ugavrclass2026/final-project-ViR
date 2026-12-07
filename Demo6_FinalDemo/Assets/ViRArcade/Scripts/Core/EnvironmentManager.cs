using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace ViR
{
    /// <summary>
    /// Transitions between environments inside ONE persistent scene. Nothing is loaded or
    /// destroyed: environments dissolve out/in through the ViR shaders (global _ArcadeDissolve),
    /// the lighting mood blends, a particle burst and whoosh play, and fully hidden
    /// environments are switched off so they cost nothing.
    /// </summary>
    public class EnvironmentManager : MonoBehaviour
    {
        public float transitionDuration = 2.2f;

        public EnvironmentId Current { get; private set; } = EnvironmentId.Arcade;
        public bool Transitioning { get; private set; }

        readonly Dictionary<EnvironmentId, EnvironmentRoot> roots = new Dictionary<EnvironmentId, EnvironmentRoot>();
        readonly float[] dissolve = { 0, 1, 1, 1, 1, 1, 1, 1 }; // per EnvironmentId (0..7)
        Color ambTop, ambBottom;

        ParticleSystem burst;
        AudioSource sfx;
        AudioClip whoosh;

        static readonly int DissolveId = Shader.PropertyToID("_ArcadeDissolve");
        static readonly int Dissolve2Id = Shader.PropertyToID("_ArcadeDissolve2");
        static readonly int AmbTopId = Shader.PropertyToID("_ArcadeAmbientTop");
        static readonly int AmbBottomId = Shader.PropertyToID("_ArcadeAmbientBottom");

        public void Init(ParticleSystem transitionBurst, AudioSource sfxSource)
        {
            burst = transitionBurst;
            sfx = sfxSource;
            whoosh = ProceduralAudio.Whoosh(transitionDuration);
        }

        public void Register(EnvironmentRoot root)
        {
            roots[root.id] = root;
            root.CacheChildren();
            if (root.id == Current) { ambTop = root.ambientTop; ambBottom = root.ambientBottom; }
            Apply();
        }

        public EnvironmentRoot Get(EnvironmentId id) => roots.TryGetValue(id, out var r) ? r : null;

        void OnDisable()
        {
            // Leave the editor scene view looking normal after Play mode.
            Shader.SetGlobalVector(DissolveId, Vector4.zero);
            Shader.SetGlobalVector(Dissolve2Id, Vector4.zero);
            Shader.SetGlobalColor(AmbTopId, Color.clear);
        }

        void Apply()
        {
            Shader.SetGlobalVector(DissolveId, new Vector4(dissolve[0], dissolve[1], dissolve[2], dissolve[3]));
            Shader.SetGlobalVector(Dissolve2Id, new Vector4(dissolve[4], dissolve[5], dissolve[6], dissolve[7]));
            Shader.SetGlobalColor(AmbTopId, new Color(ambTop.r, ambTop.g, ambTop.b, 1));
            Shader.SetGlobalColor(AmbBottomId, ambBottom);
            foreach (var kv in roots) kv.Value.ApplyDissolve(dissolve[(int)kv.Key]);
        }

        /// <summary>Show every environment at once (the arcade with all its games standing ready).</summary>
        public void ShowAll()
        {
            foreach (var kv in roots) dissolve[(int)kv.Key] = 0f;
            Apply();
        }

        /// <summary>Instantly show one environment (used at startup and by debug tools).</summary>
        public void SetImmediate(EnvironmentId target)
        {
            foreach (var kv in roots) dissolve[(int)kv.Key] = kv.Key == target ? 0f : 1f;
            Current = target;
            if (roots.TryGetValue(target, out var r)) { ambTop = r.ambientTop; ambBottom = r.ambientBottom; }
            Apply();
        }

        /// <summary>
        /// Freeze a transition part-way (0 = all `from`, 1 = all `to`). Uses the same curves as
        /// TransitionTo; used by editor previews to show the dissolve.
        /// </summary>
        public void SetBlend(EnvironmentId from, EnvironmentId to, float x)
        {
            foreach (var kv in roots) dissolve[(int)kv.Key] = 1f;
            dissolve[(int)from] = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(0f, 0.55f, x));
            dissolve[(int)to] = 1f - Mathf.SmoothStep(0, 1, Mathf.InverseLerp(0.35f, 1f, x));
            float mood = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(0.25f, 0.75f, x));
            if (roots.TryGetValue(from, out var a) && roots.TryGetValue(to, out var b))
            {
                ambTop = Color.Lerp(a.ambientTop, b.ambientTop, mood);
                ambBottom = Color.Lerp(a.ambientBottom, b.ambientBottom, mood);
            }
            Apply();
        }

        /// <summary>
        /// Fade one game's world in or out on its own, leaving the arcade (and any other game) as it is.
        /// Games play in place now: several can be lit up at once (yours and your friend's).
        /// </summary>
        public IEnumerator Fade(EnvironmentId id, bool visible, float seconds = 0.8f, Vector3? burstAt = null)
        {
            if (burstAt.HasValue && burst != null) { burst.transform.position = burstAt.Value + Vector3.up * 0.05f; burst.Play(); }
            if (visible && sfx != null && whoosh != null) sfx.PlayOneShot(whoosh, 0.5f);
            float from = dissolve[(int)id], to = visible ? 0f : 1f;
            for (float t = 0; t < seconds; t += Time.deltaTime)
            {
                dissolve[(int)id] = Mathf.Lerp(from, to, Mathf.SmoothStep(0, 1, t / seconds));
                Apply();
                yield return null;
            }
            dissolve[(int)id] = to;
            Apply();
        }

        public bool IsShown(EnvironmentId id) => dissolve[(int)id] < 0.999f;

        /// <summary>Every environment with a root (the arcade and each game's world).</summary>
        public IEnumerable<EnvironmentId> Registered => roots.Keys;

        public float DissolveOf(EnvironmentId id) => dissolve[(int)id];

        /// <summary>Set one channel at once (0 shown … 1 gone).</summary>
        public void SetChannel(EnvironmentId id, float value)
        {
            dissolve[(int)id] = value;
            Apply();
        }

        /// <summary>Switch the arcade and every game's world off at once (the start menu stands in their place).</summary>
        public void HideAllImmediate()
        {
            foreach (var kv in roots) dissolve[(int)kv.Key] = 1f;
            Apply();
        }

        /// <summary>
        /// Fade one channel to any amount (0 shown … 1 gone). Just under 1 keeps a root active while it's all but
        /// invisible, so a game living in it keeps running (Tower Tumble fades the arcade around its players).
        /// </summary>
        public IEnumerator FadeTo(EnvironmentId id, float target, float seconds = 0.8f)
        {
            float from = dissolve[(int)id];
            for (float t = 0; t < seconds; t += Time.deltaTime)
            {
                dissolve[(int)id] = Mathf.Lerp(from, target, Mathf.SmoothStep(0, 1, t / seconds));
                Apply();
                yield return null;
            }
            dissolve[(int)id] = target;
            Apply();
        }

        public IEnumerator TransitionTo(EnvironmentId target, Vector3 playerFloorPos)
        {
            if (Transitioning || target == Current) yield break;
            Transitioning = true;

            var from = Current;
            roots.TryGetValue(target, out var toRoot);
            Color topA = ambTop, botA = ambBottom;
            Color topB = toRoot != null ? toRoot.ambientTop : ambTop;
            Color botB = toRoot != null ? toRoot.ambientBottom : ambBottom;

            if (sfx != null && whoosh != null) sfx.PlayOneShot(whoosh, 0.8f);
            if (burst != null)
            {
                burst.transform.position = playerFloorPos + Vector3.up * 0.05f;
                burst.Play();
            }

            float T = transitionDuration;
            for (float t = 0; t < T; t += Time.deltaTime)
            {
                float x = t / T;
                float outT = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(0f, 0.55f, x));
                float inT = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(0.35f, 1f, x));
                dissolve[(int)from] = outT;
                dissolve[(int)target] = 1f - inT;
                float mood = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(0.25f, 0.75f, x));
                ambTop = Color.Lerp(topA, topB, mood);
                ambBottom = Color.Lerp(botA, botB, mood);
                Apply();
                yield return null;
            }

            dissolve[(int)from] = 1f;
            dissolve[(int)target] = 0f;
            ambTop = topB;
            ambBottom = botB;
            Current = target;
            Apply();
            Transitioning = false;
        }
    }
}
