using System;
using TMPro;
using UnityEngine;

namespace ViR
{
    /// <summary>
    /// A HOW TO PLAY button on a game's START post: press it and a sign pops up above the post with the
    /// rules in a few short lines. It folds away on its own after a while, when you press it again, or when
    /// the round starts.
    /// </summary>
    public class HowToPlay : MonoBehaviour
    {
        public PokeButton button;
        Transform sign;
        TextMeshPro body;
        Func<string[]> lines;
        float hideAt, grow;
        bool open;

        /// <summary>
        /// Puts the button on the front of a START post's pole and the sign above it, turned toward the play spot.
        /// post = the StartPost group; machine = the machine root (playerSpot is in its space).
        /// </summary>
        public static HowToPlay Attach(VisualKit kit, Transform machine, Transform post, float poleHeight, Vector3 playerSpot,
            EnvironmentId env, Color col, string title, Func<string[]> lines)
        {
            var b = BuildButton(kit, post, new Vector3(0, poleHeight - 0.26f, 0.03f), Quaternion.identity, env, col);
            Vector3 at = machine.InverseTransformPoint(post.position) + new Vector3(0, 1.62f, 0);
            return BuildSign(kit, machine, at, playerSpot, env, col, title, lines, b);
        }

        /// <summary>
        /// The same button anywhere on a machine (a deck, a console, a pedestal): pos / rot in parent's space, with
        /// the button's face along the group's +Z (use Euler(-90,0,0) to lay it flat on a top, reading from +Z).
        /// The sign stands at signAt (machine space), turned toward playerSpot.
        /// </summary>
        public static HowToPlay AttachAt(VisualKit kit, Transform machine, Transform parent, Vector3 pos, Quaternion rot,
            Vector3 signAt, Vector3 playerSpot, EnvironmentId env, Color col, string title, Func<string[]> lines)
        {
            var b = BuildButton(kit, parent, pos, rot, env, col);
            return BuildSign(kit, machine, signAt, playerSpot, env, col, title, lines, b);
        }

        static PokeButton BuildButton(VisualKit kit, Transform parent, Vector3 pos, Quaternion rot, EnvironmentId env, Color col)
        {
            var dark = kit.Surface(new Color(0.06f, 0.04f, 0.1f), Color.black, env, 0.6f, col);
            // A round cap on a little plate, "?" on the cap and HOW TO PLAY under it
            var plate = VisualKit.Group(parent, "HowToPlay", pos, rot);
            VisualKit.Box(plate, "Plate", Vector3.zero, new Vector3(0.11f, 0.13f, 0.012f), dark);
            var cap = VisualKit.Primitive(PrimitiveType.Cylinder, plate, "Button_HOWTO", new Vector3(0, 0.018f, 0.01f),
                new Vector3(0.05f, 0.008f, 0.05f), kit.Neon(Palette.Cyan, env, 1.2f), Quaternion.Euler(90, 0, 0));
            var q = VisualKit.Text(plate, "?", new Vector3(0, 0.018f, 0.0155f), 0.04f, Palette.Deep, 0.05f, true);
            q.transform.localRotation = Quaternion.Euler(0, 180, 0);
            var lbl = VisualKit.Text(plate, "HOW TO\nPLAY", new Vector3(0, -0.036f, 0.0065f), 0.016f, Palette.White, 0.1f, true, Palette.Cyan);
            lbl.transform.localRotation = Quaternion.Euler(0, 180, 0);
            var b = cap.AddComponent<PokeButton>();
            b.radius = 0.045f;
            return b;
        }

        static HowToPlay BuildSign(VisualKit kit, Transform machine, Vector3 at, Vector3 playerSpot, EnvironmentId env, Color col,
            string title, Func<string[]> lines, PokeButton b)
        {
            Vector3 look = playerSpot - at; look.y = 0;
            var group = VisualKit.Group(machine, "HowToSign", at, Quaternion.LookRotation(look.sqrMagnitude > 1e-4f ? look : Vector3.forward));
            var face = VisualKit.Group(group, "Face", Vector3.zero);
            VisualKit.Box(face, "Panel", Vector3.zero, new Vector3(0.7f, 0.52f, 0.025f), kit.Surface(new Color(0.05f, 0.03f, 0.09f), Color.black, env, 0.4f, col));
            kit.NeonFrame(face, new Vector3(0, 0, 0.014f), 0.68f, 0.5f, Palette.Cyan, env, 0.008f);
            var t = VisualKit.Text(face, "HOW TO PLAY", new Vector3(0, 0.205f, 0.016f), 0.045f, Palette.Cyan, 0.64f, true, Palette.Cyan);
            t.transform.localRotation = Quaternion.Euler(0, 180, 0);
            var sub = VisualKit.Text(face, title, new Vector3(0, 0.155f, 0.016f), 0.026f, Palette.Lemon, 0.64f, true);
            sub.transform.localRotation = Quaternion.Euler(0, 180, 0);
            var body = VisualKit.Text(face, "", new Vector3(0, -0.04f, 0.016f), 0.027f, Palette.White, 0.62f, false);
            body.transform.localRotation = Quaternion.Euler(0, 180, 0);
            body.alignment = TextAlignmentOptions.TopLeft;
            body.rectTransform.sizeDelta = new Vector2(0.62f, 0.3f);
            body.lineSpacing = 8f;
            body.enableAutoSizing = true;
            body.fontSizeMax = body.fontSize;
            body.fontSizeMin = body.fontSize * 0.6f;
            var foot = VisualKit.Text(face, "Press START when you're ready", new Vector3(0, -0.225f, 0.016f), 0.022f, Palette.Mint, 0.64f, true);
            foot.transform.localRotation = Quaternion.Euler(0, 180, 0);

            var h = group.gameObject.AddComponent<HowToPlay>();
            h.button = b;
            h.sign = face;
            h.body = body;
            h.lines = lines;
            face.gameObject.SetActive(false);
            b.Pressed += h.Toggle;
            return h;
        }

        public bool IsOpen => open;

        public void Toggle() { if (open) Hide(); else Show(); }

        public void Show()
        {
            var l = lines?.Invoke() ?? Array.Empty<string>();
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < l.Length; i++)
                if (!string.IsNullOrWhiteSpace(l[i])) sb.Append("<color=#FFE45C>•</color> ").Append(l[i]).Append('\n');
            body.text = sb.ToString();
            sign.gameObject.SetActive(true);
            open = true;
            grow = 0f;
            hideAt = Time.time + 25f;
        }

        public void Hide()
        {
            open = false;
            if (sign != null) sign.gameObject.SetActive(false);
        }

        void Update()
        {
            // A fingertip on the "?" presses it too (the controller pointer presses it from anywhere)
            var ht = HandTracking.Instance;
            if (ht != null && button != null)
                for (int hand = 0; hand < 2; hand++)
                {
                    var st = ht.Get((HandSide)hand);
                    if (st.tracked) button.Check(st.isController ? st.pinchPoint : st.indexTip);
                }
            if (!open) return;
            grow = Mathf.MoveTowards(grow, 1f, Time.deltaTime * 6f);
            float s = 1f - Mathf.Pow(1f - grow, 3f);
            sign.localScale = new Vector3(1f, Mathf.Max(0.02f, s), 1f);
            if (Time.time > hideAt) Hide();
        }
    }
}
