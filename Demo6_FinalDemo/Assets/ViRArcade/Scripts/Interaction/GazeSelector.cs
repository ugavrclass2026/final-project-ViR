using System.Collections.Generic;
using UnityEngine;

namespace ViR
{
    /// <summary>
    /// Head-gaze selection: the machine closest to the centre of the player's view (within a cone)
    /// gets focus. A cone is more forgiving than a thin raycast, which matters in a headset.
    /// A short dwell time stops focus from flickering between neighbouring machines.
    /// </summary>
    public class GazeSelector : MonoBehaviour
    {
        [Tooltip("Half-width (m) of the target area around each machine's focus point")]
        public float targetHalfWidth = 0.55f;
        public float minAngle = 10f;
        public float maxDistance = 6f;
        public float dwellToFocus = 0.12f;
        public float graceToLose = 0.35f;

        public ArcadeMachineInteraction Focused { get; private set; }

        readonly List<ArcadeMachineInteraction> machines = new List<ArcadeMachineInteraction>();
        ArcadeMachineInteraction candidate;
        float candidateTime, lostTime;
        Camera cam;

        public void Register(ArcadeMachineInteraction m) { if (!machines.Contains(m)) machines.Add(m); }

        public void Clear()
        {
            if (Focused != null) Focused.SetFocused(false);
            Focused = null;
            candidate = null;
        }

        void Update()
        {
            if (cam == null) { cam = Camera.main; if (cam == null) return; }
            Vector3 eye = cam.transform.position, fwd = cam.transform.forward;

            ArcadeMachineInteraction best = null;
            float bestScore = float.MaxValue;
            foreach (var m in machines)
            {
                if (m == null || !m.isActiveAndEnabled || !m.Selectable) continue;
                Vector3 to = m.FocusPosition - eye;
                float dist = to.magnitude;
                if (dist > maxDistance || dist < 0.01f) continue;
                float angle = Vector3.Angle(fwd, to);
                float allowed = Mathf.Max(minAngle, Mathf.Atan2(targetHalfWidth, dist) * Mathf.Rad2Deg);
                if (angle > allowed) continue;
                float score = angle / allowed;
                if (score < bestScore) { bestScore = score; best = m; }
            }

            float now = Time.time;
            if (best != null && best == Focused) { lostTime = now; return; }

            if (best != candidate) { candidate = best; candidateTime = now; }

            if (Focused != null && best != Focused && now - lostTime < graceToLose) return;

            if (candidate != null && now - candidateTime >= dwellToFocus) SetFocus(candidate);
            else if (candidate == null && Focused != null) SetFocus(null);
        }

        void SetFocus(ArcadeMachineInteraction m)
        {
            if (Focused == m) return;
            if (Focused != null) Focused.SetFocused(false);
            Focused = m;
            lostTime = Time.time;
            if (Focused != null) Focused.SetFocused(true);
        }
    }
}
