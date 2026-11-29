using System.Collections;
using UnityEngine;

namespace ViR
{
    /// <summary>
    /// One arcade machine riding the hover-track. Shows its name, spotlight and a brighter screen only
    /// while it's the selected game (so the arcade stays calm), and powers up when you press PLAY.
    /// </summary>
    public class ArcadeMachineInteraction : MonoBehaviour
    {
        public MachineConfig config;
        public CabinetParts parts;

        public bool Spotlit { get; private set; }

        static readonly int Brightness = Shader.PropertyToID("_Brightness");
        static readonly int Speed = Shader.PropertyToID("_Speed");
        bool poweringUp;
        float glow;

        public void Init(MachineConfig cfg, CabinetParts p)
        {
            config = cfg;
            parts = p;
            if (parts.standRing != null) parts.standRing.SetActive(false); // the track has one play spot, not one per machine
            ApplyVisuals(0f);
        }

        public void SetSpotlight(bool on) => Spotlit = on;

        void Update()
        {
            if (parts == null) return;
            glow = Mathf.MoveTowards(glow, Spotlit ? 1f : 0f, Time.deltaTime * 3f);
            ApplyVisuals(glow);
        }

        /// <summary>Also used by editor previews (no Update there).</summary>
        public void ApplyVisuals(float amount)
        {
            glow = amount;
            if (!poweringUp && parts.screenMaterial != null)
            {
                parts.screenMaterial.SetFloat(Brightness, 0.75f + amount * 0.85f);
                parts.screenMaterial.SetFloat(Speed, 1f + amount * 0.8f);
            }
            bool on = amount > 0.01f;
            // The track screen shows the name, and a spotlight over the play spot would wash out your view,
            // so the selected machine just glows from behind.
            parts.labelGroup.gameObject.SetActive(false);
            if (parts.focusBeam.activeSelf) parts.focusBeam.SetActive(false);
            if (parts.focusHalo.activeSelf != on) parts.focusHalo.SetActive(on);
        }

        /// <summary>Machine "powers up" before the environment transforms around it.</summary>
        public IEnumerator PowerUp(float duration = 0.7f)
        {
            poweringUp = true;
            Vector3 baseScale = transform.localScale;
            for (float t = 0; t < duration; t += Time.deltaTime)
            {
                float x = t / duration;
                if (parts.screenMaterial != null)
                {
                    parts.screenMaterial.SetFloat(Brightness, 1.6f + Mathf.Sin(x * Mathf.PI) * 2.4f);
                    parts.screenMaterial.SetFloat(Speed, 1.8f + x * 4f);
                }
                transform.localScale = baseScale * (1f + Mathf.Sin(x * Mathf.PI) * 0.05f);
                yield return null;
            }
            transform.localScale = baseScale;
            poweringUp = false;
        }
    }
}
