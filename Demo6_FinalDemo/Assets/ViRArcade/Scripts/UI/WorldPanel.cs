using System.Collections;
using TMPro;
using UnityEngine;

namespace ViR
{
    /// <summary>
    /// A world-space VR panel: translucent glass card, neon border, title, body, and a row of
    /// button hints. Sized for comfortable reading at ~1.2 m (text ≥ 3.5 cm tall).
    /// Built from code so every screen shares the same visual language.
    /// </summary>
    public class WorldPanel : MonoBehaviour
    {
        public TextMeshPro title, body, hints;
        public bool IsShown { get; private set; }

        Coroutine anim;

        public static WorldPanel Create(VisualKit kit, Transform parent, string name, Color accent, float width = 1.0f, float height = 0.6f)
        {
            const EnvironmentId E = EnvironmentId.UI;
            var root = new GameObject(name);
            root.transform.SetParent(parent, false);
            var p = root.AddComponent<WorldPanel>();

            // Content faces -Z (toward a viewer standing on -Z). HeadFollower places it accordingly.
            VisualKit.Box(root.transform, "Card", new Vector3(0, 0, 0.01f), new Vector3(width, height, 0.01f),
                kit.Glass(Palette.WithAlpha(Palette.Deep, 0.82f), accent, E, 0.4f));
            kit.NeonFrame(root.transform, Vector3.zero, width, height, accent, E, 0.008f);
            VisualKit.Box(root.transform, "TitleBar", new Vector3(0, height * 0.5f - 0.11f, -0.002f), new Vector3(width * 0.6f, 0.004f, 0.004f), kit.Neon(accent, E, 1.2f));

            p.title = VisualKit.Text(root.transform, "", new Vector3(0, height * 0.5f - 0.065f, -0.005f), 0.065f, Palette.White, width * 0.9f, true, accent);
            // Titles stay on one line: shrink long ones instead of wrapping onto the border.
            p.title.textWrappingMode = TextWrappingModes.NoWrap;
            p.title.enableAutoSizing = true;
            p.title.fontSizeMax = p.title.fontSize;
            p.title.fontSizeMin = p.title.fontSize * 0.5f;
            p.title.rectTransform.sizeDelta = new Vector2(width * 0.9f, 0.09f);
            p.body = VisualKit.Text(root.transform, "", new Vector3(0, 0.0f, -0.005f), 0.038f, Palette.Cream, width * 0.86f, false);
            p.body.rectTransform.sizeDelta = new Vector2(width * 0.86f, height * 0.5f);
            p.hints = VisualKit.Text(root.transform, "", new Vector3(0, -height * 0.5f + 0.07f, -0.005f), 0.036f, Palette.Cyan, width * 0.9f, true);

            root.transform.localScale = Vector3.zero;
            root.SetActive(false);
            return p;
        }

        public void Set(string titleText, string bodyText, string hintText)
        {
            title.text = titleText;
            body.text = bodyText;
            hints.text = hintText;
        }

        public void Show()
        {
            if (IsShown) return;
            IsShown = true;
            gameObject.SetActive(true);
            Animate(1f);
        }

        /// <summary>No animation (used by editor previews).</summary>
        public void ShowImmediate()
        {
            IsShown = true;
            gameObject.SetActive(true);
            transform.localScale = Vector3.one;
        }

        public void HideImmediate()
        {
            IsShown = false;
            transform.localScale = Vector3.zero;
            gameObject.SetActive(false);
        }

        public void Hide()
        {
            if (!IsShown) return;
            IsShown = false;
            Animate(0f);
        }

        void Animate(float target)
        {
            if (anim != null) StopCoroutine(anim);
            anim = StartCoroutine(ScaleTo(target));
        }

        IEnumerator ScaleTo(float target)
        {
            float start = transform.localScale.x;
            const float dur = 0.22f;
            for (float t = 0; t < dur; t += Time.deltaTime)
            {
                float x = t / dur;
                float e = target > start ? 1f - Mathf.Pow(1f - x, 3f) : x * x;
                transform.localScale = Vector3.one * Mathf.Lerp(start, target, e);
                yield return null;
            }
            transform.localScale = Vector3.one * target;
            if (target == 0f) gameObject.SetActive(false);
            anim = null;
        }
    }
}
