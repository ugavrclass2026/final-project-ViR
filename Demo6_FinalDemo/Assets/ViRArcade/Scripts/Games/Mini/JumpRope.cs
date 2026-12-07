using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ViR.Mini
{
    /// <summary>
    /// JUMP ROPE: a glowing rope swings over your head and under your feet. Hop on the Wii board (or really hop:
    /// your head bobbing up counts; A / Space on a keyboard) each time it sweeps under you. Solo, two robots turn
    /// it, a little faster after every clean jump. Three catches and you're out. Score: your jumps.
    ///
    /// Two players: the second player (the TURN START) takes the right-hand robot's place and turns the rope by
    /// circling a controller in big loops; the first (JUMP) jumps it. The turner's rope position goes over the
    /// link, so you both see the same rope, and the jumps count for the team.
    ///
    /// Machine space: the rope's axis runs left-right (x) through your play spot, <see cref="AxisY"/> up.
    /// </summary>
    public class JumpRope : VersusGame
    {
        const float AxisY = 0.95f, SpotZ = 0.75f, HalfSpan = 1.35f, Sag = 0.95f;
        const float StartPeriod = 1.6f, MinPeriod = 0.55f;
        const int Points = 28;
        const byte EvJump = 1, EvMiss = 2, EvOver = 3;

        protected override byte Channel => 8;
        protected override bool TeamGame => true;
        protected override float Duration => 0f;
        protected override string HowTo => Seat == 1 && friendHere
            ? "Circle your controller in big loops\nto turn the rope for your friend!"
            : "Hop as the rope sweeps under your feet!\nWii board, a real hop, or A";
        protected override string StartLabel(int seat) => seat == 0 ? "JUMP" : "TURN";
        protected override bool NeedsBoard => !(Seat == 1 && friendHere);
        protected override string[] HowToSteps => new[]
        {
            "Stand on the Wii board in the middle of the mat (it calibrates to you first).",
            "The rope swings over your head and down toward your feet.",
            "JUMP right as it reaches your feet: the board's plates glow gold to warn you.",
            "Both feet must be off the board as the rope passes, or you're caught.",
            "Three catches and you're out. With a friend, they turn the rope by circling a controller.",
        };
        protected override Vector3[] StartPosts => new[] { new Vector3(-0.95f, 0f, 0.05f), new Vector3(0.95f, 0f, 0.05f) };

        LineRenderer rope;
        Transform[] robots = new Transform[2], arms = new Transform[2], handles = new Transform[2];
        Transform turnerHub;
        float phase, period = StartPeriod, caughtFor;
        int jumps, misses, streak;
        bool turning;
        // airborne tracking
        float headBase = -1f, lastAir = -10f, airStart = -10f, fakeJumpUntil, pendingCheck = -1f, crossedAt;
        bool wasAir;
        bool checkedCrossing;
        // turner (second player) state
        Vector3 loopCentre;
        float turnerPrevAngle, turnerPhase, friendPhase, friendPhaseVel, friendPhaseAt;
        bool turnerHasAngle;
        AudioClip whoosh, slap, ding, catchClip;
        Renderer[] plates;
        Material plateOff, plateCue, plateAir;

        // ---------------------------------------------------------------- build

        protected override void BuildGame(Transform root)
        {
            HideCounter();
            MoveScorePost(new Vector3(0, 0, -0.75f), 0f);
            Color a = cfg.primaryColor, b = cfg.secondaryColor;
            whoosh = MiniAudio.Make("RopeWhoosh", 0.3f, t => 0.25f * (Mathf.PerlinNoise(t * 1800f, 0.4f) - 0.5f) * Mathf.Sin(Mathf.PI * t / 0.3f));
            slap = MiniAudio.Make("RopeSlap", 0.08f, t => 0.4f * (Mathf.PerlinNoise(t * 5000f, 0.9f) - 0.5f) * Mathf.Exp(-t * 50f));
            ding = MiniAudio.Tone(83, 0.18f, 14f);
            catchClip = MiniAudio.Make("Caught", 0.5f, t => 0.3f * Mathf.Sin(2 * Mathf.PI * (300f - 300f * t) * t) * Mathf.Exp(-t * 4f));

            // A round neon mat to jump on, with the spot marked
            var mat = kit.Surface(new Color(0.12f, 0.05f, 0.2f), new Color(0.04f, 0f, 0.06f), Env, 0.6f, a);
            VisualKit.Primitive(PrimitiveType.Cylinder, root, "Mat", new Vector3(0, 0.005f, SpotZ), new Vector3(1.1f, 0.005f, 1.1f), mat);
            kit.Ring(root, "MatRing", new Vector3(0, 0.012f, SpotZ), 0.52f, a, Env, 0.012f).AddComponent<Pulse>().amount = 0.03f;
            kit.Ring(root, "MatRing2", new Vector3(0, 0.012f, SpotZ), 0.3f, b, Env, 0.008f);

            // The rope
            rope = new GameObject("Rope").AddComponent<LineRenderer>();
            rope.transform.SetParent(root, false);
            rope.useWorldSpace = false;
            rope.positionCount = Points;
            rope.widthMultiplier = 0.04f;
            rope.sharedMaterial = kit.Additive(Palette.Lemon, VisualKit.GlowShape.Strip, Env, 3.5f);
            rope.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            rope.numCapVertices = 2;

            // Two robots, one at each end, turning a crank
            for (int s = 0; s < 2; s++) BuildRobot(root, s, s == 0 ? a : b);
            turnerHub = VisualKit.Group(root, "TurnerHub", new Vector3(HalfSpan + 0.12f, AxisY, SpotZ));
            kit.Ring(turnerHub, "HubRing", Vector3.zero, 0.22f, b, Env, 0.006f).transform.localRotation = Quaternion.Euler(0, 0, 90);
            turnerHub.gameObject.SetActive(false);

            // A big jump counter on the back
            // The Wii balance board you jump on, right on the spot (its plates light up: get ready, now!)
            plateOff = kit.Surface(new Color(0.55f, 0.56f, 0.6f), Color.black, Env, 0.3f, Color.white);
            plateCue = kit.Neon(Palette.Lemon, Env, 1.8f);
            plateAir = kit.Neon(Palette.Mint, Env, 1.8f);
            plates = BalanceBoardModel.Build(kit, root, "BalanceBoard", new Vector3(0, 0.012f, SpotZ), Env, plateOff);
            var mq = root.Find("Marquee");
            if (mq != null) mq.localPosition = new Vector3(0, 2.45f, -0.75f);
            Pose();
        }

        void BuildRobot(Transform root, int side, Color col)
        {
            float sx = side == 0 ? -1f : 1f;
            var body = kit.Surface(new Color(0.55f, 0.6f, 0.7f), new Color(0.05f, 0.05f, 0.08f), Env, 1.2f, col);
            var dark = kit.Surface(Palette.Deep, Color.black, Env, 0.4f, col);
            var r = VisualKit.Group(root, "Robot", new Vector3(sx * (HalfSpan + 0.45f), 0, SpotZ), Quaternion.Euler(0, -sx * 90f, 0));
            VisualKit.Primitive(PrimitiveType.Cylinder, r, "Base", new Vector3(0, 0.08f, 0), new Vector3(0.36f, 0.08f, 0.36f), dark);
            VisualKit.Box(r, "Torso", new Vector3(0, 0.75f, 0), new Vector3(0.32f, 0.6f, 0.22f), body);
            VisualKit.Box(r, "Neck", new Vector3(0, 1.1f, 0), new Vector3(0.06f, 0.1f, 0.06f), dark);
            VisualKit.Box(r, "Head", new Vector3(0, 1.26f, 0), new Vector3(0.24f, 0.2f, 0.2f), body);
            VisualKit.Box(r, "Visor", new Vector3(0, 1.28f, 0.101f), new Vector3(0.18f, 0.06f, 0.01f), kit.Neon(col, Env, 2f));
            VisualKit.Primitive(PrimitiveType.Sphere, r, "Antenna", new Vector3(0, 1.42f, 0), Vector3.one * 0.04f, kit.Neon(Palette.Lemon, Env, 2f));
            VisualKit.Box(r, "Leg", new Vector3(0, 0.3f, 0), new Vector3(0.12f, 0.36f, 0.12f), dark);
            kit.NeonTube(r, new Vector3(-0.16f, 0.5f, 0.112f), new Vector3(0.16f, 0.5f, 0.112f), col, Env, 0.008f, halo: false);
            robots[side] = r;
            // The turning arm lives in machine space (it follows the crank handle)
            arms[side] = VisualKit.Box(root, "Arm", Vector3.zero, new Vector3(0.05f, 0.05f, 0.3f), body).transform;
            handles[side] = VisualKit.Primitive(PrimitiveType.Sphere, root, "Handle", Vector3.zero, Vector3.one * 0.06f, kit.Neon(col, Env, 1.6f)).transform;
        }

        // ---------------------------------------------------------------- rope shape

        /// <summary>Rope point at x (−HalfSpan … HalfSpan) for a phase (0 = under your feet; it comes down in front of you).</summary>
        static Vector3 RopePoint(float x, float ph)
        {
            float k = x / HalfSpan;
            float r = 0.1f + (Sag - 0.1f) * (1f - k * k);
            return new Vector3(x, AxisY - Mathf.Cos(ph) * r, SpotZ + Mathf.Sin(ph) * r);
        }

        void Pose()
        {
            for (int i = 0; i < Points; i++)
            {
                float x = Mathf.Lerp(-HalfSpan, HalfSpan, i / (float)(Points - 1));
                rope.SetPosition(i, RopePoint(x, phase));
            }
            bool humanTurner = Versus;
            for (int s = 0; s < 2; s++)
            {
                float sx = s == 0 ? -1f : 1f;
                Vector3 h = RopePoint(sx * HalfSpan, phase) + new Vector3(sx * 0.12f, 0, 0);
                handles[s].localPosition = h;
                Vector3 shoulder = new Vector3(sx * (HalfSpan + 0.45f), 1.0f, SpotZ);
                arms[s].localPosition = (h + shoulder) * 0.5f;
                arms[s].localRotation = Quaternion.LookRotation(h - shoulder);
                arms[s].localScale = new Vector3(0.05f, 0.05f, (h - shoulder).magnitude);
                bool show = !(s == 1 && humanTurner);
                if (robots[s].gameObject.activeSelf != show) { robots[s].gameObject.SetActive(show); arms[s].gameObject.SetActive(show); }
            }
            if (turnerHub.gameObject.activeSelf != humanTurner) turnerHub.gameObject.SetActive(humanTurner);
            // The board's plates: green while you're in the air, gold as the rope comes round to your feet
            if (plates != null)
            {
                float f = Mathf.Repeat(phase, Mathf.PI * 2f) / (Mathf.PI * 2f);
                bool air = playing && Time.time - lastAir < 0.08f;
                var m = air ? plateAir : playing && (f > 0.8f || f < 0.04f) && caughtFor <= 0f ? plateCue : plateOff;
                foreach (var r in plates) if (r.sharedMaterial != m) r.sharedMaterial = m;
            }
        }

        // ---------------------------------------------------------------- round

        bool IAmTurner => Versus && Seat == 1;

        protected override void OnRoundStart()
        {
            jumps = misses = streak = 0;
            period = StartPeriod;
            phase = Mathf.PI; // overhead
            caughtFor = 0f;
            turning = true;
            checkedCrossing = true;
            turnerHasAngle = false;
            headBase = -1f;
        }

        protected override void OnRoundTick(float dt)
        {
            float before = phase;
            if (caughtFor > 0f)
            {
                caughtFor -= dt;
                phase = Mathf.MoveTowards(phase, Mathf.PI * Mathf.Round(phase / Mathf.PI) - 0.01f, dt * 2f);
                if (caughtFor <= 0f) phase = Mathf.PI * (2f * Mathf.Floor(phase / (2f * Mathf.PI)) + 1f); // restart overhead
            }
            else if (IAmTurner) TurnByHand(dt);
            else if (Versus) phase = friendPhase + friendPhaseVel * (Time.time - friendPhaseAt); // the turner's rope, extrapolated
            else phase += dt * Mathf.PI * 2f / period;

            // Whoosh as it comes over the top, and the rope passing under you
            if (Mathf.Floor((before - Mathf.PI) / (2f * Mathf.PI)) != Mathf.Floor((phase - Mathf.PI) / (2f * Mathf.PI))) Play(whoosh, 0.4f);
            if (caughtFor <= 0f && Mathf.Floor(before / (2f * Mathf.PI)) != Mathf.Floor(phase / (2f * Mathf.PI)) && phase > before)
            {
                Play(slap, 0.5f);
                if (!IAmTurner) { crossedAt = Time.time; pendingCheck = Time.time + 0.1f; checkedCrossing = false; }
            }

            if (!IAmTurner)
            {
                TrackAir(dt);
                if (!checkedCrossing && Time.time >= pendingCheck)
                {
                    checkedCrossing = true;
                    // Cleared only if you were really in the air as it passed: your jump began before (or right
                    // as) the rope reached your feet, and you hadn't landed yet
                    bool cleared = lastAir >= crossedAt - 0.07f && airStart <= crossedAt + 0.05f;
                    if (cleared) Jumped(); else Caught();
                }
            }
            Pose();
            SendState(false, phase, PhaseVel());
        }

        float lastPhaseForVel, lastPhaseTime, phaseVel;
        float PhaseVel()
        {
            float now = Time.time;
            if (now > lastPhaseTime + 0.001f)
            {
                phaseVel = Mathf.Lerp(phaseVel, (phase - lastPhaseForVel) / (now - lastPhaseTime), 0.3f);
                lastPhaseForVel = phase;
                lastPhaseTime = now;
            }
            return phaseVel;
        }

        void Jumped()
        {
            jumps++;
            streak++;
            score = jumps;
            period = Mathf.Max(MinPeriod, period * 0.965f);
            Play(ding, 0.4f);
            SendEvent(EvJump, jumps);
        }

        void Caught()
        {
            misses++;
            streak = 0;
            caughtFor = 1.3f;
            period = Mathf.Min(StartPeriod, period * 1.15f);
            Play(catchClip, 0.7f);
            Buzz(0, 0.8f, 0.2f); Buzz(1, 0.8f, 0.2f);
            SendEvent(EvMiss, misses);
            if (misses >= 3) { SendEvent(EvOver, jumps); GameOver(); }
        }

        /// <summary>Are you off the ground right now? Board: your weight's gone. Otherwise: your head popped up.</summary>
        void TrackAir(float dt)
        {
            bool air = false;
            var board = BalanceBoard.Instance;
            if (BoardInUse)
            {
                // On the board, only the board counts: both feet off it (your weight gone)
                air = board.Motion.Airborne || (board.Motion.Load < 0.2f && board.Motion.Calibrated);
            }
            else
            {
                float y = HeadLocal.y;
                if (headBase < 0f) headBase = y;
                if (y < headBase + 0.02f) headBase = Mathf.Lerp(headBase, y, Mathf.Clamp01(dt * 1.5f)); // standing height, slowly
                else headBase = Mathf.Lerp(headBase, y, Mathf.Clamp01(dt * 0.05f));
                if (Cam != null && y > headBase + 0.06f) air = true;
                var kb = Keyboard.current;
                bool button = (kb != null && kb.spaceKey.wasPressedThisFrame) || OVRInput.GetDown(OVRInput.Button.One) || OVRInput.GetDown(OVRInput.Button.Three);
                if (button) fakeJumpUntil = Time.time + 0.35f;
                if (Time.time < fakeJumpUntil) air = true;
            }
            if (air && !wasAir) airStart = Time.time;
            if (air) lastAir = Time.time;
            wasAir = air;
        }

        /// <summary>The second player turns the rope: the angle of your hand around the middle of the loop you're drawing.</summary>
        void TurnByHand(float dt)
        {
            int h = Hand(1).tracked ? 1 : 0;
            if (!PalmLocal(h, out var p)) return;
            if (!turnerHasAngle) loopCentre = p;
            loopCentre = Vector3.Lerp(loopCentre, p, Mathf.Clamp01(dt * 1.2f)); // the middle of your circles, roughly
            Vector3 d = p - loopCentre;
            if (new Vector2(d.y, d.z).sqrMagnitude < 0.0025f) return;   // too small a circle
            float ang = Mathf.Atan2(d.z, -d.y);                          // 0 = hand at the bottom, + = coming forward
            if (!turnerHasAngle) { turnerPrevAngle = ang; turnerPhase = phase; turnerHasAngle = true; }
            float delta = Mathf.DeltaAngle(turnerPrevAngle * Mathf.Rad2Deg, ang * Mathf.Rad2Deg) * Mathf.Deg2Rad;
            turnerPrevAngle = ang;
            turnerPhase += Mathf.Abs(delta);   // either direction turns it forward
            phase = turnerPhase;
            turnerHub.localPosition = new Vector3(HalfSpan + 0.12f, AxisY, SpotZ);
        }

        protected override void OnFriendState(int seat, int theirScore, float theirTime, float[] extra)
        {
            if (extra.Length < 2 || IAmTurner) return;
            if (seat == 1) { friendPhase = extra[0]; friendPhaseVel = extra[1]; friendPhaseAt = Time.time; }
        }

        protected override void OnFriendEvent(int seat, byte code, float value)
        {
            if (!IAmTurner) return;
            if (code == EvJump) { jumps = (int)value; score = jumps; Play(ding, 0.4f); }
            else if (code == EvMiss) { misses = (int)value; caughtFor = 1.3f; Play(catchClip, 0.6f); }
            else if (code == EvOver) { jumps = (int)value; score = jumps; GameOver(); }
        }

        protected override void OnRoundStop()
        {
            caughtFor = 0f;
            Pose();
        }

        // ---------------------------------------------------------------- the cool-down

        protected override float ResetSeconds => 2.6f;
        float windFrom, windVel, windStop, windRest;

        /// <summary>
        /// Round over: the robots don't just drop the rope. It winds down, slower and slower, then swings to a hang
        /// under your feet and settles, before the next go.
        /// </summary>
        protected override void ResetTick(float t)
        {
            if (t <= 0f)
            {
                windFrom = phase;
                windVel = Mathf.PI * 2f / Mathf.Max(0.5f, period);
                windStop = windFrom + windVel * ResetSeconds * 0.55f * 0.5f;          // where it stops turning
                windRest = Mathf.PI * 2f * Mathf.Round(windStop / (Mathf.PI * 2f));   // the nearest hang
            }
            const float spin = 0.55f;
            if (t < spin)
            {
                float u = t / spin;
                phase = windFrom + windVel * ResetSeconds * spin * (u - u * u * 0.5f);
            }
            else
            {
                float w = (t - spin) / (1f - spin);
                phase = windRest + (windStop - windRest) * Mathf.Exp(-4f * w) * Mathf.Cos(w * Mathf.PI * 2f * 1.3f);
                if (t >= 1f) phase = windRest;
            }
            Pose();
        }

        protected override void ShowScore()
        {
            scoreText.text = jumps.ToString();
            infoText.text = (IAmTurner ? "YOU'RE TURNING · " : "") + $"<color=#FF8FB1>LIVES {Mathf.Max(0, 3 - misses)}</color>   ·   BEST {HighScore}";
        }

        protected override string OverLine(bool best) => friendHere ? $"<color=#FFE45C>TEAM JUMPS {jumps}</color>" : base.OverLine(best);

        protected override void AttractTick(float dt)
        {
            // The robots keep turning slowly while nobody's playing
            phase += dt * Mathf.PI * 2f / 2.2f;
            Pose();
        }

        /// <summary>Editor stills: the rope coming down in front of you.</summary>
        public void PreviewPlaying()
        {
            phase = -0.7f;
            Pose();
            foreach (var r in plates) r.sharedMaterial = plateCue;
            scoreText.text = "17";
            infoText.text = "<color=#FF8FB1>LIVES 2</color>   ·   BEST 31";
        }
    }
}
