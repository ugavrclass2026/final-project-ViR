using UnityEngine;

namespace ViR
{
    /// <summary>
    /// Makes long hair hang: one pivot under the head that the lower part of long hairstyles is skinned to.
    /// Each frame it turns back toward "hanging straight down" from wherever the head put it, with a little
    /// lag so the hair swings when you move. One rotation per avatar: no cloth simulation, so it costs nothing on Quest.
    /// Runs after <see cref="AvatarVRTracking"/> has posed the head, and before the photo booth mirror copies poses.
    /// </summary>
    [DefaultExecutionOrder(150)]
    public class HairSwing : MonoBehaviour
    {
        [Range(0, 30)] public float stiffness = 9f;
        [Range(0, 90)] public float maxAngle = 65f;
        Transform swing, head;
        Quaternion restLocal, current;
        Vector3 localDown;
        bool started;

        public void Init(Transform pivot, Transform headBone)
        {
            swing = pivot;
            head = headBone;
            restLocal = pivot.localRotation;
            localDown = Quaternion.Inverse(pivot.rotation) * Vector3.down; // the model is built upright
            started = false;
        }

        void LateUpdate()
        {
            if (swing == null || head == null) return;
            Quaternion rigid = head.rotation * restLocal;          // where the hair would be if stuck to the head
            Vector3 hairDown = rigid * localDown;
            float angle = Vector3.Angle(hairDown, Vector3.down);
            Quaternion toDown = Quaternion.FromToRotation(hairDown, Vector3.down);
            if (angle > maxAngle) toDown = Quaternion.Slerp(Quaternion.identity, toDown, maxAngle / angle);
            Quaternion target = toDown * rigid;
            current = started ? Quaternion.Slerp(current, target, 1f - Mathf.Exp(-stiffness * Time.deltaTime)) : target;
            started = true;
            swing.rotation = current;
        }
    }
}
