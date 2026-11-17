using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace ViR
{
    /// <summary>
    /// Marks the root of one environment (Arcade, Dance, Claw). The shaders dissolve its meshes;
    /// this component fades the bits shaders can't reach (TextMeshPro text, audio) and switches
    /// the whole thing off when fully hidden so it costs nothing on Quest.
    /// </summary>
    public class EnvironmentRoot : MonoBehaviour
    {
        public EnvironmentId id;
        public AudioSource ambience;
        public float ambienceVolume = 0.35f;

        /// <summary>Lighting mood applied while this environment is active.</summary>
        public Color ambientTop = new Color(0.95f, 0.9f, 1.1f);
        public Color ambientBottom = new Color(0.35f, 0.25f, 0.55f);

        readonly List<TextMeshPro> texts = new List<TextMeshPro>();
        readonly List<float> textAlpha = new List<float>();

        public void CacheChildren()
        {
            texts.Clear();
            textAlpha.Clear();
            foreach (var t in GetComponentsInChildren<TextMeshPro>(true))
            {
                texts.Add(t);
                textAlpha.Add(t.alpha);
            }
        }

        /// <summary>0 = fully visible, 1 = fully dissolved.</summary>
        public void ApplyDissolve(float d)
        {
            float vis = 1f - d;
            for (int i = 0; i < texts.Count; i++)
                if (texts[i] != null) texts[i].alpha = textAlpha[i] * Mathf.Clamp01(vis * 1.5f - 0.25f);
            if (ambience != null) ambience.volume = ambienceVolume * vis;

            bool shouldBeActive = d < 0.999f;
            if (gameObject.activeSelf != shouldBeActive)
            {
                gameObject.SetActive(shouldBeActive);
                if (shouldBeActive && Application.isPlaying && ambience != null && !ambience.isPlaying) ambience.Play();
            }
        }
    }
}
