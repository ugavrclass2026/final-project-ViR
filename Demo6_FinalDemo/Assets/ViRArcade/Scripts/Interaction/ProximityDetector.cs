using UnityEngine;

namespace ViR
{
    /// <summary>
    /// Is the player's head (projected onto the floor) within `radius` of this object?
    /// Uses a little hysteresis so the prompt doesn't flicker at the boundary.
    /// </summary>
    public class ProximityDetector : MonoBehaviour
    {
        public float radius = 1.4f;
        public float exitMargin = 0.2f;

        public bool InRange { get; private set; }
        public float Distance { get; private set; } = float.MaxValue;

        Camera cam;

        void Update()
        {
            if (cam == null) { cam = Camera.main; if (cam == null) return; }
            Vector3 a = cam.transform.position, b = transform.position;
            a.y = b.y = 0;
            Distance = Vector3.Distance(a, b);
            InRange = InRange ? Distance < radius + exitMargin : Distance < radius;
        }
    }
}
