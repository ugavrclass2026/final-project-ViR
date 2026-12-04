using System.Collections.Generic;
using UnityEngine;

namespace ViR.Dance
{
    /// <summary>
    /// One dance move: where each hand goes and which spot you step to. Hand positions are in YOUR frame,
    /// relative to your head: x = your right, y = up, z = forward (toward the screen), in metres for someone
    /// whose eyes are at 1.6 m (scaled to you).
    /// </summary>
    public struct DanceMove
    {
        public string name;
        public Vector3 left, right;
        public int step; // -1 left, 0 centre, +1 right

        public DanceMove(string name, Vector3 left, Vector3 right, int step)
        {
            this.name = name; this.left = left; this.right = right; this.step = step;
        }

        static Vector3 Flip(Vector3 v) => new Vector3(-v.x, v.y, v.z);

        /// <summary>The same move to the other side.</summary>
        public DanceMove Mirror(string mirrored) => new DanceMove(mirrored, Flip(right), Flip(left), -step);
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
            var up = new[]
            {
                new DanceMove("HANDS UP", new Vector3(-0.3f, 0.35f, 0.15f), new Vector3(0.3f, 0.35f, 0.15f), 0),
                new DanceMove("ARMS OUT", new Vector3(-0.6f, -0.2f, 0.05f), new Vector3(0.6f, -0.2f, 0.05f), 0),
                new DanceMove("CLAP HIGH", new Vector3(-0.06f, 0.25f, 0.3f), new Vector3(0.06f, 0.25f, 0.3f), 0),
            };
            var low = new[]
            {
                new DanceMove("HANDS ON HIPS", new Vector3(-0.25f, -0.62f, 0.05f), new Vector3(0.25f, -0.62f, 0.05f), 0),
                new DanceMove("PUSH", new Vector3(-0.18f, -0.25f, 0.5f), new Vector3(0.18f, -0.25f, 0.5f), 0),
                new DanceMove("CROSS", new Vector3(0.12f, -0.35f, 0.3f), new Vector3(-0.12f, -0.35f, 0.3f), 0),
            };
            var left = new[]
            {
                new DanceMove("DISCO LEFT", new Vector3(-0.45f, 0.4f, 0.2f), new Vector3(0.15f, -0.5f, 0.15f), -1),
                new DanceMove("WAVE LEFT", new Vector3(-0.65f, 0.0f, 0.1f), new Vector3(-0.25f, -0.2f, 0.25f), -1),
                new DanceMove("POINT LEFT", new Vector3(-0.6f, -0.25f, 0.3f), new Vector3(0.2f, -0.55f, 0.1f), -1),
            };
            var right = new[]
            {
                left[0].Mirror("DISCO RIGHT"),
                left[1].Mirror("WAVE RIGHT"),
                left[2].Mirror("POINT RIGHT"),
            };
            var all = new List<DanceMove>();
            int[] Add(DanceMove[] g) { var idx = new int[g.Length]; for (int i = 0; i < g.Length; i++) { idx[i] = all.Count; all.Add(g[i]); } return idx; }
            var l = Add(left); var d = Add(low); var u = Add(up); var r = Add(right);
            All = all.ToArray();
            ByLane = new[] { l, d, u, r };
        }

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
