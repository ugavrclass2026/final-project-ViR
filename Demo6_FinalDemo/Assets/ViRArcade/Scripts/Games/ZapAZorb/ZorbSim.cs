using System;
using UnityEngine;

namespace ViR.Zorb
{
    public enum CreatureKind { Zorb = 0, Zip = 1, Bubble = 2, Golden = 3, Bomb = 4 }
    public enum CreatureState { Hidden, Rising, Up, Sinking, Squashed }

    public enum ZorbEventType { Spawn, Hit, BubblePop, Escape, BombHit, ComboBreak, TimeBonus, RoundOver }

    public struct ZorbEvent
    {
        public ZorbEventType type;
        public int portal;
        public CreatureKind kind;
        public int points;       // signed
        public int multiplier;
        public float strength;   // 0..1 how hard the swing was
    }

    [Serializable]
    public class ZorbSpec
    {
        public float roundSeconds = 60f;
        public float ringRadius = 0.24f;      // six portals around the centre one (m)
        public float portalRadius = 0.065f;
        public float headRadius = 0.045f;     // mallet head
        public float creatureHeight = 0.11f;  // top of a fully risen creature above the deck
        public float minHitSpeed = 1.0f;      // m/s downward: a real swing, not a rest
        public float comboWindow = 1.5f;
        public float riseTime = 0.15f, sinkTime = 0.2f, squashTime = 0.35f;
        public float goldenBonusSeconds = 3f;
    }

    /// <summary>
    /// ZAP-A-ZORB rules, no GameObjects (unit-tested): seven warp portals, creatures that rise, wiggle
    /// and duck back down faster as the round goes on, swept mallet-head hit detection that only counts
    /// a downward swing, combo multiplier, bombs, bonus time. Table space: x right, y up from the deck,
    /// z away from the player; the centre portal is at the origin.
    /// </summary>
    public class ZorbSim
    {
        public class Creature
        {
            public CreatureKind kind;
            public CreatureState state = CreatureState.Hidden;
            public float t;            // time in state
            public float upTime;       // how long it stays up
            public int hitsLeft;
            public float invulnerable; // after a bubble pops
            public bool wasHit;
        }

        public static readonly int[] BasePoints = { 100, 200, 300, 500, -300 };

        public readonly ZorbSpec spec;
        public readonly Vector2[] portals = new Vector2[7];
        public readonly Creature[] creatures = new Creature[7];

        public bool Running { get; private set; }
        public float Elapsed { get; private set; }
        public float TimeLeft { get; private set; }
        public int Score { get; private set; }
        public int Streak { get; private set; }
        public int BestStreak { get; private set; }
        public int Hits { get; private set; }
        public int Escapes { get; private set; }
        public int BombHits { get; private set; }
        public int Multiplier => Mathf.Clamp(1 + Streak / 3, 1, 5);
        public float Accuracy => Hits + Escapes + BombHits == 0 ? 1f : Hits / (float)(Hits + Escapes + BombHits);
        /// <summary>0..1 how far through the round (drives the speed-up).</summary>
        public float Progress => Mathf.Clamp01(Elapsed / spec.roundSeconds);

        public event Action<ZorbEvent> Event;

        System.Random rng;
        float nextSpawn, lastHitTime = -100f;
        int lastPortal = -1;

        public ZorbSim(ZorbSpec spec, int seed = 0)
        {
            this.spec = spec;
            portals[0] = Vector2.zero;
            for (int i = 0; i < 6; i++)
            {
                float a = (90f + i * 60f) * Mathf.Deg2Rad;
                portals[i + 1] = new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * spec.ringRadius;
            }
            for (int i = 0; i < 7; i++) creatures[i] = new Creature();
            rng = new System.Random(seed == 0 ? Environment.TickCount : seed);
            TimeLeft = spec.roundSeconds;
        }

        public void StartRound()
        {
            Running = true;
            Elapsed = 0;
            TimeLeft = spec.roundSeconds;
            Score = Streak = BestStreak = Hits = Escapes = BombHits = 0;
            lastHitTime = -100f;
            nextSpawn = 0.6f;
            foreach (var c in creatures) { c.state = CreatureState.Hidden; c.t = 0; }
        }

        // ---------------------------------------------------------------- time

        public void Step(float dt)
        {
            if (!Running) return;
            Elapsed += dt;
            TimeLeft -= dt;
            if (Streak > 0 && Elapsed - lastHitTime > spec.comboWindow) BreakCombo();

            for (int i = 0; i < 7; i++)
            {
                var c = creatures[i];
                if (c.state == CreatureState.Hidden) continue;
                c.t += dt;
                c.invulnerable -= dt;
                switch (c.state)
                {
                    case CreatureState.Rising when c.t >= spec.riseTime: Set(c, CreatureState.Up); break;
                    case CreatureState.Up when c.t >= c.upTime:
                        Set(c, CreatureState.Sinking);
                        if (c.kind != CreatureKind.Bomb && !c.wasHit)
                        {
                            Escapes++;
                            Raise(ZorbEventType.Escape, i, c.kind, 0);
                            BreakCombo();
                        }
                        break;
                    case CreatureState.Sinking when c.t >= spec.sinkTime: Set(c, CreatureState.Hidden); break;
                    case CreatureState.Squashed when c.t >= spec.squashTime: Set(c, CreatureState.Hidden); break;
                }
            }

            if (TimeLeft <= 0f)
            {
                TimeLeft = 0f;
                Running = false;
                foreach (var c in creatures) if (c.state != CreatureState.Hidden && c.state != CreatureState.Squashed) Set(c, CreatureState.Sinking);
                Raise(ZorbEventType.RoundOver, -1, CreatureKind.Zorb, Score);
                return;
            }

            nextSpawn -= dt;
            if (nextSpawn <= 0f)
            {
                float p = Progress;
                nextSpawn = Mathf.Lerp(0.9f, 0.35f, p) * (0.8f + 0.4f * (float)rng.NextDouble());
                int maxUp = p < 0.4f ? 1 : p < 0.75f ? 2 : 3;
                if (ActiveCount() < maxUp) SpawnRandom();
            }
        }

        public int ActiveCount()
        {
            int n = 0;
            foreach (var c in creatures) if (c.state == CreatureState.Rising || c.state == CreatureState.Up) n++;
            return n;
        }

        void SpawnRandom()
        {
            // Free portal, not the one used last time
            int free = 0;
            for (int i = 0; i < 7; i++) if (creatures[i].state == CreatureState.Hidden && i != lastPortal) free++;
            if (free == 0) return;
            int pick = rng.Next(free);
            int portal = -1;
            for (int i = 0; i < 7; i++)
                if (creatures[i].state == CreatureState.Hidden && i != lastPortal && pick-- == 0) { portal = i; break; }

            float p = Progress;
            bool goldUp = false;
            foreach (var c in creatures) goldUp |= c.kind == CreatureKind.Golden && c.state != CreatureState.Hidden;
            float wZorb = 55, wZip = p > 0.15f ? 15 : 0, wBubble = 12, wGold = goldUp ? 0 : 4, wBomb = Mathf.Lerp(8, 20, p);
            float r = (float)rng.NextDouble() * (wZorb + wZip + wBubble + wGold + wBomb);
            CreatureKind kind = r < wZorb ? CreatureKind.Zorb
                : (r -= wZorb) < wZip ? CreatureKind.Zip
                : (r -= wZip) < wBubble ? CreatureKind.Bubble
                : (r -= wBubble) < wGold ? CreatureKind.Golden
                : CreatureKind.Bomb;
            Spawn(portal, kind);
        }

        /// <summary>Pop a specific creature out of a specific portal (tests, previews, attract mode).</summary>
        public void Spawn(int portal, CreatureKind kind)
        {
            var c = creatures[portal];
            float speed = Mathf.Lerp(1f, 0.7f, Progress);
            float up = kind switch
            {
                CreatureKind.Zip => 0.55f,
                CreatureKind.Bubble => 1.6f,
                CreatureKind.Golden => 0.9f,
                CreatureKind.Bomb => 1.4f,
                _ => 1.2f,
            };
            c.kind = kind;
            c.upTime = up * speed;
            c.hitsLeft = kind == CreatureKind.Bubble ? 2 : 1;
            c.invulnerable = 0;
            c.wasHit = false;
            Set(c, CreatureState.Rising);
            lastPortal = portal;
            Raise(ZorbEventType.Spawn, portal, kind, 0);
        }

        static void Set(Creature c, CreatureState s) { c.state = s; c.t = 0; }

        /// <summary>0 = hidden in the portal, 1 = fully up.</summary>
        public float Height(int portal)
        {
            var c = creatures[portal];
            return c.state switch
            {
                CreatureState.Rising => Mathf.SmoothStep(0, 1, c.t / spec.riseTime),
                CreatureState.Up => 1f,
                CreatureState.Sinking => 1f - Mathf.SmoothStep(0, 1, c.t / spec.sinkTime),
                CreatureState.Squashed => c.t < spec.squashTime * 0.6f ? 0.35f : Mathf.Lerp(0.35f, 0f, (c.t - spec.squashTime * 0.6f) / (spec.squashTime * 0.4f)),
                _ => 0f,
            };
        }

        // ---------------------------------------------------------------- hits

        /// <summary>
        /// The mallet head moved from <paramref name="from"/> to <paramref name="to"/> (table space) over
        /// <paramref name="dt"/>. Counts a hit on any creature the head swept onto while moving DOWN fast
        /// enough. Returns the number of creatures hit.
        /// </summary>
        public int Swing(Vector3 from, Vector3 to, float dt)
        {
            if (!Running || dt <= 0f) return 0;
            float down = (from.y - to.y) / dt;
            if (down < spec.minHitSpeed) return 0;
            float strength = Mathf.Clamp01((down - spec.minHitSpeed) / 3f);
            int count = 0;
            for (int i = 0; i < 7; i++)
            {
                var c = creatures[i];
                if (c.state != CreatureState.Up && !(c.state == CreatureState.Rising && c.t > spec.riseTime * 0.4f)) continue;
                if (c.invulnerable > 0f) continue;
                float top = spec.creatureHeight * Height(i);
                bool hit = false;
                for (int k = 0; k <= 4 && !hit; k++)
                {
                    var p = Vector3.Lerp(from, to, k / 4f);
                    float horizontal = Vector2.Distance(new Vector2(p.x, p.z), portals[i]);
                    hit = horizontal < spec.portalRadius + spec.headRadius * 0.6f && p.y - spec.headRadius <= top;
                }
                if (!hit) continue;
                count++;
                OnHit(i, c, strength);
            }
            return count;
        }

        void OnHit(int portal, Creature c, float strength)
        {
            if (c.kind == CreatureKind.Bomb)
            {
                BombHits++;
                Score = Mathf.Max(0, Score + BasePoints[(int)CreatureKind.Bomb]);
                c.wasHit = true;
                Set(c, CreatureState.Squashed);
                Raise(ZorbEventType.BombHit, portal, c.kind, BasePoints[(int)CreatureKind.Bomb], 1, strength);
                BreakCombo();
                return;
            }
            if (--c.hitsLeft > 0)
            {
                c.invulnerable = 0.2f;
                Raise(ZorbEventType.BubblePop, portal, c.kind, 0, Multiplier, strength);
                return;
            }
            Hits++;
            Streak = Elapsed - lastHitTime <= spec.comboWindow || Streak == 0 ? Streak + 1 : 1;
            BestStreak = Mathf.Max(BestStreak, Streak);
            lastHitTime = Elapsed;
            int mult = Multiplier;
            int pts = BasePoints[(int)c.kind] * mult;
            Score += pts;
            c.wasHit = true;
            Set(c, CreatureState.Squashed);
            Raise(ZorbEventType.Hit, portal, c.kind, pts, mult, strength);
            if (c.kind == CreatureKind.Golden)
            {
                TimeLeft += spec.goldenBonusSeconds;
                Raise(ZorbEventType.TimeBonus, portal, c.kind, 0);
            }
        }

        void BreakCombo()
        {
            if (Streak >= 3) Raise(ZorbEventType.ComboBreak, -1, CreatureKind.Zorb, 0);
            Streak = 0;
        }

        void Raise(ZorbEventType type, int portal, CreatureKind kind, int points, int mult = 1, float strength = 0f) =>
            Event?.Invoke(new ZorbEvent { type = type, portal = portal, kind = kind, points = points, multiplier = mult, strength = strength });
    }
}
