using System;
using NUnit.Framework;
using ViR.Mini;

namespace ViR.Tests
{
    public class BossTests
    {
        static BossSheet Sheet(string name, BossElement el, int hp = 60, int atk = 60, int def = 60, int spd = 60) =>
            BossRules.Normalize(new BossSheet { name = name, element = el.ToString(), hp = hp, atk = atk, def = def, spd = spd });

        [Test]
        public void EveryElementIsStrongAgainstTwoAndWeakAgainstTwo()
        {
            foreach (BossElement a in Enum.GetValues(typeof(BossElement)))
            {
                int strong = 0, weak = 0;
                foreach (BossElement d in Enum.GetValues(typeof(BossElement)))
                {
                    float m = BossRules.TypeMultiplier(a, d);
                    if (m > 1.5f) { strong++; Assert.AreEqual(0.5f, BossRules.TypeMultiplier(d, a), $"{a}>{d} must be one-way"); }
                    if (m < 0.75f) weak++;
                }
                Assert.AreEqual(2, strong, a + " strong");
                Assert.AreEqual(2, weak, a + " weak");
            }
            Assert.AreEqual(2f, BossRules.TypeMultiplier(BossElement.Water, BossElement.Fire));
        }

        [Test]
        public void NormalizeMakesAnySheetFair()
        {
            var wild = new BossSheet
            {
                name = "<b>A Really Long Boss Name That Goes On</b>", element = "lava", hp = 999, atk = 999, def = -5, spd = 0,
                moves = new[]
                {
                    new BossMove { name = "Nuke", power = 500, accuracy = 100, effect = "none" },
                    new BossMove { name = "Heal1", effect = "heal" }, new BossMove { name = "Heal2", effect = "heal" },
                    new BossMove { name = "Heal3", effect = "heal" }, new BossMove { name = "Extra" },
                },
            };
            var s = BossRules.Normalize(wild);
            Assert.AreEqual("Fire", s.element, "lava sounds like fire");
            Assert.LessOrEqual(s.name.Length, 18);
            Assert.IsFalse(s.name.Contains("<"));
            foreach (int v in new[] { s.hp, s.atk, s.def, s.spd }) Assert.That(v, Is.InRange(20, 100));
            Assert.That(s.hp + s.atk + s.def + s.spd, Is.InRange(250, 270));
            Assert.AreEqual(4, s.moves.Length);
            Assert.AreEqual(100, s.moves[0].power);
            Assert.LessOrEqual(s.moves[0].accuracy, 75, "the strongest hits are less accurate");
            int support = 0;
            foreach (var m in s.moves) if (m.Support) support++;
            Assert.LessOrEqual(support, 2, "at least two moves do damage");
        }

        [Test]
        public void NormalizingTwiceChangesNothing()
        {
            // The other headset normalizes the sheet it receives again: it must stay identical (or fights desync)
            var rng = new Random(11);
            for (int i = 0; i < 300; i++)
            {
                var s = new BossSheet
                {
                    name = "B" + i, element = ((BossElement)rng.Next(6)).ToString(),
                    hp = rng.Next(-20, 160), atk = rng.Next(0, 200), def = rng.Next(1, 120), spd = rng.Next(0, 101),
                    moves = new[]
                    {
                        new BossMove { name = "a", power = rng.Next(0, 150), accuracy = rng.Next(0, 120), effect = "burn" },
                        new BossMove { name = "b", power = rng.Next(0, 150), accuracy = rng.Next(0, 120), effect = rng.Next(2) == 0 ? "heal" : "none" },
                        new BossMove { name = "c", power = rng.Next(0, 150), accuracy = rng.Next(0, 120), effect = "shield" },
                        new BossMove { name = "d", power = rng.Next(0, 150), accuracy = rng.Next(0, 120), effect = "boost" },
                    },
                };
                string once = UnityEngine.JsonUtility.ToJson(BossRules.Normalize(s));
                string twice = UnityEngine.JsonUtility.ToJson(BossRules.Normalize(UnityEngine.JsonUtility.FromJson<BossSheet>(once)));
                Assert.AreEqual(once, twice);
            }
        }

        [Test]
        public void EmptySheetGetsFourMovesAndAName()
        {
            var s = BossRules.Normalize(null, BossElement.Shadow);
            Assert.AreEqual(4, s.moves.Length);
            Assert.IsFalse(string.IsNullOrEmpty(s.name));
            Assert.AreEqual("Shadow", s.element);
        }

        [Test]
        public void SuperEffectiveHitsHarder()
        {
            var a = new Fighter(Sheet("A", BossElement.Water));
            var fire = new Fighter(Sheet("F", BossElement.Fire));
            var nature = new Fighter(Sheet("N", BossElement.Nature));
            var move = new BossMove { name = "Splash", element = "Water", power = 70, accuracy = 100, effect = "None" };
            var d1 = new BossRules.Dice(1, 1);
            var d2 = new BossRules.Dice(1, 1);
            int vsFire = BossRules.Damage(a, fire, move, ref d1, out float m1);
            int vsNature = BossRules.Damage(a, nature, move, ref d2, out float m2);
            Assert.AreEqual(2f, m1);
            Assert.AreEqual(0.5f, m2);
            Assert.Greater(vsFire, vsNature * 3);
        }

        [Test]
        public void SameSeedAndPicksPlayTheSameFight()
        {
            for (int seed = 1; seed < 30; seed++)
            {
                var a1 = new Fighter(Sheet("A", BossElement.Fire, spd: 70)); var b1 = new Fighter(Sheet("B", BossElement.Nature, spd: 50));
                var a2 = new Fighter(Sheet("A", BossElement.Fire, spd: 70)); var b2 = new Fighter(Sheet("B", BossElement.Nature, spd: 50));
                for (int turn = 1; turn <= 30 && !a1.Down && !b1.Down; turn++)
                {
                    int pa = turn % 4, pb = (turn * 3) % 4;
                    var x = BossRules.PlayTurn(a1, b1, pa, pb, seed, turn);
                    var y = BossRules.PlayTurn(a2, b2, pa, pb, seed, turn);
                    Assert.AreEqual(x.Count, y.Count);
                    for (int i = 0; i < x.Count; i++) Assert.AreEqual(x[i].line, y[i].line);
                    Assert.AreEqual(a1.hp, a2.hp);
                    Assert.AreEqual(b1.hp, b2.hp);
                }
            }
        }

        [Test]
        public void FasterBossStrikesFirst()
        {
            var fast = new Fighter(Sheet("FAST", BossElement.Electric, spd: 100, hp: 20));
            var slow = new Fighter(Sheet("SLOW", BossElement.Cosmic, spd: 20, hp: 100));
            var beats = BossRules.PlayTurn(slow, fast, 0, 0, 5, 1);
            Assert.AreEqual(1, beats[0].actor, "B (fast) goes first");
        }

        [Test]
        public void FightsEndInAReasonableNumberOfTurns()
        {
            int total = 0, fights = 0;
            var els = (BossElement[])Enum.GetValues(typeof(BossElement));
            for (int seed = 1; seed <= 60; seed++)
            {
                var a = new Fighter(Sheet("A", els[seed % 6]));
                var b = new Fighter(Sheet("B", els[(seed / 6) % 6]));
                int turn = 1;
                for (; turn <= 60 && !a.Down && !b.Down; turn++)
                    BossRules.PlayTurn(a, b, BossRules.CpuPick(a, b, seed, turn), BossRules.CpuPick(b, a, seed + 1, turn), seed, turn);
                Assert.IsTrue(a.Down || b.Down, $"fight {seed} never ended");
                total += turn;
                fights++;
            }
            float avg = total / (float)fights;
            Assert.That(avg, Is.InRange(3f, 12f), "average turns " + avg);
        }

        [Test]
        public void SupportMovesRunOutAndHealIsCapped()
        {
            var s = Sheet("H", BossElement.Water);
            s.moves[3] = new BossMove { name = "Heal", element = "Water", effect = "Heal" };
            var a = new Fighter(s);
            var b = new Fighter(Sheet("B", BossElement.Fire));
            a.hp = a.sheet.MaxHp - 5;
            var beats = BossRules.PlayTurn(a, b, 3, 0, 9, 1);
            var heal = beats.Find(x => x.kind == BattleBeat.Kind.Heal);
            Assert.LessOrEqual(heal.amount, 5);
            BossRules.PlayTurn(a, b, 3, 0, 9, 2);
            Assert.AreEqual(0, a.usesLeft[3]);
            var third = BossRules.PlayTurn(a, b, 3, 0, 9, 3);
            Assert.IsFalse(third.Exists(x => x.kind == BattleBeat.Kind.Heal && x.actor == 0), "no heals left: it attacks instead");
        }

        [Test]
        public void GuessesElementsFromWords()
        {
            Assert.AreEqual(BossElement.Electric, BossRules.GuessElement("A robot shark with lightning horns", BossElement.Fire));
            Assert.AreEqual(BossElement.Shadow, BossRules.GuessElement("Smoky ghost with a skull mask", BossElement.Fire));
            Assert.AreEqual(BossElement.Cosmic, BossRules.GuessElement("made of swirling galaxy clouds and stars", BossElement.Fire));
        }

        [Test]
        public void OfflineBossesAreValid()
        {
            var rng = new Random(4);
            for (int i = 0; i < 25; i++)
            {
                var s = BossBrain.OfflineSheet(BossBrain.RandomAnswers(rng));
                Assert.AreEqual(4, s.moves.Length);
                Assert.IsFalse(string.IsNullOrEmpty(s.name));
                Assert.Greater(s.MaxHp, 120);
                var o = BossBrain.OfflineOptions(i % 5, rng);
                Assert.AreEqual(4, o.Length);
                Assert.AreEqual(4, new System.Collections.Generic.HashSet<string>(o).Count, "four different ideas");
            }
        }

        [Test]
        public void PowersNameTheBigMove()
        {
            Assert.AreEqual("Rainbow Plasma", BossBrain.PowerMoveName("Breathes rainbow plasma", BossElement.Fire));
            Assert.AreEqual("Laser Beams", BossBrain.PowerMoveName("Shoots laser beams from its eyes", BossElement.Electric));
            Assert.AreEqual("Meteors Nova", BossBrain.PowerMoveName("Summons meteors from the sky", BossElement.Cosmic));
            Assert.AreEqual("Three Copies", BossBrain.PowerMoveName("Splits into three copies", BossElement.Shadow));
            Assert.AreEqual("Turn Strike", BossBrain.PowerMoveName("Turns into", BossElement.Shadow));
        }

        [Test]
        public void AnswersInAiRepliesAreFound()
        {
            Assert.AreEqual("{\"a\":1}", VelChat.ExtractJson("Sure! ```json\n{\"a\":1}\n``` Enjoy"));
            Assert.IsNull(VelChat.ExtractJson("no json here"));
        }
    }
}
