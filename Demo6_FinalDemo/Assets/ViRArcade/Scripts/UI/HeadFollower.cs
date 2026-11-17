using UnityEngine;

namespace ViR
{
    /// <summary>
    /// "Lazy follow" for VR UI: keeps a panel in a comfortable spot in front of the player,
    /// but only re-centres when it drifts too far out of view (no head-locked UI = no nausea).
    /// </summary>
    public class HeadFollower : MonoBehaviour
    {
        public float distance = 1.15f;
        public float heightOffset = -0.12f;
        public float recenterAngle = 28f;
        public float followSpeed = 4f;

        Camera cam;
        Vector3 targetPos;
        bool moving;

        void OnEnable() => Snap();

        public void Snap(Camera camera)
        {
            cam = camera;
            Snap();
        }

        public void Snap()
        {
            if (!TryGetTarget(out targetPos)) return;
            transform.position = targetPos;
            FaceCamera();
        }

        bool TryGetTarget(out Vector3 pos)
        {
            pos = default;
            if (cam == null) cam = Camera.main;
            if (cam == null) return false;
            Vector3 fwd = cam.transform.forward;
            fwd.y = 0;
            if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
            pos = cam.transform.position + fwd.normalized * distance + Vector3.up * heightOffset;
            return true;
        }

        void LateUpdate()
        {
            if (cam == null) { cam = Camera.main; if (cam == null) return; }
            Vector3 toPanel = transform.position - cam.transform.position;
            Vector3 fwd = cam.transform.forward;
            toPanel.y = 0; fwd.y = 0;
            if (!moving && Vector3.Angle(fwd, toPanel) > recenterAngle) moving = true;
            if (moving)
            {
                TryGetTarget(out targetPos);
                transform.position = Vector3.Lerp(transform.position, targetPos, 1f - Mathf.Exp(-followSpeed * Time.deltaTime));
                if (Vector3.Distance(transform.position, targetPos) < 0.02f) moving = false;
            }
            FaceCamera();
        }

        void FaceCamera()
        {
            // Panel content faces -Z, so point +Z away from the camera.
            Vector3 dir = transform.position - cam.transform.position;
            dir.y = 0;
            if (dir.sqrMagnitude > 1e-4f) transform.rotation = Quaternion.LookRotation(dir, Vector3.up);
        }
    }
}
