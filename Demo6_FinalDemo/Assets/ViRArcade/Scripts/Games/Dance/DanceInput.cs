using UnityEngine;

namespace ViR.Dance
{
    /// <summary>
    /// Where DANCE REVOLUTION reads moves from. The game never touches hardware directly: hands today, and the
    /// Wii Balance Board later (a BoardDanceInput that turns weight shifts on the four corners into the four
    /// lanes) plugs in here without changing the game.
    /// </summary>
    public interface IDanceInput
    {
        string Name { get; }
        /// <summary>The four targets (Left, Down, Up, Right) in the game's space; called when a song starts.</summary>
        void Begin(Transform space, Vector3[] targets);
        /// <summary>Read this frame's input.</summary>
        void Tick();
        /// <summary>A move into this lane started this frame.</summary>
        bool Pressed(Lane lane);
        /// <summary>Something is in this lane right now (lights the target up).</summary>
        bool Held(Lane lane);
        /// <summary>Which hand (0 left, 1 right) made the last press in this lane, or -1 (for rumble).</summary>
        int PressedBy(Lane lane);
        void End();
    }

    /// <summary>
    /// Hand moves: four glowing targets float around you (left, right, high, low). Punch a controller (or a
    /// tracked hand) into a target as its arrow arrives. It counts when your hand ENTERS the target, so you
    /// can't just park your hands there. Either hand can hit any target.
    /// </summary>
    public class HandDanceInput : IDanceInput
    {
        public string Name => "HANDS";
        public float enterRadius = 0.19f, exitRadius = 0.25f;

        Transform space;
        Vector3[] targets;
        readonly bool[,] inside = new bool[2, 4];
        readonly bool[] pressed = new bool[4], held = new bool[4];
        readonly int[] by = new int[4];

        public void Begin(Transform s, Vector3[] t)
        {
            space = s;
            targets = t;
            for (int h = 0; h < 2; h++)
                for (int l = 0; l < 4; l++) inside[h, l] = true; // nothing counts until a hand has been outside
        }

        public void Tick()
        {
            for (int l = 0; l < 4; l++) { pressed[l] = false; held[l] = false; by[l] = -1; }
            var ht = HandTracking.Instance;
            if (ht == null || space == null || targets == null) return;
            for (int h = 0; h < 2; h++)
            {
                var s = ht.Get((HandSide)h);
                if (!s.tracked) { for (int l = 0; l < 4; l++) inside[h, l] = false; continue; }
                // Controllers: the grip; hands: the middle of the palm.
                Vector3 p = space.InverseTransformPoint(s.palm);
                for (int l = 0; l < 4; l++)
                {
                    float d = Vector3.Distance(p, targets[l]);
                    bool was = inside[h, l];
                    bool now = was ? d < exitRadius : d < enterRadius;
                    if (now && !was) { pressed[l] = true; by[l] = h; }
                    if (now) held[l] = true;
                    inside[h, l] = now;
                }
            }
        }

        public bool Pressed(Lane lane) => pressed[(int)lane];
        public bool Held(Lane lane) => held[(int)lane];
        public int PressedBy(Lane lane) => by[(int)lane];
        public void End() { space = null; }
    }
}
