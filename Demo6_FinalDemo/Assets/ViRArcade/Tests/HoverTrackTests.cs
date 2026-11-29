using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace ViR.Tests
{
    public class HoverTrackTests
    {
        static List<MachineConfig> Machines() => new List<MachineConfig>
        {
            MachineConfig.CreateDefault("airhockey", "AIR HOCKEY", "", CabinetStyle.AirHockey, EnvironmentId.AirHockey, Color.cyan, Color.magenta, Vector3.zero, 0),
            MachineConfig.CreateDefault("zapazorb", "ZAP-A-ZORB", "", CabinetStyle.ZapAZorb, EnvironmentId.ZapAZorb, Color.green, Color.blue, Vector3.zero, 0),
            MachineConfig.CreateDefault("dance", "DANCE", "", CabinetStyle.Dance, EnvironmentId.Dance, Color.red, Color.cyan, Vector3.zero, 0),
            MachineConfig.CreateDefault("claw", "CLAW", "", CabinetStyle.Claw, EnvironmentId.Claw, Color.cyan, Color.yellow, Vector3.zero, 0),
        };

        [Test]
        public void SelectedGameSitsOnThePlaySpotFacingYou()
        {
            var m = Machines();
            for (int sel = 0; sel < m.Count; sel++)
            {
                var poses = HoverTrack.Layout(m, sel);
                float stand = ArcadeManager.StandDistance(m[sel]);
                Assert.AreEqual(new Vector3(0, 0, stand), poses[sel].position, $"selected {sel}");
                // Its front (+Z) points back at you (the play spot is at the origin)
                Assert.Less(Vector3.Dot(poses[sel].rotation * Vector3.forward, Vector3.forward), -0.99f);
            }
        }

        [Test]
        public void ParkedGamesWaitOnTheLoopFacingTheMiddleWithoutOverlapping()
        {
            var m = Machines();
            var poses = HoverTrack.Layout(m, 1);
            var parked = new List<Pose>();
            for (int i = 0; i < m.Count; i++) if (i != 1) parked.Add(poses[i]);
            foreach (var p in parked)
            {
                Vector3 flat = p.position - HoverTrack.Center; flat.y = 0;
                Assert.AreEqual(HoverTrack.Radius, flat.magnitude, 1e-3f, "on the loop");
                Assert.Greater(Vector3.Dot(p.rotation * Vector3.forward, -flat.normalized), 0.99f, "faces the middle");
                Assert.Greater(p.position.z, -0.5f, "never parked behind you");
            }
            for (int a = 0; a < parked.Count; a++)
                for (int b = a + 1; b < parked.Count; b++)
                    Assert.Greater(Vector3.Distance(parked[a].position, parked[b].position), 1.4f, "room between machines");
        }

        [Test]
        public void EveryGameGetsAUniquePose()
        {
            var m = Machines();
            var poses = HoverTrack.Layout(m, 2);
            for (int a = 0; a < poses.Length; a++)
                for (int b = a + 1; b < poses.Length; b++)
                    Assert.Greater(Vector3.Distance(poses[a].position, poses[b].position), 0.5f);
        }
    }
}
