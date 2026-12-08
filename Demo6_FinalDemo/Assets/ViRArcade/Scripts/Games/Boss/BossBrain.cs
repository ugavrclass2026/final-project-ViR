using System;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;

namespace ViR.Mini
{
    /// <summary>
    /// The AI half of BOSS FORGE: the questions, VelChat prompts for four answer ideas per question and for the
    /// finished boss (name, element, stats, moves), plus offline answers and an offline boss maker so the game
    /// still works with no network.
    /// </summary>
    public static class BossBrain
    {
        public static readonly string[] Questions =
        {
            "What kind of creature is your boss?",
            "What does it look like?",
            "What's its special power?",
            "What's its secret weakness?",
            "What's its personality?",
        };

        public static readonly string[] Short = { "CREATURE", "LOOK", "POWER", "WEAKNESS", "PERSONALITY" };

        static readonly string[][] Offline =
        {
            new[] { "A giant lava salamander", "A robot shark on legs", "A crystal moth queen", "A haunted suit of armor", "A thundercloud with teeth",
                    "A moss-covered stone golem", "A cosmic jellyfish", "A three-headed neon cobra", "A volcano turtle", "A frost owl knight",
                    "A mushroom wizard", "A cyber gorilla", "A shadow wolf made of smoke", "A starfish emperor", "A clockwork dragon", "A swamp hydra" },
            new[] { "Glowing cracks of magma all over", "Chrome armor with pink neon stripes", "Covered in sparkling purple crystals", "Huge bat wings and glowing eyes",
                    "Made of swirling galaxy clouds", "Vines, leaves and blooming flowers", "Ice spikes and a frozen crown", "Golden plates and a giant crystal heart",
                    "Smoky black body with a skull mask", "Lightning bolts crackling off its horns", "Bubblegum-pink slime with a tiny hat", "Patched together from old arcade parts",
                    "Feathers made of fire", "A massive glowing third eye", "Barnacles, coral and seaweed hair", "Armored like a medieval tank" },
            new[] { "Breathes rainbow plasma", "Summons meteors from the sky", "Turns invisible at will", "Freezes time for a second", "Controls lightning storms",
                    "Grows giant thorny vines", "Splits into three copies", "Swallows attacks and fires them back", "Screams so loud it shakes the ground",
                    "Heals by eating sunlight", "Opens portals to the void", "Shoots laser beams from its eyes", "Rolls into a spiked ball", "Floods the arena with a tidal wave",
                    "Hypnotizes with its glowing pattern", "Explodes into fireworks and reforms" },
            new[] { "Terrified of rubber ducks", "Its tail is made of glass", "Falls asleep when it hears music", "Can't see the color blue", "Gets dizzy spinning",
                    "Ticklish armpits", "Loses power in the rain", "Has a tiny off switch on its back", "Allergic to glitter", "Very slow to turn around",
                    "Sneezes when it's nervous", "Its crystal heart is exposed", "Can't resist chasing laser pointers", "Gets hiccups after big attacks",
                    "Weak to bad jokes", "Has a loose bolt in its knee" },
            new[] { "Dramatic and loves to monologue", "Grumpy, wants a nap", "Hyper and giggles constantly", "A polite gentleman villain", "Thinks it's a pop star",
                    "Sneaky and loves pranks", "Brave, honorable warrior", "Overconfident show-off", "Shy until it gets angry", "Chaotic and unpredictable",
                    "Talks like an old pirate", "Wise and mysterious", "Always hungry for snacks", "A sore loser", "Super competitive gamer", "Thinks everyone is its friend" },
        };

        [Serializable] class OptionList { public string[] options; }

        // ---- fresh ideas every time: remember what was shown lately (saved between games) and never offer it again soon,
        // and give the AI a different random theme to riff on each time
        const string RecentKey = "ViR.Boss.RecentIdeas";
        const int RecentMax = 48;
        static System.Collections.Generic.List<string> recent;

        static System.Collections.Generic.List<string> Recent
        {
            get
            {
                if (recent != null) return recent;
                recent = new System.Collections.Generic.List<string>();
                foreach (var x in PlayerPrefs.GetString(RecentKey, "").Split('|')) if (!string.IsNullOrWhiteSpace(x)) recent.Add(x);
                return recent;
            }
        }

        /// <summary>These ideas were just offered: keep them out of the next few rounds of ideas.</summary>
        public static void Remember(string[] shown)
        {
            if (shown == null) return;
            foreach (var o in shown)
                if (!string.IsNullOrWhiteSpace(o) && !Recent.Contains(o)) Recent.Add(o.Replace("|", " "));
            while (Recent.Count > RecentMax) Recent.RemoveAt(0);
            PlayerPrefs.SetString(RecentKey, string.Join("|", Recent));
        }

        /// <summary>What to avoid: the caller's list plus everything offered lately.</summary>
        static string[] AvoidAll(string[] avoid)
        {
            var all = new System.Collections.Generic.List<string>(Recent);
            if (avoid != null) foreach (var a in avoid) if (!string.IsNullOrEmpty(a) && !all.Contains(a)) all.Add(a);
            return all.ToArray();
        }

        static readonly string[] Themes =
        {
            "deep sea", "outer space", "candy land", "haunted castle", "jungle", "volcano", "arctic tundra", "robot factory", "medieval knights",
            "desert ruins", "neon city", "storm clouds", "crystal caves", "pirate ships", "ancient temples", "dinosaurs", "insects", "mushroom forest",
            "music and sound", "kitchen and food", "sports", "dreams and nightmares", "weather", "toys", "circus", "time travel", "magnets",
            "origami", "lava lamps", "glitches and pixels", "garden", "carnival games", "mirrors", "clockwork", "slime", "moon and stars",
        };

        /// <summary>Four answers to question <paramref name="q"/> from the offline lists (no repeats of <paramref name="avoid"/>).</summary>
        public static string[] OfflineOptions(int q, System.Random rng, string[] avoid = null)
        {
            var pool = Offline[Mathf.Clamp(q, 0, Offline.Length - 1)];
            avoid = AvoidAll(avoid);
            var picks = new string[4];
            int n = 0, guard = 0;
            while (n < 4 && guard++ < 200)
            {
                var o = pool[rng.Next(pool.Length)];
                if (Array.IndexOf(picks, o) >= 0 || (avoid != null && guard < 100 && Array.IndexOf(avoid, o) >= 0)) continue;
                picks[n++] = o;
            }
            return picks;
        }

        static string SoFar(string[] answers)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < answers.Length; i++)
                if (!string.IsNullOrEmpty(answers[i])) sb.Append(Short[i].ToLowerInvariant()).Append(": ").Append(answers[i]).Append("; ");
            return sb.ToString();
        }

        /// <summary>Four AI answer ideas for question <paramref name="q"/>, fitting the answers so far. Throws if VelChat fails.</summary>
        public static async Task<string[]> AskOptions(int q, string[] answers, string[] avoid)
        {
            avoid = AvoidAll(avoid);
            if (avoid.Length > 24) { var last = new string[24]; Array.Copy(avoid, avoid.Length - 24, last, 0, 24); avoid = last; }
            var rng = new System.Random();
            string theme = Themes[rng.Next(Themes.Length)], theme2 = Themes[rng.Next(Themes.Length)];
            string prompt =
                "You are the game master of a VR arcade game where players design an original boss monster to battle a friend. " +
                (SoFar(answers).Length > 0 ? "The boss so far: " + SoFar(answers) : "Nothing is decided yet. ") +
                $"The player is now asked: \"{Questions[q]}\" " +
                "Give four very different, vivid, funny or cool answers that fit the boss so far, each 2 to 7 words. " +
                $"Be surprising and fresh: for inspiration this time, think about {theme} and {theme2} (idea batch {rng.Next(10000)}). " +
                (avoid != null && avoid.Length > 0 ? "Don't repeat these: " + string.Join(", ", avoid) + ". " : "") +
                "Only original ideas: no characters, creatures or names from existing games, movies or shows. " +
                "Reply with ONLY this JSON and nothing else: {\"options\":[\"...\",\"...\",\"...\",\"...\"]}";
            var reply = await VelChat.Ask(prompt, 15f);
            var list = VelChat.ParseAnswer<OptionList>(reply);
            if (list?.options == null) throw new Exception("no options in the answer");
            var clean = new string[4];
            int n = 0;
            foreach (var o in list.options)
            {
                if (string.IsNullOrWhiteSpace(o) || n >= 4) continue;
                var t = o.Trim().Trim('"', '.', '*').Replace("<", "").Replace(">", "");
                if (t.Length > 48) t = t.Substring(0, 48).TrimEnd() + "…";
                clean[n++] = t;
            }
            if (n < 4) throw new Exception("fewer than four options");
            return clean;
        }

        /// <summary>What the 3D model is asked to look like (creature + looks).</summary>
        public static string ModelDescription(string[] answers) =>
            $"{answers[0]}, {answers[1]}, a full-body boss monster creature standing, colorful video game character figure";

        /// <summary>The finished boss from the five answers, written by the AI. Throws if VelChat fails.</summary>
        public static async Task<BossSheet> AskSheet(string[] answers)
        {
            string prompt =
                "Design an original boss monster for a turn-based battle game from a player's choices: " + SoFar(answers) +
                "Its weakness should show up as its lowest stat; its power should be its strongest move. " +
                "Reply with ONLY this JSON and nothing else:\n" +
                "{\"name\":\"1-2 word original name\",\"title\":\"short epic title\"," +
                "\"element\":\"one of Fire, Water, Nature, Electric, Shadow, Cosmic\"," +
                "\"hp\":20-100,\"atk\":20-100,\"def\":20-100,\"spd\":20-100,\"color\":\"#RRGGBB main color\"," +
                "\"intro\":\"battle cry in its personality, under 12 words\"," +
                "\"moves\":[{\"name\":\"move name\",\"element\":\"Fire/Water/Nature/Electric/Shadow/Cosmic\",\"power\":35-100,\"accuracy\":60-100," +
                "\"effect\":\"none, burn, stun, heal, shield, boost or drain\"}, …exactly 4 moves, at least 2 that do damage]}";
            var reply = await VelChat.Ask(prompt, 20f);
            var sheet = VelChat.ParseAnswer<BossSheet>(reply);
            if (sheet == null || string.IsNullOrEmpty(sheet.name)) throw new Exception("no boss in the answer");
            sheet.look = $"{answers[0]}, {answers[1]}";
            Keep(sheet, answers);
            return BossRules.Normalize(sheet, BossRules.GuessElement(string.Join(" ", answers), BossElement.Fire));
        }

        static readonly string[] SyllA = { "Gor", "Zy", "Vex", "Mal", "Kra", "Lum", "Thra", "Nox", "Bel", "Quo", "Sha", "Dra", "Pyx", "Ul", "Fen", "Zor" };
        static readonly string[] SyllB = { "gax", "thor", "vyrn", "mora", "zul", "kesh", "lith", "nok", "drax", "phyr", "rok", "sila", "tusk", "vane", "quar", "mox" };
        static readonly string[] Titles = { "the Unstoppable", "Lord of Chaos", "the Cursed", "Bringer of Doom", "the Magnificent", "Eater of Worlds", "the Neon Terror", "Arcade Champion" };

        /// <summary>A boss made without the AI, from the answers (same answers → same boss).</summary>
        public static BossSheet OfflineSheet(string[] answers)
        {
            string all = string.Join(" ", answers);
            int h = 17;
            foreach (char c in all) h = h * 31 + c;
            var rng = new System.Random(h);
            var el = BossRules.GuessElement(all, (BossElement)rng.Next(6));
            var s = new BossSheet
            {
                name = SyllA[rng.Next(SyllA.Length)] + SyllB[rng.Next(SyllB.Length)],
                title = Titles[rng.Next(Titles.Length)],
                element = el.ToString(),
                hp = 40 + rng.Next(50), atk = 40 + rng.Next(50), def = 40 + rng.Next(50), spd = 40 + rng.Next(50),
                intro = Intros[rng.Next(Intros.Length)],
                look = $"{answers[0]}, {answers[1]}",
                moves = new BossMove[4],
            };
            // The weakness is the lowest stat, more or less
            string w = (answers[3] ?? "").ToLowerInvariant();
            if (w.Contains("slow") || w.Contains("sleep") || w.Contains("dizzy")) s.spd = 20;
            else if (w.Contains("glass") || w.Contains("exposed") || w.Contains("loose") || w.Contains("tickl")) s.def = 20;
            else s.hp = Mathf.Min(s.hp, 35);
            for (int i = 0; i < 4; i++) s.moves[i] = BossRules.DefaultMove(i == 1 ? BossRules.GuessElement(answers[2], el) : el, i);
            // The special power names its big move ("Breathes rainbow plasma" → "Rainbow Plasma")
            if (!string.IsNullOrEmpty(answers[2])) s.moves[1].name = PowerMoveName(answers[2], BossRules.ParseElement(s.moves[1].element, el));
            Keep(s, answers);
            return BossRules.Normalize(s, el);
        }

        /// <summary>The power, weakness and personality the player picked go on the sheet (and its name plate).</summary>
        static void Keep(BossSheet s, string[] answers)
        {
            s.power = answers.Length > 2 ? answers[2] : "";
            s.weakness = answers.Length > 3 ? answers[3] : "";
            s.personality = answers.Length > 4 ? answers[4] : "";
        }

        static readonly string[] Intros = { "You dare challenge me?", "This arena is MINE!", "Prepare to be forged into dust!", "I've waited ages for this!", "Your boss looks… snackable.", "Feel my power!" };

        static readonly string[] StopWords = { "from", "its", "the", "a", "an", "at", "of", "for", "into", "to", "with", "and", "by", "on", "in", "it", "will" };
        static readonly string[] ElementWord = { "Blaze", "Surge", "Crush", "Bolt", "Strike", "Nova" };

        /// <summary>A move name from a power: the words after its verb, up to the first little word (+ an element word if that's just one).</summary>
        public static string PowerMoveName(string power, BossElement el)
        {
            var words = power.Trim().Split(' ');
            var picked = new System.Collections.Generic.List<string>();
            for (int i = 1; i < words.Length && picked.Count < 2; i++)
            {
                string w = words[i].Trim(',', '.', '!');
                if (Array.IndexOf(StopWords, w.ToLowerInvariant()) >= 0) { if (picked.Count > 0) break; continue; }
                picked.Add(Cap(w));
            }
            if (picked.Count == 0) picked.Add(Cap(words[0].TrimEnd('s')));
            if (picked.Count == 1) picked.Add(ElementWord[(int)el]);
            return string.Join(" ", picked);
        }

        static string Cap(string w) => string.IsNullOrEmpty(w) ? w : char.ToUpperInvariant(w[0]) + w.Substring(1).Trim(',', '.', '!');

        /// <summary>The computer's five answers (one random pick per question).</summary>
        public static string[] RandomAnswers(System.Random rng)
        {
            var a = new string[Questions.Length];
            for (int i = 0; i < a.Length; i++) a[i] = Offline[i][rng.Next(Offline[i].Length)];
            return a;
        }
    }
}
