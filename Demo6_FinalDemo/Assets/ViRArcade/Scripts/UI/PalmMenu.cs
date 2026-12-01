using System;
using TMPro;
using UnityEngine;

namespace ViR
{
    /// <summary>
    /// Turn your LEFT palm up toward your face and buttons float above it (like the Quest's own menu).
    /// Poke one with your right finger (or aim and pinch). In the arcade: HOP and SETTINGS; in a game: EXIT.
    /// Hand tracking only: with controllers you have the B and menu buttons.
    /// </summary>
    public class PalmMenu : MonoBehaviour
    {
        /// <summary>A button was pressed (its label).</summary>
        public event Action<string> Pressed;

        readonly PokeButton[] buttons = new PokeButton[2];
        readonly TextMeshPro[] texts = new TextMeshPro[2];
        readonly Transform[] slots = new Transform[2];
        Transform root;
        float facingSince = -1f;
        bool showing;
        string[] labels = new string[0];
        Camera cam;
        static PalmMenu instance;
        const int Hand = 0; // left

        /// <summary>True while the button floats over this hand (so its pinch doesn't also move you).</summary>
        public static bool ShowingOn(int hand) => instance != null && instance.showing && hand == Hand;

        public void Build(VisualKit kit)
        {
            instance = this;
            const EnvironmentId E = EnvironmentId.UI;
            root = VisualKit.Group(transform, "PalmMenu");
            Color[] cols = { Palette.Mint, Palette.Pink };
            for (int i = 0; i < 2; i++)
            {
                int idx = i;
                slots[i] = VisualKit.Group(root, "Slot" + i);
                var go = VisualKit.Primitive(PrimitiveType.Cylinder, slots[i], "PalmButton", Vector3.zero, new Vector3(0.065f, 0.006f, 0.065f),
                    kit.Neon(cols[i], E, 1.1f), Quaternion.Euler(90, 0, 0));
                buttons[i] = go.AddComponent<PokeButton>();
                buttons[i].radius = 0.038f;
                buttons[i].ignoreHand = Hand; // the hand they float over can't press them by accident
                kit.Ring(slots[i], "PalmRing", Vector3.zero, 0.046f, Palette.Cyan, E, 0.005f).transform.localRotation = Quaternion.Euler(90, 0, 0);
                texts[i] = VisualKit.Text(slots[i], "", new Vector3(0, -0.055f, -0.004f), 0.02f, Palette.White, 0.2f, true, cols[i]);
                buttons[i].label = texts[i];
                buttons[i].Pressed += () => { if (idx < labels.Length) Pressed?.Invoke(labels[idx]); };
            }
            root.gameObject.SetActive(false);
        }

        /// <summary>The buttons to show (up to two); none hides the menu.</summary>
        public void SetButtons(params string[] l)
        {
            labels = l ?? new string[0];
            for (int i = 0; i < 2; i++)
            {
                bool on = i < labels.Length;
                slots[i].gameObject.SetActive(on);
                if (on) texts[i].text = labels[i];
                // Side by side when there are two
                slots[i].localPosition = new Vector3(labels.Length == 2 ? (i == 0 ? -0.05f : 0.05f) : 0f, 0, 0);
            }
        }

        void Update()
        {
            if (cam == null) cam = Camera.main;
            var ht = HandTracking.Instance;
            bool want = false;
            if (cam != null && ht != null && labels.Length > 0 && DesktopRig.XRActive)
            {
                var s = ht.Get((HandSide)Hand);
                if (s.tracked && !s.isController && s.palmNormal != Vector3.zero)
                {
                    Vector3 toHead = (cam.transform.position - s.palm).normalized;
                    float facing = Vector3.Dot(s.palmNormal, toHead);
                    bool open = s.grip < 0.5f;
                    bool now = open && (showing ? facing > 0.45f : facing > 0.7f);
                    if (now && facingSince < 0) facingSince = Time.time;
                    if (!now) facingSince = -1f;
                    want = now && Time.time - facingSince > 0.25f;
                    if (want)
                    {
                        Vector3 pos = s.palm + s.palmNormal * 0.09f;
                        root.position = showing ? Vector3.Lerp(root.position, pos, 1f - Mathf.Exp(-20f * Time.deltaTime)) : pos;
                        root.rotation = Quaternion.LookRotation(root.position - cam.transform.position, Vector3.up);
                    }
                }
            }
            if (want != showing)
            {
                showing = want;
                root.gameObject.SetActive(want);
            }
        }
    }
}
