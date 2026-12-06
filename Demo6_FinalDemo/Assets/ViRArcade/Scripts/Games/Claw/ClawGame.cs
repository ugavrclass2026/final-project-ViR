using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace ViR.Claw
{
    /// <summary>
    /// PRIZE CLAW, on the big claw machine in the prize room. Press START on the deck to drop in a coin;
    /// its own tune starts. GRAB THE JOYSTICK (squeeze grip on the ball or the shaft) and lean it: the claw
    /// moves the way the stick leans. Press the big DROP button (or wait out the 25-second timer).
    ///
    /// It's real physics: the prizes are rigid bodies that tumble and pile up; the claw drops until it
    /// touches something, closes, and holds whatever's between its prongs with a joint whose strength
    /// depends on how centred and how big the grab is (and a little arcade luck). Lifting and swinging to
    /// the chute can break a weak grip. Anything that falls through the chute hole is yours: it comes out
    /// of the prize door. Some prizes are accessory capsules: win one and you're wearing it.
    ///
    /// Local space = the prize-room root (the machine faces +Z; you stand at about z 0.75, facing -Z).
    /// </summary>
    public class ClawGame : MonoBehaviour, IArcadeGame, IStartable, IHasStartButtons
    {
        const EnvironmentId Env = EnvironmentId.Claw;
        const float MoveTime = 25f, ClawSpeed = 0.28f, MaxLean = 28f, Accel = 1.2f;
        const float TopY = 2.2f, TipBelow = 0.47f;               // claw group height; grab point below it
        const float FloorY = 1.0f, PitX = 0.68f, PitZ = 0.58f, GlassTop = 2.42f;
        static readonly Vector2 MinXZ = new Vector2(-0.55f, -0.45f), MaxXZ = new Vector2(0.55f, 0.45f);
        // The chute hole is the front-right corner (as you see it): x < -0.35, z > 0.25
        const float HoleX = -0.35f, HoleZ = 0.25f;
        static readonly Vector3 Chute = new Vector3(-0.5f, TopY, 0.4f);
        static readonly Vector3 Door = new Vector3(-0.5f, 0.3f, 0.62f), Tray = new Vector3(-0.5f, 0.24f, 0.74f);
        static readonly Vector3 StickPivot = new Vector3(0.2f, 1.03f, 0.74f);   // front-left, under your left hand
        const float StickLen = 0.17f;

        enum Phase { Idle, Ready, Move, Drop, Close, Rise, Carry, Release, Result }
        Phase phase = Phase.Idle;
        float phaseTime, timeLeft;

        VisualKit kit;
        PlayerAvatars avatars;
        Transform machine, claw, grabPoint, cable, railX, railZ, stick;
        Renderer stickBallR;
        Material stickIdle, stickHot;
        Rigidbody grabBody;
        readonly List<Transform> uppers = new List<Transform>();
        readonly List<Rigidbody> prizes = new List<Rigidbody>();
        readonly Dictionary<Rigidbody, AvatarAppearance.Accessory> capsules = new Dictionary<Rigidbody, AvatarAppearance.Accessory>();
        PokeButton startButton, dropButton;
        public PokeButton[] StartButtons => startButton != null ? new[] { startButton } : null;
        TextMeshPro info, sign;
        AudioSource sfx, music, motor;
        AudioClip coinClip, dropClip, upClip, winClip, loseClip, grabClip, clunkClip;
        ClawIdleMover idle;
        GameContext ctx;
        bool paused;
        int holder = -1;                 // hand on the stick, or -1
        Vector3 clawVel;
        SpringJoint joint;
        Rigidbody held, won;
        float wonAnim = -1f;
        Vector3 wonFrom;
        int prizesWon;
        float freezeAt = -1f;
        bool physicsOn;
        Matrix4x4 lastMachinePose;   // where the machine was last frame, to carry awake prizes along when it moves
        bool haveMachinePose;
        readonly float[] rumbleUntil = new float[2];
        float ambienceWas = -1f;

        // ---------------------------------------------------------------- build

        public void Build(VisualKit k, Transform room, PlayerAvatars playerAvatars)
        {
            kit = k;
            avatars = playerAvatars;
            machine = room.Find("BigClawMachine");
            if (machine == null) { Debug.LogWarning("ViR: no claw machine in the prize room"); return; }
            claw = machine.Find("Claw");
            idle = claw.GetComponent<ClawIdleMover>();
            foreach (var t in claw.GetComponentsInChildren<Transform>(true)) if (t.name == "Upper") uppers.Add(t);
            foreach (var t in machine.GetComponentsInChildren<TextMeshPro>(true)) if (t.text == "PRIZE CLAW") sign = t;
            if (sign != null)
            {
                // Long messages ("YOU WON SUNGLASSES!") shrink to fit the sign instead of wrapping
                sign.textWrappingMode = TextWrappingModes.NoWrap;
                sign.enableAutoSizing = true;
                sign.fontSizeMax = sign.fontSize;
                sign.fontSizeMin = sign.fontSize * 0.35f;
            }

            // The grab point: a kinematic body between the prongs that held prizes hang from
            grabPoint = VisualKit.Group(claw, "GrabPoint", new Vector3(0, -TipBelow, 0));
            grabBody = grabPoint.gameObject.AddComponent<Rigidbody>();
            grabBody.isKinematic = true;
            grabBody.useGravity = false;

            BuildAudio();
            BuildCabinetPhysics();
            BuildPrizes();

            var chrome = kit.Surface(new Color(0.8f, 0.8f, 0.9f), Color.black, Env, 1.2f, Color.white);
            var dark = kit.Surface(new Color(0.08f, 0.04f, 0.12f), Color.black, Env, 0.7f, Palette.Pink);

            // Gantry: a rail each way that follows the claw, and a cable down to it
            railX = VisualKit.Box(machine, "RailX", Vector3.zero, new Vector3(1.3f, 0.025f, 0.035f), chrome).transform;
            railZ = VisualKit.Box(machine, "RailZ", Vector3.zero, new Vector3(0.035f, 0.025f, 1.1f), chrome).transform;
            cable = VisualKit.Primitive(PrimitiveType.Cylinder, machine, "Cable", Vector3.zero, new Vector3(0.008f, 0.1f, 0.008f), chrome).transform;

            // Chute: a clear box in the front-right corner, down to a prize door
            VisualKit.Box(machine, "Chute", new Vector3(Chute.x, 1.2f, Chute.z), new Vector3(0.3f, 0.4f, 0.3f),
                kit.Glass(Palette.WithAlpha(Palette.Lemon, 0.08f), Palette.Lemon, Env, 1f));
            kit.NeonFrame(VisualKit.Group(machine, "ChuteRim", new Vector3(Chute.x, 1.4f, Chute.z), Quaternion.Euler(90, 0, 0)), Vector3.zero, 0.3f, 0.3f, Palette.Lemon, Env, 0.012f);
            VisualKit.Box(machine, "PrizeDoor", new Vector3(Door.x, Door.y, 0.605f), new Vector3(0.3f, 0.26f, 0.01f), dark);
            kit.NeonFrame(VisualKit.Group(machine, "DoorFrame", new Vector3(Door.x, Door.y, 0.612f), Quaternion.Euler(0, 180, 0)), Vector3.zero, 0.3f, 0.26f, Palette.Mint, Env, 0.01f);
            VisualKit.Box(machine, "PrizeTray", new Vector3(Tray.x, 0.17f, 0.72f), new Vector3(0.34f, 0.04f, 0.24f), dark);
            var push = VisualKit.Text(machine, "PRIZE", new Vector3(Door.x, Door.y + 0.18f, 0.612f), 0.035f, Palette.Mint, 0.3f, true);
            push.transform.localRotation = Quaternion.Euler(0, 180, 0);

            // Control deck in front of the glass: joystick on your left, START in the middle, DROP on your right
            var deck = VisualKit.Group(machine, "ControlDeck", new Vector3(0, 1.0f, 0.74f));
            VisualKit.Box(deck, "Deck", Vector3.zero, new Vector3(0.8f, 0.06f, 0.3f), dark);
            kit.NeonTube(deck, new Vector3(-0.4f, 0.032f, 0.15f), new Vector3(0.4f, 0.032f, 0.15f), Palette.Pink, Env, 0.01f, halo: false);
            VisualKit.Box(deck, "Front", new Vector3(0, -0.2f, 0.13f), new Vector3(0.8f, 0.36f, 0.04f), dark);
            stick = VisualKit.Group(machine, "Joystick", StickPivot);
            VisualKit.Primitive(PrimitiveType.Sphere, machine, "StickBoot", StickPivot, new Vector3(0.07f, 0.03f, 0.07f), dark);
            VisualKit.Primitive(PrimitiveType.Cylinder, stick, "Shaft", new Vector3(0, StickLen * 0.5f, 0), new Vector3(0.022f, StickLen * 0.5f, 0.022f), chrome);
            stickIdle = kit.Surface(Palette.Pink, Palette.Pink * 0.5f, Env, 1f, Color.white);
            stickHot = kit.Neon(Palette.Pink, Env, 2.2f);
            stickBallR = VisualKit.Primitive(PrimitiveType.Sphere, stick, "Ball", new Vector3(0, StickLen, 0), Vector3.one * 0.065f, stickIdle).GetComponent<Renderer>();
            var stickTag = VisualKit.Text(deck, "GRAB + LEAN", new Vector3(0.2f, 0.033f, 0.1f), 0.018f, Palette.Pink, 0.25f, true);
            stickTag.transform.localRotation = Quaternion.Euler(90, 180, 0);

            startButton = StartButton.Build(kit, deck, new Vector3(0, 0.05f, 0.02f), Quaternion.identity, Env, Palette.Mint, "START");

            // DROP: a big red arcade dome on a ring
            VisualKit.Primitive(PrimitiveType.Cylinder, deck, "DropBezel", new Vector3(-0.22f, 0.033f, 0), new Vector3(0.12f, 0.004f, 0.12f), chrome);
            var btn = VisualKit.Primitive(PrimitiveType.Sphere, deck, "Button_DROP", new Vector3(-0.22f, 0.04f, 0), new Vector3(0.1f, 0.05f, 0.1f), kit.Neon(new Color(1f, 0.25f, 0.2f), Env, 1.3f));
            dropButton = btn.AddComponent<PokeButton>();
            dropButton.radius = 0.065f;
            var dropLabel = VisualKit.Text(deck, "DROP", new Vector3(-0.22f, 0.034f, 0.09f), 0.024f, Palette.White, 0.2f, true, Palette.Warm);
            dropLabel.transform.localRotation = Quaternion.Euler(90, 180, 0);
            dropButton.label = dropLabel;
            dropButton.Pressed += () => { if (ctx != null && phase == Phase.Move) DoDrop(); };

            // Status on the deck's front panel
            info = VisualKit.Text(machine, "", new Vector3(0, 0.88f, 0.896f), 0.032f, Palette.White, 0.76f, true, Palette.Pink);
            info.transform.localRotation = Quaternion.Euler(0, 180, 0);

            SetProngs(30f);
            ShowAttract();
        }

        void BuildAudio()
        {
            sfx = gameObject.AddComponent<AudioSource>();
            Spatial(sfx);
            music = gameObject.AddComponent<AudioSource>();
            Spatial(music);
            music.loop = true;
            music.clip = ClawAudio.Tune();
            music.volume = 0.45f;
            motor = gameObject.AddComponent<AudioSource>();
            Spatial(motor);
            motor.loop = true;
            motor.clip = ClawAudio.Motor();
            motor.volume = 0f;
            coinClip = Mini.MiniAudio.Arp(new[] { 84, 91 }, 0.06f);
            dropClip = ClawAudio.Slide(78, 60, 0.6f);
            upClip = ClawAudio.Slide(60, 76, 0.6f);
            winClip = Mini.MiniAudio.Arp(new[] { 72, 76, 79, 84, 88, 91, 96 }, 0.08f);
            loseClip = Mini.MiniAudio.Arp(new[] { 67, 63, 60, 55 }, 0.16f);
            grabClip = Mini.MiniAudio.Tone(64, 0.12f, 18f);
            clunkClip = Mini.MiniAudio.Bonk();
        }

        void Spatial(AudioSource s)
        {
            s.playOnAwake = false;
            s.spatialBlend = 0.85f;
            s.rolloffMode = AudioRolloffMode.Linear;
            s.minDistance = 1.5f;
            s.maxDistance = 8f;
            s.dopplerLevel = 0f;
        }

        // ---------------------------------------------------------------- physics setup

        void Wall(string name, Vector3 center, Vector3 size)
        {
            var go = new GameObject(name);
            go.transform.SetParent(machine, false);
            go.transform.localPosition = center;
            go.AddComponent<BoxCollider>().size = size;
        }

        /// <summary>The pit floor (with the chute hole), the glass, the chute walls and the lid, as colliders.</summary>
        void BuildCabinetPhysics()
        {
            const float t = 0.1f;
            // Floor: everything except the hole in the front-right corner
            Wall("Floor", new Vector3(0, FloorY - t * 0.5f, (-PitZ + HoleZ) * 0.5f), new Vector3(PitX * 2f, t, HoleZ + PitZ));
            Wall("FloorFront", new Vector3((HoleX + PitX) * 0.5f, FloorY - t * 0.5f, (HoleZ + PitZ) * 0.5f), new Vector3(PitX - HoleX, t, PitZ - HoleZ));
            float h = GlassTop - FloorY, cy = (GlassTop + FloorY) * 0.5f;
            Wall("GlassL", new Vector3(-PitX - t * 0.5f, cy, 0), new Vector3(t, h, PitZ * 2f));
            Wall("GlassR", new Vector3(PitX + t * 0.5f, cy, 0), new Vector3(t, h, PitZ * 2f));
            Wall("GlassB", new Vector3(0, cy, -PitZ - t * 0.5f), new Vector3(PitX * 2f, h, t));
            Wall("GlassF", new Vector3(0, cy, PitZ + t * 0.5f), new Vector3(PitX * 2f, h, t));
            Wall("Lid", new Vector3(0, GlassTop + t * 0.5f, 0), new Vector3(PitX * 2f, t, PitZ * 2f));
            // The chute's two inner walls (the outer two are the glass), up to 1.4 m
            Wall("ChuteWallX", new Vector3(HoleX + 0.01f, 1.2f, (HoleZ + PitZ) * 0.5f), new Vector3(0.02f, 0.4f, PitZ - HoleZ));
            Wall("ChuteWallZ", new Vector3((HoleX - PitX) * 0.5f, 1.2f, HoleZ - 0.01f), new Vector3(PitX - (-HoleX), 0.4f, 0.02f));
        }

        void BuildPrizes()
        {
            foreach (Transform t in machine)
            {
                if (t.name != "Prize") continue;
                var p = t.localPosition;
                if (InHole(p, 0.08f)) p.x = HoleX + 0.12f;  // keep the chute corner clear
                t.localPosition = p;
                if (t.GetComponent<Collider>() == null) t.gameObject.AddComponent<BoxCollider>();
                prizes.Add(MakeBody(t.gameObject, 0.25f));
            }
            // Accessory capsules: win one and you're wearing it
            var accs = new[] { AvatarAppearance.Accessory.headband, AvatarAppearance.Accessory.glasses, AvatarAppearance.Accessory.sunglasses,
                               AvatarAppearance.Accessory.bow, AvatarAppearance.Accessory.partyhat };
            var cols = new[] { Palette.Pink, Palette.Cyan, Palette.Lemon, Palette.Mint, Palette.Purple };
            var rng = new System.Random(5);
            for (int i = 0; i < accs.Length; i++)
            {
                var pos = new Vector3(-0.4f + i * 0.2f + (float)rng.NextDouble() * 0.06f, FloorY + 0.056f, (float)rng.NextDouble() * 0.5f - 0.35f); // resting on the pit floor
                var cap = BuildCapsule(accs[i], cols[i], pos);
                capsules[cap] = accs[i];
                prizes.Add(cap);
            }
            SetPhysics(false);
        }

        Rigidbody MakeBody(GameObject go, float mass)
        {
            var rb = go.AddComponent<Rigidbody>();
            rb.mass = mass;
            rb.linearDamping = 0.3f;
            rb.angularDamping = 0.8f;
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            rb.sleepThreshold = 0.02f;
            var col = go.GetComponent<Collider>();
            if (col != null) col.material = new PhysicsMaterial("Plush") { dynamicFriction = 0.8f, staticFriction = 0.9f, bounciness = 0.05f };
            return rb;
        }

        /// <summary>A gacha capsule: a coloured bottom half, a clear top half and the accessory's name inside.</summary>
        Rigidbody BuildCapsule(AvatarAppearance.Accessory acc, Color col, Vector3 pos)
        {
            const float r = 0.055f;
            var go = new GameObject("Capsule_" + acc);
            go.transform.SetParent(machine, false);
            go.transform.localPosition = pos;
            VisualKit.Primitive(PrimitiveType.Sphere, go.transform, "Shell", Vector3.zero, Vector3.one * r * 2f, kit.Glass(Palette.WithAlpha(Color.white, 0.25f), col, Env, 1.2f));
            VisualKit.Primitive(PrimitiveType.Sphere, go.transform, "Bottom", new Vector3(0, -r * 0.35f, 0), new Vector3(r * 1.96f, r * 1.3f, r * 1.96f), kit.Surface(col, col * 0.35f, Env, 0.9f, Color.white));
            VisualKit.Primitive(PrimitiveType.Cylinder, go.transform, "Band", Vector3.zero, new Vector3(r * 2.04f, 0.004f, r * 2.04f), kit.Neon(Palette.White, Env, 1f));
            var label = VisualKit.Text(go.transform, acc.ToString().ToUpper(), new Vector3(0, r * 0.25f, r * 0.75f), 0.014f, Palette.White, 0.12f, true, col);
            label.transform.localRotation = Quaternion.Euler(0, 180, 0);
            go.AddComponent<SphereCollider>().radius = r;
            return MakeBody(go, 0.12f);
        }

        static bool InHole(Vector3 p, float margin = 0f) => p.x < HoleX + margin && p.z > HoleZ - margin;

        /// <summary>Prizes only simulate while the machine is in use (and a moment after): otherwise they're frozen.</summary>
        void SetPhysics(bool on)
        {
            physicsOn = on;
            foreach (var rb in prizes)
            {
                if (rb == null || rb == won) continue;
                rb.isKinematic = !on;
                // Frozen prizes just ride along in the machine. Interpolation would keep pulling them back to where
                // the physics last saw them, so it's only on while they simulate.
                rb.interpolation = on ? RigidbodyInterpolation.Interpolate : RigidbodyInterpolation.None;
                if (on) rb.WakeUp();
            }
        }

        // ---------------------------------------------------------------- IArcadeGame

        public void Begin(GameContext c)
        {
            if (machine == null) return;
            ctx = c;
            paused = false;
            if (idle != null) idle.enabled = false;
            clawVel = Vector3.zero;
            if (ctx.environment != null && ctx.environment.ambience != null)
            {
                ambienceWas = ctx.environment.ambienceVolume;
                ctx.environment.ambienceVolume = 0f;
                ctx.environment.ambience.volume = 0f; // the machine plays its own tune
            }
            Go(Phase.Ready);
        }

        public void SetPaused(bool p) => paused = p;

        /// <summary>START on the deck: drop in a coin.</summary>
        public void StartPressed()
        {
            if (ctx == null || paused) return;
            if (phase != Phase.Ready && phase != Phase.Result) return;
            ReturnWonPrize();
            SetPhysics(true);
            freezeAt = -1f;
            sfx.PlayOneShot(coinClip, 0.6f);
            if (!music.isPlaying) music.Play();
            timeLeft = MoveTime;
            if (sign != null) sign.text = "PRIZE CLAW";
            Go(Phase.Move);
        }

        public void End()
        {
            Release();
            holder = -1;
            stick.localRotation = Quaternion.identity;
            SetProngs(30f);
            music.Stop();
            motor.volume = 0f;
            if (idle != null) { claw.localPosition = new Vector3(0, TopY, 0); idle.enabled = true; }
            if (ctx?.environment != null && ambienceWas >= 0f)
            {
                ctx.environment.ambienceVolume = ambienceWas;
                if (ctx.environment.ambience != null) ctx.environment.ambience.volume = ambienceWas;
            }
            ctx = null;
            phase = Phase.Idle;
            freezeAt = Time.time + 3f; // let things settle, then freeze
            ShowAttract();
            for (int h = 0; h < 2; h++) Rumble(h, 0f, 0f);
        }

        public void Tick()
        {
            if (ctx == null || paused || machine == null) return;
            float dt = Time.deltaTime;
            phaseTime += dt;
            Vector2 lean = Stick();
            Vector3 p = claw.localPosition;
            Vector3 want = Vector3.zero;

            switch (phase)
            {
                case Phase.Ready:
                    info.text = "Press START to drop in a coin";
                    break;
                case Phase.Move:
                    timeLeft -= dt;
                    want = new Vector3(lean.x, 0, lean.y) * ClawSpeed;
                    info.text = holder < 0
                        ? $"Grab the joystick and lean it  ·  {Mathf.CeilToInt(timeLeft)}"
                        : $"Press DROP when you're lined up  ·  {Mathf.CeilToInt(timeLeft)}";
                    if (holder >= 0 && lean.sqrMagnitude > 0.04f) Rumble(holder, 0.12f, 0.05f);
                    if (timeLeft <= 0f) DoDrop();
                    break;
                case Phase.Drop:
                    SetProngs(Mathf.Lerp(30f, 50f, phaseTime / 0.3f));
                    want = Vector3.down * 0.3f;
                    // Stop on whatever the prongs touch (a prize, or the floor)
                    if (phaseTime > 0.2f && (Touching() || p.y - TipBelow < FloorY + 0.03f)) { clawVel = Vector3.zero; Go(Phase.Close); }
                    break;
                case Phase.Close:
                    SetProngs(Mathf.Lerp(50f, 14f, phaseTime / 0.6f));
                    if (phaseTime >= 0.6f) { TryGrab(); sfx.PlayOneShot(upClip, 0.4f); Go(Phase.Rise); }
                    break;
                case Phase.Rise:
                    want = Vector3.up * 0.28f;
                    if (p.y >= TopY) { p.y = TopY; clawVel.y = 0f; Go(Phase.Carry); }
                    break;
                case Phase.Carry:
                    Vector3 to = new Vector3(Chute.x - p.x, 0, Chute.z - p.z);
                    want = to.normalized * Mathf.Min(ClawSpeed, to.magnitude * 2f);
                    if (to.magnitude < 0.005f) { clawVel = Vector3.zero; Go(Phase.Release); }
                    break;
                case Phase.Release:
                    SetProngs(Mathf.Lerp(14f, 42f, phaseTime / 0.3f));
                    if (phaseTime > 0.15f) Release();
                    if (phaseTime > 2.2f) Finish();
                    break;
                case Phase.Result:
                    SetProngs(Mathf.MoveTowards(uppers.Count > 0 ? uppers[0].localEulerAngles.z : 30f, 30f, 40f * dt));
                    info.text = "Press START to play again";
                    break;
            }

            // Smooth motion: the claw speeds up and slows down (a jerk would shake prizes loose unfairly)
            clawVel = Vector3.MoveTowards(clawVel, want, Accel * dt);
            p += clawVel * dt;
            p.x = Mathf.Clamp(p.x, MinXZ.x, MaxXZ.x);
            p.z = Mathf.Clamp(p.z, MinXZ.y, MaxXZ.y);
            p.y = Mathf.Min(p.y, TopY);
            claw.localPosition = p;
            motor.volume = Mathf.Clamp01(clawVel.magnitude / ClawSpeed) * 0.35f;
            motor.pitch = clawVel.y > 0.02f ? 1.15f : clawVel.y < -0.02f ? 0.85f : 1f;
            if (!motor.isPlaying && motor.volume > 0f) motor.Play();

            // A held prize that slipped (the joint broke)
            if (held != null && joint == null) { sfx.PlayOneShot(loseClip, 0.35f); held = null; }
            UpdateGantry();
            for (int h = 0; h < 2; h++)
                if (rumbleUntil[h] > 0 && Time.time > rumbleUntil[h]) Rumble(h, 0f, 0f);
        }

        /// <summary>
        /// You never move in the arcade: the world moves around you (Locomotion), and the machine with it. Physics
        /// keeps awake prizes where they are in the room, so after any move this carries them along with the machine.
        /// Runs after Update, when hops and rides have moved the world.
        /// </summary>
        void LateUpdate()
        {
            if (machine == null || !Application.isPlaying) return;
            Matrix4x4 now = machine.localToWorldMatrix;
            if (haveMachinePose && now != lastMachinePose)
            {
                Matrix4x4 delta = now * lastMachinePose.inverse;
                Quaternion turn = delta.rotation;
                foreach (var rb in prizes)
                {
                    if (rb == null || rb.isKinematic) continue;   // kinematic ones already follow their parent
                    Vector3 pos = delta.MultiplyPoint3x4(rb.position);
                    Quaternion rot = turn * rb.rotation;
                    rb.position = pos;
                    rb.rotation = rot;
                    rb.transform.SetPositionAndRotation(pos, rot);
                    rb.linearVelocity = turn * rb.linearVelocity;
                    rb.angularVelocity = turn * rb.angularVelocity;
                }
            }
            lastMachinePose = now;
            haveMachinePose = true;
        }

        void Update()
        {
            if (machine == null) return;
            if (!Application.isPlaying) return;
            // Prizes that fall through the chute hole are won (even one you knocked in)
            if (physicsOn)
                foreach (var rb in prizes)
                {
                    if (rb == null || rb == won || rb.isKinematic) continue;
                    Vector3 lp = machine.InverseTransformPoint(rb.position);
                    if (lp.y < FloorY - 0.12f && InHole(lp)) Captured(rb);
                    else if (lp.y < 0.3f) Restock(rb); // fell out somewhere it shouldn't: put it back
                }
            if (won != null && wonAnim >= 0f) AnimateWon();
            if (freezeAt > 0f && Time.time > freezeAt && ctx == null) { SetPhysics(false); freezeAt = -1f; }
            if (ctx == null && railX != null) UpdateGantry();
        }

        // ---------------------------------------------------------------- the stick

        /// <summary>Squeeze grip on the joystick (ball or shaft) to hold it; leaning it returns how far it leans (-1..1 in x and z).</summary>
        Vector2 Stick()
        {
            var ht = HandTracking.Instance;
            if (ht == null) { holder = -1; stick.localRotation = Quaternion.identity; return Vector2.zero; }
            if (holder >= 0)
            {
                var s = ht.Get((HandSide)holder);
                if (!s.tracked || s.grip < 0.3f) holder = -1;
            }
            bool near = false;
            for (int h = 0; h < 2 && holder < 0; h++)
            {
                var s = ht.Get((HandSide)h);
                if (!s.tracked) continue;
                Vector3 hand = machine.InverseTransformPoint(s.palm);
                Vector3 top = StickPivot + stick.localRotation * Vector3.up * StickLen;
                bool close = DistanceToSegment(hand, StickPivot, top) < 0.12f;
                near |= close;
                if (close && s.grip > 0.6f)
                {
                    holder = h;
                    sfx.PlayOneShot(grabClip, 0.4f);
                    Rumble(h, 0.5f, 0.06f);
                }
            }
            stickBallR.sharedMaterial = holder >= 0 || near ? stickHot : stickIdle;
            if (holder < 0)
            {
                stick.localRotation = Quaternion.Slerp(stick.localRotation, Quaternion.identity, Time.deltaTime * 12f);
                return Vector2.zero;
            }
            Vector3 d = machine.InverseTransformPoint(ht.Get((HandSide)holder).palm) - StickPivot;
            if (d.y < 0.02f) d.y = 0.02f;
            var rot = Quaternion.FromToRotation(Vector3.up, d.normalized);
            float ang = Vector3.Angle(Vector3.up, d);
            if (ang > MaxLean) rot = Quaternion.Slerp(Quaternion.identity, rot, MaxLean / ang);
            stick.localRotation = rot;
            Vector3 tip = rot * Vector3.up;
            var lean = new Vector2(tip.x, tip.z) / Mathf.Sin(MaxLean * Mathf.Deg2Rad);
            if (lean.magnitude < 0.2f) return Vector2.zero; // dead zone
            return Vector2.ClampMagnitude(lean, 1f);
        }

        static float DistanceToSegment(Vector3 p, Vector3 a, Vector3 b)
        {
            Vector3 ab = b - a;
            float t = Mathf.Clamp01(Vector3.Dot(p - a, ab) / Mathf.Max(1e-6f, ab.sqrMagnitude));
            return Vector3.Distance(p, a + ab * t);
        }

        // ---------------------------------------------------------------- the claw

        void Go(Phase p)
        {
            phase = p;
            phaseTime = 0f;
        }

        void DoDrop()
        {
            sfx.PlayOneShot(dropClip, 0.6f);
            info.text = "Dropping...";
            if (holder >= 0) Rumble(holder, 0.7f, 0.1f);
            clawVel = Vector3.zero;
            Go(Phase.Drop);
        }

        bool Touching() => Physics.CheckSphere(grabPoint.position, 0.05f, ~0, QueryTriggerInteraction.Ignore);

        /// <summary>
        /// The prongs have closed: whatever is between them hangs from the claw on a spring joint. How hard it
        /// holds depends on how centred the grab is and how big the prize is, times a little arcade luck.
        /// </summary>
        void TryGrab()
        {
            Rigidbody best = null;
            float bestD = 0.11f;
            foreach (var col in Physics.OverlapSphere(grabPoint.position, 0.11f, ~0, QueryTriggerInteraction.Ignore))
            {
                var rb = col.attachedRigidbody;
                if (rb == null || rb.isKinematic || !prizes.Contains(rb)) continue;
                Vector3 c = col.bounds.center - grabPoint.position; c.y = 0;
                if (c.magnitude < bestD) { bestD = c.magnitude; best = rb; }
            }
            if (best == null) { sfx.PlayOneShot(clunkClip, 0.3f); return; }

            var bounds = best.GetComponent<Collider>().bounds;
            float size = Mathf.Max(bounds.size.x, bounds.size.z);
            float centred = 1f - bestD / 0.11f;
            float fit = size < 0.06f ? 0.6f : size > 0.24f ? 0.45f : 1f;
            float luck = Random.Range(0.8f, 1.2f);
            float strength = Mathf.Clamp01(centred * fit) * luck;
            float weight = best.mass * Physics.gravity.magnitude;

            joint = best.gameObject.AddComponent<SpringJoint>();
            joint.connectedBody = grabBody;
            joint.autoConfigureConnectedAnchor = false;
            joint.anchor = best.transform.InverseTransformPoint(new Vector3(bounds.center.x, bounds.max.y - 0.01f, bounds.center.z));
            joint.connectedAnchor = Vector3.zero;
            joint.spring = 900f * best.mass;
            joint.damper = 18f * best.mass;
            joint.maxDistance = 0.015f;
            joint.breakForce = weight * (1.05f + 2.6f * strength);
            joint.breakTorque = Mathf.Infinity;
            joint.enableCollision = false;
            held = best;
            SetProngs(24f);
            sfx.PlayOneShot(grabClip, 0.5f);
        }

        void Release()
        {
            if (joint != null) Destroy(joint);
            joint = null;
            held = null;
        }

        void Captured(Rigidbody rb)
        {
            if (joint != null && held == rb) Release();
            if (won != null && won != rb) ReturnWonPrize(); // only one prize in the tray at a time
            won = rb;
            rb.isKinematic = true;
            wonFrom = machine.InverseTransformPoint(rb.position);
            wonAnim = 0f;
            sfx.PlayOneShot(clunkClip, 0.5f);
        }

        /// <summary>The won prize drops down the chute and slides out of the prize door onto the tray.</summary>
        void AnimateWon()
        {
            wonAnim += Time.deltaTime;
            float u = Mathf.Clamp01(wonAnim / 0.8f);
            Vector3 bottom = new Vector3(Chute.x, Door.y, Chute.z);
            Vector3 p = u < 0.6f ? Vector3.Lerp(wonFrom, bottom, (u / 0.6f) * (u / 0.6f)) : Vector3.Lerp(bottom, Tray, (u - 0.6f) / 0.4f);
            won.transform.localPosition = p;
            if (u >= 1f) wonAnim = -1f;
        }

        void Finish()
        {
            bool gotOne = won != null;
            if (gotOne)
            {
                prizesWon++;
                sfx.PlayOneShot(winClip, 0.8f);
                string what = "A PRIZE";
                if (capsules.TryGetValue(won, out var acc))
                {
                    what = acc.ToString().ToUpper();
                    avatars?.ChangeLook(a => a.Wear(acc, true)); // you're wearing it now
                }
                if (sign != null) sign.text = "YOU WON " + what + "!";
                for (int h = 0; h < 2; h++) Rumble(h, 0.8f, 0.25f);
            }
            else
            {
                sfx.PlayOneShot(loseClip, 0.5f);
                if (sign != null) sign.text = "SO CLOSE!";
            }
            Go(Phase.Result);
        }

        /// <summary>Back into the pit, dropped in from above.</summary>
        void Restock(Rigidbody rb)
        {
            if (rb == null) return;
            rb.isKinematic = false;
            rb.transform.localPosition = new Vector3(Random.Range(-0.4f, 0.5f), FloorY + 0.5f, Random.Range(-0.45f, 0.1f));
            rb.transform.localRotation = Random.rotation;
            rb.linearVelocity = rb.angularVelocity = Vector3.zero;
            if (!physicsOn) rb.isKinematic = true;
        }

        void ReturnWonPrize()
        {
            if (won == null) return;
            var w = won;
            won = null;
            wonAnim = -1f;
            Restock(w);
        }

        void SetProngs(float angle)
        {
            foreach (var u in uppers) u.localRotation = Quaternion.Euler(0, 0, angle);
        }

        void UpdateGantry()
        {
            Vector3 p = claw.localPosition;
            railX.localPosition = new Vector3(0, 2.38f, p.z);
            railZ.localPosition = new Vector3(p.x, 2.36f, 0);
            float len = Mathf.Max(0.01f, 2.36f - p.y);
            cable.localPosition = new Vector3(p.x, p.y + len * 0.5f, p.z);
            cable.localScale = new Vector3(0.008f, len * 0.5f, 0.008f);
        }

        void ShowAttract()
        {
            if (info == null) return;
            info.text = prizesWon > 0 ? $"PRIZES WON: {prizesWon}  ·  Press START" : "Press START to play";
            if (sign != null) sign.text = "PRIZE CLAW";
            if (railX != null) UpdateGantry();
        }

        void Rumble(int h, float amp, float seconds)
        {
            var s = HandTracking.Instance != null ? HandTracking.Instance.Get((HandSide)h) : default;
            if (!s.isController) return;
            var c = h == 0 ? OVRInput.Controller.LTouch : OVRInput.Controller.RTouch;
            OVRInput.SetControllerVibration(amp > 0 ? 0.5f : 0f, amp, c);
            rumbleUntil[h] = amp > 0 ? Time.time + seconds : 0f;
        }

        // ---------------------------------------------------------------- editor previews

        public Transform Machine => machine;

        /// <summary>Editor stills: mid-game, the stick leaned and the claw lowered over a prize.</summary>
        public void Preview()
        {
            if (machine == null) return;
            if (idle != null) idle.enabled = false;
            var target = prizes.Count > 0 ? prizes[prizes.Count / 2].transform.localPosition : Vector3.zero;
            claw.localPosition = new Vector3(target.x, 1.85f, target.z);
            SetProngs(45f);
            stick.localRotation = Quaternion.Euler(-18f, 0, 14f);
            info.text = "Press DROP when you're lined up  ·  14";
            UpdateGantry();
        }
    }

    /// <summary>The claw machine's own sounds: a bouncy little tune, the gantry motor, and up/down slides.</summary>
    public static class ClawAudio
    {
        const int SR = 22050;

        /// <summary>An 8-bar music-box tune in C, 132 BPM, that loops seamlessly.</summary>
        public static AudioClip Tune()
        {
            int[] melody = { 72, 76, 79, 76, 77, 81, 79, 77, 76, 79, 84, 79, 77, 74, 72, -1,
                             72, 76, 79, 81, 79, 77, 76, 74, 76, 77, 79, 77, 74, 71, 72, -1 };
            int[] bass = { 48, 48, 53, 53, 55, 55, 48, 48 };
            float beat = 60f / 132f, step = beat * 0.5f;
            float len = melody.Length * step;
            return Mini.MiniAudio.Make("ClawTune", len, t =>
            {
                int i = Mathf.Min(melody.Length - 1, (int)(t / step));
                float lt = t - i * step;
                float v = 0f;
                if (melody[i] > 0)
                {
                    float f = Mini.MiniAudio.Midi(melody[i]);
                    v += 0.22f * (Mathf.Sin(2 * Mathf.PI * f * t) + 0.3f * Mathf.Sin(6 * Mathf.PI * f * t)) * Mathf.Exp(-lt * 7f);
                }
                int b = Mathf.Min(bass.Length - 1, (int)(t / (beat * 2f)));
                float bt = t - b * beat * 2f;
                float bf = Mini.MiniAudio.Midi(bass[b]);
                v += 0.16f * Mathf.Sign(Mathf.Sin(2 * Mathf.PI * bf * t)) * Mathf.Exp(-bt * 3f) * 0.5f;
                // off-beat tick
                float ot = (t + beat * 0.5f) % beat;
                v += 0.05f * (Mathf.PerlinNoise(t * 4000f, 0.3f) - 0.5f) * Mathf.Exp(-ot * 60f);
                return v;
            });
        }

        /// <summary>The gantry motor: a soft buzzing hum (loops).</summary>
        public static AudioClip Motor() => Mini.MiniAudio.Make("ClawMotor", 0.5f, t =>
            0.18f * (Mathf.Repeat(t * 110f, 1f) * 2f - 1f) * 0.6f + 0.1f * Mathf.Sin(2 * Mathf.PI * 220f * t) + 0.03f * (Mathf.PerlinNoise(t * 900f, 0f) - 0.5f));

        /// <summary>A pitch slide from one note to another (down when dropping, up when lifting).</summary>
        public static AudioClip Slide(int from, int to, float seconds) => Mini.MiniAudio.Make("ClawSlide", seconds, t =>
        {
            float u = t / seconds;
            float f = Mini.MiniAudio.Midi(from) * Mathf.Pow(2f, (to - from) * u / 12f);
            return 0.25f * Mathf.Sin(2 * Mathf.PI * f * t) * Mathf.Clamp01((1f - u) * 6f) * Mathf.Clamp01(t * 80f);
        });
    }
}
