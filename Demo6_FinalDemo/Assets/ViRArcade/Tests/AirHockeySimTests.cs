using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using ViR.AirHockey;

namespace ViR.Tests
{
    /// <summary>Checks the air hockey physics against what a real table does.</summary>
    public class AirHockeySimTests
    {
        const float Frame = 1f / 90f; // Quest 3 frame time

        static AirHockeySim Sim(bool frictionless = false)
        {
            var spec = new TableSpec();
            if (frictionless) { spec.airDecel = 0; spec.linearDrag = 0; }
            var sim = new AirHockeySim(spec);
            // Park both mallets in the far corners, out of the way.
            sim.mallets[0].onTable = false;
            sim.mallets[1].onTable = false;
            return sim;
        }

        static void Run(AirHockeySim sim, float seconds)
        {
            for (float t = 0; t < seconds; t += Frame) sim.Step(Frame);
        }

        [Test]
        public void SideRailReflectsWithRestitution()
        {
            var sim = Sim(frictionless: true);
            sim.puck.velocity = new Vector2(2f, 0f);
            Run(sim, 0.5f);
            Assert.Less(sim.puck.velocity.x, 0f, "puck should have bounced back");
            Assert.AreEqual(2f * sim.spec.wallRestitution, -sim.puck.velocity.x, 0.02f);
            Assert.AreEqual(0f, sim.puck.velocity.y, 1e-3f, "head-on hit adds no sideways motion");
        }

        [Test]
        public void FullSpeedSmashNeverTunnelsThroughARail()
        {
            var sim = Sim(frictionless: true);
            sim.puck.position = new Vector2(0f, 0.3f);
            sim.puck.velocity = new Vector2(1f, 0.13f).normalized * sim.spec.maxPuckSpeed;
            for (int i = 0; i < 300; i++)
            {
                sim.Step(Frame);
                Assert.LessOrEqual(Mathf.Abs(sim.puck.position.x), sim.spec.HalfWidth - sim.spec.puckRadius + 1e-3f, $"frame {i}");
            }
        }

        [Test]
        public void AirCushionLetsThePuckGlide()
        {
            var sim = Sim();
            sim.puck.position = new Vector2(-0.3f, -0.6f);
            sim.puck.velocity = new Vector2(0f, 0.5f);
            Run(sim, 2f);
            float speed = sim.puck.velocity.magnitude;
            Assert.Greater(speed, 0.25f, "with air on, a slow puck keeps gliding");
            Assert.Less(speed, 0.5f, "but it does lose speed");
        }

        [Test]
        public void WithoutAirThePuckStopsQuickly()
        {
            var sim = Sim();
            sim.airOn = false;
            sim.puck.velocity = new Vector2(1f, 0f);
            Run(sim, 0.6f);
            Assert.AreEqual(0f, sim.puck.velocity.magnitude, 1e-4f);
        }

        [Test]
        public void StraightShotScoresInTheGoal()
        {
            var sim = Sim();
            var goals = new List<Side>();
            sim.GoalScored += s => goals.Add(s);
            sim.puck.velocity = new Vector2(0f, -3f);
            Run(sim, 1f);
            CollectionAssert.AreEqual(new[] { Side.A }, goals);
        }

        [Test]
        public void ShotOutsideTheGoalMouthBouncesOffTheEndRail()
        {
            var sim = Sim();
            var goals = new List<Side>();
            sim.GoalScored += s => goals.Add(s);
            sim.puck.position = new Vector2(0.3f, 0f);
            sim.puck.velocity = new Vector2(0f, 3f);
            Run(sim, 0.5f);
            Assert.IsEmpty(goals);
            Assert.Less(sim.puck.velocity.y, 0f);
        }

        [Test]
        public void MalletStrikeLaunchesThePuck()
        {
            var sim = Sim();
            sim.mallets[0].onTable = true;
            sim.puck.position = new Vector2(0f, -0.3f);
            sim.PlaceMallet(0, new Vector2(0f, -0.6f));
            // Swing at 3 m/s straight up the table.
            float malletSpeed = 3f;
            for (int i = 0; i < 12; i++)
            {
                var m = sim.mallets[0].position;
                sim.SetMalletTarget(0, m + Vector2.up * malletSpeed * Frame);
                sim.Step(Frame);
            }
            float expected = (1f + sim.spec.malletRestitution) * malletSpeed;
            Assert.AreEqual(expected, sim.puck.velocity.y, 0.35f, "a heavy mallet sends the puck off at (1+e) times its speed");
            Assert.AreEqual(0f, sim.puck.velocity.x, 0.05f);
        }

        [Test]
        public void AngledRailHitPicksUpSpin()
        {
            var sim = Sim(frictionless: true);
            sim.puck.velocity = new Vector2(2f, 2f);
            Run(sim, 0.4f);
            Assert.Less(sim.puck.velocity.x, 0f, "bounced off the side rail");
            Assert.AreNotEqual(0f, sim.puck.spin, "rail friction spins the puck");
            Assert.Less(sim.puck.velocity.y, 2f, "and costs some speed along the rail");
        }

        [Test]
        public void RailsNeverAddEnergy()
        {
            var sim = Sim(frictionless: true);
            sim.puck.velocity = new Vector2(3.1f, 4.7f);
            float E() => 0.5f * sim.spec.puckMass * sim.puck.velocity.sqrMagnitude + 0.5f * sim.spec.PuckInertia * sim.puck.spin * sim.puck.spin;
            float before = E();
            for (int i = 0; i < 400; i++)
            {
                sim.Step(Frame);
                float now = E();
                Assert.LessOrEqual(now, before + 1e-6f, $"frame {i}");
                before = now;
            }
        }

        [Test]
        public void TwoBotsPlayAFullMinuteWithGoalsAndNoGlitches()
        {
            var sim = new AirHockeySim(new TableSpec());
            var botA = new AirHockeyBot { maxSpeed = 3f, reaction = 0.08f };
            var botB = new AirHockeyBot { maxSpeed = 1.2f, reaction = 0.25f }; // a slower defender, so goals happen
            int goals = 0, malletHits = 0;
            sim.GoalScored += s => { goals++; sim.ResetPuck(new Vector2(0, (s == Side.A ? -1 : 1) * 0.4f)); };
            sim.ContactHappened += c => { if (c.kind == ContactKind.Mallet && c.impactSpeed > 0.3f) malletHits++; };
            sim.ResetPuck(new Vector2(0.05f, -0.4f));
            for (int i = 0; i < 60 * 90; i++)
            {
                sim.SetMalletTarget(0, botA.NextTarget(sim, Side.A, Frame));
                sim.SetMalletTarget(1, botB.NextTarget(sim, Side.B, Frame));
                sim.Step(Frame);
                var p = sim.puck.position;
                Assert.LessOrEqual(Mathf.Abs(p.x), sim.spec.HalfWidth, $"puck left the table sideways at frame {i}");
                Assert.LessOrEqual(sim.puck.velocity.magnitude, sim.spec.maxPuckSpeed + 1e-3f);
                Assert.IsFalse(float.IsNaN(p.x) || float.IsNaN(p.y));
            }
            Assert.Greater(malletHits, 20, "the bots actually rally");
            Assert.Greater(goals, 0, "and somebody scores");
        }

        [Test]
        public void MalletsStayOnTheirOwnHalf()
        {
            var sim = Sim();
            var p = sim.ClampMallet(Side.A, new Vector2(5f, 2f));
            Assert.LessOrEqual(p.y, 0f);
            Assert.LessOrEqual(p.x, sim.spec.HalfWidth - sim.spec.malletRadius);
            p = sim.ClampMallet(Side.B, new Vector2(0f, -1f));
            Assert.GreaterOrEqual(p.y, 0f);
        }
    }
}
