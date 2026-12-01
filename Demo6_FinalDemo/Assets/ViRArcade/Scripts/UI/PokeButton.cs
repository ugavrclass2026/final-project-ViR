using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace ViR
{
    /// <summary>
    /// A glowing pad. Press it by touching it with a fingertip, or from anywhere by aiming at it (controller
    /// or hand) and pulling the trigger / pinching (see <see cref="ControllerPointer"/>). It grows while aimed at.
    /// </summary>
    public class PokeButton : MonoBehaviour
    {
        /// <summary>Every button currently visible, for the controller pointer.</summary>
        public static readonly List<PokeButton> Active = new List<PokeButton>();

        public TextMeshPro label;
        public float radius = 0.055f;
        /// <summary>A hand (0 left, 1 right) whose fingertip never presses this (e.g. the palm menu over that hand).</summary>
        public int ignoreHand = -1;
        public event Action Pressed;
        float cooldownUntil;
        Vector3 restScale;
        int hoverFrame = -10;

        void Awake() => restScale = transform.localScale;
        void OnEnable() { if (!Active.Contains(this)) Active.Add(this); }
        void OnDisable() => Active.Remove(this);

        public void Show(bool on)
        {
            gameObject.SetActive(on);
            if (label != null) label.gameObject.SetActive(on);
        }

        /// <summary>Fingertip check: presses (once) when the tip comes within reach. Returns true if pressed.</summary>
        public bool Check(Vector3 fingertip)
        {
            if (!isActiveAndEnabled) return false;
            float d = Vector3.Distance(fingertip, transform.position);
            if (d < radius * 2.5f) Hover();
            return d <= radius && Press();
        }

        public void Hover() => hoverFrame = Time.frameCount;

        /// <summary>Press it now (pointer trigger, keyboard, or a fingertip). Has a short cooldown.</summary>
        public bool Press()
        {
            if (!isActiveAndEnabled || Time.time < cooldownUntil) return false;
            cooldownUntil = Time.time + 0.5f;
            transform.localScale = restScale * 0.85f;
            Invoke(nameof(Restore), 0.15f);
            Pressed?.Invoke();
            return true;
        }

        void Restore() => transform.localScale = restScale;

        void LateUpdate()
        {
            if (Time.time < cooldownUntil || restScale == Vector3.zero) return;
            transform.localScale = restScale * (hoverFrame >= Time.frameCount - 1 ? 1.15f : 1f);
        }
    }
}
