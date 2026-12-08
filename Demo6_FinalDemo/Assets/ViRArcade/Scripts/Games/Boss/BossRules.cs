using System;
using System.Collections.Generic;
using UnityEngine;

namespace ViR.Mini
{
    public enum BossElement { Fire, Water, Nature, Electric, Shadow, Cosmic }
    public enum MoveEffect { None, Burn, Stun, Heal, Shield, Boost, Drain }

    /// <summary>One of a boss's four moves (as the AI writes it, then made fair by <see cref="BossRules.Normalize"/>).</summary>
    [Serializable]
    public class BossMove
    {
        public string name;
        public string element;
        public int power;
        public int accuracy;
        public string effect;

        public BossElement Element => BossRules.ParseElement(element, BossElement.Fire);
        public MoveEffect Effect => BossRules.ParseEffect(effect);
        /// <summary>Heal / shield / boost: no damage, limited uses.</summary>
        public bool Support => Effect == MoveEffect.Heal || Effect == MoveEffect.Shield || Effect == MoveEffect.Boost;
    }

    /// <summary>A whole boss: what the AI made from the player's answers (sent to the other headset as JSON).</summary>
    [Serializable]
    public class BossSheet
    {
        public string name;
        public string title;
        public string element;
        public int hp, atk, def, spd;
        public string color;
        public string intro;
        public string look;
        public string power, weakness, personality;   // the player's answers, shown on the boss's name plate
        public BossMove[] moves;

        public BossElement Element => BossRules.ParseElement(element, BossElement.Fire);
        public int MaxHp => 120 + hp;
        public Color Tint => ColorUtility.TryParseHtmlString(color, out var c) ? c : BossRules.ElementColor(Element);
    }

    /// <summary>A boss mid-fight.</summary>
    public class Fighter
    {
        public BossSheet sheet;
        public int hp, burnTurns, boosts;
        public bool stunned, shielded;
        public int[] usesLeft = new int[4];

        public Fighter(BossSheet s)
        {
            sheet = s;
            hp = s.MaxHp;
            for (int i = 0; i < 4; i++) usesLeft[i] = s.moves[i].Support ? BossRules.SupportUses : 99;
        }

        public bool Down => hp <= 0;
    }

    /// <summary>Something that happened in a turn, for the arena to act out in order.</summary>
    public struct BattleBeat
    {
        public enum Kind { Attack, Miss, Stunned, Heal, Shield, Boost, Burned, Faint }
        public Kind kind;
        public int actor;        // 0 = A, 1 = B
        public int move;         // which move (-1: none)
        public int amount;       // damage or healing
        public float typeMult;   // 2 super effective, 0.5 resisted
        public bool applied;     // the move's burn / stun took hold
        public string line;      // what the announcer says
    }

    /// <summary>
    /// The battle rules: elements, a fair stat budget, the damage formula and a whole turn. Pure, integer math with its
    /// own little random generator so both headsets, given the same bosses, seed and picks, play out exactly the same fight.
    /// </summary>
    public static class BossRules
    {
        public const int SupportUses = 2;
        const int StatMin = 20, StatMax = 100, StatBudget = 260;

        // Each element is strong against two and weak against two (see the tests).
        static readonly BossElement[][] Strong =
        {
            new[] { BossElement.Nature, BossElement.Shadow },    // Fire
            new[] { BossElement.Fire, BossElement.Cosmic },      // Water
            new[] { BossElement.Water, BossElement.Electric },   // Nature
            new[] { BossElement.Water, BossElement.Shadow },     // Electric
            new[] { BossElement.Cosmic, BossElement.Nature },    // Shadow
            new[] { BossElement.Electric, BossElement.Fire },    // Cosmic
        };

        /// <summary>×2 super effective, ×0.5 resisted, ×1 otherwise.</summary>
        public static float TypeMultiplier(BossElement attack, BossElement defend)
        {
            if (Array.IndexOf(Strong[(int)attack], defend) >= 0) return 2f;
            if (Array.IndexOf(Strong[(int)defend], attack) >= 0) return 0.5f;
            return 1f;
        }

        public static Color ElementColor(BossElement e) => e switch
        {
            BossElement.Fire => new Color(1f, 0.42f, 0.12f),
            BossElement.Water => new Color(0.2f, 0.6f, 1f),
            BossElement.Nature => new Color(0.35f, 0.95f, 0.35f),
            BossElement.Electric => new Color(1f, 0.92f, 0.2f),
            BossElement.Shadow => new Color(0.62f, 0.25f, 1f),
            _ => new Color(1f, 0.4f, 0.85f),
        };

        public static string ElementIcon(BossElement e) => e switch
        {
            BossElement.Fire => "FIRE",
            BossElement.Water => "WATER",
            BossElement.Nature => "NATURE",
            BossElement.Electric => "ELECTRIC",
            BossElement.Shadow => "SHADOW",
            _ => "COSMIC",
        };

        public static BossElement ParseElement(string s, BossElement fallback)
        {
            if (string.IsNullOrEmpty(s)) return fallback;
            foreach (BossElement e in Enum.GetValues(typeof(BossElement)))
                if (string.Equals(s.Trim(), e.ToString(), StringComparison.OrdinalIgnoreCase)) return e;
            return GuessElement(s, fallback);
        }

        public static MoveEffect ParseEffect(string s)
        {
            if (string.IsNullOrEmpty(s)) return MoveEffect.None;
            foreach (MoveEffect e in Enum.GetValues(typeof(MoveEffect)))
                if (string.Equals(s.Trim(), e.ToString(), StringComparison.OrdinalIgnoreCase)) return e;
            return MoveEffect.None;
        }

        static readonly (string[] words, BossElement e)[] Keywords =
        {
            (new[] { "fire", "flame", "lava", "magma", "volcan", "burn", "ember", "sun", "dragon", "blaze", "inferno", "heat", "solar" }, BossElement.Fire),
            (new[] { "water", "ocean", "sea", "ice", "frost", "snow", "wave", "tide", "rain", "squid", "shark", "fish", "bubble", "aqua", "frozen", "glacier" }, BossElement.Water),
            (new[] { "plant", "tree", "forest", "vine", "leaf", "flower", "moss", "mushroom", "nature", "root", "jungle", "thorn", "bug", "insect", "beetle", "earth", "stone", "rock" }, BossElement.Nature),
            (new[] { "electric", "lightning", "thunder", "robot", "mech", "laser", "neon", "volt", "spark", "storm", "cyber", "machine", "circuit", "plasma" }, BossElement.Electric),
            (new[] { "shadow", "ghost", "dark", "night", "spirit", "void", "skull", "phantom", "curse", "nightmare", "bat", "smoke", "haunt", "spooky" }, BossElement.Shadow),
            (new[] { "star", "space", "cosmic", "galaxy", "moon", "planet", "crystal", "alien", "meteor", "comet", "nebula", "astral", "gravity", "time" }, BossElement.Cosmic),
        };

        /// <summary>The element a description sounds like (by key words), or the fallback.</summary>
        public static BossElement GuessElement(string text, BossElement fallback)
        {
            if (string.IsNullOrEmpty(text)) return fallback;
            string t = text.ToLowerInvariant();
            int best = 0;
            var found = fallback;
            foreach (var (words, e) in Keywords)
            {
                int n = 0;
                foreach (var w in words) if (t.Contains(w)) n++;
                if (n > best) { best = n; found = e; }
            }
            return found;
        }

        static string Clip(string s, int max, string fallback)
        {
            s = string.IsNullOrWhiteSpace(s) ? fallback : s.Trim().Replace("\n", " ").Replace("<", "").Replace(">", "");
            return s.Length > max ? s.Substring(0, max).TrimEnd() : s;
        }

        /// <summary>
        /// Makes any sheet (the AI's, or an old one) fair and safe to show: four moves, stats within the budget,
        /// strong moves less accurate, effect moves weaker, short names, no rich-text tags.
        /// </summary>
        public static BossSheet Normalize(BossSheet s, BossElement fallback = BossElement.Fire)
        {
            s ??= new BossSheet();
            var el = ParseElement(s.element, GuessElement(s.look + " " + s.name, fallback));
            s.element = el.ToString();
            s.name = Clip(s.name, 18, "Mystery Boss").ToUpperInvariant();
            s.title = Clip(s.title, 32, "The Unknown");
            s.intro = Clip(s.intro, 80, "Prepare to fall!");
            s.look = Clip(s.look, 200, s.name);
            s.power = Clip(s.power, 48, "");
            s.weakness = Clip(s.weakness, 48, "");
            s.personality = Clip(s.personality, 48, "");
            if (!ColorUtility.TryParseHtmlString(s.color ?? "", out _)) s.color = "#" + ColorUtility.ToHtmlStringRGB(ElementColor(el));

            // Stats: each 20..100, then scaled to share one budget (a tank hits softer; a glass cannon falls fast)
            int[] st = { s.hp, s.atk, s.def, s.spd };
            int sum = 0;
            for (int i = 0; i < 4; i++) { st[i] = Mathf.Clamp(st[i] <= 0 ? 60 : st[i], StatMin, StatMax); sum += st[i]; }
            // (Already fair, e.g. a sheet from the other headset: leave it exactly as it is, so both play the same fight)
            for (int pass = 0; pass < 8 && Mathf.Abs(sum - StatBudget) > 8; pass++)
            {
                int total = 0;
                for (int i = 0; i < 4; i++) { st[i] = Mathf.Clamp(Mathf.RoundToInt(st[i] * (float)StatBudget / Mathf.Max(1, sum)), StatMin, StatMax); total += st[i]; }
                if (total == sum) break;
                sum = total;
                if (Mathf.Abs(total - StatBudget) <= 2) break;
            }
            s.hp = st[0]; s.atk = st[1]; s.def = st[2]; s.spd = st[3];

            // Moves: exactly four, at least two that do damage
            var list = new List<BossMove>();
            if (s.moves != null) foreach (var m in s.moves) if (m != null && list.Count < 4) list.Add(m);
            while (list.Count < 4) list.Add(DefaultMove(el, list.Count));
            int support = 0;
            for (int i = 0; i < 4; i++)
            {
                var m = list[i];
                m.name = Clip(m.name, 18, DefaultMove(el, i).name);
                m.element = ParseElement(m.element, el).ToString();
                var fx = ParseEffect(m.effect);
                bool sup = fx == MoveEffect.Heal || fx == MoveEffect.Shield || fx == MoveEffect.Boost;
                if (sup && ++support > 2) { fx = MoveEffect.None; sup = false; }
                m.effect = fx.ToString();
                if (sup) { m.power = 0; m.accuracy = 100; continue; }
                int maxPower = fx == MoveEffect.None ? 100 : 65;
                m.power = Mathf.Clamp(m.power <= 0 ? 60 : m.power, 35, maxPower);
                int maxAcc = m.power >= 90 ? 75 : m.power >= 75 ? 85 : 100;
                m.accuracy = Mathf.Clamp(m.accuracy <= 0 ? 90 : m.accuracy, 60, maxAcc);
            }
            s.moves = list.ToArray();
            return s;
        }

        static readonly string[][] ElementMoveNames =
        {
            new[] { "Ember Lash", "Inferno Roar", "Scorch Mark", "Heat Shield" },
            new[] { "Tidal Slam", "Frost Spear", "Whirlpool", "Healing Rain" },
            new[] { "Vine Whip", "Boulder Crash", "Thorn Bind", "Bloom" },
            new[] { "Volt Strike", "Plasma Cannon", "Static Shock", "Overcharge" },
            new[] { "Shade Claw", "Void Burst", "Nightmare", "Fade Out" },
            new[] { "Star Shard", "Meteor Fall", "Gravity Well", "Supernova Glow" },
        };

        /// <summary>A filler move (slot 0..3): two attacks, an effect move and a support move.</summary>
        public static BossMove DefaultMove(BossElement el, int slot)
        {
            string name = ElementMoveNames[(int)el][slot % 4];
            MoveEffect fx = slot switch
            {
                2 => el == BossElement.Fire ? MoveEffect.Burn : el == BossElement.Electric || el == BossElement.Shadow ? MoveEffect.Stun : MoveEffect.Drain,
                3 => el == BossElement.Fire || el == BossElement.Shadow ? MoveEffect.Shield : el == BossElement.Electric || el == BossElement.Cosmic ? MoveEffect.Boost : MoveEffect.Heal,
                _ => MoveEffect.None,
            };
            return new BossMove { name = name, element = el.ToString(), power = slot == 0 ? 60 : slot == 1 ? 90 : 55, accuracy = slot == 1 ? 75 : 95, effect = fx.ToString() };
        }

        // ---------------------------------------------------------------- the fight

        /// <summary>Tiny deterministic random numbers (the same on every headset).</summary>
        public struct Dice
        {
            uint s;
            public Dice(int seed, int turn) { s = (uint)(seed * 747796405 + turn * 2891336453u + 12345) | 1u; Next(); Next(); }
            public uint Next() { s ^= s << 13; s ^= s >> 17; s ^= s << 5; return s; }
            /// <summary>0..n-1</summary>
            public int Range(int n) => (int)(Next() % (uint)Mathf.Max(1, n));
            public bool Chance(int percent) => Range(100) < percent;
        }

        /// <summary>Damage of a move (before the shield): power × attack ÷ defence × type × same-element bonus × 85–100 %.</summary>
        public static int Damage(Fighter user, Fighter target, BossMove m, ref Dice dice, out float typeMult)
        {
            typeMult = TypeMultiplier(m.Element, target.sheet.Element);
            int atk = user.sheet.atk * (10 + 4 * user.boosts) / 10;
            int def = Mathf.Max(10, target.sheet.def);
            int baseDmg = m.power * atk * 35 / (def * 100) + 3;
            int pct = 85 + dice.Range(16);
            int stab = m.Element == user.sheet.Element ? 120 : 100;
            int mult = typeMult > 1.5f ? 200 : typeMult < 0.75f ? 50 : 100;
            return Mathf.Max(1, baseDmg * pct * stab * mult / 1000000);
        }

        /// <summary>
        /// Plays one turn: <paramref name="pickA"/>/<paramref name="pickB"/> are the moves chosen (0..3). The faster boss
        /// goes first (a tie is a coin toss). Returns what happened, in order. Changes the fighters.
        /// </summary>
        public static List<BattleBeat> PlayTurn(Fighter a, Fighter b, int pickA, int pickB, int seed, int turn)
        {
            var beats = new List<BattleBeat>();
            var dice = new Dice(seed, turn);
            var f = new[] { a, b };
            int[] pick = { Mathf.Clamp(pickA, 0, 3), Mathf.Clamp(pickB, 0, 3) };
            // A move with no uses left falls back to the first attack
            for (int i = 0; i < 2; i++) if (f[i].usesLeft[pick[i]] <= 0) pick[i] = FirstAttack(f[i].sheet);
            int first = a.sheet.spd > b.sheet.spd ? 0 : b.sheet.spd > a.sheet.spd ? 1 : dice.Range(2);
            for (int k = 0; k < 2; k++)
            {
                int me = k == 0 ? first : 1 - first, them = 1 - me;
                var user = f[me]; var target = f[them];
                if (user.Down || target.Down) break;
                var m = user.sheet.moves[pick[me]];
                string who = user.sheet.name;
                if (user.stunned)
                {
                    user.stunned = false;
                    if (dice.Chance(50)) { beats.Add(new BattleBeat { kind = BattleBeat.Kind.Stunned, actor = me, move = pick[me], line = $"{who} is stunned and can't move!" }); continue; }
                }
                user.usesLeft[pick[me]]--;
                switch (m.Effect)
                {
                    case MoveEffect.Heal:
                    {
                        int amt = Mathf.Min(user.sheet.MaxHp * 3 / 10, user.sheet.MaxHp - user.hp);
                        user.hp += amt;
                        beats.Add(new BattleBeat { kind = BattleBeat.Kind.Heal, actor = me, move = pick[me], amount = amt, line = $"{who} used {m.name} and healed {amt}!" });
                        continue;
                    }
                    case MoveEffect.Shield:
                        user.shielded = true;
                        beats.Add(new BattleBeat { kind = BattleBeat.Kind.Shield, actor = me, move = pick[me], line = $"{who} used {m.name}! A shield goes up!" });
                        continue;
                    case MoveEffect.Boost:
                        user.boosts = Mathf.Min(2, user.boosts + 1);
                        beats.Add(new BattleBeat { kind = BattleBeat.Kind.Boost, actor = me, move = pick[me], line = $"{who} used {m.name}! Its attack rose!" });
                        continue;
                }
                if (!dice.Chance(m.accuracy))
                {
                    beats.Add(new BattleBeat { kind = BattleBeat.Kind.Miss, actor = me, move = pick[me], line = $"{who} used {m.name}… but it missed!" });
                    continue;
                }
                int dmg = Damage(user, target, m, ref dice, out float tm);
                if (target.shielded) { dmg = Mathf.Max(1, dmg * 4 / 10); target.shielded = false; }
                dmg = Mathf.Min(dmg, target.hp);
                target.hp -= dmg;
                bool applied = false;
                if (m.Effect == MoveEffect.Burn && target.burnTurns == 0) { target.burnTurns = 3; applied = true; }
                else if (m.Effect == MoveEffect.Stun && !target.Down) { target.stunned = true; applied = true; }
                else if (m.Effect == MoveEffect.Drain) { int heal = Mathf.Min(dmg / 2, user.sheet.MaxHp - user.hp); user.hp += heal; applied = heal > 0; }
                string line = $"{who} used {m.name}!";
                if (tm > 1.5f) line += " It's super effective!";
                else if (tm < 0.75f) line += " It's not very effective…";
                if (applied) line += m.Effect == MoveEffect.Burn ? $" {target.sheet.name} is burning!" : m.Effect == MoveEffect.Stun ? $" {target.sheet.name} is stunned!" : " It drained some health!";
                beats.Add(new BattleBeat { kind = BattleBeat.Kind.Attack, actor = me, move = pick[me], amount = dmg, typeMult = tm, applied = applied, line = line });
                if (target.Down) beats.Add(new BattleBeat { kind = BattleBeat.Kind.Faint, actor = them, move = -1, line = $"{target.sheet.name} is defeated!" });
            }
            // Shields last one turn; burns tick at the end
            for (int i = 0; i < 2; i++)
            {
                var x = f[i];
                if (!beats.Exists(bt => bt.actor == i && bt.kind == BattleBeat.Kind.Shield)) x.shielded = false;
                if (x.burnTurns > 0 && !x.Down && !f[1 - i].Down)
                {
                    x.burnTurns--;
                    int burn = Mathf.Min(x.hp, Mathf.Max(1, x.sheet.MaxHp / 16));
                    x.hp -= burn;
                    beats.Add(new BattleBeat { kind = BattleBeat.Kind.Burned, actor = i, move = -1, amount = burn, line = $"{x.sheet.name} is hurt by its burn!" });
                    if (x.Down) beats.Add(new BattleBeat { kind = BattleBeat.Kind.Faint, actor = i, move = -1, line = $"{x.sheet.name} is defeated!" });
                }
            }
            return beats;
        }

        public static int FirstAttack(BossSheet s)
        {
            for (int i = 0; i < 4; i++) if (!s.moves[i].Support) return i;
            return 0;
        }

        /// <summary>The computer's pick: usually its best hit, heals when low, sometimes something else.</summary>
        public static int CpuPick(Fighter me, Fighter foe, int seed, int turn)
        {
            var dice = new Dice(seed + 977, turn);
            int best = FirstAttack(me.sheet);
            float bestScore = -1f;
            for (int i = 0; i < 4; i++)
            {
                if (me.usesLeft[i] <= 0) continue;
                var m = me.sheet.moves[i];
                float score;
                switch (m.Effect)
                {
                    case MoveEffect.Heal: score = me.hp < me.sheet.MaxHp * 0.4f ? 200f : 0f; break;
                    case MoveEffect.Shield: score = me.hp < me.sheet.MaxHp * 0.6f && !me.shielded ? 60f : 5f; break;
                    case MoveEffect.Boost: score = me.boosts < 2 && turn < 3 ? 70f : 5f; break;
                    default:
                        score = m.power * m.accuracy / 100f * TypeMultiplier(m.Element, foe.sheet.Element) * (m.Element == me.sheet.Element ? 1.2f : 1f);
                        if (m.Effect == MoveEffect.Burn && foe.burnTurns > 0) score *= 0.7f;
                        break;
                }
                score *= 0.8f + dice.Range(40) / 100f;
                if (score > bestScore) { bestScore = score; best = i; }
            }
            return best;
        }
    }
}
