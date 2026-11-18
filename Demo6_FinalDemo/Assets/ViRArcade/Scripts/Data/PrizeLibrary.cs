using System;
using UnityEngine;

namespace ViR
{
    /// <summary>
    /// Prize toys for the claw machines and prize shelves: meshes generated with VelChat, reduced for
    /// Quest by Tools/arcade.sh prizes. If the library is empty, the arcade falls back to simple shapes.
    /// </summary>
    [CreateAssetMenu(menuName = "ViR/Prize Library", fileName = "PrizeLibrary")]
    public class PrizeLibrary : ScriptableObject
    {
        [Serializable]
        public class Prize
        {
            public string id;
            public Mesh mesh;          // origin on the bottom centre, largest side = 1 m (scale it)
            public Texture2D texture;
            [Tooltip("Real-world largest side (m) of a normal-sized prize")]
            public float size = 0.15f;
        }

        public Prize[] prizes = new Prize[0];

        public int Count => prizes?.Length ?? 0;
    }
}
