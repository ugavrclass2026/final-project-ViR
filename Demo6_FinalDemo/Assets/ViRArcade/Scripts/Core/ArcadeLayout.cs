using System.Collections.Generic;
using UnityEngine;

namespace ViR
{
    /// <summary>
    /// Where the machines stand. Two layouts (Settings → LAYOUT, applied the next time the app starts):
    ///  • RING: every game in one big circle round the hover track (the original).
    ///  • PODS: a hall you walk into from the entrance (where you start, facing in). The big games stand on
    ///    their own: the three music stages along the back wall, Boss Forge in the back corner, Air Hockey and
    ///    Zap-a-Zorb (versus) down the left, the Claw (with its prize room), Hammer Tower and the Axe lane down
    ///    the right, the Photo Booth and prize counter by the entrance. The small games stand in round pods of
    ///    three, back to back round a pillar and facing outward: CLASSIC (Skee-Ball, Pinball, Target Blaster),
    ///    BALANCE BOARD (Tower Tumble, Board Surfer, Jump Rope) and CARNIVAL (Hoop Shot, Ring Fling, Splash Race).
    /// Positions are in arcade space: you start at the origin facing +Z. They were checked offline so no two
    /// machines (or their play areas) overlap and every play spot is clear.
    /// </summary>
    public static class ArcadeLayout
    {
        const string Key = "ViR.Layout";
        static int mode = -1;

        /// <summary>True for the PODS layout (the default), false for the original RING.</summary>
        public static bool Pods
        {
            get { if (mode < 0) mode = PlayerPrefs.GetInt(Key, 1); return mode == 1; }
        }
        /// <summary>What the next start will use (the current arcade keeps its layout until the app restarts).</summary>
        public static bool PodsNextStart => PlayerPrefs.GetInt(Key, 1) == 1;
        public static void SetPodsNextStart(bool pods) { PlayerPrefs.SetInt(Key, pods ? 1 : 0); PlayerPrefs.Save(); }

        /// <summary>The middle of the PODS hall and how far from it you can go.</summary>
        public static readonly Vector3 HallCenter = new Vector3(0f, 0f, 15.5f);
        public const float HallRadius = 20f;

        /// <summary>Machine id → (x, z, the way its front faces in degrees). The front is where you stand to play.</summary>
        static readonly Dictionary<string, (float x, float z, float yaw)> Spots = new Dictionary<string, (float, float, float)>
        {
            // music stages along the back wall, Boss Forge in the corner: all facing the entrance
            { "dance", (-10.5f, 28.5f, 180f) }, { "jam", (-3.5f, 28.5f, 180f) }, { "djbattle", (3.5f, 28.5f, 180f) }, { "bossforge", (10.5f, 28.5f, 180f) },
            // versus games down the left, facing in
            { "airhockey", (-13.5f, 19.5f, 90f) }, { "zapazorb", (-13.5f, 10.5f, 90f) },
            // the right side: the claw and its prize room, the high striker, the axe lane along the wall
            { "claw", (13.5f, 10.5f, -90f) }, { "hammer", (12.5f, 19.0f, -90f) }, { "axethrow", (15.0f, 24.5f, -90f) },
            // CLASSIC pod round (-5, 19)
            { "skeeball", (-4.48f, 21.95f, 10f) }, { "pinball", (-3.08f, 17.39f, 130f) }, { "blaster", (-7.82f, 17.97f, 250f) },
            // BALANCE BOARD pod round (5.5, 19.5)
            { "tower", (7.38f, 18.82f, 110f) }, { "surfer", (3.55f, 17.86f, 230f) }, { "jumprope", (5.06f, 22.01f, 350f) },
            // CARNIVAL pod round (3.5, 8.5)
            { "hoops", (3.5f, 11.2f, 0f) }, { "ringfling", (5.79f, 7.18f, 120f) }, { "splash", (1.16f, 7.15f, 240f) },
        };

        /// <summary>The pods: their pillar and their name.</summary>
        public static readonly (Vector3 at, string name, Color color)[] PodCenters =
        {
            (new Vector3(-5f, 0f, 19f), "CLASSIC", Palette.Cyan),
            (new Vector3(5.5f, 0f, 19.5f), "BALANCE BOARD", Palette.Mint),
            (new Vector3(3.5f, 0f, 8.5f), "CARNIVAL", Palette.Pink),
        };

        /// <summary>Where machine <paramref name="id"/> stands in the PODS layout (its front, +Z, toward its play spot).</summary>
        public static Pose MachinePose(string id, int fallbackIndex)
        {
            if (id != null && Spots.TryGetValue(id, out var s))
                return new Pose(new Vector3(s.x, 0f, s.z), Quaternion.Euler(0f, s.yaw, 0f));
            // a game this list doesn't know yet: a row near the entrance, facing in
            return new Pose(new Vector3(-12f + 3.5f * (fallbackIndex % 4), 0f, 5.5f + 4f * (fallbackIndex / 4)), Quaternion.Euler(0f, 90f, 0f));
        }

        /// <summary>The photo booth by the entrance, on your left as you walk in, its open front turned to the hall.</summary>
        public static Pose BoothPose
        {
            get
            {
                var p = new Vector3(-6.5f, 0f, 2.5f);
                Vector3 outward = p - HallCenter; outward.y = 0f;
                return new Pose(p, Quaternion.LookRotation(outward.normalized));
            }
        }

        /// <summary>The prize counter by the entrance, on your right, facing the hall.</summary>
        public static Pose PrizeCounterPose
        {
            get
            {
                var p = new Vector3(8f, 0f, 2f);
                Vector3 inward = HallCenter - p; inward.y = 0f;
                return new Pose(p, Quaternion.LookRotation(inward.normalized));
            }
        }
    }
}
