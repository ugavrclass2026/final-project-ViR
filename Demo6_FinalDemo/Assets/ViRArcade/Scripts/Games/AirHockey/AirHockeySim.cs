using System;
using System.Collections.Generic;
using UnityEngine;

namespace ViR.AirHockey
{
    /// <summary>Real-world air hockey dimensions and material constants (SI units).</summary>
    [Serializable]
    public class TableSpec
    {
        [Header("Table (playing surface)")]
        public float length = 1.90f;         // between end rails
        public float width = 0.95f;          // between side rails
        public float cornerRadius = 0.09f;
        public float goalWidth = 0.27f;

        [Header("Puck: 3.25\" Lexan arcade puck")]
        public float puckRadius = 0.04125f;
        public float puckMass = 0.025f;

        [Header("Mallet: 3.8\" striker")]
        public float malletRadius = 0.048f;

        [Header("Materials")]
        [Tooltip("Rubber rail bumpers: share of normal speed kept after a rail hit")]
        public float wallRestitution = 0.86f;
        [Tooltip("Plastic mallet rim on Lexan puck")]
        public float malletRestitution = 0.78f;
        [Tooltip("Coulomb friction at contacts; turns sliding into puck spin (english)")]
        public float contactFriction = 0.18f;
        [Tooltip("Below this impact speed (m/s) a contact is treated as resting (no bounce)")]
        public float restingSpeed = 0.04f;

        [Header("Air cushion")]
        [Tooltip("Constant deceleration (m/s²) with the blower on: the puck floats")]
        public float airDecel = 0.08f;
        [Tooltip("Speed-proportional air drag (1/s)")]
        public float linearDrag = 0.035f;
        [Tooltip("Deceleration (m/s²) with the blower off: plastic on plastic, μ ≈ 0.25")]
        public float noAirDecel = 2.45f;
        [Tooltip("Spin decay (1/s) with air on")]
        public float spinDecay = 1.2f;
        public float maxPuckSpeed = 14f;

        public float HalfLength => length * 0.5f;
        public float HalfWidth => width * 0.5f;
        public float PuckInertia => 0.5f * puckMass * puckRadius * puckRadius; // solid disc
    }

    /// <summary>Side A defends the goal at y = -L/2 (the host's end); side B defends y = +L/2.</summary>
    public enum Side { A = 0, B = 1 }

    public enum ContactKind { Wall, Post, Mallet }

    public struct Contact
    {
        public ContactKind kind;
        public Vector2 point;      // table space
        public float impactSpeed;  // m/s along the contact normal
        public int mallet;         // which mallet, for Mallet contacts
    }

    public struct PuckState
    {
        public Vector2 position;
        public Vector2 velocity;
        public float spin;         // rad/s, counter-clockwise seen from above
    }

    public class MalletState
    {
        public Vector2 position;
        public Vector2 velocity;
        public bool onTable = true;
        internal Vector2 from, to;
    }

    /// <summary>
    /// 2D air hockey physics in table space (x across the table, y along it, metres).
    /// Pure C#: no GameObjects, deterministic, unit-tested (see Tests/AirHockeySimTests).
    ///
    /// Model: the puck is a disc floating on an air cushion (tiny constant deceleration plus air drag).
    /// Contacts are impulse-based with restitution along the normal and Coulomb friction along the
    /// surface, which converts sliding into spin and back (real "english" off the rails). Mallets are
    /// kinematic (driven by the player's hand, effectively infinite mass) and move continuously across
    /// each frame. Fixed 1 kHz sub-steps keep even a 14 m/s smash from tunnelling through a rail.
    /// </summary>
    public class AirHockeySim
    {
        public const float SubStep = 0.001f;
        const int MaxSubStepsPerFrame = 100;

        public readonly TableSpec spec;
        public PuckState puck;
        /// <summary>Puck is held by a hand (or off the table): position is set from outside, no physics.</summary>
        public bool puckHeld;
        public bool airOn = true;
        public readonly MalletState[] mallets = { new MalletState(), new MalletState() };

        public event Action<Contact> ContactHappened;
        /// <summary>Raised with the side that conceded.</summary>
        public event Action<Side> GoalScored;

        readonly List<(Vector2 a, Vector2 b, bool postA, bool postB)> walls = new List<(Vector2, Vector2, bool, bool)>();
        float accumulator;
        bool goalPending;

        public AirHockeySim(TableSpec spec)
        {
            this.spec = spec;
            BuildWalls();
            ResetPuck(Vector2.zero);
            for (int i = 0; i < 2; i++)
            {
                var start = new Vector2(0, (i == 0 ? -1 : 1) * spec.HalfLength * 0.7f);
                mallets[i].position = mallets[i].from = mallets[i].to = start;
            }
        }

        public IReadOnlyList<(Vector2 a, Vector2 b, bool postA, bool postB)> Walls => walls;

        // ---------------------------------------------------------------- geometry

        void BuildWalls()
        {
            float hx = spec.HalfWidth, hy = spec.HalfLength, rc = spec.cornerRadius, gw = spec.goalWidth * 0.5f;
            const int arcSegments = 6;

            // Left chain: bottom goal post → bottom-left corner → left rail → top-left corner → top goal post.
            var left = new List<Vector2> { new Vector2(-gw, -hy), new Vector2(-hx + rc, -hy) };
            AddArc(left, new Vector2(-hx + rc, -hy + rc), rc, 270f, 180f, arcSegments);
            left.Add(new Vector2(-hx, hy - rc));
            AddArc(left, new Vector2(-hx + rc, hy - rc), rc, 180f, 90f, arcSegments);
            left.Add(new Vector2(-gw, hy));

            // Right chain mirrors it.
            var right = new List<Vector2>();
            foreach (var p in left) right.Add(new Vector2(-p.x, p.y));

            AddChain(left);
            AddChain(right);
        }

        static void AddArc(List<Vector2> pts, Vector2 c, float r, float fromDeg, float toDeg, int n)
        {
            for (int i = 0; i <= n; i++)
            {
                float a = Mathf.Lerp(fromDeg, toDeg, i / (float)n) * Mathf.Deg2Rad;
                var p = c + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * r;
                if (pts.Count == 0 || (pts[pts.Count - 1] - p).sqrMagnitude > 1e-8f) pts.Add(p);
            }
        }

        void AddChain(List<Vector2> pts)
        {
            for (int i = 0; i < pts.Count - 1; i++)
                walls.Add((pts[i], pts[i + 1], i == 0, i == pts.Count - 2)); // chain ends are the goal posts
        }

        /// <summary>Keeps a mallet inside the rails and on its own half (centre may not cross the centre line).</summary>
        public Vector2 ClampMallet(Side side, Vector2 p)
        {
            float r = spec.malletRadius;
            float hx = spec.HalfWidth - r, hy = spec.HalfLength - r;
            p.x = Mathf.Clamp(p.x, -hx, hx);
            p.y = side == Side.A ? Mathf.Clamp(p.y, -hy, -r * 0.25f) : Mathf.Clamp(p.y, r * 0.25f, hy);
            return p;
        }

        public Side HalfOf(Vector2 p) => p.y < 0 ? Side.A : Side.B;

        // ---------------------------------------------------------------- control

        public void ResetPuck(Vector2 position)
        {
            puck = new PuckState { position = position };
            accumulator = 0;
            goalPending = false;
        }

        /// <summary>Teleport a mallet (no sweep, no velocity): spawning, serving, editor previews.</summary>
        public void PlaceMallet(int index, Vector2 position)
        {
            var m = mallets[index];
            m.position = m.from = m.to = ClampMallet((Side)index, position);
            m.velocity = Vector2.zero;
        }

        /// <summary>Where a mallet should be by the end of the next Step (it sweeps there continuously).</summary>
        public void SetMalletTarget(int index, Vector2 target)
        {
            var m = mallets[index];
            m.from = m.position;
            m.to = ClampMallet((Side)index, target);
        }

        /// <summary>Advance by one rendered frame.</summary>
        public void Step(float frameDt)
        {
            if (frameDt <= 0f) return;
            accumulator += frameDt;
            int steps = Mathf.Min(Mathf.FloorToInt(accumulator / SubStep), MaxSubStepsPerFrame);
            accumulator -= steps * SubStep;
            if (steps == 0) { accumulator = Mathf.Min(accumulator, SubStep); return; }
            if (accumulator > SubStep) accumulator = 0; // a hitch: drop time rather than spiral

            for (int k = 0; k < 2; k++)
                mallets[k].velocity = (mallets[k].to - mallets[k].from) / Mathf.Max(frameDt, 1e-4f);

            for (int i = 1; i <= steps; i++)
            {
                float alpha = i / (float)steps;
                for (int k = 0; k < 2; k++) mallets[k].position = Vector2.Lerp(mallets[k].from, mallets[k].to, alpha);
                if (!puckHeld && !goalPending) SubStepPuck(SubStep);
            }
            for (int k = 0; k < 2; k++) mallets[k].from = mallets[k].to;
        }

        void SubStepPuck(float h)
        {
            // Air cushion: constant deceleration + linear drag; much more friction with the blower off.
            float speed = puck.velocity.magnitude;
            if (speed > 0f)
            {
                float decel = (airOn ? spec.airDecel : spec.noAirDecel) + spec.linearDrag * speed;
                float next = Mathf.Max(0f, speed - decel * h);
                puck.velocity *= next / speed;
            }
            puck.spin *= Mathf.Exp(-(airOn ? spec.spinDecay : spec.spinDecay * 8f) * h);
            puck.position += puck.velocity * h;

            // Mallets first, then rails (rails win if the puck is pinned between them).
            for (int k = 0; k < 2; k++)
            {
                var m = mallets[k];
                if (!m.onTable) continue;
                Vector2 d = puck.position - m.position;
                float minDist = spec.puckRadius + spec.malletRadius;
                float dist = d.magnitude;
                if (dist < minDist && dist > 1e-6f)
                {
                    Vector2 n = d / dist;
                    puck.position = m.position + n * minDist;
                    Resolve(n, m.velocity, spec.malletRestitution, ContactKind.Mallet, m.position + n * spec.malletRadius, k);
                }
            }
            for (int pass = 0; pass < 2; pass++)
                foreach (var w in walls)
                {
                    Vector2 c = ClosestPoint(puck.position, w.a, w.b, out float t);
                    Vector2 d = puck.position - c;
                    float dist = d.magnitude;
                    if (dist >= spec.puckRadius || dist < 1e-7f) continue;
                    Vector2 n = d / dist;
                    puck.position = c + n * spec.puckRadius;
                    bool post = (t <= 0f && w.postA) || (t >= 1f && w.postB);
                    Resolve(n, Vector2.zero, spec.wallRestitution, post ? ContactKind.Post : ContactKind.Wall, c, -1);
                }

            float cap = spec.maxPuckSpeed;
            if (puck.velocity.sqrMagnitude > cap * cap) puck.velocity = puck.velocity.normalized * cap;

            // Goal: the whole puck is past the end line (it can only get there through a goal mouth).
            float hy = spec.HalfLength;
            if (puck.position.y < -hy - spec.puckRadius) { goalPending = true; GoalScored?.Invoke(Side.A); }
            else if (puck.position.y > hy + spec.puckRadius) { goalPending = true; GoalScored?.Invoke(Side.B); }
            else if (Mathf.Abs(puck.position.x) > spec.HalfWidth + spec.puckRadius) ResetPuck(new Vector2(0, puck.position.y * 0.5f)); // safety
        }

        /// <summary>Impulse with restitution along n and Coulomb friction along the surface (spin coupling).</summary>
        void Resolve(Vector2 n, Vector2 surfaceVelocity, float restitution, ContactKind kind, Vector2 point, int mallet)
        {
            float m = spec.puckMass, R = spec.puckRadius, I = spec.PuckInertia;
            Vector2 r = -n * R; // centre → contact point
            Vector2 spinVel = new Vector2(-puck.spin * r.y, puck.spin * r.x);
            Vector2 vRel = puck.velocity + spinVel - surfaceVelocity;
            float vn = Vector2.Dot(vRel, n);
            if (vn >= 0f) return; // already separating

            float e = -vn < spec.restingSpeed ? 0f : restitution;
            float jn = -(1f + e) * vn * m;

            Vector2 t = new Vector2(-n.y, n.x);
            float vt = Vector2.Dot(vRel, t);
            float kT = 1f / m + R * R / I;
            float jt = Mathf.Clamp(-vt / kT, -spec.contactFriction * jn, spec.contactFriction * jn);

            Vector2 impulse = jn * n + jt * t;
            puck.velocity += impulse / m;
            puck.spin += (r.x * (jt * t).y - r.y * (jt * t).x) / I;

            ContactHappened?.Invoke(new Contact { kind = kind, point = point, impactSpeed = -vn, mallet = mallet });
        }

        static Vector2 ClosestPoint(Vector2 p, Vector2 a, Vector2 b, out float t)
        {
            Vector2 ab = b - a;
            t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(ab.sqrMagnitude, 1e-9f));
            return a + ab * t;
        }
    }
}
