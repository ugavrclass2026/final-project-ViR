using System.Collections.Generic;
using TMPro;
using UnityEngine;
using ViR.Tower;

namespace ViR.Claw
{
    /// <summary>
    /// PRIZE CLAW, on the big claw machine in the prize room. Press START on the deck to drop in a coin;
    /// its own tune starts. GRAB THE JOYSTICK (squeeze grip on the ball or the shaft) and lean it: the claw
    /// moves the way the stick leans. Press the big DROP button (or wait out the 25-second timer).
    ///
    /// It's real physics: the prizes are rigid bodies that rest in a pile (laid out so nothing starts
    /// inside anything else). The claw drops with its prongs open until its palm or a prong lands on
    /// something, then each prong closes until it touches the prize and stops there: it wraps round it.
    /// Two or three prongs on a prize lift it; how centred and how deep the wrap is (and a little arcade
    /// luck) decides whether it holds all the way or slips out on the way up. Anything that falls through
    /// the chute hole is yours: it comes out of the prize door, glowing, and you can pick it up.
    /// Capsules hold claw-only accessories (necklace, crown, cat ears, earrings, bow tie): put it on your
    /// head and you're wearing it, and a little you on the MY PRIZES shelf shows off the new look.
    /// Every prize is an accessory capsule (two of each accessory); there are no stuffed animals.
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
        // Prong angles (the upper segment's swing): open to drop, resting, and fully shut
        const float OpenAng = 50f, RestAng = 30f, ShutAng = 8f, ProngSpeed = 70f;
        static readonly Vector3 ShelfAt = new Vector3(0.98f, 0f, 0.32f);         // MY PRIZES, beside the machine on your left
        /// <summary>Claw accessories you've won (one bit per AvatarAppearance.Accessory), saved.</summary>
        public const string WonKey = "ViR.ClawWon";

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
        readonly List<Transform> lowers = new List<Transform>();
        readonly float[] prongAng = { RestAng, RestAng, RestAng };
        readonly bool[] prongStop = new bool[3];
        readonly Rigidbody[] prongHit = new Rigidbody[3];
        readonly Collider[] overlaps = new Collider[24];
        readonly List<Rigidbody> prizes = new List<Rigidbody>();
        readonly HashSet<Rigidbody> prizeSet = new HashSet<Rigidbody>();
        /// <summary>Prizes the claw has picked up this go: only one of these dropping down the chute is a win.</summary>
        readonly HashSet<Rigidbody> carried = new HashSet<Rigidbody>();
        readonly Dictionary<Rigidbody, AvatarAppearance.Accessory> capsules = new Dictionary<Rigidbody, AvatarAppearance.Accessory>();
        PokeButton startButton, dropButton;
        public PokeButton[] StartButtons => startButton != null ? new[] { startButton } : null;
        TextMeshPro info, sign, trayLabel, lookLabel;
        GameObject trayGlow;
        AudioSource sfx, music, motor;
        AudioClip coinClip, dropClip, upClip, winClip, loseClip, grabClip, clunkClip, popClip;
        ClawIdleMover idle;
        GameContext ctx;
        bool paused;
        int holder = -1;                 // hand on the stick, or -1
        Vector3 clawVel;
        FixedJoint grip;
        Rigidbody held, won;
        float slipAt = -1f;
        float wonAnim = -1f, wonSince, wonFly = -1f;
        bool wonBack;                    // the won prize is floating back into the tray (you let go of it)
        Vector3 wonFrom;
        int wonHand = -1;                // hand holding the won prize, or -1
        bool wonWorn;
        int prizesWon;
        float freezeAt = -1f;
        bool physicsOn;
        Matrix4x4 lastMachinePose;   // where the machine was last frame, to carry awake prizes along when it moves
        bool haveMachinePose;
        readonly float[] rumbleUntil = new float[2];
        float ambienceWas = -1f;
        Transform shelf;
        readonly List<Transform> shelfPrizes = new List<Transform>();
        TowerMini me;
        float showLookUntil = -1f;

        // ---------------------------------------------------------------- build

        public void Build(VisualKit k, Transform room, PlayerAvatars playerAvatars)
        {
            kit = k;
            avatars = playerAvatars;
            machine = room.Find("BigClawMachine");
            if (machine == null) { Debug.LogWarning("ViR: no claw machine in the prize room"); return; }
            claw = machine.Find("Claw");
            idle = claw.GetComponent<ClawIdleMover>();
            foreach (var t in claw.GetComponentsInChildren<Transform>(true))
                if (t.name == "Upper") { uppers.Add(t); lowers.Add(t.Find("Lower")); }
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
            HowToPlay.AttachAt(kit, machine, deck, new Vector3(-0.35f, 0.037f, 0.04f), Quaternion.Euler(-90, 0, 0),
                new Vector3(-1.05f, 1.55f, 0.75f), new Vector3(0, 0, 1.3f), Env, Palette.Pink, "PRIZE CLAW", () => new[]
                {
                    "Press START to drop in a coin",
                    "Squeeze grip on the joystick and lean it to steer the claw (25 seconds)",
                    "Press DROP when it's over a prize: the claw drops, closes and lifts",
                    "Two or three prongs round a prize hold it best; centre it for a strong grip",
                    "Only a prize the claw carries into the chute (front corner) is yours",
                    "Capsules hold things to wear: lift one to your head to open it",
                });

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

            // The prize door lights up when there's something in it for you
            trayGlow = kit.Halo(machine, Tray + new Vector3(0, 0.08f, 0.02f), 0.55f, Palette.Mint, Env, 1.6f);
            trayGlow.AddComponent<Pulse>().amount = 0.18f;
            trayGlow.SetActive(false);
            trayLabel = VisualKit.Text(machine, "GRAB YOUR PRIZE!", new Vector3(Door.x, Door.y + 0.26f, 0.68f), 0.04f, Palette.Mint, 0.5f, true, Palette.Mint);
            trayLabel.transform.localRotation = Quaternion.Euler(0, 180, 0);
            trayLabel.gameObject.SetActive(false);
            BuildShelf(dark, chrome);
            ShowWonOnShelf();

            SetProngs(RestAng);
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
            popClip = Mini.MiniAudio.Make("Pop", 0.5f, t =>
                0.4f * Mathf.Sin(2 * Mathf.PI * (300f + 1600f * t) * t) * Mathf.Exp(-t * 25f) +
                0.18f * Mathf.Sin(2 * Mathf.PI * Mini.MiniAudio.Midi(t < 0.12f ? 84 : t < 0.24f ? 88 : 91) * t) * Mathf.Exp(-(t % 0.12f) * 12f));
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
            // Every prize is an accessory capsule (no stuffed animals): win one, put it on and everyone sees it.
            // Any decorative plushies left in the machine by the room builder are removed.
            var old = new List<GameObject>();
            foreach (Transform t in machine) if (t.name == "Prize") old.Add(t.gameObject);
            foreach (var g in old) VisualKit.DestroySafe(g);
            for (int copy = 0; copy < 3; copy++)
                for (int i = 0; i < CapsuleAccessories.Length; i++)
                {
                    var cap = BuildCapsule(CapsuleAccessories[i], CapsuleColors[i], Vector3.zero);
                    capsules[cap] = CapsuleAccessories[i];
                    prizes.Add(cap);
                }
            foreach (var rb in prizes) prizeSet.Add(rb);
            LayOutPrizes();
            SetPhysics(false);
        }

        /// <summary>
        /// Lay the prizes out in a resting pile, none of them inside another or in the floor: each one is set
        /// down (upright, a random turn) on the lowest of a few spots, on top of whatever is already there.
        /// Overlapping bodies are what made the pile explode and fly about when the physics woke up.
        /// </summary>
        void LayOutPrizes()
        {
            const float cell = 0.02f;
            int nx = Mathf.CeilToInt(PitX * 2f / cell), nz = Mathf.CeilToInt(PitZ * 2f / cell);
            var height = new float[nx, nz];
            for (int i = 0; i < nx; i++) for (int k = 0; k < nz; k++) height[i, k] = FloorY;
            var rng = new System.Random(7);
            float R() => (float)rng.NextDouble();
            var order = new List<Rigidbody>(prizes);
            order.Sort((p, q) => Footprint(q).CompareTo(Footprint(p))); // big ones first
            foreach (var rb in order)
            {
                var t = rb.transform;
                t.localRotation = Quaternion.Euler(0, R() * 360f, 0);
                t.localPosition = Vector3.zero;
                var b = LocalBounds(t);
                Vector3 off = b.center; // bounds centre relative to the pivot (at the origin)
                float hx = b.extents.x + 0.008f, hz = b.extents.z + 0.008f;
                float bestBase = float.MaxValue; Vector2 bestXZ = Vector2.zero;
                for (int tries = 0; tries < 14; tries++)
                {
                    float x = Mathf.Lerp(-PitX + hx, PitX - hx, R()), z = Mathf.Lerp(-PitZ + hz, PitZ - hz, R());
                    if (x - hx < HoleX + 0.04f && z + hz > HoleZ - 0.04f) continue; // keep the chute corner clear
                    float baseY = FloorY;
                    ForCells(x, z, hx, hz, (i, k) => baseY = Mathf.Max(baseY, height[i, k]));
                    if (baseY < bestBase - 0.005f) { bestBase = baseY; bestXZ = new Vector2(x, z); }
                }
                if (bestBase == float.MaxValue) { bestBase = FloorY + 0.4f; bestXZ = new Vector2(0.2f, -0.2f); }
                float top = bestBase + 0.003f + b.size.y;
                t.localPosition = new Vector3(bestXZ.x - off.x, bestBase + 0.003f + b.extents.y - off.y, bestXZ.y - off.z);
                ForCells(bestXZ.x, bestXZ.y, hx - 0.008f, hz - 0.008f, (i, k) => height[i, k] = top);
            }

            void ForCells(float x, float z, float hx, float hz, System.Action<int, int> f)
            {
                int i0 = Mathf.Clamp(Mathf.FloorToInt((x - hx + PitX) / cell), 0, nx - 1), i1 = Mathf.Clamp(Mathf.FloorToInt((x + hx + PitX) / cell), 0, nx - 1);
                int k0 = Mathf.Clamp(Mathf.FloorToInt((z - hz + PitZ) / cell), 0, nz - 1), k1 = Mathf.Clamp(Mathf.FloorToInt((z + hz + PitZ) / cell), 0, nz - 1);
                for (int i = i0; i <= i1; i++) for (int k = k0; k <= k1; k++) f(i, k);
            }
        }

        float Footprint(Rigidbody rb) { var b = LocalBounds(rb.transform); return b.size.x * b.size.z; }

        /// <summary>A prize's box in machine space (from its mesh or sphere, not the physics engine).</summary>
        Bounds LocalBounds(Transform t)
        {
            var mf = t.GetComponent<MeshFilter>();
            Bounds src;
            if (mf != null && mf.sharedMesh != null) src = mf.sharedMesh.bounds;
            else if (t.GetComponent<SphereCollider>() is SphereCollider sc) src = new Bounds(sc.center, Vector3.one * sc.radius * 2f);
            else if (t.GetComponent<BoxCollider>() is BoxCollider bc) src = new Bounds(bc.center, bc.size);
            else src = new Bounds(Vector3.zero, Vector3.one * 0.1f);
            var b = new Bounds(machine.InverseTransformPoint(t.TransformPoint(src.min)), Vector3.zero);
            for (int i = 0; i < 8; i++)
            {
                var c = new Vector3((i & 1) == 0 ? src.min.x : src.max.x, (i & 2) == 0 ? src.min.y : src.max.y, (i & 4) == 0 ? src.min.z : src.max.z);
                b.Encapsulate(machine.InverseTransformPoint(t.TransformPoint(c)));
            }
            return b;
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
            rb.maxDepenetrationVelocity = 0.25f; // if two ever do overlap, they ease apart instead of flying off
            var col = go.GetComponent<Collider>();
            if (col != null) col.material = new PhysicsMaterial("Plush") { dynamicFriction = 0.8f, staticFriction = 0.9f, bounciness = 0.05f };
            return rb;
        }

        /// <summary>The accessories the claw gives out (all of them), and each one's capsule colour.</summary>
        /// <summary>
        /// What the claw gives out: ONLY the claw-exclusive accessories (you can't get these anywhere else; the photo
        /// booth keeps them locked until you win one). The everyday ones (headband, glasses, shades, bow, party hat)
        /// are free on the booth's shelf, so they're not in here.
        /// </summary>
        public static readonly AvatarAppearance.Accessory[] CapsuleAccessories =
        {
            AvatarAppearance.Accessory.necklace, AvatarAppearance.Accessory.crown, AvatarAppearance.Accessory.catears,
            AvatarAppearance.Accessory.earrings, AvatarAppearance.Accessory.bowtie,
        };
        public static readonly Color[] CapsuleColors = { Palette.Pink, Palette.Lemon, Palette.Purple, Palette.Cyan, Palette.Mint };

        /// <summary>A capsule's look on its own (no physics): used for the claw cabinet out in the arcade.</summary>
        public static Transform CapsuleVisual(VisualKit kit, Transform parent, string name, Color col, EnvironmentId env, float r = 0.06f)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            VisualKit.Primitive(PrimitiveType.Sphere, go.transform, "Shell", Vector3.zero, Vector3.one * r * 2f, kit.Glass(Palette.WithAlpha(Color.white, 0.18f), col, env, 1.2f));
            VisualKit.Primitive(PrimitiveType.Sphere, go.transform, "Bottom", new Vector3(0, -r * 0.35f, 0), new Vector3(r * 1.96f, r * 1.3f, r * 1.96f), kit.Surface(col, col * 0.35f, env, 0.9f, Color.white));
            VisualKit.Primitive(PrimitiveType.Cylinder, go.transform, "Band", Vector3.zero, new Vector3(r * 2.04f, 0.004f, r * 2.04f), kit.Neon(Palette.White, env, 1f));
            return go.transform;
        }

        /// <summary>A gacha capsule: a coloured bottom half, a clear top half, and a little model of the accessory inside.</summary>
        Rigidbody BuildCapsule(AvatarAppearance.Accessory acc, Color col, Vector3 pos)
        {
            const float r = 0.06f;
            var go = new GameObject("Capsule_" + acc);
            go.transform.SetParent(machine, false);
            go.transform.localPosition = pos;
            VisualKit.Primitive(PrimitiveType.Sphere, go.transform, "Shell", Vector3.zero, Vector3.one * r * 2f, kit.Glass(Palette.WithAlpha(Color.white, 0.18f), col, Env, 1.2f));
            VisualKit.Primitive(PrimitiveType.Sphere, go.transform, "Bottom", new Vector3(0, -r * 0.35f, 0), new Vector3(r * 1.96f, r * 1.3f, r * 1.96f), kit.Surface(col, col * 0.35f, Env, 0.9f, Color.white));
            VisualKit.Primitive(PrimitiveType.Cylinder, go.transform, "Band", Vector3.zero, new Vector3(r * 2.04f, 0.004f, r * 2.04f), kit.Neon(Palette.White, Env, 1f));
            var model = Photobooth.DisplayModel(kit, acc, Env);
            model.SetParent(go.transform, false);
            model.localPosition = new Vector3(0, r * 0.3f, 0);
            model.localScale *= 0.45f;
            var label = VisualKit.Text(go.transform, Name(acc), new Vector3(0, -r * 0.45f, r * 1.0f), 0.013f, Palette.White, 0.12f, true, col);
            label.transform.localRotation = Quaternion.Euler(0, 180, 0);
            go.AddComponent<SphereCollider>().radius = r;
            return MakeBody(go, 0.12f);
        }

        static string Name(AvatarAppearance.Accessory acc) => acc switch
        {
            AvatarAppearance.Accessory.catears => "CAT EARS",
            AvatarAppearance.Accessory.bowtie => "BOW TIE",
            _ => acc.ToString().ToUpper(),
        };

        /// <summary>MY PRIZES: a little display shelf beside the machine for what you've won, with a tiny you on top.</summary>
        void BuildShelf(Material dark, Material chrome)
        {
            shelf = VisualKit.Group(machine, "MyPrizes", ShelfAt);
            var wood = kit.Surface(new Color(0.12f, 0.06f, 0.2f), Color.black, Env, 0.8f, Palette.Pink);
            VisualKit.Box(shelf, "Back", new Vector3(0, 0.75f, -0.17f), new Vector3(0.38f, 1.5f, 0.03f), wood);
            foreach (float sx in new[] { -0.18f, 0.18f })
                VisualKit.Box(shelf, "Side", new Vector3(sx, 0.75f, 0), new Vector3(0.02f, 1.5f, 0.36f), wood);
            foreach (float y in new[] { 0.02f, 0.5f, 0.95f, 1.42f })
            {
                VisualKit.Box(shelf, "Plank", new Vector3(0, y, 0), new Vector3(0.36f, 0.025f, 0.36f), wood);
                kit.NeonTube(shelf, new Vector3(-0.18f, y + 0.015f, 0.18f), new Vector3(0.18f, y + 0.015f, 0.18f), Palette.Mint, Env, 0.006f, halo: false);
            }
            var title = VisualKit.Text(shelf, "MY PRIZES", new Vector3(0, 1.385f, 0.185f), 0.032f, Palette.Mint, 0.34f, true, Palette.Mint);
            title.transform.localRotation = Quaternion.Euler(0, 180, 0);
            // A tiny you on top, wearing whatever you've got on (it cheers when you win something new)
            if (AvatarRig.Available)
            {
                me = new TowerMini(kit, shelf, "MiniMe", 0.42f, Env);
                me.Pose(new Vector3(0, 1.435f, 0), 0f, MiniPose.Idle, 0f, 0f);
            }
            lookLabel = VisualKit.Text(shelf, "NEW LOOK!", new Vector3(0, 1.95f, 0.05f), 0.045f, Palette.Lemon, 0.4f, true, Palette.Warm);
            lookLabel.transform.localRotation = Quaternion.Euler(0, 180, 0);
            lookLabel.gameObject.SetActive(false);
        }

        static bool InHole(Vector3 p, float margin = 0f) => p.x < HoleX + margin && p.z > HoleZ - margin;
        /// <summary>Inside the glass, above the pit floor (or down the chute).</summary>
        static bool InCabinet(Vector3 p) => Mathf.Abs(p.x) < PitX + 0.04f && Mathf.Abs(p.z) < PitZ + 0.04f && p.y < GlassTop + 0.06f
                                            && (p.y > FloorY - 0.06f || (InHole(p, 0.03f) && p.y > 0.3f));

        /// <summary>Prizes only simulate while the machine is in use (and a moment after): otherwise they're frozen.</summary>
        void SetPhysics(bool on)
        {
            physicsOn = on;
            foreach (var rb in prizes)
            {
                if (rb == null || rb == won) continue;
                if (!InCabinet(machine.InverseTransformPoint(rb.position))) Restock(rb); // never leave one lying about the arcade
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
            me?.SetLook(avatars?.Local?.Export() ?? "");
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
            carried.Clear();
            SetPhysics(true);
            slipAt = -1f;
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
            SetProngs(RestAng);
            if (won != null && wonHand >= 0) { wonHand = -1; wonAnim = 1f; } // put it back in the tray
            if (won != null && capsules.ContainsKey(won) && !wonWorn) WearWon(); // don't walk off without it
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
                    SetProngs(Mathf.Lerp(RestAng, OpenAng, Mathf.Clamp01(phaseTime / 0.3f)));
                    want = Vector3.down * 0.3f;
                    // Stop when the palm sits on a prize, a prong lands on one, or the prongs reach the floor
                    if (phaseTime > 0.3f && (PalmOnPrize() || TipOnPrize() || LowestTip() < FloorY + 0.012f))
                    {
                        clawVel = Vector3.zero;
                        for (int i = 0; i < 3; i++) { prongStop[i] = false; prongHit[i] = null; }
                        Go(Phase.Close);
                    }
                    break;
                case Phase.Close:
                {
                    // Each prong swings in until it touches a prize, and stays there: wrapped round it
                    bool done = true;
                    for (int i = 0; i < uppers.Count; i++)
                    {
                        if (prongStop[i]) continue;
                        prongAng[i] = Mathf.Max(ShutAng, prongAng[i] - ProngSpeed * dt);
                        ApplyProng(i);
                        var hit = ProngTouch(i);
                        if (hit != null) { prongHit[i] = hit; prongStop[i] = true; prongAng[i] += 1.5f; ApplyProng(i); }
                        else if (prongAng[i] <= ShutAng) prongStop[i] = true;
                        done &= prongStop[i];
                    }
                    if (done || phaseTime >= 1.1f) { TryGrab(); sfx.PlayOneShot(upClip, 0.4f); Go(Phase.Rise); }
                    break;
                }
                case Phase.Rise:
                    want = Vector3.up * 0.28f;
                    CheckSlip();
                    if (p.y >= TopY) { p.y = TopY; clawVel.y = 0f; Go(Phase.Carry); }
                    break;
                case Phase.Carry:
                    Vector3 to = new Vector3(Chute.x - p.x, 0, Chute.z - p.z);
                    want = to.normalized * Mathf.Min(ClawSpeed, to.magnitude * 2f);
                    CheckSlip();
                    if (to.magnitude < 0.005f) { clawVel = Vector3.zero; Go(Phase.Release); }
                    break;
                case Phase.Release:
                    for (int i = 0; i < uppers.Count; i++) { prongAng[i] = Mathf.MoveTowards(prongAng[i], OpenAng, 110f * dt); ApplyProng(i); }
                    if (phaseTime > 0.15f) Release();
                    if (phaseTime > 2.2f) Finish();
                    break;
                case Phase.Result:
                    for (int i = 0; i < uppers.Count; i++) { prongAng[i] = Mathf.MoveTowards(prongAng[i], RestAng, 40f * dt); ApplyProng(i); }
                    info.text = won != null && !wonWorn && wonHand < 0 ? (capsules.ContainsKey(won) ? "Grab your prize and put it on your head!" : "Grab your prize from the prize door!")
                        : "Press START to play again";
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
            // A prize the claw carried that drops down the chute is won. One that only tumbled in (nudged off the
            // pile) goes back in the pit, and anything that's got out of the cabinet is put straight back inside.
            if (physicsOn)
                foreach (var rb in prizes)
                {
                    if (rb == null || rb == won || rb.isKinematic) continue;
                    Vector3 lp = machine.InverseTransformPoint(rb.position);
                    bool inChute = lp.x < HoleX + 0.03f && lp.x > -PitX - 0.03f && lp.z > HoleZ - 0.03f && lp.z < PitZ + 0.03f;
                    if (lp.y < FloorY - 0.12f && inChute) { if (carried.Contains(rb) && ctx != null) Captured(rb); else Restock(rb); }
                    else if (!InCabinet(lp)) Restock(rb);
                }
            if (won != null && wonAnim >= 0f) AnimateWon();
            else if (won != null) HandleWon();
            UpdateLook();
            UpdateShelf();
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

        // ---------------------------------------------------------------- prongs

        void ApplyProng(int i) { if (i < uppers.Count) uppers[i].localRotation = Quaternion.Euler(0, 0, prongAng[i]); }

        void SetProngs(float angle)
        {
            for (int i = 0; i < uppers.Count; i++) { prongAng[i] = angle; ApplyProng(i); }
        }

        Vector3 Tip(int i) => lowers[i] != null ? lowers[i].TransformPoint(new Vector3(0, -0.07f, 0)) : uppers[i].position;

        float LowestTip()
        {
            float y = float.MaxValue;
            for (int i = 0; i < lowers.Count; i++) y = Mathf.Min(y, machine.InverseTransformPoint(Tip(i)).y);
            return y;
        }

        /// <summary>A prize (a moving one) touching this sphere, or null.</summary>
        Rigidbody PrizeAt(Vector3 world, float r)
        {
            int n = Physics.OverlapSphereNonAlloc(world, r, overlaps, ~0, QueryTriggerInteraction.Ignore);
            for (int k = 0; k < n; k++)
            {
                var rb = overlaps[k].attachedRigidbody;
                if (rb != null && !rb.isKinematic && prizeSet.Contains(rb)) return rb;
            }
            return null;
        }

        bool PalmOnPrize() => PrizeAt(claw.TransformPoint(new Vector3(0, -0.36f, 0)), 0.035f) != null;

        bool TipOnPrize()
        {
            for (int i = 0; i < lowers.Count; i++) if (PrizeAt(Tip(i), 0.012f) != null) return true;
            return false;
        }

        /// <summary>What this prong's tip or inside edge is touching.</summary>
        Rigidbody ProngTouch(int i)
        {
            if (lowers[i] == null) return null;
            return PrizeAt(Tip(i), 0.014f) ?? PrizeAt(lowers[i].TransformPoint(new Vector3(0, -0.035f, 0)), 0.013f) ?? PrizeAt(lowers[i].position, 0.012f);
        }

        /// <summary>
        /// The prongs have closed round something. A prize touched by two or three prongs is lifted just where it
        /// is (it doesn't jump to the claw). How well it's held: how many prongs, how centred, and whether the
        /// tips got under its middle, times a little arcade luck. A weak grip slips out on the way up.
        /// </summary>
        void TryGrab()
        {
            Rigidbody best = null;
            int bestN = 0;
            for (int i = 0; i < 3; i++)
            {
                var rb = prongHit[i];
                if (rb == null) continue;
                int n = 0;
                for (int k = 0; k < 3; k++) if (prongHit[k] == rb) n++;
                if (n > bestN) { bestN = n; best = rb; }
            }
            if (best == null || bestN < 2) { sfx.PlayOneShot(clunkClip, 0.3f); return; }

            var bounds = best.GetComponent<Collider>().bounds;
            Vector3 c = machine.InverseTransformPoint(bounds.center), axis = machine.InverseTransformPoint(grabPoint.position);
            float off = new Vector2(c.x - axis.x, c.z - axis.z).magnitude;
            float tips = 0f;
            for (int i = 0; i < lowers.Count; i++) tips += machine.InverseTransformPoint(Tip(i)).y / lowers.Count;
            float cradle = Mathf.Clamp01((c.y - tips) / Mathf.Max(0.02f, bounds.extents.y) * 0.5f + 0.5f); // tips under its middle
            float centred = Mathf.Clamp01(1f - off / 0.09f);
            float strength = bestN / 3f * (0.4f + 0.6f * centred) * (0.35f + 0.65f * cradle) * Random.Range(0.8f, 1.25f);

            grip = best.gameObject.AddComponent<FixedJoint>();
            grip.connectedBody = grabBody;
            grip.enableCollision = false;
            held = best;
            carried.Add(best);
            best.WakeUp();
            // A good wrap holds all the way; a fair one slips near the top; a poor one slips straight away
            slipAt = strength >= 0.5f ? -1f : Time.time + (strength >= 0.28f ? Random.Range(1.4f, 2.8f) : Random.Range(0.3f, 0.9f));
            sfx.PlayOneShot(grabClip, 0.5f);
        }

        void CheckSlip()
        {
            if (grip == null || slipAt < 0f || Time.time < slipAt) return;
            // The prongs give a little and it slides out
            for (int i = 0; i < uppers.Count; i++) { prongAng[i] = Mathf.Min(OpenAng, prongAng[i] + 9f); ApplyProng(i); }
            Release();
            sfx.PlayOneShot(loseClip, 0.35f);
        }

        void Release()
        {
            if (grip != null) Destroy(grip);
            grip = null;
            held = null;
            slipAt = -1f;
        }

        void Captured(Rigidbody rb)
        {
            if (held == rb) Release();
            if (won != null && won != rb) ReturnWonPrize(); // only one prize in the tray at a time
            won = rb;
            // Out of the machine it's moved by hand (no physics): not interpolated, or it'd be drawn where its old
            // physics pose was and drift away from you as you walk up to it
            rb.interpolation = RigidbodyInterpolation.None;
            rb.isKinematic = true;
            wonFrom = machine.InverseTransformPoint(rb.position);
            wonAnim = 0f;
            wonBack = false;
            sfx.PlayOneShot(clunkClip, 0.5f);
        }

        /// <summary>The won prize drops down the chute and slides out of the prize door onto the tray.</summary>
        void AnimateWon()
        {
            wonAnim += Time.deltaTime;
            float u = Mathf.Clamp01(wonAnim / 0.8f);
            Vector3 bottom = new Vector3(Chute.x, Door.y, Chute.z);
            Vector3 p = wonBack ? Vector3.Lerp(wonFrom, Tray, Mathf.SmoothStep(0f, 1f, u))
                : u < 0.6f ? Vector3.Lerp(wonFrom, bottom, (u / 0.6f) * (u / 0.6f)) : Vector3.Lerp(bottom, Tray, (u - 0.6f) / 0.4f);
            won.transform.localPosition = p;
            if (u >= 1f) { wonAnim = -1f; wonBack = false; }
        }

        void Finish()
        {
            bool gotOne = won != null;
            if (gotOne)
            {
                prizesWon++;
                sfx.PlayOneShot(winClip, 0.8f);
                wonSince = Time.time;
                wonWorn = false;
                if (sign != null) sign.text = capsules.TryGetValue(won, out var acc) ? "YOU WON " + ArticleFor(acc) + Name(acc) + "!" : "YOU WON A PRIZE!";
                for (int h = 0; h < 2; h++) Rumble(h, 0.8f, 0.25f);
            }
            else
            {
                sfx.PlayOneShot(loseClip, 0.5f);
                if (sign != null) sign.text = "SO CLOSE!";
            }
            Go(Phase.Result);
        }

        static string ArticleFor(AvatarAppearance.Accessory acc) =>
            acc == AvatarAppearance.Accessory.catears || acc == AvatarAppearance.Accessory.earrings ? "" : "A ";

        /// <summary>
        /// The won prize sits glowing in the prize door. Squeeze grip on it to pick it up; let go and it goes
        /// back. A capsule you bring up to your head pops open and you're wearing what was inside (if you leave
        /// it, it flies onto your head by itself after a while).
        /// </summary>
        void HandleWon()
        {
            bool waiting = !wonWorn && wonHand < 0 && wonFly < 0f;
            if (trayGlow.activeSelf != waiting) trayGlow.SetActive(waiting);
            if (trayLabel.gameObject.activeSelf != waiting) trayLabel.gameObject.SetActive(waiting);
            if (wonWorn) return;
            bool capsule = capsules.TryGetValue(won, out var acc);
            var cam = Camera.main;
            if (wonFly >= 0f)
            {
                // Flying up onto your head
                wonFly += Time.deltaTime / 0.9f;
                if (cam != null) won.transform.position = Vector3.Lerp(won.transform.position, cam.transform.position + cam.transform.up * 0.12f, Mathf.Clamp01(wonFly));
                if (wonFly >= 1f) WearWon();
                return;
            }
            var ht = HandTracking.Instance;
            if (wonHand < 0 && ht != null)
            {
                for (int h = 0; h < 2; h++)
                {
                    var s = ht.Get((HandSide)h);
                    if (s.tracked && s.grip > 0.6f && Vector3.Distance(s.palm, won.transform.position) < 0.2f)
                    {
                        wonHand = h;
                        sfx.PlayOneShot(grabClip, 0.5f);
                        Rumble(h, 0.6f, 0.08f);
                        break;
                    }
                }
            }
            if (wonHand >= 0 && ht != null)
            {
                var s = ht.Get((HandSide)wonHand);
                if (!s.tracked || s.grip < 0.3f)
                {
                    // Let go: back to the tray
                    wonHand = -1;
                    wonFrom = machine.InverseTransformPoint(won.transform.position);
                    wonBack = true;
                    wonAnim = 0f;
                    return;
                }
                won.transform.position = s.palm;
                won.transform.rotation = Quaternion.Slerp(won.transform.rotation, Quaternion.LookRotation(cam != null ? cam.transform.position - s.palm : Vector3.forward), Time.deltaTime * 6f);
                if (capsule && cam != null && Vector3.Distance(s.palm, cam.transform.position) < 0.26f) WearWon();
                return;
            }
            if (capsule && Time.time - wonSince > 12f && cam != null) { wonFly = 0f; sfx.PlayOneShot(upClip, 0.5f); }
        }

        /// <summary>Pop: the capsule's accessory goes on you, and the tiny you on the shelf shows it off.</summary>
        void WearWon()
        {
            if (won == null || !capsules.TryGetValue(won, out var acc)) return;
            wonWorn = true;
            wonFly = -1f;
            wonHand = -1;
            avatars?.ChangeLook(a => a.Wear(acc, true));
            PlayerPrefs.SetInt(WonKey, PlayerPrefs.GetInt(WonKey, 0) | (1 << (int)acc));
            PlayerPrefs.Save();
            won.gameObject.SetActive(false);
            trayGlow.SetActive(false);
            trayLabel.gameObject.SetActive(false);
            sfx.PlayOneShot(popClip, 0.8f);
            if (sign != null) sign.text = "LOOKING GOOD!";
            if (info != null) info.text = "You're wearing the " + Name(acc).ToLower() + "  ·  see it on the shelf";
            for (int h = 0; h < 2; h++) Rumble(h, 0.5f, 0.15f);
            me?.SetLook(avatars?.Local?.Export() ?? "");
            showLookUntil = Time.time + 10f;
            ShowWonOnShelf();   // the capsule joins your prizes on the shelf
        }

        /// <summary>The tiny you idles on the shelf, and cheers and turns about for a while after a new look.</summary>
        void UpdateLook()
        {
            if (me == null) return;
            bool cheer = Time.time < showLookUntil;
            float t = Time.time;
            me.Pose(new Vector3(0, 1.435f, 0), cheer ? Mathf.Sin(t * 1.3f) * 70f : Mathf.Sin(t * 0.4f) * 20f, cheer ? MiniPose.Cheer : MiniPose.Idle, 0f, t);
            if (lookLabel.gameObject.activeSelf != cheer) lookLabel.gameObject.SetActive(cheer);
        }

        /// <summary>
        /// MY PRIZES shows every claw accessory you've ever won (saved, so it's still there next time): the accessory
        /// itself on a little glowing stand, its name under it, two to a plank. Grab one (grip) and bring it to your
        /// head to put it on; do the same with one you're wearing to take it off. Let go anywhere else and it goes back.
        /// </summary>
        void ShowWonOnShelf()
        {
            if (shelf == null) return;
            foreach (var t in shelfPrizes) if (t != null) VisualKit.DestroySafe(t.gameObject);
            shelfPrizes.Clear();
            shelfItems.Clear();
            shelfAccs.Clear();
            shelfTags.Clear();
            shelfHeld = -1;
            int mask = Application.isPlaying ? PlayerPrefs.GetInt(WonKey, 0) : (PreviewAllWon ? ~0 : 0);
            float[] planks = { 0.035f, 0.515f, 0.965f };
            for (int k = 0; k < CapsuleAccessories.Length; k++)
            {
                var acc = CapsuleAccessories[k];
                if ((mask & (1 << (int)acc)) == 0) continue;
                int i = shelfPrizes.Count;
                if (i >= 6) break;
                var slot = VisualKit.Group(shelf, "Won_" + acc, new Vector3(i % 2 == 0 ? -0.08f : 0.08f, planks[i / 2], 0.02f));
                kit.Ring(slot, "Stand", new Vector3(0, 0.006f, 0), 0.055f, CapsuleColors[k], Env, 0.006f);
                kit.Halo(slot, new Vector3(0, 0.08f, 0.02f), 0.22f, CapsuleColors[k], Env, 0.4f);
                var item = Photobooth.DisplayModel(kit, acc, Env);
                item.SetParent(slot, false);
                item.localPosition = new Vector3(0, 0.08f, 0);
                item.localRotation = Quaternion.Euler(0, 180, 0);   // facing out at you
                item.localScale = Vector3.one * 0.9f;
                var tag = VisualKit.Text(slot, Name(acc).ToUpper(), new Vector3(0, 0.2f, 0.12f), 0.018f, Palette.Lemon, 0.16f, true);
                tag.transform.localRotation = Quaternion.Euler(0, 180, 0);
                shelfPrizes.Add(slot);
                shelfItems.Add(item);
                shelfAccs.Add(acc);
                shelfTags.Add(tag);
            }
            RefreshShelfTags();
        }

        /// <summary>Editor previews: show every accessory on the MY PRIZES shelf.</summary>
        public static bool PreviewAllWon;

        readonly List<Transform> shelfItems = new List<Transform>();
        readonly List<AvatarAppearance.Accessory> shelfAccs = new List<AvatarAppearance.Accessory>();
        readonly List<TMPro.TMP_Text> shelfTags = new List<TMPro.TMP_Text>();
        int shelfHeld = -1, shelfHand = -1;

        bool Wearing(AvatarAppearance.Accessory acc) => avatars?.Local?.appearance != null && avatars.Local.appearance.Has(acc);

        void RefreshShelfTags()
        {
            for (int i = 0; i < shelfTags.Count; i++)
            {
                if (shelfTags[i] == null) continue;
                bool on = Application.isPlaying && Wearing(shelfAccs[i]);
                shelfTags[i].text = Name(shelfAccs[i]).ToUpper() + (on ? "\n<size=70%>WEARING</size>" : "");
                shelfTags[i].color = on ? Palette.Mint : Palette.Lemon;
            }
        }

        /// <summary>Grab a prize off the shelf and put it on (or take it off) by bringing it to your head.</summary>
        void UpdateShelf()
        {
            if (shelfItems.Count == 0) return;
            avatars ??= FindAnyObjectByType<PlayerAvatars>();
            var ht = HandTracking.Instance;
            var cam = Camera.main;
            if (ht == null || cam == null) return;
            if (shelfHeld < 0)
            {
                for (int h = 0; h < 2 && shelfHeld < 0; h++)
                {
                    var s = ht.Get((HandSide)h);
                    if (!s.tracked || s.grip < 0.6f || (h == wonHand)) continue;
                    for (int i = 0; i < shelfItems.Count; i++)
                        if (shelfItems[i] != null && Vector3.Distance(s.palm, shelfItems[i].position) < 0.13f)
                        {
                            shelfHeld = i; shelfHand = h;
                            sfx.PlayOneShot(popClip, 0.4f);
                            Rumble(h, 0.3f, 0.06f);
                            break;
                        }
                }
                return;
            }
            var held = shelfItems[shelfHeld];
            var hs = ht.Get((HandSide)shelfHand);
            if (held == null || !hs.tracked || hs.grip < 0.3f) { PutBack(); return; }
            held.position = hs.palm;
            held.rotation = Quaternion.Slerp(held.rotation, Quaternion.LookRotation(cam.transform.position - hs.palm), Time.deltaTime * 8f);
            if (Vector3.Distance(hs.palm, cam.transform.position) < 0.26f)
            {
                var acc = shelfAccs[shelfHeld];
                bool on = !Wearing(acc);
                avatars?.ChangeLook(a => a.Wear(acc, on));
                sfx.PlayOneShot(popClip, 0.8f);
                Rumble(shelfHand, 0.5f, 0.15f);
                if (info != null) info.text = on ? "You're wearing the " + Name(acc).ToLower() : "Took off the " + Name(acc).ToLower();
                me?.SetLook(avatars?.Local?.Export() ?? "");
                if (on) showLookUntil = Time.time + 6f;
                PutBack();
                RefreshShelfTags();
            }
        }

        void PutBack()
        {
            if (shelfHeld >= 0 && shelfHeld < shelfItems.Count && shelfItems[shelfHeld] != null)
            {
                var t = shelfItems[shelfHeld];
                t.localPosition = new Vector3(0, 0.08f, 0);
                t.localRotation = Quaternion.Euler(0, 180, 0);
            }
            shelfHeld = shelfHand = -1;
        }

        /// <summary>A copy of a won plushie goes up on the MY PRIZES shelf (six spots; the oldest makes room).</summary>
        void AddToShelf(Rigidbody rb)
        {
            var copy = Instantiate(rb.gameObject, shelf).transform;
            foreach (var j in copy.GetComponentsInChildren<Joint>()) Destroy(j);
            foreach (var r in copy.GetComponentsInChildren<Rigidbody>()) Destroy(r);
            foreach (var c in copy.GetComponentsInChildren<Collider>()) Destroy(c);
            copy.name = "Won_" + rb.name;
            var b = LocalBounds(rb.transform);
            float fit = Mathf.Min(1f, 0.2f / Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z)));
            copy.localScale = rb.transform.localScale * fit;
            copy.localRotation = Quaternion.Euler(0, 180f + Random.Range(-20f, 20f), 0);
            if (shelfPrizes.Count >= 6) { Destroy(shelfPrizes[0].gameObject); shelfPrizes.RemoveAt(0); }
            shelfPrizes.Add(copy);
            for (int i = 0; i < shelfPrizes.Count; i++)
            {
                var t = shelfPrizes[i];
                float y = new[] { 0.035f, 0.515f, 0.965f }[i / 2];
                t.localPosition = new Vector3(i % 2 == 0 ? -0.08f : 0.08f, y, 0.02f);
                // sit it on the plank: lift by how far its bottom hangs below the pivot
                var lb = new Bounds(t.position, Vector3.zero);
                foreach (var r in t.GetComponentsInChildren<Renderer>()) lb.Encapsulate(r.bounds);
                t.position += Vector3.up * (shelf.TransformPoint(new Vector3(0, y, 0)).y - lb.min.y + 0.002f);
            }
        }

        /// <summary>Back into the pit, dropped in from above.</summary>
        void Restock(Rigidbody rb)
        {
            if (rb == null) return;
            rb.isKinematic = false;
            // Dropped back in from up by the lid, somewhere clear of the chute corner
            rb.transform.localPosition = new Vector3(Random.Range(-0.2f, 0.5f), FloorY + 0.6f, Random.Range(-0.4f, 0.1f));
            rb.transform.localRotation = Quaternion.Euler(0, Random.Range(0f, 360f), 0);
            rb.linearVelocity = rb.angularVelocity = Vector3.zero;
            if (!physicsOn) rb.isKinematic = true;
        }

        /// <summary>
        /// Playing again: a plushie you won goes up on your shelf (and a fresh one drops into the pit); a capsule
        /// you never opened goes on you first. Then it's restocked from the top.
        /// </summary>
        void ReturnWonPrize()
        {
            if (won == null) return;
            var w = won;
            if (capsules.ContainsKey(w)) { if (!wonWorn) WearWon(); }
            else AddToShelf(w);
            won = null;
            wonAnim = -1f;
            wonHand = -1;
            wonFly = -1f;
            trayGlow.SetActive(false);
            trayLabel.gameObject.SetActive(false);
            w.gameObject.SetActive(true);
            Restock(w);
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
            SetProngs(OpenAng);
            stick.localRotation = Quaternion.Euler(-18f, 0, 14f);
            info.text = "Press DROP when you're lined up  ·  14";
            ShowWonOnShelf();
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
