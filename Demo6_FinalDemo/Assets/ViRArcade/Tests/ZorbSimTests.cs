using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using ViR.Zorb;

namespace ViR.Tests
{
    public class ZorbSimTests
    {
        const float Frame = 1f / 90f;

        static ZorbSim Started(out List<ZorbEvent> events)
        {
            var sim = new ZorbSim(new ZorbSpec(), seed: 1234);
            sim.StartRound();
            var list = new List<ZorbEvent>();
            sim.Event += e => list.Add(e);
            events = list;
            return sim;
        }

        static void RiseFully(ZorbSim sim) { for (int i = 0; i < 20; i++) sim.Step(Frame); }

        /// <summary>A swing straight down onto portal <paramref name="p"/> at <paramref name="speed"/> m/s.</summary>
        static int SwingDown(ZorbSim sim, int p, float speed)
        {
            var at = sim.portals[p];
            float dy = speed * Frame;
            var from = new Vector3(at.x, sim.spec.creatureHeight + sim.spec.headRadius + dy * 0.5f, at.y);
            return sim.Swing(from, from - new Vector3(0, dy, 0), Frame);
        }

        [Test]
        public void DownwardSwingBonksAZorb()
        {
            var sim = Started(out var ev);
            sim.Spawn(3, CreatureKind.Zorb);
            RiseFully(sim);
            Assert.AreEqual(1, SwingDown(sim, 3, 2.5f));
            Assert.AreEqual(100, sim.Score);
            Assert.AreEqual(CreatureState.Squashed, sim.creatures[3].state);
            Assert.IsTrue(ev.Exists(e => e.type == ZorbEventType.Hit && e.portal == 3));
        }

        [Test]
        public void RestingTheMalletOnItDoesNotCount()
        {
            var sim = Started(out _);
            sim.Spawn(0, CreatureKind.Zorb);
            RiseFully(sim);
            Assert.AreEqual(0, SwingDown(sim, 0, 0.3f));
            Assert.AreEqual(0, sim.Score);
        }

        [Test]
        public void SidewaysSwipeDoesNotCount()
        {
            var sim = Started(out _);
            sim.Spawn(0, CreatureKind.Zorb);
            RiseFully(sim);
            var y = sim.spec.creatureHeight;
            Assert.AreEqual(0, sim.Swing(new Vector3(-0.1f, y, 0), new Vector3(0.1f, y, 0), Frame));
        }

        [Test]
        public void MissingTheGapScoresNothing()
        {
            var sim = Started(out _);
            sim.Spawn(1, CreatureKind.Zorb);
            RiseFully(sim);
            Assert.AreEqual(0, SwingDown(sim, 4, 3f)); // wrong portal
        }

        [Test]
        public void BombBotCostsPointsAndBreaksTheCombo()
        {
            var sim = Started(out var ev);
            for (int i = 0; i < 4; i++) { sim.Spawn(i, CreatureKind.Zorb); RiseFully(sim); SwingDown(sim, i, 2f); }
            Assert.AreEqual(4, sim.Streak);
            int before = sim.Score;
            sim.Spawn(5, CreatureKind.Bomb);
            RiseFully(sim);
            SwingDown(sim, 5, 2f);
            Assert.AreEqual(0, sim.Streak);
            Assert.AreEqual(before - 300, sim.Score);
            Assert.IsTrue(ev.Exists(e => e.type == ZorbEventType.ComboBreak));
        }

        [Test]
        public void BubbleZorbTakesTwoHits()
        {
            var sim = Started(out var ev);
            sim.Spawn(2, CreatureKind.Bubble);
            RiseFully(sim);
            SwingDown(sim, 2, 2f);
            Assert.AreEqual(0, sim.Score, "first hit only pops the bubble");
            Assert.IsTrue(ev.Exists(e => e.type == ZorbEventType.BubblePop));
            for (int i = 0; i < 25; i++) sim.Step(Frame); // past the brief invulnerability
            SwingDown(sim, 2, 2f);
            Assert.AreEqual(300, sim.Score);
        }

        [Test]
        public void GoldenZorbAddsTime()
        {
            var sim = Started(out _);
            sim.Spawn(6, CreatureKind.Golden);
            RiseFully(sim);
            float before = sim.TimeLeft;
            SwingDown(sim, 6, 2f);
            Assert.AreEqual(before + 3f, sim.TimeLeft, 0.01f);
            Assert.AreEqual(500, sim.Score);
        }

        [Test]
        public void ComboMultiplierClimbsAndExpires()
        {
            var sim = Started(out _);
            for (int i = 0; i < 6; i++) { sim.Spawn(i % 7, CreatureKind.Zorb); RiseFully(sim); SwingDown(sim, i % 7, 2f); }
            Assert.AreEqual(3, sim.Multiplier, "6 in a row = x3");
            // 100+100+200+200+200+300 = 1100
            Assert.AreEqual(1100, sim.Score);
            for (int i = 0; i < 200; i++) sim.Step(Frame); // > 1.5 s with no hit
            Assert.AreEqual(1, sim.Multiplier);
        }

        [Test]
        public void EscapedZorbBreaksTheStreak()
        {
            var sim = Started(out var ev);
            sim.Spawn(1, CreatureKind.Zorb); RiseFully(sim); SwingDown(sim, 1, 2f);
            sim.Spawn(2, CreatureKind.Zorb);
            for (int i = 0; i < 160; i++) sim.Step(Frame);
            Assert.IsTrue(ev.Exists(e => e.type == ZorbEventType.Escape));
            Assert.AreEqual(0, sim.Streak);
        }

        [Test]
        public void SpawnsSpeedUpAndNeverShareAPortal()
        {
            var sim = new ZorbSim(new ZorbSpec(), seed: 7);
            sim.StartRound();
            int early = 0, late = 0, maxUp = 0;
            sim.Event += e =>
            {
                if (e.type != ZorbEventType.Spawn) return;
                if (sim.Elapsed < 15f) early++;
                else if (sim.Elapsed > 45f) late++;
            };
            while (sim.Running)
            {
                sim.Step(Frame);
                maxUp = Mathf.Max(maxUp, sim.ActiveCount());
                Assert.LessOrEqual(sim.ActiveCount(), 3);
            }
            Assert.Greater(late, early, "more pop-ups at the end than the start");
            Assert.GreaterOrEqual(maxUp, 2, "several up at once near the end");
        }

        [Test]
        public void RoundEndsAfterSixtySeconds()
        {
            var sim = Started(out var ev);
            for (int i = 0; i < 61 * 90; i++) sim.Step(Frame);
            Assert.IsFalse(sim.Running);
            Assert.IsTrue(ev.Exists(e => e.type == ZorbEventType.RoundOver));
        }
    }
}
