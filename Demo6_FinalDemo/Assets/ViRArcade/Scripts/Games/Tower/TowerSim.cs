using System.Collections.Generic;
using UnityEngine;

namespace ViR.Tower
{
    /// <summary>A sloped beam of the tower. x runs to the climber's right; y is up from the tower's base (m).</summary>
    public class Girder
    {
        public float x0, x1, yLeft, yRight;
        /// <summary>-1: drums roll off the left end; +1: off the right end; 0: they don't (the goal ledge).</summary>
        public int openSide;
        public float Y(float x) => Mathf.Lerp(yLeft, yRight, Mathf.InverseLerp(x0, x1, x));
        public bool Contains(float x, float margin = 0f) => x >= x0 - margin && x <= x1 + margin;
        public float Length => new Vector2(x1 - x0, yRight - yLeft).magnitude;
        public float AngleDeg => Mathf.Atan2(yRight - yLeft, x1 - x0) * Mathf.Rad2Deg;
    }

    public class Ladder
    {
        public float x;
        public int lower, upper;  // girder indices
    }

    /// <summary>A rolling drum the boss sends down the tower.</summary>
    public class Drum
    {
        public int id;
        public float x, y, vx, vy, spin;
        public int girder = -1;     // the girder it's rolling on, or -1 while falling
        public int ladder = -1;     // the ladder it's dropping down, or -1
        public int lastLadder = -1; // the last ladder it considered (each is a coin toss once)
        public bool cleared;        // you've jumped it (scored once)
        public bool alive = true;
        /// <summary>What the boss threw: see <see cref="TowerSim.Barrel"/> and the others.</summary>
        public byte kind;
        /// <summary>A bouncy ball's height above the girder, and its up/down speed.</summary>
        public float hop, hopV;
        public float age;
    }

    public enum ClimberState : byte { Walk, Climb, Jump, Fall, Hit, Won }

    /// <summary>What the climber's body is doing this frame (from the balance board, the headset or keys).</summary>
    public struct TowerInput
    {
        /// <summary>-1..1: march speed, signed by the way you're leaning (left / right).</summary>
        public float walk;
        /// <summary>-1..1: march speed while leaning forward (up a ladder) or back (down one).</summary>
        public float climb;
        public bool jump;
    }

    public enum TowerEvent : byte { Jump, JumpedDrum, Hit, Respawn, Won, Lost, DrumLanded, DrumGone, ClimbedUp, Step }

    /// <summary>
    /// TOWER TUMBLE's rules, in the tower's own plane. Pure (no Unity objects), deterministic, for tests.
    /// The climber starts at the bottom and has to reach the trophy ledge at the top; the boss at the top
    /// sends drums rolling down the sloped girders (they drop off the open ends and sometimes down a ladder).
    /// A drum that touches you knocks you back to the start; jumping one scores. Three knocks and the boss wins.
    /// </summary>
    public class TowerSim
    {
        public const float Width = 1.2f;
        public const float DrumR = 0.028f, ClimberW = 0.022f, ClimberH = 0.11f;
        public const float WalkSpeed = 0.17f, ClimbSpeed = 0.1f, JumpSpeed = 0.6f, Gravity = 1.6f;  // a floaty jump: ~0.75 s in the air, room to hop a drum
        /// <summary>How close (centre to centre) a drum has to be to knock you: a bit forgiving.</summary>
        public const float HitW = 0.026f;
        public const float DrumSpeed = 0.2f, DrumDropSpeed = 0.16f, DrumLadderChance = 0.3f;
        public const int Lives = 3, MaxDrums = 7;
        public const float LadderReach = 0.04f, TrophyX = 0.44f;
        /// <summary>The things the boss can throw. A barrel rolls (and sometimes takes a ladder); a bouncy ball hops
        /// along (jump it when it's low, let it sail over you when it's high); a fireball always drops down the
        /// ladders after you and fizzles out at the bottom; a spiky ball rolls nearly twice as fast and never takes a ladder.</summary>
        public const byte Barrel = 0, Bouncer = 1, Fireball = 2, Spiky = 3, Kinds = 4;
        public const float BounceV = 0.64f, FireLife = 18f;
        public static string KindName(int k) => k switch { Bouncer => "BOUNCY BALL", Fireball => "FIREBALL", Spiky => "SPIKY BALL", _ => "BARREL" };
        public static float KindSpeed(int k) => k switch { Spiky => DrumSpeed * 1.75f, Fireball => DrumSpeed * 0.7f, _ => DrumSpeed };
        /// <summary>How high off its girder a thing's bottom is right now (only bouncy balls leave it).</summary>
        public static float Lift(Drum d) => d.kind == Bouncer && d.girder >= 0 ? d.hop : 0f;

        public readonly List<Girder> girders = new List<Girder>();
        public readonly List<Ladder> ladders = new List<Ladder>();
        public readonly List<Drum> drums = new List<Drum>();
        public readonly List<TowerEvent> events = new List<TowerEvent>();

        // The climber
        public float cx, cy, cvy;
        public int cGirder, cLadder = -1;
        public ClimberState state;
        public int facing = 1;
        public float stateTime, invulnerable, walkPhase, takeoffY;
        public int lives, score, hits, highest;
        public int Goal => girders.Count - 1;
        public static readonly Vector2 Start = new Vector2(0.3f, 0f);
        /// <summary>Where the boss stands and sends drums from (on the top working girder).</summary>
        public Vector2 BossSpot => new Vector2(-0.5f, girders[girders.Count - 2].Y(-0.5f));
        public float SpawnX => -0.36f;

        int nextId;
        uint rng = 12345;

        public TowerSim() { BuildLevel(); Reset(); }

        /// <summary>Six working girders zigzagging up, each tilted so drums run downhill to its open end, and a trophy ledge on top.</summary>
        void BuildLevel()
        {
            void G(float x0, float x1, float yl, float yr, int open) => girders.Add(new Girder { x0 = x0, x1 = x1, yLeft = yl, yRight = yr, openSide = open });
            G(-0.6f, 0.6f, 0.0f, 0.02f, -1);   // 0: the floor; drums leave at the left into the bin
            G(-0.6f, 0.5f, 0.21f, 0.18f, 1);   // 1
            G(-0.5f, 0.6f, 0.36f, 0.39f, -1);  // 2
            G(-0.6f, 0.5f, 0.57f, 0.54f, 1);   // 3
            G(-0.5f, 0.6f, 0.72f, 0.75f, -1);  // 4
            G(-0.6f, 0.5f, 0.93f, 0.91f, 1);   // 5: the boss's girder
            G(0.3f, 0.56f, 1.1f, 1.1f, 0);     // 6: the trophy ledge
            void L(float x, int lo) => ladders.Add(new Ladder { x = x, lower = lo, upper = lo + 1 });
            L(0.42f, 0); L(-0.22f, 0);
            L(-0.4f, 1); L(0.08f, 1);
            L(0.42f, 2); L(-0.12f, 2);
            L(-0.42f, 3); L(0.22f, 3);
            L(0.3f, 4); L(-0.06f, 4);
            L(0.48f, 5);
        }

        public float LadderBottom(Ladder l) => girders[l.lower].Y(l.x);
        public float LadderTop(Ladder l) => girders[l.upper].Y(l.x);

        public void Reset()
        {
            drums.Clear();
            lives = Lives;
            score = hits = 0;
            highest = 0;
            Respawn();
            invulnerable = 0f;
        }

        void Respawn()
        {
            cx = Start.x;
            cGirder = 0;
            cy = girders[0].Y(cx);
            cvy = 0f;
            cLadder = -1;
            state = ClimberState.Walk;
            stateTime = 0f;
            facing = -1;
            invulnerable = 1.5f;
        }

        float Rand() { rng = rng * 1664525u + 1013904223u; return (rng >> 8) / 16777216f; }

        /// <summary>The boss sends a drum. speed 0..1 (how hard it's pushed). Returns false if there's no room yet.</summary>
        public bool Spawn(float push, int kind = Barrel)
        {
            int live = 0;
            foreach (var d in drums) if (d.alive) live++;
            if (live >= MaxDrums || state == ClimberState.Won) return false;
            var g = girders[Goal - 1];
            drums.Add(new Drum { id = nextId++, x = SpawnX, y = g.Y(SpawnX), girder = Goal - 1, vx = KindSpeed(kind) * (1f + Mathf.Clamp01(push)),
                kind = (byte)Mathf.Clamp(kind, 0, Kinds - 1), hopV = BounceV * 0.6f });
            return true;
        }

        public void Step(float dt, TowerInput input)
        {
            events.Clear();
            dt = Mathf.Min(dt, 0.05f);
            StepDrums(dt);
            StepClimber(dt, input);
            drums.RemoveAll(d => !d.alive);
        }

        // ---------------------------------------------------------------- drums

        void StepDrums(float dt)
        {
            foreach (var d in drums)
            {
                if (!d.alive) continue;
                d.age += dt;
                if (d.kind == Fireball && d.age > FireLife) { d.alive = false; events.Add(TowerEvent.DrumGone); continue; } // fizzles out
                if (d.ladder >= 0)
                {
                    var l = ladders[d.ladder];
                    d.y -= DrumDropSpeed * dt;
                    d.spin += dt * 2f;
                    if (d.y <= LadderBottom(l)) { d.y = LadderBottom(l); d.girder = l.lower; d.ladder = -1; d.vx = 0f; events.Add(TowerEvent.DrumLanded); }
                    continue;
                }
                if (d.girder < 0)
                {
                    d.hop = 0f;
                    // Falling: drop onto the next girder down that's under it
                    d.vy -= Gravity * dt;
                    float oldY = d.y;
                    d.x += d.vx * 0.5f * dt;
                    d.y += d.vy * dt;
                    for (int gi = girders.Count - 1; gi >= 0; gi--)
                    {
                        var g = girders[gi];
                        float gy = g.Y(d.x);
                        if (g.Contains(d.x) && oldY >= gy - 0.001f && d.y <= gy)
                        {
                            d.y = gy; d.girder = gi; d.vx *= 0.6f;
                            if (d.kind == Bouncer) d.hopV = Mathf.Max(BounceV * 0.8f, -d.vy * 0.7f);
                            d.vy = 0f;
                            events.Add(TowerEvent.DrumLanded);
                            break;
                        }
                    }
                    if (d.y < -0.3f) d.alive = false;
                    continue;
                }
                var gr = girders[d.girder];
                // Roll downhill (toward the open end), speeding up a little
                int dir = gr.openSide != 0 ? gr.openSide : (gr.yRight < gr.yLeft ? 1 : -1);
                float target = KindSpeed(d.kind) * dir;
                if (d.kind == Bouncer)
                {
                    d.hopV -= Gravity * dt;
                    d.hop += d.hopV * dt;
                    if (d.hop <= 0f) { d.hop = 0f; d.hopV = BounceV; }
                }
                d.vx = Mathf.MoveTowards(d.vx, target, 0.6f * dt); // a hard push slows to the usual roll
                float oldX = d.x;
                d.x += d.vx * dt;
                d.spin += -d.vx / DrumR * dt;
                // Sometimes it takes a ladder down instead
                for (int li = 0; li < ladders.Count; li++)
                {
                    var l = ladders[li];
                    if (l.upper != d.girder || li == d.lastLadder) continue;
                    if ((oldX - l.x) * (d.x - l.x) > 0f) continue;   // didn't pass it this step
                    d.lastLadder = li;
                    bool onIt = state == ClimberState.Climb && cLadder == li; // never down the ladder you're on: you couldn't dodge it
                    bool takes = d.kind == Fireball || (d.kind == Barrel && Rand() < DrumLadderChance);
                    if (d.girder > 0 && !onIt && takes) { d.ladder = li; d.x = l.x; d.girder = -1; d.hop = 0f; break; }
                }
                if (d.ladder >= 0) continue;
                if (d.girder < 0) continue;
                // Off the end
                if (d.x > gr.x1 || d.x < gr.x0)
                {
                    if (d.girder == 0) { d.alive = false; events.Add(TowerEvent.DrumGone); continue; }
                    d.girder = -1;
                    d.y += d.hop;
                    d.vy = d.kind == Bouncer ? Mathf.Max(0f, d.hopV) : 0f;
                    d.hop = 0f;
                    continue;
                }
                d.y = gr.Y(d.x);
            }
        }

        // ---------------------------------------------------------------- climber

        void StepClimber(float dt, TowerInput input)
        {
            stateTime += dt;
            invulnerable = Mathf.Max(0f, invulnerable - dt);
            switch (state)
            {
                case ClimberState.Won:
                    return;
                case ClimberState.Hit:
                    if (stateTime > 1.3f)
                    {
                        if (lives <= 0) { events.Add(TowerEvent.Lost); state = ClimberState.Won; lives = 0; stateTime = 0f; return; }
                        // A fresh start: everything that was thrown is cleared away too
                        drums.Clear();
                        Respawn();
                        events.Add(TowerEvent.Respawn);
                    }
                    return;
                case ClimberState.Climb:
                {
                    var l = ladders[cLadder];
                    float v = input.climb;
                    if (Mathf.Abs(v) < 0.15f) v = 0f;
                    cy += v * ClimbSpeed * dt;
                    walkPhase += Mathf.Abs(v) * dt * 6f;
                    if (cy >= LadderTop(l)) { cy = LadderTop(l); cGirder = l.upper; cLadder = -1; state = ClimberState.Walk; ReachedGirder(); }
                    else if (cy <= LadderBottom(l)) { cy = LadderBottom(l); cGirder = l.lower; cLadder = -1; state = ClimberState.Walk; }
                    break;
                }
                case ClimberState.Jump:
                case ClimberState.Fall:
                {
                    cvy -= Gravity * dt;
                    cx += (state == ClimberState.Jump ? input.walk * WalkSpeed * 0.6f : 0f) * dt;
                    float oldY = cy;
                    cy += cvy * dt;
                    cx = Mathf.Clamp(cx, -Width * 0.5f + ClimberW, Width * 0.5f - ClimberW);
                    // Land on the girder under you (the one you jumped from, or one below if you went off an end)
                    for (int gi = girders.Count - 1; gi >= 0; gi--)
                    {
                        var g = girders[gi];
                        float gy = g.Y(cx);
                        if (!g.Contains(cx) || oldY < gy - 0.001f || cy > gy) continue;
                        float fell = takeoffY - gy;
                        cy = gy; cvy = 0f; cGirder = gi;
                        if (fell > 0.12f) { Knock(); return; } // jumped off an end: a long fall hurts
                        state = ClimberState.Walk;
                        stateTime = 0f;
                        break;
                    }
                    break;
                }
                default: // Walk
                {
                    var g = girders[cGirder];
                    // On a ladder? Leaning forward goes up it, leaning back goes down one
                    if (Mathf.Abs(input.climb) > 0.3f)
                        for (int li = 0; li < ladders.Count; li++)
                        {
                            var l = ladders[li];
                            if (Mathf.Abs(cx - l.x) > LadderReach) continue;
                            if ((input.climb > 0 && l.lower == cGirder) || (input.climb < 0 && l.upper == cGirder))
                            {
                                cLadder = li; cx = l.x; state = ClimberState.Climb; stateTime = 0f;
                                break;
                            }
                        }
                    if (state == ClimberState.Climb) break;
                    if (input.jump) { state = ClimberState.Jump; cvy = JumpSpeed; takeoffY = cy; stateTime = 0f; events.Add(TowerEvent.Jump); break; }
                    float v = input.walk;
                    if (Mathf.Abs(v) < 0.1f) v = 0f;
                    if (v != 0f) facing = v > 0 ? 1 : -1;
                    cx += v * WalkSpeed * dt;
                    walkPhase += Mathf.Abs(v) * dt * 9f;
                    // You can't walk off a girder (only jump off one, which hurts)
                    cx = Mathf.Clamp(cx, g.x0 + ClimberW, g.x1 - ClimberW);
                    cy = g.Y(cx);
                    if (cGirder == Goal && Mathf.Abs(cx - TrophyX) < 0.05f) Win();
                    break;
                }
            }
            if (state != ClimberState.Hit && state != ClimberState.Won) CheckDrums();
        }

        void ReachedGirder()
        {
            events.Add(TowerEvent.ClimbedUp);
            if (cGirder > highest) { highest = cGirder; score += 50; }
        }

        void CheckDrums()
        {
            float feet = cy, head = cy + ClimberH;
            foreach (var d in drums)
            {
                if (!d.alive) continue;
                float bottom = d.y + Lift(d), top = bottom + DrumR * 2f;
                bool overlapX = Mathf.Abs(d.x - cx) < HitW;
                float clear = state == ClimberState.Jump ? 0.02f : 0.004f; // in the air, just over the top counts as over
                if (overlapX && feet < top - clear && head > bottom && invulnerable <= 0f) { Knock(); return; }
                // Cleared it in the air: the drum passed under your feet
                if (!d.cleared && state == ClimberState.Jump && overlapX && feet >= top - clear && feet - top < 0.12f && d.girder == cGirder)
                {
                    d.cleared = true;
                    score += d.kind == Spiky ? 150 : 100;
                    events.Add(TowerEvent.JumpedDrum);
                }
            }
        }

        void Knock()
        {
            lives--;
            hits++;
            state = ClimberState.Hit;
            stateTime = 0f;
            cLadder = -1;
            events.Add(TowerEvent.Hit);
        }

        void Win()
        {
            state = ClimberState.Won;
            stateTime = 0f;
            score += 1000;
            events.Add(TowerEvent.Won);
        }

        public bool Over => state == ClimberState.Won;
        public bool ClimberWon => state == ClimberState.Won && lives > 0;

        // ---------------------------------------------------------------- the bots

        /// <summary>A drum is at the top of ladder li, or rolling to it within `seconds`.</summary>
        bool TopBusy(int li, float seconds)
        {
            var l = ladders[li];
            foreach (var d in drums)
            {
                if (!d.alive) continue;
                if (d.ladder == li) return true;
                // one dropping down a ladder from above, about to land by the top of this one
                if (d.ladder >= 0 && ladders[d.ladder].lower == l.upper && Mathf.Abs(ladders[d.ladder].x - l.x) < 0.25f) return true;
                if (d.girder != l.upper) continue;
                float off = d.x - l.x;
                if (Mathf.Abs(off) < HitW + 0.02f) return true;
                if (off * d.vx < 0f && (Mathf.Abs(off) - HitW) / Mathf.Max(0.05f, Mathf.Abs(d.vx)) < seconds) return true;
            }
            return false;
        }

        /// <summary>A computer climber: heads for the nearest ladder up, climbs, and hops a drum about to reach it
        /// (reaction = seconds before the drum would touch).</summary>
        public TowerInput BotClimber(float reaction = 0.2f)
        {
            var input = new TowerInput();
            if (state == ClimberState.Climb)
            {
                // Duck down the ladder (head below the girder) while a drum crosses the top; back off one coming down it
                var cl = ladders[cLadder];
                bool headUp = cy + ClimberH + 0.01f > LadderTop(cl);
                bool nearTop = cy + ClimberH + ClimbSpeed * 0.6f > LadderTop(cl);
                bool falling = drums.Exists(d => d.alive && d.ladder == cLadder && d.y > cy);
                // look ahead for as long as it'll take to get off the top (and a bit)
                float toTop = Mathf.Max(0f, LadderTop(cl) - (cy + ClimberH)) / ClimbSpeed;
                if (falling) input.climb = -1f;
                else if (TopBusy(cLadder, Mathf.Max(1.0f, toTop + 0.8f)))
                {
                    // ducking back down a short ladder: not into a drum rolling past its foot
                    bool footBusy = drums.Exists(d => d.alive && d.girder == cl.lower && Mathf.Abs(d.x - cl.x) < HitW + 0.08f);
                    input.climb = headUp ? (footBusy && cy < LadderBottom(cl) + DrumR * 2.5f ? 0f : -1f) : nearTop ? 0f : 1f;
                }
                else input.climb = 1f;
                return input;
            }
            if (state != ClimberState.Walk) return input;
            if (cGirder == Goal) { input.walk = Mathf.Sign(TrophyX - cx); return input; }
            Ladder best = null;
            foreach (var l in ladders)
                if (l.lower == cGirder && (best == null || Mathf.Abs(l.x - cx) < Mathf.Abs(best.x - cx))) best = l;
            if (best == null) return input;
            bool dropping = drums.Exists(d => d.alive && d.ladder == ladders.IndexOf(best));
            // A drum rolling at you on this girder: don't start up the ladder into it (jump it first)
            bool rolling = drums.Exists(d => d.alive && d.girder == cGirder && (d.x - cx) * Mathf.Sign(-d.vx) > 0f && Mathf.Abs(d.vx) > 0.02f
                && ((d.x - cx) * Mathf.Sign(-d.vx) - HitW) / Mathf.Abs(d.vx) < 1.2f);
            if (dropping && Mathf.Abs(best.x - cx) < 0.08f) input.walk = cx >= best.x ? 1f : -1f; // step aside
            else if (dropping) { }
            else if (Mathf.Abs(best.x - cx) < LadderReach * 0.5f)
            {
                // only start up when the way's clear for the whole climb
                float climbSecs = (LadderTop(best) - LadderBottom(best)) / ClimbSpeed;
                if (!rolling && !TopBusy(ladders.IndexOf(best), climbSecs + 0.6f)) input.climb = 1f;
            }
            else input.walk = Mathf.Sign(best.x - cx);
            foreach (var d in drums)
            {
                if (!d.alive || d.girder != cGirder) continue;
                float gap = (d.x - cx) * Mathf.Sign(-d.vx);
                if (d.kind == Bouncer && d.hop > ClimberH) continue;
                if (gap > 0f && Mathf.Abs(d.vx) > 0.02f && (gap - HitW) / Mathf.Abs(d.vx) < reaction) { input.jump = true; break; }
            }
            return input;
        }
    }
}
