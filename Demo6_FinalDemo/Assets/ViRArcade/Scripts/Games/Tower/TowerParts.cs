using UnityEngine;
using UnityEngine.InputSystem;

namespace ViR.Tower
{
    public enum MiniPose { Idle, Walk, Climb, Jump, Tumble, Cheer, Hold, Throw }

    /// <summary>
    /// A player's avatar shrunk to a little figure on the tower (same face, hair, clothes and accessories),
    /// posed by swinging its arm and leg bones: walking, climbing, jumping, tumbling, cheering, throwing.
    /// </summary>
    public class TowerMini
    {
        public readonly Transform root;
        readonly AvatarRig rig;
        readonly Transform[] bones = new Transform[8];
        readonly Quaternion[] rest = new Quaternion[8];
        readonly Vector3[] axis = new Vector3[8];
        string look;
        readonly string defaultLook;
        static readonly string[] BoneNames = { "LeftUpperArm", "LeftLowerArm", "RightUpperArm", "RightLowerArm", "LeftUpperLeg", "LeftLowerLeg", "RightUpperLeg", "RightLowerLeg" };
        const int LUA = 0, LLA = 1, RUA = 2, RLA = 3, LUL = 4, LLL = 5, RUL = 6, RLL = 7;

        public TowerMini(VisualKit kit, Transform parent, string name, float height, EnvironmentId env)
        {
            root = VisualKit.Group(parent, name);
            rig = AvatarRig.Available ? AvatarRig.Create(kit, root, name + "_Avatar", tracked: false, env) : null;
            if (rig == null)
            {
                // No avatar model: a simple figure
                var m = kit.Surface(Palette.Cyan, Palette.Cyan * 0.2f, env, 0.6f, Color.white);
                VisualKit.Primitive(PrimitiveType.Capsule, root, "Body", new Vector3(0, height * 0.35f, 0), new Vector3(height * 0.35f, height * 0.35f, height * 0.25f), m);
                VisualKit.Primitive(PrimitiveType.Sphere, root, "Head", new Vector3(0, height * 0.82f, 0), Vector3.one * height * 0.3f, m);
                return;
            }
            defaultLook = rig.Export();
            var t = rig.root.transform;
            Transform head = null;
            foreach (var b in t.GetComponentsInChildren<Transform>(true))
            {
                if (b.name == "VR_Head") head = b;
                int i = System.Array.IndexOf(BoneNames, b.name.StartsWith("VR_") ? b.name.Substring(3) : "");
                if (i < 0) continue;
                bones[i] = b;
                rest[i] = b.localRotation;
                // The avatar's own sideways axis, in the bone's parent's frame: swinging about it moves a limb forward / back
                var parentRel = Quaternion.Inverse(t.rotation) * b.parent.rotation;
                axis[i] = Quaternion.Inverse(parentRel) * Vector3.right;
            }
            float headY = head != null ? t.InverseTransformPoint(head.position).y : 1.5f;
            t.localScale = Vector3.one * (height / Mathf.Max(0.3f, headY * 1.12f));
        }

        public bool Visible { set { if (root.gameObject.activeSelf != value) root.gameObject.SetActive(value); } }

        /// <summary>Dress it as a player (their exported look), or "" for the default look (a computer player).</summary>
        public void SetLook(string json, AvatarAppearance.Accessory botHat = AvatarAppearance.Accessory.none)
        {
            if (rig == null) return;
            string want = string.IsNullOrEmpty(json) ? "bot:" + botHat : json;
            if (want == look) return;
            look = want;
            if (!string.IsNullOrEmpty(json)) { rig.Import(json); return; }
            rig.Import(defaultLook);
            if (botHat != AvatarAppearance.Accessory.none && rig.appearance != null)
            {
                rig.appearance.Wear(botHat, true);
                rig.ApplyAppearance();
            }
        }

        void Swing(int i, float deg)
        {
            if (bones[i] != null) bones[i].localRotation = Quaternion.AngleAxis(deg, axis[i]) * rest[i];
        }

        /// <summary>Place and pose it. yaw 0 = facing you; phase drives walk / climb cycles; t = time in the pose.</summary>
        public void Pose(Vector3 localPos, float yaw, MiniPose pose, float phase, float t)
        {
            root.localPosition = localPos;
            // Knocked down: it topples over backwards (no spinning)
            root.localRotation = Quaternion.Euler(0, yaw, 0) * Quaternion.Euler(pose == MiniPose.Tumble ? -80f * Mathf.Clamp01(t / 0.3f) : 0f, 0, 0);
            float s = Mathf.Sin(phase), a = Mathf.Sin(phase);
            // Negative angles swing a limb forward (and up)
            switch (pose)
            {
                case MiniPose.Walk:
                    Swing(LUL, -30f * s); Swing(RUL, 30f * s);
                    Swing(LLL, 30f * Mathf.Max(0f, s)); Swing(RLL, 30f * Mathf.Max(0f, -s));
                    Swing(LUA, 26f * s); Swing(RUA, -26f * s);
                    Swing(LLA, -25f); Swing(RLA, -25f);
                    break;
                case MiniPose.Climb:
                    Swing(LUA, -160f + 22f * a); Swing(RUA, -160f - 22f * a);
                    Swing(LLA, -15f); Swing(RLA, -15f);
                    Swing(LUL, -15f - 40f * Mathf.Max(0f, a)); Swing(RUL, -15f - 40f * Mathf.Max(0f, -a));
                    Swing(LLL, 70f * Mathf.Max(0f, a)); Swing(RLL, 70f * Mathf.Max(0f, -a));
                    break;
                case MiniPose.Jump:
                    Swing(LUA, -150f); Swing(RUA, -150f); Swing(LLA, -10f); Swing(RLA, -10f);
                    Swing(LUL, -45f); Swing(RUL, -45f); Swing(LLL, 75f); Swing(RLL, 75f);
                    break;
                case MiniPose.Tumble:
                    Swing(LUA, -90f); Swing(RUA, -90f); Swing(LLA, 0f); Swing(RLA, 0f);
                    Swing(LUL, -20f); Swing(RUL, 20f); Swing(LLL, 20f); Swing(RLL, 20f);
                    break;
                case MiniPose.Cheer:
                    Swing(LUA, -165f + 15f * Mathf.Sin(t * 9f)); Swing(RUA, -165f - 15f * Mathf.Sin(t * 9f));
                    Swing(LLA, -20f); Swing(RLA, -20f);
                    Swing(LUL, 0f); Swing(RUL, 0f); Swing(LLL, 0f); Swing(RLL, 0f);
                    break;
                case MiniPose.Hold:
                    Swing(LUA, -170f); Swing(RUA, -170f); Swing(LLA, -30f); Swing(RLA, -30f);
                    Swing(LUL, 0f); Swing(RUL, 0f); Swing(LLL, 0f); Swing(RLL, 0f);
                    break;
                case MiniPose.Throw:
                {
                    float u = Mathf.Clamp01(t / 0.3f);
                    float arm = Mathf.Lerp(-170f, -50f, u);
                    Swing(LUA, arm); Swing(RUA, arm); Swing(LLA, -10f); Swing(RLA, -10f);
                    Swing(LUL, -15f * u); Swing(RUL, 10f * u); Swing(LLL, 10f); Swing(RLL, 0f);
                    break;
                }
                default: // Idle: a little sway
                    float w = Mathf.Sin(t * 2.2f) * 5f;
                    Swing(LUA, w); Swing(RUA, -w); Swing(LLA, -10f); Swing(RLA, -10f);
                    Swing(LUL, 0f); Swing(RUL, 0f); Swing(LLL, 0f); Swing(RLL, 0f);
                    break;
            }
        }
    }

    /// <summary>
    /// The climber's controls, from the body: the Wii Balance Board when it's sending readings, otherwise
    /// the headset (march in place, lean, hop), plus the keyboard in the editor.
    ///   • March in place: walk. Lean left or right while marching to choose the way.
    ///   • Lean forward while marching at a ladder: climb up. Lean back: climb down.
    ///   • Hop (or bounce): jump.
    /// </summary>
    public class TowerControls
    {
        public string Source { get; private set; } = "HEADSET";
        int dir = 1;
        int lastSteps = -1, lastHops = -1;
        float lastStepAt = -10f;
        // headset
        bool calibrated;
        Vector3 centre;
        float baseY, bobBase, prevY;
        int bobSide;
        readonly System.Collections.Generic.Queue<float> headSteps = new System.Collections.Generic.Queue<float>();
        float jumpReadyAt;

        /// <summary>Call when a round starts: where you're standing (machine space) is the centre.</summary>
        public void Calibrate(Vector3 head)
        {
            centre = head;
            baseY = bobBase = prevY = head.y;
            calibrated = true;
            headSteps.Clear();
        }

        /// <summary>
        /// This frame's input. head = your head in machine space (the machine's +Z faces you, so the tower's
        /// right is the machine's -X). now = Time.time.
        /// </summary>
        public TowerInput Read(Vector3 head, float now, float dt)
        {
            var input = new TowerInput();
            var board = BalanceBoard.Instance;
            if (board != null && board.Live && board.Motion.OnBoard) { Source = "BOARD"; ReadBoard(board.Motion, now, ref input); }
            else { Source = board != null && board.Live ? "BOARD (step on)" : "HEADSET"; ReadHead(head, now, dt, ref input); }
            ReadKeys(ref input);
            return input;
        }

        void ReadBoard(BoardMotion m, float now, ref TowerInput input)
        {
            if (lastSteps < 0) { lastSteps = m.Steps; lastHops = m.Hops; }
            if (m.Steps != lastSteps) { lastSteps = m.Steps; lastStepAt = now; }
            bool hop = m.Hops != lastHops;
            lastHops = m.Hops;
            float effort = now - lastStepAt < 0.7f ? Mathf.Clamp01(Mathf.Max(0.55f, m.Cadence / 1.8f)) : 0f;
            // Calibrated leans run -1..1 across your own reach; raw ones are a fraction of the board
            float side = m.Calibrated ? 0.22f : 0.1f, fwd = m.Calibrated ? 0.3f : 0.18f, back = m.Calibrated ? 0.32f : 0.2f;
            if (m.LeanX > side) dir = 1; else if (m.LeanX < -side) dir = -1;
            if (m.LeanY > fwd) input.climb = effort;
            else if (m.LeanY < -back) input.climb = -effort;
            else input.walk = dir * effort;
            input.jump = hop;
        }

        void ReadHead(Vector3 head, float now, float dt, ref TowerInput input)
        {
            if (!calibrated) Calibrate(head);
            // Marching in place bobs your head: each bob is a step
            bobBase = Mathf.Lerp(bobBase, head.y, Mathf.Clamp01(dt / 0.6f));
            float d = head.y - bobBase;
            int side = d > 0.006f ? 1 : d < -0.006f ? -1 : bobSide;
            if (side != bobSide && bobSide != 0) headSteps.Enqueue(now);
            bobSide = side;
            while (headSteps.Count > 0 && now - headSteps.Peek() > 1.2f) headSteps.Dequeue();
            float effort = headSteps.Count >= 2 ? Mathf.Clamp01(Mathf.Max(0.55f, headSteps.Count / 1.2f / 2.5f)) : 0f;
            // Lean: your head moves over (the tower's right is the machine's -X; forward is toward it, -Z)
            float side2 = -(head.x - centre.x), fwd = -(head.z - centre.z);
            if (side2 > 0.08f) dir = 1; else if (side2 < -0.08f) dir = -1;
            if (fwd > 0.1f) input.climb = Mathf.Max(effort, 0.6f);
            else if (fwd < -0.12f) input.climb = -Mathf.Max(effort, 0.6f);
            else input.walk = Mathf.Abs(side2) > 0.08f ? dir * Mathf.Max(effort, 0.6f) : dir * effort;
            // A hop: your head rises fast
            float vy = (head.y - prevY) / Mathf.Max(1e-3f, dt);
            prevY = head.y;
            if (vy > 0.75f && head.y > baseY + 0.03f && now >= jumpReadyAt) { input.jump = true; jumpReadyAt = now + 0.6f; }
            baseY = Mathf.Lerp(baseY, head.y, Mathf.Clamp01(dt / 3f));
        }

        void ReadKeys(ref TowerInput input)
        {
            var kb = Keyboard.current;
            if (kb == null) return;
            if (kb.aKey.isPressed) { input.walk = -1f; Source = "KEYS"; }
            if (kb.dKey.isPressed) { input.walk = 1f; Source = "KEYS"; }
            if (kb.wKey.isPressed) { input.climb = 1f; Source = "KEYS"; }
            if (kb.sKey.isPressed) { input.climb = -1f; Source = "KEYS"; }
            if (kb.spaceKey.wasPressedThisFrame) { input.jump = true; Source = "KEYS"; }
        }
    }

    /// <summary>
    /// What the boss throws, drawn the same at any size (the booth's little tower and the life-size one):
    /// child 0 a barrel, 1 a bouncy ball, 2 a fireball, 3 a spiky ball. Only one shows at a time.
    /// </summary>
    public static class TowerHazards
    {
        /// <param name="r">radius</param><param name="half">a barrel's half length (into the tower)</param>
        public static Transform Build(VisualKit kit, Transform parent, string name, float r, float half, EnvironmentId env)
        {
            var g = VisualKit.Group(parent, name);

            var barrel = VisualKit.Group(g, "Barrel");
            VisualKit.Primitive(PrimitiveType.Cylinder, barrel, "Body", Vector3.zero, new Vector3(r * 2f, half, r * 2f),
                kit.Surface(new Color(0.85f, 0.35f, 0.12f), new Color(0.2f, 0.06f, 0.01f), env, 0.8f, Palette.Warm), Quaternion.Euler(90, 0, 0));
            foreach (float z in new[] { -half * 0.6f, half * 0.6f })
                VisualKit.Primitive(PrimitiveType.Cylinder, barrel, "Band", new Vector3(0, 0, z), new Vector3(r * 2.08f, half * 0.1f, r * 2.08f), kit.Neon(Palette.Lemon, env, 1.4f), Quaternion.Euler(90, 0, 0));
            VisualKit.Box(barrel, "Stripe", new Vector3(0, r * 0.98f, 0), new Vector3(r * 0.33f, r * 0.15f, half * 1.95f), kit.Neon(Palette.White, env, 1.2f));

            // A bouncy ball: a big pink rubber ball with a white stripe round it (so you can see it spin)
            var ball = VisualKit.Group(g, "Bouncer");
            VisualKit.Primitive(PrimitiveType.Sphere, ball, "Ball", Vector3.zero, Vector3.one * r * 2.2f,
                kit.Surface(new Color(1f, 0.3f, 0.65f), new Color(0.3f, 0.03f, 0.15f), env, 1.2f, Palette.Pink));
            VisualKit.Primitive(PrimitiveType.Cylinder, ball, "Stripe", Vector3.zero, new Vector3(r * 2.25f, r * 0.12f, r * 2.25f), kit.Neon(Palette.White, env, 1.2f));
            VisualKit.Primitive(PrimitiveType.Cylinder, ball, "Stripe2", Vector3.zero, new Vector3(r * 2.25f, r * 0.12f, r * 2.25f), kit.Neon(Palette.Lemon, env, 1.2f), Quaternion.Euler(90, 0, 0));

            // A fireball: a hot core in a glow, with a flickering flame round it
            var fire = VisualKit.Group(g, "Fireball");
            VisualKit.Primitive(PrimitiveType.Sphere, fire, "Core", Vector3.zero, Vector3.one * r * 1.5f, kit.Neon(new Color(1f, 0.85f, 0.3f), env, 2.4f));
            VisualKit.Primitive(PrimitiveType.Sphere, fire, "Flame", Vector3.zero, Vector3.one * r * 2.1f, kit.Additive(new Color(1f, 0.35f, 0.05f), VisualKit.GlowShape.SoftCircle, env, 1.6f));
            kit.Halo(fire, Vector3.zero, r * 9f, new Color(1f, 0.45f, 0.1f), env, 1.2f);
            fire.gameObject.AddComponent<Pulse>().amount = 0.18f;

            // A spiky ball: dark steel with glowing red spikes all round
            var spiky = VisualKit.Group(g, "Spiky");
            VisualKit.Primitive(PrimitiveType.Sphere, spiky, "Ball", Vector3.zero, Vector3.one * r * 1.6f,
                kit.Surface(new Color(0.22f, 0.22f, 0.28f), Color.black, env, 1.2f, Palette.Warm));
            var spike = kit.Neon(new Color(1f, 0.2f, 0.25f), env, 1.6f);
            for (int i = 0; i < 14; i++)
            {
                // Spread the spikes round the ball (a golden-angle spiral)
                float yy = 1f - 2f * (i + 0.5f) / 14f, rr = Mathf.Sqrt(1f - yy * yy), th = i * 2.39996f;
                var dir = new Vector3(Mathf.Cos(th) * rr, yy, Mathf.Sin(th) * rr);
                VisualKit.Box(spiky, "Spike", dir * r * 0.95f, new Vector3(r * 0.22f, r * 0.22f, r * 0.75f), spike, Quaternion.LookRotation(dir) * Quaternion.Euler(0, 0, 45));
            }
            Show(g, TowerSim.Barrel);
            return g;
        }

        public static void Show(Transform v, int kind)
        {
            if (v == null) return;
            for (int i = 0; i < TowerSim.Kinds && i < v.childCount; i++)
            {
                var c = v.GetChild(i).gameObject;
                if (c.activeSelf != (i == kind)) c.SetActive(i == kind);
            }
        }

        /// <summary>The boss's next throw, picked at random (barrels most often; more of the nasty ones later in the round).</summary>
        public static int Pick(float progress)
        {
            float r = Random.value;
            float spiky = Mathf.Lerp(0.12f, 0.22f, progress), fire = Mathf.Lerp(0.12f, 0.2f, progress), bounce = 0.2f;
            if (r < spiky) return TowerSim.Spiky;
            if (r < spiky + fire) return TowerSim.Fireball;
            if (r < spiky + fire + bounce) return TowerSim.Bouncer;
            return TowerSim.Barrel;
        }
    }
}
