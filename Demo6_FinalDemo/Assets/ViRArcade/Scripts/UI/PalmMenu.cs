using System;
using TMPro;
using UnityEngine;

namespace ViR
{
    /// <summary>
    /// Turn your LEFT palm up toward your face and a button floats above it (like the Quest's own menu).
    /// Poke it with your right finger (or aim and pinch). In a game it's EXIT; in the arcade, SETTINGS.
    /// Hand tracking only: with controllers you have the B and menu buttons.
    /// </summary>
    public class PalmMenu : MonoBehaviour
    {
        public event Action Pressed;

        PokeButton button;
        TextMeshPro text;
        Transform root;
        float facingSince = -1f;
        bool showing;
        string label = "";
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
            var go = VisualKit.Primitive(PrimitiveType.Cylinder, root, "PalmButton", Vector3.zero, new Vector3(0.07f, 0.006f, 0.07f),
                kit.Neon(Palette.Pink, E, 1.1f), Quaternion.Euler(90, 0, 0));
            button = go.AddComponent<PokeButton>();
            button.radius = 0.04f;
            button.ignoreHand = Hand; // the hand it floats over can't press it by accident
            kit.Ring(root, "PalmRing", Vector3.zero, 0.05f, Palette.Cyan, E, 0.005f).transform.localRotation = Quaternion.Euler(90, 0, 0);
            text = VisualKit.Text(root, "", new Vector3(0, -0.06f, 0), 0.022f, Palette.White, 0.2f, true, Palette.Pink);
            button.label = text;
            button.Pressed += () => Pressed?.Invoke();
            root.gameObject.SetActive(false);
        }

        /// <summary>What the button says; empty hides it.</summary>
        public void SetLabel(string l) => label = l ?? "";

        void Update()
        {
            if (cam == null) cam = Camera.main;
            var ht = HandTracking.Instance;
            bool want = false;
            if (cam != null && ht != null && label.Length > 0 && DesktopRig.XRActive)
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
            if (showing && text.text != label) text.text = label;
        }
    }
}
