using NUnit.Framework;
using UnityEngine;
using ViR.Dance;

namespace ViR.Tests
{
    public class DanceTests
    {
        [Test]
        public void TimingWindows()
        {
            Assert.AreEqual(DanceRules.Judgement.Perfect, DanceRules.Judge(0.03f));
            Assert.AreEqual(DanceRules.Judgement.Perfect, DanceRules.Judge(-0.06f));
            Assert.AreEqual(DanceRules.Judgement.Great, DanceRules.Judge(0.1f));
            Assert.AreEqual(DanceRules.Judgement.Good, DanceRules.Judge(-0.18f));
            Assert.AreEqual(DanceRules.Judgement.None, DanceRules.Judge(0.3f));
        }

        [Test]
        public void PerfectRunIsAMillion()
        {
            float total = 0;
            for (int i = 0; i < 137; i++) total += DanceRules.Points(DanceRules.Judgement.Perfect, 137);
            Assert.AreEqual(1_000_000f, total, 1f);
            Assert.AreEqual("S", DanceRules.Grade(1_000_000));
            Assert.AreEqual("D", DanceRules.Grade(100_000));
        }

        [Test]
        public void SongsLoadWithPlayableCharts()
        {
            var songs = DanceSong.LoadAll();
            Assert.GreaterOrEqual(songs.Count, 4, "four songs in Resources/Dance");
            foreach (var s in songs)
            {
                Assert.IsNotNull(s.clip, s.id);
                Assert.Greater(s.bpm, 60f, s.id);
                for (int level = 0; level < 3; level++)
                {
                    var c = s.Chart(level);
                    Assert.Greater(c.Count, 30, $"{s.id} level {level} has arrows");
                    Assert.Greater(c.t[0], 2.5f, $"{s.id}: time to get ready before the first arrow");
                    Assert.Less(c.t[c.Count - 1], s.length, $"{s.id}: arrows end before the song does");
                    for (int i = 0; i < c.Count; i++)
                    {
                        Assert.That(c.l[i], Is.InRange(0, 3));
                        if (i > 0) Assert.GreaterOrEqual(c.t[i], c.t[i - 1], $"{s.id} sorted");
                    }
                }
                Assert.Less(s.easy.Count, s.normal.Count, s.id + ": easy has fewer arrows");
                Assert.LessOrEqual(s.normal.Count, s.hard.Count, s.id + ": hard has the most");
            }
        }

        [Test]
        public void MovesFollowTheChartAtTheLevelsPace()
        {
            foreach (var s in DanceSong.LoadAll())
                for (int level = 0; level < 3; level++)
                {
                    var cues = DanceMoves.Cues(s.Chart(level), level);
                    Assert.Greater(cues.Count, 20, $"{s.id} level {level} has moves");
                    for (int i = 1; i < cues.Count; i++)
                        Assert.GreaterOrEqual(cues[i].t - cues[i - 1].t, DanceMoves.MinGap[level] - 1e-4f, $"{s.id} paced");
                    var kinds = new System.Collections.Generic.HashSet<int>();
                    foreach (var c in cues) kinds.Add(c.move);
                    Assert.GreaterOrEqual(kinds.Count, 6, $"{s.id} level {level}: a varied routine");
                }
        }

        [Test]
        public void PoseScoring()
        {
            Assert.AreEqual(1f, DanceMoves.HandScore(0.05f));
            Assert.AreEqual(0f, DanceMoves.HandScore(0.5f));
            Assert.AreEqual(DanceRules.Judgement.Perfect, DanceMoves.Judge(DanceMoves.Quality(1f, 0.9f, true)));
            // Right arms, wrong spot: no better than GOOD
            Assert.AreEqual(DanceRules.Judgement.Good, DanceMoves.Judge(DanceMoves.Quality(1f, 1f, false)));
            Assert.AreEqual(DanceRules.Judgement.Miss, DanceMoves.Judge(DanceMoves.Quality(0f, 0.3f, true)));
            // Mirrored moves step the other way with the hands swapped
            foreach (var m in DanceMoves.All)
                if (m.name.EndsWith("RIGHT")) Assert.AreEqual(1, m.step, m.name);
                else if (m.name.EndsWith("LEFT")) Assert.AreEqual(-1, m.step, m.name);
                else Assert.AreEqual(0, m.step, m.name);
        }
    }
}
