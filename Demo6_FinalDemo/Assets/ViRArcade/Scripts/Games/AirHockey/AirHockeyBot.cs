using UnityEngine;

namespace ViR.AirHockey
{
    /// <summary>
    /// Practice opponent: guards its goal by predicting where the puck will cross its defence line
    /// (bouncing off the side rails), and attacks pucks on its half by lining up behind them and
    /// striking toward the other goal. Its mallet speed is limited like a human arm.
    /// </summary>
    public class AirHockeyBot
    {
        public float maxSpeed = 2.2f;      // m/s; a human flick is 3-6, so a good shot beats it
        public float reaction = 0.12f;     // s of "thinking" lag
        Vector2 aimLagged;
        float clock; // its own clock, so a game is repeatable (tests)

        public Vector2 NextTarget(AirHockeySim sim, Side side, float dt)
        {
            clock += dt;
            var spec = sim.spec;
            float s = side == Side.B ? 1f : -1f;        // +1: own goal is at +y
            float hy = spec.HalfLength, hx = spec.HalfWidth;
            var p = sim.puck.position;
            var v = sim.puck.velocity;
            var me = sim.mallets[(int)side].position;
            Vector2 goal = new Vector2(0, s * hy);
            Vector2 desired;

            bool onMyHalf = p.y * s > 0.02f;
            bool comingAtMe = v.y * s > 0.15f;
            if (onMyHalf && !(comingAtMe && v.magnitude > 2.5f))
            {
                // Attack: get behind the puck (relative to the far goal) then drive through it.
                Vector2 target = new Vector2(Mathf.Sin(clock * 0.7f) * spec.goalWidth * 0.3f, -s * hy);
                Vector2 dir = (target - p).normalized;
                Vector2 behind = p - dir * (spec.puckRadius + spec.malletRadius + 0.03f);
                bool lined = Vector2.Dot((p - me).normalized, dir) > 0.8f && (me - behind).magnitude < 0.06f;
                desired = lined ? p + dir * 0.15f : behind;
            }
            else
            {
                // Defend: where will the puck cross my guard line?
                float guardY = s * (hy - 0.22f);
                float x = p.x;
                if (comingAtMe)
                {
                    float t = (guardY - p.y) / v.y;
                    float raw = p.x + v.x * t;
                    float span = hx - spec.puckRadius;
                    // Fold the straight-line prediction back inside the rails (mirror bounces).
                    float period = 4f * span;
                    float m = Mathf.Repeat(raw + span, period);
                    x = m < 2f * span ? m - span : 3f * span - m;
                }
                x = Mathf.Clamp(x, -spec.goalWidth * 0.75f, spec.goalWidth * 0.75f);
                desired = new Vector2(x, guardY);
            }

            aimLagged = Vector2.Lerp(aimLagged, desired, 1f - Mathf.Exp(-dt / Mathf.Max(reaction, 1e-3f)));
            Vector2 step = Vector2.ClampMagnitude(aimLagged - me, maxSpeed * dt);
            return me + step;
        }
    }

    /// <summary>Arcade attract mode: the puck glides around the display table on its own.</summary>
    public class AirHockeyAttract : MonoBehaviour
    {
        public AirHockeyTableView view;
        AirHockeySim sim;

        void Start()
        {
            var spec = new TableSpec { airDecel = 0f, linearDrag = 0f, goalWidth = 0.0001f };
            sim = new AirHockeySim(spec);
            sim.mallets[0].onTable = sim.mallets[1].onTable = false;
            sim.puck.velocity = new Vector2(0.55f, 0.9f);
        }

        void Update()
        {
            if (view == null || sim == null) return;
            sim.Step(Time.deltaTime);
            view.ShowPuck(sim.puck.position);
            float t = Time.time;
            view.ShowMallet(0, new Vector2(Mathf.Sin(t * 0.8f) * 0.25f, -view.spec.HalfLength * 0.7f));
            view.ShowMallet(1, new Vector2(Mathf.Sin(t * 0.9f + 2f) * 0.25f, view.spec.HalfLength * 0.7f));
        }
    }
}
