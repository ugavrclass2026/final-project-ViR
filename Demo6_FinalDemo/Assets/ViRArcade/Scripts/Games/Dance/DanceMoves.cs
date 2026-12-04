using System.Collections.Generic;
using UnityEngine;

namespace ViR.Dance
{
    /// <summary>How a move's hands travel while you hold it.</summary>
    public enum Motion
    {
        /// <summary>Stay in the pose (with a little groove).</summary>
        Hold,
        /// <summary>Swing between pose A and pose B, one beat each way (A on the move's beat), like a disco finger point.</summary>
        Swing,
        /// <summary>Roll the hands in circles (A = each circle's centre, B = from the centre to where the hand is on the beat), one circle per two beats.</summary>
        Circle,
    }

    /// <summary>
    /// One dance move: where each hand goes, how it moves on the beat, and which side your weight goes to.
    /// Hand positions are in YOUR frame, relative to your head: x = your right, y = up, z = forward (toward
    /// the screen), in metres for someone whose eyes are at 1.6 m (scaled to you).
    /// </summary>
    public struct DanceMove
    {
        public string name;
        public Vector3 left, right;     // pose A (on the beat); circle centres for Circle
        public Vector3 left2, right2;   // pose B (the off-beat); circle radius vectors for Circle
        public Motion motion;
        public int step; // -1 left, 0 centre, +1 right

        public DanceMove(string name, Vector3 left, Vector3 right, int step)
        {
            this.name = name; this.left = left; this.right = right; this.step = step;
            left2 = left; right2 = right; motion = Motion.Hold;
        }

        public DanceMove(string name, Motion motion, Vector3 left, Vector3 right, Vector3 left2, Vector3 right2, int step)
        {
            this.name = name; this.motion = motion; this.left = left; this.right = right; this.left2 = left2; this.right2 = right2; this.step = step;
        }

        static Vector3 Flip(Vector3 v) => new Vector3(-v.x, v.y, v.z);

        /// <summary>The same move to the other side.</summary>
        public DanceMove Mirror(string mirrored) => new DanceMove(mirrored, motion, Flip(right), Flip(left), Flip(right2), Flip(left2), -step);
    }

    /// <summary>A move to hit at a time in the song.</summary>
    public struct MoveCue
    {
        public float t;
        public int move;
    }

    /// <summary>
    /// The move library, the choreography built from a song's chart, and pose scoring. Pure, for tests.
    /// </summary>
    public static class DanceMoves
    {
        /// <summary>You're judged on your best pose from this long before a move's beat to this long after.</summary>
        public const float Early = 0.4f, Late = 0.3f;
        /// <summary>Fewest seconds between moves, per level (EASY, NORMAL, HARD).</summary>
        public static readonly float[] MinGap = { 1.6f, 1.0f, 0.6f };
        /// <summary>Where your hands rest between songs.</summary>
        public static readonly DanceMove Rest = new DanceMove("", new Vector3(-0.22f, -0.75f, 0.05f), new Vector3(0.22f, -0.75f, 0.05f), 0);

        public static readonly DanceMove[] All;
        /// <summary>Moves for each chart lane: Left, Down, Up, Right.</summary>
        static readonly int[][] ByLane;

        static DanceMoves()
        {
            Vector3 V(float x, float y, float z) => new Vector3(x, y, z);
            var hipR = V(0.25f, -0.62f, 0.05f);   // right hand resting on your hip
            var up = new[]
            {
                // Palms pump up over your head and back to ear height
                new DanceMove("RAISE THE ROOF", Motion.Swing, V(-0.22f, 0.4f, 0.12f), V(0.22f, 0.4f, 0.12f), V(-0.2f, 0.08f, 0.18f), V(0.2f, 0.08f, 0.18f), 0),
                // Both hands up, swaying side to side overhead
                new DanceMove("SWAY HIGH", Motion.Swing, V(-0.45f, 0.3f, 0.12f), V(0.05f, 0.4f, 0.12f), V(-0.05f, 0.4f, 0.12f), V(0.45f, 0.3f, 0.12f), 0),
                // Clap above your head
                new DanceMove("CLAP HIGH", Motion.Swing, V(-0.05f, 0.28f, 0.28f), V(0.05f, 0.28f, 0.28f), V(-0.32f, 0.22f, 0.2f), V(0.32f, 0.22f, 0.2f), 0),
            };
            var low = new[]
            {
                // Rolling arms in front of your chest
                new DanceMove("ROLL IT", Motion.Circle, V(-0.06f, -0.38f, 0.32f), V(0.06f, -0.38f, 0.32f), V(0, 0, 0.12f), V(0, 0, -0.12f), 0),
                // Hands on hips, swinging them side to side
                new DanceMove("HIP SWING", Motion.Swing, V(-0.3f, -0.6f, 0.05f), V(0.2f, -0.64f, 0.05f), V(-0.2f, -0.64f, 0.05f), V(0.3f, -0.6f, 0.05f), 0),
                // Punch forward, one hand then the other
                new DanceMove("PUNCH IT", Motion.Swing, V(-0.12f, -0.28f, 0.5f), V(0.2f, -0.4f, 0.12f), V(-0.2f, -0.4f, 0.12f), V(0.12f, -0.28f, 0.5f), 0),
            };
            var left = new[]
            {
                // The disco finger point: up and out to the left, then down across your body; other hand on your hip
                new DanceMove("DISCO LEFT", Motion.Swing, V(-0.5f, 0.42f, 0.2f), hipR, V(0.12f, -0.5f, 0.25f), hipR + V(0, 0.04f, 0), -1),
                // Both arms out to the left, waving up and down
                new DanceMove("ARM WAVE LEFT", Motion.Swing, V(-0.62f, 0.1f, 0.1f), V(-0.22f, 0.05f, 0.28f), V(-0.62f, -0.22f, 0.1f), V(-0.22f, -0.28f, 0.28f), -1),
                // Roll your hands round each other out on the left
                new DanceMove("ROLL LEFT", Motion.Circle, V(-0.42f, -0.2f, 0.28f), V(-0.2f, -0.2f, 0.32f), V(0.12f, 0, 0), V(-0.12f, 0, 0), -1),
            };
            var right = new[]
            {
                left[0].Mirror("DISCO RIGHT"),
                left[1].Mirror("ARM WAVE RIGHT"),
                left[2].Mirror("ROLL RIGHT"),
            };
            var all = new List<DanceMove>();
            int[] Add(DanceMove[] g) { var idx = new int[g.Length]; for (int i = 0; i < g.Length; i++) { idx[i] = all.Count; all.Add(g[i]); } return idx; }
            var l = Add(left); var d = Add(low); var u = Add(up); var r = Add(right);
            All = all.ToArray();
            ByLane = new[] { l, d, u, r };
        }

        /// <summary>
        /// Where the hands are <paramref name="beats"/> beats after the move's beat (negative = before it).
        /// Swings are at pose A on the move's beat, pose B on the next beat, back at A on the one after (up, down,
        /// up, down: like a disco finger point). Circles go round once every two beats.
        /// </summary>
        public static void HandsAt(in DanceMove m, float beats, out Vector3 left, out Vector3 right)
        {
            switch (m.motion)
            {
                case Motion.Swing:
                {
                    float u = 0.5f - 0.5f * Mathf.Cos(beats * Mathf.PI);   // 0 on the move's beat, 1 a beat later
                    left = Vector3.Lerp(m.left, m.left2, u);
                    right = Vector3.Lerp(m.right, m.right2, u);
                    return;
                }
                case Motion.Circle:
                {
                    float a = beats * Mathf.PI;                               // one turn per two beats
                    left = m.left + Around(m.left2, a);
                    right = m.right + Around(m.right2, a);
                    return;
                }
                default:
                    left = m.left; right = m.right;
                    return;
            }
        }

        /// <summary>A point on a circle: <paramref name="r"/> rotated by angle a toward straight up.</summary>
        static Vector3 Around(Vector3 r, float a) => r * Mathf.Cos(a) + Vector3.up * r.magnitude * Mathf.Sin(a);

        /// <summary>
        /// The choreography for a chart: the chart's beats, thinned to the level's pace. The chart lane picks
        /// the kind of move (left, low, up, right) and every 8 moves the routine switches to new variations,
        /// so moves repeat in phrases the way a real routine does.
        /// </summary>
        public static List<MoveCue> Cues(DanceChart chart, int level)
        {
            var cues = new List<MoveCue>();
            if (chart == null) return cues;
            float gap = MinGap[Mathf.Clamp(level, 0, 2)];
            float last = float.NegativeInfinity;
            for (int i = 0; i < chart.Count; i++)
            {
                float t = chart.t[i];
                if (t - last < gap) continue;
                int lane = Mathf.Clamp(chart.l[i], 0, 3);
                var group = ByLane[lane];
                int variant = (cues.Count / 8 + lane) % group.Length;
                cues.Add(new MoveCue { t = t, move = group[variant] });
                last = t;
            }
            return cues;
        }

        /// <summary>One hand: full marks within 15 cm of the spot, nothing past 42 cm.</summary>
        public static float HandScore(float distance) => 1f - Mathf.Clamp01((distance - 0.15f) / 0.27f);

        /// <summary>How well a pose matched: both hands, halved if you're on the wrong spot.</summary>
        public static float Quality(float left, float right, bool stepOk) => (left + right) * 0.5f * (stepOk ? 1f : 0.5f);

        public static DanceRules.Judgement Judge(float quality) =>
            quality >= 0.8f ? DanceRules.Judgement.Perfect :
            quality >= 0.55f ? DanceRules.Judgement.Great :
            quality >= 0.3f ? DanceRules.Judgement.Good : DanceRules.Judgement.Miss;
    }
}
