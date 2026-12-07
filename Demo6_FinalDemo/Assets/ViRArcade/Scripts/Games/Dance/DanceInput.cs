using UnityEngine;

namespace ViR.Dance
{
    /// <summary>
    /// Where DANCE REVOLUTION reads your feet from. Today it's the headset swaying left and right over the pad;
    /// the Wii Balance Board later (a BoardStepInput that reads which side your weight is on) plugs in here
    /// without changing the game. -1 = stepped left, 0 = centre, +1 = stepped right (your left and right).
    /// </summary>
    public interface IStepInput
    {
        string Name { get; }
        /// <summary>Called when a song starts. space = the stage pad; centre = where you stand (pad space).</summary>
        void Begin(Transform space, Vector3 centre);
        /// <summary>Read this frame's input.</summary>
        void Tick();
        /// <summary>Which spot you're on: -1 left, 0 centre, +1 right.</summary>
        int Step { get; }
        /// <summary>How far toward your right you are from the centre (m), for the floor lights.</summary>
        float Offset { get; }
        void End();
    }

    /// <summary>
    /// Steps from the headset: when you step to one side your head goes with you. Past 14 cm counts as a step;
    /// back within 10 cm counts as centre (the gap in between keeps it from flickering).
    /// </summary>
    public class HeadStepInput : IStepInput
    {
        public string Name => "HEADSET";
        public float stepAt = 0.14f, centreAt = 0.10f;

        Transform space;
        Vector3 centre;
        int step;
        float offset;

        public int Step => step;
        public float Offset => offset;

        public void Begin(Transform s, Vector3 c) { space = s; centre = c; step = 0; offset = 0; }

        public void Tick()
        {
            var cam = Camera.main;
            if (space == null || cam == null) return;
            Vector3 head = space.InverseTransformPoint(cam.transform.position);
            // You face -Z on the pad, so your right is -X
            offset = -(head.x - centre.x);
            if (offset > stepAt) step = 1;
            else if (offset < -stepAt) step = -1;
            else if (Mathf.Abs(offset) < centreAt) step = 0;
        }

        public void End() { space = null; step = 0; offset = 0; }
    }
}

namespace ViR.Dance
{
    /// <summary>
    /// Steps from the Wii Balance Board: which side your weight is on, relative to your own calibrated lean.
    /// A third of the way over counts as stepping there; back within a sixth is centre.
    /// </summary>
    public class BoardStepInput : IStepInput
    {
        public string Name => "BALANCE BOARD";
        public float stepAt = 0.33f, centreAt = 0.16f;
        int step;
        float offset;
        public int Step => step;
        public float Offset => offset;

        public void Begin(Transform space, Vector3 centre) { step = 0; offset = 0; }

        public void Tick()
        {
            var board = BalanceBoard.Instance;
            if (board == null || !board.Live || !board.Motion.OnBoard) return;
            var m = board.Motion;
            // Your lean, calibrated to you (-1 all the way left … +1 all the way right; standing straight is 0)
            float x = m.Calibrated ? m.Tilt.x : m.Cop.x;
            offset = x * 0.3f;
            if (x > stepAt) step = 1;
            else if (x < -stepAt) step = -1;
            else if (Mathf.Abs(x) < centreAt) step = 0;
        }

        public void End() { step = 0; offset = 0; }

        /// <summary>The board if it's sending readings, otherwise the headset.</summary>
        public static IStepInput Best(IStepInput headset)
        {
            var b = BalanceBoard.Instance;
            return b != null && b.Live ? new BoardStepInput() : headset;
        }
    }
}
