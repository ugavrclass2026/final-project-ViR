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
        public void FirstGameIsRightInFrontOfWhereYouStart()
        {
            var m = Machines();
            var spots = HoverTrack.Spots(m);
            var machines = HoverTrack.MachinePoses(m);
            Assert.Less(spots[0].position.magnitude, 1e-3f, "play spot at the origin");
            Assert.Greater(Vector3.Dot(spots[0].rotation * Vector3.forward, Vector3.forward), 0.999f, "facing +Z");
            Assert.AreEqual(ArcadeManager.StandDistance(m[0]), machines[0].position.z, 1e-3f, "machine in front");
            Assert.Less(Vector3.Dot(machines[0].rotation * Vector3.forward, Vector3.forward), -0.999f, "machine faces you");
        }

        [Test]
        public void EveryPlaySpotFacesItsMachineAtTheRightDistance()
        {
            var m = Machines();
            var spots = HoverTrack.Spots(m);
            var machines = HoverTrack.MachinePoses(m);
            for (int i = 0; i < m.Count; i++)
            {
                Vector3 toMachine = machines[i].position - spots[i].position;
                Assert.AreEqual(ArcadeManager.StandDistance(m[i]), toMachine.magnitude, 1e-3f, m[i].id);
                Assert.Greater(Vector3.Dot(spots[i].rotation * Vector3.forward, toMachine.normalized), 0.999f, m[i].id);
            }
        }

        [Test]
        public void GamesAreSpreadOutAroundTheTrack()
        {
            var m = Machines();
            var machines = HoverTrack.MachinePoses(m);
            var spots = HoverTrack.Spots(m);
            var c = HoverTrack.CenterFor(m);
            for (int a = 0; a < m.Count; a++)
            {
                Vector3 flat = machines[a].position - c; flat.y = 0;
                Assert.AreEqual(HoverTrack.Radius, flat.magnitude, 1e-3f, "on the loop");
                for (int b = a + 1; b < m.Count; b++)
                {
                    Assert.Greater(Vector3.Distance(machines[a].position, machines[b].position), 5f, "room between games");
                    Assert.Greater(Vector3.Distance(spots[a].position, spots[b].position), 3f, "separate play spots");
                }
            }
        }

        [Test]
        public void AlignPutsTheSpotUnderYouFacingTheGame()
        {
            var m = Machines();
            var spots = HoverTrack.Spots(m);
            var feet = new Vector3(0.7f, 0, -1.2f);
            const float yaw = 35f;
            foreach (var spot in spots)
            {
                var w = Locomotion.Align(spot, feet, yaw);
                Vector3 p = w.position + w.rotation * spot.position;
                Assert.Less(Vector3.Distance(new Vector3(p.x, 0, p.z), feet), 1e-3f);
                Vector3 f = w.rotation * spot.rotation * Vector3.forward;
                Assert.AreEqual(yaw, Quaternion.LookRotation(f).eulerAngles.y, 0.05f);
            }
        }
    }
}
