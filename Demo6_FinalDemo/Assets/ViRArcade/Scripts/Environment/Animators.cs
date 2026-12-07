using UnityEngine;

namespace ViR
{
    // Tiny reusable animation components. Cheap (no allocations) so they're fine on Quest.

    /// <summary>Faces the main camera (for glow sprites and floating labels).</summary>
    public class Billboard : MonoBehaviour
    {
        public bool yawOnly;
        Camera cam;

        void LateUpdate()
        {
            if (cam == null) { cam = Camera.main; if (cam == null) return; }
            Face(cam);
        }

        public void Face(Camera c)
        {
            Vector3 dir = transform.position - c.transform.position;
            if (yawOnly) dir.y = 0;
            if (dir.sqrMagnitude > 1e-4f) transform.rotation = Quaternion.LookRotation(dir, Vector3.up);
        }
    }

    public class Spinner : MonoBehaviour
    {
        public Vector3 degreesPerSecond = new Vector3(0, 30, 0);
        void Update() => transform.Rotate(degreesPerSecond * Time.deltaTime, Space.Self);
    }

    /// <summary>Gentle floating up and down.</summary>
    public class Bobber : MonoBehaviour
    {
        public float amplitude = 0.04f;
        public float speed = 1.2f;
        public float phase;
        Vector3 basePos;
        void Start() { basePos = transform.localPosition; if (phase == 0) phase = Random.value * 6.28f; }
        void Update() => transform.localPosition = basePos + Vector3.up * Mathf.Sin(Time.time * speed + phase) * amplitude;
    }

    /// <summary>Pulses scale (good for "look here" rings and buttons).</summary>
    public class Pulse : MonoBehaviour
    {
        public float amount = 0.06f;
        public float speed = 3f;
        Vector3 baseScale;
        void Start() => baseScale = transform.localScale;
        void Update() => transform.localScale = baseScale * (1f + Mathf.Sin(Time.time * speed) * amount);
    }

    /// <summary>Equalizer-style bars that bounce to a fake beat.</summary>
    public class EqualizerBar : MonoBehaviour
    {
        public float bpm = 120f;
        public float minHeight = 0.1f, maxHeight = 1f;
        public float seed;
        Vector3 baseScale;
        Vector3 basePos;

        void Start()
        {
            baseScale = transform.localScale;
            basePos = transform.localPosition;
            if (seed == 0) seed = Random.value * 10f;
        }

        void Update()
        {
            float beat = Time.time * bpm / 60f;
            float kick = Mathf.Pow(1f - (beat % 1f), 3f);
            float wobble = Mathf.PerlinNoise(seed, Time.time * 2.5f);
            float h = Mathf.Lerp(minHeight, maxHeight, Mathf.Clamp01(kick * 0.6f + wobble * 0.6f));
            transform.localScale = new Vector3(baseScale.x, h, baseScale.z);
            transform.localPosition = basePos + Vector3.up * (h * 0.5f);
        }
    }

    /// <summary>Sweeps a transform's rotation back and forth (stage light beams).</summary>
    public class Sweeper : MonoBehaviour
    {
        public Vector3 axis = Vector3.forward;
        public float angle = 25f;
        public float speed = 0.7f;
        public float phase;
        Quaternion baseRot;
        void Start() => baseRot = transform.localRotation;
        void Update() => transform.localRotation = baseRot * Quaternion.AngleAxis(Mathf.Sin(Time.time * speed + phase) * angle, axis);
    }
}

namespace ViR
{
    /// <summary>
    /// Circles its parent's up axis (you stand at the middle): a slow loop at a set radius and height, with a
    /// gentle bob and an optional tilt to the loop. <see cref="Spread"/> pushes every orbiter outward (the
    /// title screen's exit).
    /// </summary>
    public class Orbiter : MonoBehaviour
    {
        public static float Spread = 1f;
        public float radius = 4f, height = 1.6f, degreesPerSecond = 15f, phase, bob = 0.1f, bobSpeed = 1f, tilt;
        public bool faceAlong;

        void Update()
        {
            float a = (phase + Time.time * degreesPerSecond) * Mathf.Deg2Rad;
            float r = radius * Spread;
            var p = new Vector3(Mathf.Sin(a) * r, 0f, Mathf.Cos(a) * r);
            p = Quaternion.Euler(tilt, 0, 0) * p;
            p.y += height + Mathf.Sin(Time.time * bobSpeed + phase) * bob;
            transform.localPosition = p;
            if (faceAlong)
            {
                var fwd = new Vector3(Mathf.Cos(a), 0, -Mathf.Sin(a)) * Mathf.Sign(degreesPerSecond);
                transform.localRotation = Quaternion.LookRotation(fwd);
            }
        }
    }
}
