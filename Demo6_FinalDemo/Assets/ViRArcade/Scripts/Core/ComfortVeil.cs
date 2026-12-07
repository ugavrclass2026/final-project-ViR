using System;
using System.Collections;
using UnityEngine;

namespace ViR
{
    /// <summary>
    /// A comfortable way to move you somewhere new: your view gently dims to black, the world is swapped while
    /// it's dark (so you never see it slide or jump), then it gently comes back. Lives on its own object so it
    /// always finishes, even if the game that asked for it switches off.
    /// </summary>
    public class ComfortVeil : MonoBehaviour
    {
        static ComfortVeil inst;
        Material mat;
        GameObject quad;
        float amount;
        Action pending;
        Coroutine running;

        public static bool Dark => inst != null && inst.amount > 0.98f;

        static ComfortVeil Get(VisualKit kit)
        {
            if (inst != null) return inst;
            var go = new GameObject("ComfortVeil");
            DontDestroyOnLoad(go);
            inst = go.AddComponent<ComfortVeil>();
            inst.mat = new Material(kit.Glass(new Color(0, 0, 0, 0), Color.black, EnvironmentId.UI, 0f)) { renderQueue = 4100 };
            inst.quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            inst.quad.name = "Veil";
            Destroy(inst.quad.GetComponent<Collider>());
            var r = inst.quad.GetComponent<MeshRenderer>();
            r.sharedMaterial = inst.mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            inst.quad.SetActive(false);
            return inst;
        }

        /// <summary>Dim out (cover s), run whileDark, wait (hold s), then brighten back (reveal s).</summary>
        public static void Swap(VisualKit kit, Action whileDark, float cover = 0.35f, float hold = 0.25f, float reveal = 0.55f)
        {
            var v = Get(kit);
            if (v.running != null) { v.StopCoroutine(v.running); v.Flush(); }
            v.pending = whileDark;
            v.running = v.StartCoroutine(v.Run(cover, hold, reveal));
        }

        void Flush()
        {
            var p = pending;
            pending = null;
            try { p?.Invoke(); } catch (Exception e) { Debug.LogException(e); }
        }

        IEnumerator Run(float cover, float hold, float reveal)
        {
            yield return To(1f, cover);
            Flush();
            yield return new WaitForSeconds(hold);
            yield return To(0f, reveal);
            running = null;
        }

        IEnumerator To(float target, float seconds)
        {
            float from = amount;
            for (float t = 0f; t < seconds; t += Time.deltaTime)
            {
                Set(Mathf.Lerp(from, target, Mathf.SmoothStep(0f, 1f, t / seconds)));
                yield return null;
            }
            Set(target);
        }

        void Set(float a)
        {
            amount = a;
            mat.SetColor("_BaseColor", new Color(0, 0, 0, a));
            bool show = a > 0.002f;
            if (quad.activeSelf != show) quad.SetActive(show);
        }

        void LateUpdate()
        {
            if (!quad.activeSelf) return;
            var cam = Camera.main;
            if (cam == null) return;
            // Just past the near clip, big enough to fill the view
            float z = Mathf.Max(0.05f, cam.nearClipPlane * 1.6f);
            var t = cam.transform;
            quad.transform.SetPositionAndRotation(t.position + t.forward * z, t.rotation);
            quad.transform.localScale = Vector3.one * z * 8f;
        }
    }
}
