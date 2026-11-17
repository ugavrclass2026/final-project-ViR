using System;
using System.Collections;
using TMPro;
using UnityEngine;

namespace ViR
{
    /// <summary>
    /// One arcade machine in the world. Handles the "look → highlight → approach → prompt" loop.
    /// It never starts a game by itself: ArcadeManager asks for confirmation first.
    /// </summary>
    public class ArcadeMachineInteraction : MonoBehaviour
    {
        public MachineConfig config;
        public CabinetParts parts;

        public bool Focused { get; private set; }
        public bool InRange => proximity != null && proximity.InRange;
        /// <summary>Looking at it AND close enough: the play prompt is showing.</summary>
        public bool Ready => Focused && InRange && Selectable;
        /// <summary>ArcadeManager turns this off while a confirmation or game is active.</summary>
        public bool Selectable { get; set; } = true;
        public Vector3 FocusPosition => parts.focusPoint.position;

        public event Action<ArcadeMachineInteraction, bool> FocusChanged;

        ProximityDetector proximity;
        Transform prompt;
        TextMeshPro promptText;
        float focusAmount, readyAmount;
        Vector3 labelBaseScale;
        static readonly int Brightness = Shader.PropertyToID("_Brightness");
        static readonly int Speed = Shader.PropertyToID("_Speed");
        bool poweringUp;

        public void Init(MachineConfig cfg, CabinetParts p)
        {
            config = cfg;
            parts = p;
            labelBaseScale = p.labelGroup.localScale;

            proximity = p.interactionPoint.gameObject.AddComponent<ProximityDetector>();
            proximity.radius = cfg.activationRadius;

            // Floating "press to play" prompt between the player and the machine
            prompt = VisualKit.Group(transform, "Prompt", new Vector3(0, 1.0f, 0.55f));
            prompt.gameObject.AddComponent<Billboard>().yawOnly = true;
            promptText = VisualKit.Text(prompt, "", Vector3.zero, 0.055f, Palette.White, 1.2f, true, cfg.secondaryColor);
            prompt.localScale = Vector3.zero;
        }

        public void SetFocused(bool focused)
        {
            if (Focused == focused) return;
            Focused = focused;
            FocusChanged?.Invoke(this, focused);
        }

        void Update()
        {
            if (parts == null) return;
            float dt = Time.deltaTime;
            focusAmount = Mathf.MoveTowards(focusAmount, Focused && Selectable ? 1f : 0f, dt * 4f);
            readyAmount = Mathf.MoveTowards(readyAmount, Ready ? 1f : 0f, dt * 5f);
            float promptTarget = Focused && Selectable ? 1f : 0f;
            ApplyVisuals(Mathf.MoveTowards(prompt.localScale.x, promptTarget, dt * 6f), InRange);
        }

        /// <summary>
        /// Editor previews: show the machine idle, focused from afar, or focused and in range,
        /// without running Update.
        /// </summary>
        public void PreviewHighlight(bool focused, bool inRange)
        {
            Focused = focused;
            focusAmount = focused ? 1f : 0f;
            readyAmount = focused && inRange ? 1f : 0f;
            ApplyVisuals(focused ? 1f : 0f, inRange);
        }

        void ApplyVisuals(float promptScale, bool inRange)
        {
            // Highlight: brighter faster screen, bigger label, spotlight + halo
            if (!poweringUp && parts.screenMaterial != null)
            {
                parts.screenMaterial.SetFloat(Brightness, 1f + focusAmount * 0.6f);
                parts.screenMaterial.SetFloat(Speed, 1f + focusAmount * 0.8f);
            }
            float s = 1f + EaseOutBack(focusAmount) * 0.18f;
            parts.labelGroup.localScale = labelBaseScale * s;
            bool showFx = focusAmount > 0.01f;
            if (parts.focusBeam.activeSelf != showFx) parts.focusBeam.SetActive(showFx);
            if (parts.focusHalo.activeSelf != showFx) parts.focusHalo.SetActive(showFx);
            parts.focusBeam.transform.localScale = new Vector3(0.9f * focusAmount, 3.1f, 0.9f * focusAmount);

            // Stand ring grows when the player is close
            parts.standRing.transform.localScale = Vector3.one * 0.45f * (inRange ? 1.15f : 1f);

            // Prompt text depends on what the player still needs to do
            if (Focused && Selectable)
                promptText.text = inRange
                    ? "<size=130%>PLAY " + config.displayName + "</size>\nPress  A  ·  E  ·  Trigger"
                    : "Walk closer to play";
            prompt.localScale = Vector3.one * promptScale;
            promptText.color = Color.Lerp(Palette.Cyan, Palette.White, readyAmount);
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

        static float EaseOutBack(float x)
        {
            const float c1 = 1.70158f, c3 = c1 + 1f;
            return 1f + c3 * Mathf.Pow(x - 1f, 3f) + c1 * Mathf.Pow(x - 1f, 2f);
        }
    }
}
