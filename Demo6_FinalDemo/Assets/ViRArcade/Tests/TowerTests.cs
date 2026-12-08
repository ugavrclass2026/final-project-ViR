using NUnit.Framework;
using UnityEngine;
using ViR.Tower;

namespace ViR.Tests
{
    public class TowerTests
    {
        const float Dt = 1f / 60f;

        static TowerSim Fresh()
        {
            var s = new TowerSim();
            s.invulnerable = 0f;
            return s;
        }

        static bool Run(TowerSim s, float seconds, System.Func<TowerSim, TowerInput> input, TowerEvent? until = null)
        {
            for (float t = 0; t < seconds; t += Dt)
            {
                s.Step(Dt, input(s));
                if (until.HasValue && s.events.Contains(until.Value)) return true;
            }
            return false;
        }

        [Test]
        public void LevelIsConnected()
        {
            var s = new TowerSim();
            // Every girder but the ledge has a ladder up, and every ladder fits on both its girders
            for (int g = 0; g < s.Goal; g++)
                Assert.IsTrue(s.ladders.Exists(l => l.lower == g), $"no ladder up from girder {g}");
            foreach (var l in s.ladders)
            {
                Assert.IsTrue(s.girders[l.lower].Contains(l.x), $"ladder at {l.x} misses girder {l.lower}");
                Assert.IsTrue(s.girders[l.upper].Contains(l.x), $"ladder at {l.x} misses girder {l.upper}");
                Assert.Greater(s.LadderTop(l), s.LadderBottom(l));
            }
        }

        [Test]
        public void DrumsRollDownToTheBin()
        {
            var s = Fresh();
            s.invulnerable = 1000f; // keep the climber out of it
            Assert.IsTrue(s.Spawn(0.5f));
            Assert.IsTrue(Run(s, 60f, _ => default, TowerEvent.DrumGone), "the drum never reached the bin");
            Assert.AreEqual(0, s.drums.Count);
        }

        [Test]
        public void StandingStillGetsKnocked()
        {
            var s = Fresh();
            for (float t = 0; t < 60f && s.hits == 0; t += Dt)
            {
                if (s.drums.Count == 0) s.Spawn(0.3f);
                s.Step(Dt, default);
            }
            Assert.Greater(s.hits, 0);
            Assert.AreEqual(TowerSim.Lives - 1, s.lives);
        }

        [Test]
        public void JumpingOverADrumScores()
        {
            var s = Fresh();
            var g0 = s.girders[0];
            s.drums.Add(new Drum { girder = 0, x = s.cx + 0.3f, y = g0.Y(s.cx + 0.3f), vx = -TowerSim.DrumSpeed });
            bool jumped = false;
            Run(s, 4f, sim =>
            {
                var d = sim.drums.Count > 0 ? sim.drums[0] : null;
                bool go = !jumped && d != null && (d.x - sim.cx - TowerSim.HitW) / TowerSim.DrumSpeed < 0.25f;
                if (go) jumped = true;
                return new TowerInput { jump = go };
            });
            Assert.AreEqual(0, s.hits, "the jump didn't clear the drum");
            Assert.AreEqual(100, s.score);
        }

        [Test]
        public void ClimbingALadderReachesTheNextGirder()
        {
            var s = Fresh();
            var l = s.ladders.Find(x => x.lower == 0);
            Assert.IsTrue(Run(s, 10f, sim => sim.state == ClimberState.Climb ? new TowerInput { climb = 1f }
                : Mathf.Abs(sim.cx - l.x) > 0.01f ? new TowerInput { walk = Mathf.Sign(l.x - sim.cx) } : new TowerInput { climb = 1f },
                TowerEvent.ClimbedUp));
            Assert.AreEqual(l.upper, s.cGirder);
            Assert.AreEqual(50, s.score);
        }

        [Test]
        public void JumpingOffAnEndHurts()
        {
            var s = Fresh();
            s.cGirder = 1;
            s.cx = 0.48f;
            s.cy = s.girders[1].Y(s.cx);
            Run(s, 2f, _ => new TowerInput { walk = 1f, jump = true }, TowerEvent.Hit);
            Assert.AreEqual(1, s.hits);
        }

        [Test]
        public void TheComputerClimberWinsAnEmptyTower()
        {
            var s = Fresh();
            Assert.IsTrue(Run(s, 120f, sim => sim.BotClimber(), TowerEvent.Won), $"stuck on girder {s.cGirder} at x {s.cx}");
            Assert.IsTrue(s.ClimberWon);
            Assert.GreaterOrEqual(s.score, 1000 + 50 * s.Goal);
        }

        [Test]
        public void TheComputerClimberDodgesMostDrums()
        {
            var s = Fresh();
            float next = 1f;
            for (float t = 0; t < 120f && !s.Over; t += Dt)
            {
                if (t > next) { s.Spawn(0.3f); next = t + 2.5f; }
                var before = $"state {s.state} girder {s.cGirder} x {s.cx:F3} y {s.cy:F3} ladder {s.cLadder}";
                s.Step(Dt, s.BotClimber());
                if (s.events.Contains(TowerEvent.Hit))
                {
                    var ds = "";
                    foreach (var d in s.drums) ds += $" [g{d.girder} l{d.ladder} x{d.x:F3} y{d.y:F3} vx{d.vx:F2}]";
                    TestContext.WriteLine($"t {t:F2} HIT {before} drums{ds}");
                }
            }
            Assert.Greater(s.score, 0);
            Assert.Less(s.hits, 3, "the bot should usually survive");
        }

        [Test]
        public void ThreeKnocksEndsIt()
        {
            var s = Fresh();
            for (int i = 0; i < 3; i++)
            {
                s.invulnerable = 0f;
                s.drums.Clear();
                s.drums.Add(new Drum { girder = s.cGirder, x = s.cx, y = s.cy });
                Run(s, 3f, _ => default, i < 2 ? TowerEvent.Respawn : TowerEvent.Lost);
            }
            Assert.IsTrue(s.Over);
            Assert.IsFalse(s.ClimberWon);
            Assert.AreEqual(3, s.hits);
            Assert.IsFalse(s.Spawn(0f), "no more drums once it's over");
        }

        // ---------------------------------------------------------------- the balance board

        [Test]
        public void ParsesRelayLines()
        {
            Assert.IsTrue(BalanceBoard.TryParse("BB 1234 10.5 11 9.25 12\n", out var tl, out var tr, out var bl, out var br));
            Assert.AreEqual(10.5f, tl, 1e-4f); Assert.AreEqual(11f, tr); Assert.AreEqual(9.25f, bl); Assert.AreEqual(12f, br);
            Assert.IsFalse(BalanceBoard.TryParse("hello", out _, out _, out _, out _));
            Assert.IsFalse(BalanceBoard.TryParse("BB 1 2 3", out _, out _, out _, out _));
        }

        [Test]
        public void ParsesRelayReplies()
        {
            Assert.IsTrue(BalanceBoard.TryParseReply("BOARD GRANT me 2 2", "me", out var kind, out int board, out int on));
            Assert.AreEqual("GRANT", kind); Assert.AreEqual(2, board); Assert.AreEqual(2, on);
            Assert.IsTrue(BalanceBoard.TryParseReply("BOARD BUSY me 1", "me", out kind, out _, out on));
            Assert.AreEqual("BUSY", kind); Assert.AreEqual(1, on);
            Assert.IsTrue(BalanceBoard.TryParseReply("BOARD NONE me", "me", out kind, out _, out _));
            Assert.AreEqual("NONE", kind);
            Assert.IsTrue(BalanceBoard.TryParseReply("BOARD HELLO 2", "me", out kind, out _, out on));
            Assert.AreEqual("HELLO", kind); Assert.AreEqual(2, on);
            Assert.IsFalse(BalanceBoard.TryParseReply("BOARD GRANT someoneelse 1 1", "me", out _, out _, out _), "another headset's board");
            Assert.IsFalse(BalanceBoard.TryParseReply("BB 1 2 3 4 5", "me", out _, out _, out _));
            Assert.IsTrue(BalanceBoard.TryParse("BB 1234 1 2 3 4", out long ms, out _, out _, out _, out _));
            Assert.AreEqual(1234L, ms);
        }

        [Test]
        public void MarchingWalksStandingStillDoesNot()
        {
            var m = new BoardMotion();
            float t = Feed(m, 0, 1f, 0f, _ => (0.5f, 0.5f));
            t = Feed(m, t, 2f, 60f, _ => (0.5f, 0.5f));
            Assert.IsFalse(m.Marching(t), "standing still");
            t = Feed(m, t, 0.4f, 60f, _ => (0.62f, 0.5f));  // one shift of weight isn't marching
            Assert.IsFalse(m.Marching(t), "one weight shift");
            t = Feed(m, t, 2f, 60f, e => (0.5f + 0.35f * Mathf.Sign(Mathf.Sin(e * Mathf.PI * 1.8f)), 0.5f));
            Assert.IsTrue(m.Marching(t), "marching");
            t = Feed(m, t, 1.2f, 60f, _ => (0.5f, 0.5f));
            Assert.IsFalse(m.Marching(t), "stopped");
        }

        /// <summary>Feeds 100 Hz readings: an empty board, then someone standing (weight split by side and front/back).</summary>
        static float Feed(BoardMotion m, float t, float seconds, float weight, System.Func<float, (float right, float front)> where)
        {
            var rng = new System.Random(3);
            for (float e = 0; e < seconds; e += 0.01f, t += 0.01f)
            {
                float n() => (float)(rng.NextDouble() - 0.5) * 0.2f;
                var (r, f) = where(e);
                float w = weight;
                float right = w * r, left = w - right;
                m.Add(t, 2f + left * f + n(), 2f + right * f + n(), 2f + left * (1 - f) + n(), 2f + right * (1 - f) + n());
            }
            return t;
        }

        [Test]
        public void BoardSeesSomeoneStepOn()
        {
            var m = new BoardMotion();
            float t = Feed(m, 0, 2f, 0f, _ => (0.5f, 0.5f));
            Assert.IsFalse(m.OnBoard);
            Feed(m, t, 2f, 60f, _ => (0.5f, 0.5f));
            Assert.IsTrue(m.OnBoard);
            Assert.AreEqual(0f, m.Cop.x, 0.05f);
            Assert.AreEqual(0, m.Steps);
        }

        [Test]
        public void MarchingInPlaceCountsSteps()
        {
            var m = new BoardMotion();
            float t = Feed(m, 0, 1f, 0f, _ => (0.5f, 0.5f));
            t = Feed(m, t, 1f, 60f, _ => (0.5f, 0.5f));
            // About two steps a second: weight rocks to 80% on one foot, then the other
            Feed(m, t, 3f, 60f, e => (0.5f + 0.3f * Mathf.Sign(Mathf.Sin(e * Mathf.PI * 2f)), 0.5f));
            Assert.GreaterOrEqual(m.Steps, 4);
            Assert.Greater(m.Cadence, 1f);
            Assert.AreEqual(0f, m.LeanX, 0.15f, "marching evenly isn't a lean");
        }

        [Test]
        public void LeaningShowsUp()
        {
            var m = new BoardMotion();
            float t = Feed(m, 0, 1f, 0f, _ => (0.5f, 0.5f));
            t = Feed(m, t, 1f, 60f, _ => (0.5f, 0.5f));
            t = Feed(m, t, 2f, 60f, _ => (0.75f, 0.5f));
            Assert.Greater(m.LeanX, 0.3f, "leaning right");
            Feed(m, t, 1.5f, 60f, _ => (0.5f, 0.8f));
            Assert.Greater(m.LeanY, 0.3f, "leaning forward onto your toes");
        }

        [Test]
        public void HoppingCountsAHop()
        {
            var m = new BoardMotion();
            float t = Feed(m, 0, 1f, 0f, _ => (0.5f, 0.5f));
            t = Feed(m, t, 2f, 60f, _ => (0.5f, 0.5f));
            t = Feed(m, t, 0.25f, 0f, _ => (0.5f, 0.5f));   // in the air
            Feed(m, t, 1f, 60f, _ => (0.5f, 0.5f));          // landed
            Assert.AreEqual(1, m.Hops);
        }

        // ---------------------------------------------------------------- calibration

        /// <summary>The setup calibration: stand, jump, right foot, left foot, lean forward, lean back (back to the middle between).</summary>
        static float Calibrate(BoardMotion m, float t, System.Func<string, (float, float)> at)
        {
            m.BeginCalibration();
            t = Feed(m, t, 2.5f, 60f, _ => at("mid"));
            Assert.AreEqual(2, m.CalibStep, "after standing still it asks for a jump");
            t = Feed(m, t, 0.25f, 0f, _ => at("mid"));
            t = Feed(m, t, 1f, 60f, _ => at("mid"));
            Assert.AreEqual(3, m.CalibStep, "then the right foot");
            foreach (var step in new[] { "right", "left", "front", "back" })
            {
                t = Feed(m, t, 1.5f, 60f, _ => at(step));
                t = Feed(m, t, 0.5f, 60f, _ => at("mid"));
            }
            return t;
        }

        [Test]
        public void CalibrationLearnsYourStanceAndReach()
        {
            var m = new BoardMotion();
            float t = Feed(m, 0, 1f, 0f, _ => (0.5f, 0.5f));
            // you stand a little to the right without knowing it
            t = Calibrate(m, t, k => k switch { "right" => (0.78f, 0.5f), "left" => (0.3f, 0.5f), "front" => (0.56f, 0.8f), "back" => (0.56f, 0.25f), _ => (0.56f, 0.5f) });
            Assert.IsTrue(m.Calibrated);
            Assert.IsFalse(m.Calibrating);
            Assert.AreEqual(0.12f, m.Center.x, 0.04f, "your own centre");

            // Standing your usual way is straight; leaning to your own reach is a full turn either way
            t = Feed(m, t, 1f, 60f, _ => (0.56f, 0.5f));
            Assert.AreEqual(0f, m.Tilt.x, 0.12f);
            t = Feed(m, t, 1f, 60f, _ => (0.74f, 0.5f));
            Assert.Greater(m.Tilt.x, 0.5f, "leaning right");
            t = Feed(m, t, 1f, 60f, _ => (0.34f, 0.5f));
            Assert.Less(m.Tilt.x, -0.5f, "leaning left");
            Feed(m, t, 1f, 60f, _ => (0.56f, 0.75f));
            Assert.Greater(m.Tilt.y, 0.5f, "leaning forward");
        }

        [Test]
        public void ABoardTurnedSidewaysStillKnowsRightFromForward()
        {
            // The board is on the floor turned a quarter: your right foot presses its front edge, your toes its left side
            var m = new BoardMotion();
            float t = Feed(m, 0, 1f, 0f, _ => (0.5f, 0.5f));
            t = Calibrate(m, t, k => k switch { "right" => (0.5f, 0.8f), "left" => (0.5f, 0.2f), "front" => (0.2f, 0.5f), "back" => (0.8f, 0.5f), _ => (0.5f, 0.5f) });
            Assert.IsTrue(m.Calibrated);
            t = Feed(m, t, 1f, 60f, _ => (0.5f, 0.75f));
            Assert.Greater(m.Tilt.x, 0.5f, "weight on your right foot is right (not forward)");
            Assert.AreEqual(0f, m.Tilt.y, 0.15f);
            Feed(m, t, 1f, 60f, _ => (0.25f, 0.5f));
            Assert.Greater(m.Tilt.y, 0.5f, "leaning forward is forward (not left)");

            // and it saves and loads
            var copy = new BoardMotion();
            Assert.IsTrue(copy.Import(m.Export()));
            Assert.IsTrue(copy.Calibrated);
            Assert.AreEqual(m.AxisX.y, copy.AxisX.y, 1e-4f);
        }

        [Test]
        public void SomeoneNewOnTheBoardIsNoticed()
        {
            var m = new BoardMotion();
            float t = Feed(m, 0, 1f, 0f, _ => (0.5f, 0.5f));
            t = Calibrate(m, t, k => k switch { "right" => (0.75f, 0.5f), "left" => (0.25f, 0.5f), "front" => (0.5f, 0.8f), "back" => (0.5f, 0.2f), _ => (0.5f, 0.5f) });
            Assert.IsTrue(m.Calibrated);
            Assert.IsFalse(m.NewRider);
            t = Feed(m, t, 1.5f, 0f, _ => (0.5f, 0.5f));      // they step off
            Feed(m, t, 3f, 30f, _ => (0.5f, 0.5f));            // a much lighter player steps on
            Assert.IsTrue(m.NewRider);
        }

        // ---------------------------------------------------------------- what the boss throws

        [Test]
        public void FireballsComeDownTheLadders()
        {
            var s = new TowerSim();
            Assert.IsTrue(s.Spawn(0f, TowerSim.Fireball));
            bool laddered = false;
            for (int i = 0; i < 600 && s.drums.Count > 0 && !laddered; i++)
            {
                s.Step(0.02f, new TowerInput());
                laddered = s.drums.Exists(d => d.ladder >= 0);
            }
            Assert.IsTrue(laddered, "a fireball always takes the next ladder down");
        }

        [Test]
        public void SpikyBallsRollFastAndNeverTakeALadder()
        {
            var s = new TowerSim();
            Assert.IsTrue(s.Spawn(0f, TowerSim.Spiky));
            var d = s.drums[0];
            Assert.Greater(Mathf.Abs(d.vx), TowerSim.DrumSpeed * 1.5f);
            for (int i = 0; i < 1500 && d.alive; i++)
            {
                s.Step(0.02f, new TowerInput());
                Assert.AreEqual(-1, d.ladder);
            }
        }

        [Test]
        public void BouncyBallsBounceOverYourHead()
        {
            var s = new TowerSim();
            Assert.IsTrue(s.Spawn(0f, TowerSim.Bouncer));
            var d = s.drums[0];
            float most = 0f; bool landed = false;
            for (int i = 0; i < 150 && d.alive; i++)
            {
                s.Step(0.02f, new TowerInput());
                if (d.girder < 0) continue;
                most = Mathf.Max(most, TowerSim.Lift(d));
                landed |= TowerSim.Lift(d) <= 0.001f;
            }
            Assert.Greater(most, TowerSim.ClimberH, "at the top of a bounce you can walk under it");
            Assert.IsTrue(landed, "and it comes back down to the girder (jump it then)");
        }
    }
}
