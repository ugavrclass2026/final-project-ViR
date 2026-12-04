using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace ViR.Claw
{
    /// <summary>
    /// PRIZE CLAW, played on the big claw machine in the prize room. Press START to drop in a coin, then
    /// GRAB THE JOYSTICK (grip near its ball) and lean it to steer the claw: it moves the way the stick leans.
    /// Pull the trigger (or press the DROP button) to drop. The claw drops, closes, and if it caught something
    /// carries it to the chute, where it falls out of the prize door in front of you. 20 seconds to line up
    /// a drop, then it drops by itself. A centred grab nearly always holds; an edge grab often slips.
    /// Local space = the prize-room root (the machine faces +Z; you stand at about z 0.75, facing -Z).
    /// </summary>
    public class ClawGame : MonoBehaviour, IArcadeGame, IStartable
    {
        const EnvironmentId Env = EnvironmentId.Claw;
        const float MoveTime = 20f, ClawSpeed = 0.32f, MaxLean = 28f;
        const float TopY = 2.2f, GrabY = 1.62f, TipBelow = 0.5f;     // claw group heights (machine space)
        const float CatchRadius = 0.14f;
        static readonly Vector2 MinXZ = new Vector2(-0.55f, -0.42f), MaxXZ = new Vector2(0.55f, 0.42f);
        static readonly Vector3 Chute = new Vector3(-0.5f, TopY, 0.4f);        // you see it front-right
        static readonly Vector3 Door = new Vector3(-0.5f, 0.3f, 0.62f), Tray = new Vector3(-0.5f, 0.27f, 0.74f);
        static readonly Vector3 StickPivot = new Vector3(0.18f, 1.03f, 0.74f);  // front-left, under your left hand
        const float StickLen = 0.17f;

        enum Phase { Idle, Ready, Move, Drop, Close, Rise, Carry, Release, Result }
        Phase phase = Phase.Idle;
        float phaseTime, timeLeft;

        VisualKit kit;
        Transform machine, claw, cable, railX, railZ, stick, stickBall;
        readonly List<Transform> uppers = new List<Transform>();
        readonly List<Transform> prizes = new List<Transform>();
        readonly Dictionary<Transform, Vector3> prizeHome = new Dictionary<Transform, Vector3>();
        PokeButton dropButton;
        TextMeshPro info, big;
        AudioSource audioSrc;
        AudioClip coinClip, dropClip, winClip, loseClip, grabClip;
        ClawIdleMover idle;
        GameContext ctx;
        bool paused;
        int holder = -1;              // hand on the stick, or -1
        readonly bool[] trigWas = new bool[2];
        Transform caught, won;
        Vector3 caughtOffset;
        float slipAt = -1f;
        int prizesWon;
        float prizeFall;
        readonly float[] rumbleUntil = new float[2];

        // ---------------------------------------------------------------- build

        public void Build(VisualKit k, Transform room)
        {
            kit = k;
            machine = room.Find("BigClawMachine");
            if (machine == null) { Debug.LogWarning("ViR: no claw machine in the prize room"); return; }
            claw = machine.Find("Claw");
            idle = claw.GetComponent<ClawIdleMover>();
            foreach (var t in claw.GetComponentsInChildren<Transform>(true)) if (t.name == "Upper") uppers.Add(t);
            foreach (Transform t in machine)
                if (t.name == "Prize")
                {
                    // keep the chute corner clear
                    var p = t.localPosition;
                    if (p.x < -0.28f && p.z > 0.18f) p.x = -0.2f + (p.x + 0.55f);
                    t.localPosition = p;
                    prizes.Add(t);
                    prizeHome[t] = p;
                }

            audioSrc = gameObject.AddComponent<AudioSource>();
            audioSrc.playOnAwake = false;
            audioSrc.spatialBlend = 0.7f;
            coinClip = Mini.MiniAudio.Arp(new[] { 84, 91 }, 0.06f);
            dropClip = Mini.MiniAudio.Arp(new[] { 72, 67, 64, 60 }, 0.09f);
            winClip = Mini.MiniAudio.Arp(new[] { 72, 76, 79, 84, 88, 91 }, 0.08f);
            loseClip = Mini.MiniAudio.Arp(new[] { 67, 63, 60 }, 0.16f);
            grabClip = Mini.MiniAudio.Tone(64, 0.12f, 18f);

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

            // Control deck in front of the glass: joystick on your left, DROP button on your right
            var deck = VisualKit.Group(machine, "ControlDeck", new Vector3(0, 1.0f, 0.74f));
            VisualKit.Box(deck, "Deck", Vector3.zero, new Vector3(0.8f, 0.06f, 0.3f), dark);
            kit.NeonTube(deck, new Vector3(-0.4f, 0.032f, 0.15f), new Vector3(0.4f, 0.032f, 0.15f), Palette.Pink, Env, 0.01f, halo: false);
            VisualKit.Box(deck, "Front", new Vector3(0, -0.2f, 0.13f), new Vector3(0.8f, 0.36f, 0.04f), dark);
            stick = VisualKit.Group(machine, "Joystick", StickPivot);
            VisualKit.Primitive(PrimitiveType.Sphere, machine, "StickBoot", StickPivot, new Vector3(0.07f, 0.03f, 0.07f), dark);
            VisualKit.Primitive(PrimitiveType.Cylinder, stick, "Shaft", new Vector3(0, StickLen * 0.5f, 0), new Vector3(0.022f, StickLen * 0.5f, 0.022f), chrome);
            stickBall = VisualKit.Primitive(PrimitiveType.Sphere, stick, "Ball", new Vector3(0, StickLen, 0), Vector3.one * 0.065f,
                kit.Surface(Palette.Pink, Palette.Pink * 0.5f, Env, 1f, Color.white)).transform;
            var stickTag = VisualKit.Text(deck, "GRAB + LEAN", new Vector3(0.18f, 0.033f, 0.1f), 0.018f, Palette.Pink, 0.25f, true);
            stickTag.transform.localRotation = Quaternion.Euler(90, 180, 0);
            var btn = VisualKit.Primitive(PrimitiveType.Cylinder, deck, "Button_DROP", new Vector3(-0.2f, 0.04f, 0), new Vector3(0.09f, 0.015f, 0.09f), kit.Neon(Palette.Lemon, Env, 1.1f));
            dropButton = btn.AddComponent<PokeButton>();
            var dropLabel = VisualKit.Text(deck, "DROP", new Vector3(-0.2f, 0.05f, 0.075f), 0.022f, Palette.White, 0.2f, true, Palette.Lemon);
            dropLabel.transform.localRotation = Quaternion.Euler(90, 180, 0);
            dropButton.label = dropLabel;
            dropButton.Pressed += () => { if (phase == Phase.Move) DoDrop(); };

            // Status on the deck's front, and a big line above the machine for wins
            info = VisualKit.Text(machine, "", new Vector3(0, 0.88f, 0.896f), 0.032f, Palette.White, 0.76f, true, Palette.Pink);
            info.transform.localRotation = Quaternion.Euler(0, 180, 0);
            big = VisualKit.Text(machine, "", new Vector3(0, 2.95f, 0.64f), 0.16f, Palette.Lemon, 2.2f, true, Palette.Pink);
            big.transform.localRotation = Quaternion.Euler(0, 180, 0);

            SetProngs(30f);
            ShowAttract();
        }

        // ---------------------------------------------------------------- IArcadeGame

        public void Begin(GameContext c)
        {
            if (machine == null) return;
            ctx = c;
            paused = false;
            if (idle != null) idle.enabled = false;
            ReturnWonPrize();
            Go(Phase.Ready);
        }

        public void SetPaused(bool p) => paused = p;

        public void StartPressed()
        {
            if (ctx == null || paused) return;
            if (phase == Phase.Ready || phase == Phase.Result)
            {
                ReturnWonPrize();
                audioSrc.PlayOneShot(coinClip, 0.6f);
                timeLeft = MoveTime;
                big.text = "";
                Go(Phase.Move);
            }
        }

        public void End()
        {
            if (caught != null) { Restock(caught); caught = null; }
            ReturnWonPrize();
            holder = -1;
            stick.localRotation = Quaternion.identity;
            claw.localPosition = new Vector3(0, TopY, 0);
            SetProngs(30f);
            if (idle != null) idle.enabled = true;
            ctx = null;
            phase = Phase.Idle;
            ShowAttract();
            for (int h = 0; h < 2; h++) Rumble(h, 0f, 0f);
        }

        public void Tick()
        {
            if (ctx == null || paused || machine == null) return;
            float dt = Time.deltaTime;
            phaseTime += dt;
            Vector2 lean = Stick();
            bool trigger = TriggerDown();
            Vector3 p = claw.localPosition;

            switch (phase)
            {
                case Phase.Ready:
                    info.text = "Press START to drop in a coin";
                    break;
                case Phase.Move:
                    timeLeft -= dt;
                    p.x = Mathf.Clamp(p.x + lean.x * ClawSpeed * dt, MinXZ.x, MaxXZ.x);
                    p.z = Mathf.Clamp(p.z + lean.y * ClawSpeed * dt, MinXZ.y, MaxXZ.y);
                    claw.localPosition = p;
                    info.text = holder < 0
                        ? $"Grab the stick and lean it  ·  {Mathf.CeilToInt(timeLeft)}"
                        : $"Trigger or DROP to drop  ·  {Mathf.CeilToInt(timeLeft)}";
                    if (holder >= 0 && lean.sqrMagnitude > 0.04f) Rumble(holder, 0.15f, 0.05f);
                    if (trigger || timeLeft <= 0f) DoDrop();
                    break;
                case Phase.Drop:
                    SetProngs(Mathf.Lerp(30f, 48f, phaseTime / 0.3f));
                    p.y = Mathf.MoveTowards(p.y, GrabY, 0.55f * dt);
                    claw.localPosition = p;
                    if (p.y <= GrabY + 1e-3f) Go(Phase.Close);
                    break;
                case Phase.Close:
                    SetProngs(Mathf.Lerp(48f, 12f, phaseTime / 0.5f));
                    if (phaseTime >= 0.5f) { TryCatch(); Go(Phase.Rise); }
                    break;
                case Phase.Rise:
                    p.y = Mathf.MoveTowards(p.y, TopY, 0.45f * dt);
                    claw.localPosition = p;
                    if (caught != null && slipAt >= 0f && p.y > GrabY + 0.3f) Slip();
                    if (p.y >= TopY - 1e-3f) Go(Phase.Carry);
                    break;
                case Phase.Carry:
                    var flat = Vector3.MoveTowards(new Vector3(p.x, 0, p.z), new Vector3(Chute.x, 0, Chute.z), 0.35f * dt);
                    claw.localPosition = new Vector3(flat.x, TopY, flat.z);
                    if ((flat - new Vector3(Chute.x, 0, Chute.z)).sqrMagnitude < 1e-5f) Go(Phase.Release);
                    break;
                case Phase.Release:
                    SetProngs(Mathf.Lerp(12f, 40f, phaseTime / 0.3f));
                    if (caught != null && phaseTime > 0.25f) { won = caught; caught = null; prizeFall = 0f; }
                    if (won != null) FallToDoor(dt);
                    if (phaseTime > 1.6f) Finish();
                    break;
                case Phase.Result:
                    if (won != null) FallToDoor(dt);
                    SetProngs(Mathf.MoveTowards(uppers.Count > 0 ? uppers[0].localEulerAngles.z : 30f, 30f, 40f * dt));
                    info.text = "START: play again  ·  EXIT: leave";
                    break;
            }

            if (caught != null) caught.localPosition = claw.localPosition + caughtOffset;
            UpdateGantry();
            for (int h = 0; h < 2; h++)
                if (rumbleUntil[h] > 0 && Time.time > rumbleUntil[h]) Rumble(h, 0f, 0f);
        }

        // ---------------------------------------------------------------- the stick

        /// <summary>Grab the ball with grip; leaning it returns how far it leans (-1..1 each way, x and z).</summary>
        Vector2 Stick()
        {
            var ht = HandTracking.Instance;
            Vector3 ballRest = StickPivot + Vector3.up * StickLen;
            if (ht == null) { holder = -1; stick.localRotation = Quaternion.identity; return Vector2.zero; }
            if (holder >= 0)
            {
                var s = ht.Get((HandSide)holder);
                if (!s.tracked || s.grip < 0.3f) holder = -1;
            }
            if (holder < 0)
                for (int h = 0; h < 2; h++)
                {
                    var s = ht.Get((HandSide)h);
                    if (!s.tracked || s.grip < 0.6f) continue;
                    if (Vector3.Distance(machine.InverseTransformPoint(s.palm), ballRest) < 0.13f)
                    {
                        holder = h;
                        audioSrc.PlayOneShot(grabClip, 0.4f);
                        Rumble(h, 0.5f, 0.06f);
                        break;
                    }
                }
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
            float max = Mathf.Sin(MaxLean * Mathf.Deg2Rad);
            var lean = new Vector2(tip.x, tip.z) / max;
            if (lean.magnitude < 0.15f) return Vector2.zero; // dead zone
            return Vector2.ClampMagnitude(lean, 1f);
        }

        bool TriggerDown()
        {
            var ht = HandTracking.Instance;
            bool down = false;
            for (int h = 0; h < 2; h++)
            {
                float t = ht != null && ht.Get((HandSide)h).tracked ? ht.Get((HandSide)h).pinch : 0f;
                if (t > 0.75f && !trigWas[h]) down = true;
                if (t > 0.75f) trigWas[h] = true; else if (t < 0.35f) trigWas[h] = false;
            }
            return down;
        }

        // ---------------------------------------------------------------- the claw

        void Go(Phase p)
        {
            phase = p;
            phaseTime = 0f;
            dropButton.Show(p == Phase.Move);
        }

        void DoDrop()
        {
            audioSrc.PlayOneShot(dropClip, 0.6f);
            info.text = "Dropping...";
            if (holder >= 0) Rumble(holder, 0.7f, 0.1f);
            Go(Phase.Drop);
        }

        void TryCatch()
        {
            Vector3 c = claw.localPosition;
            Transform best = null; float bd = CatchRadius;
            foreach (var t in prizes)
            {
                if (t == won) continue;
                float d = new Vector2(t.localPosition.x - c.x, t.localPosition.z - c.z).magnitude;
                if (d < bd) { bd = d; best = t; }
            }
            slipAt = -1f;
            if (best == null) { audioSrc.PlayOneShot(grabClip, 0.3f); return; }
            float hold = Mathf.Lerp(0.92f, 0.3f, bd / CatchRadius);
            if (Random.value > hold)
            {
                // Got it for a moment... it slips out on the way up
                caught = best;
                caughtOffset = best.localPosition - c;
                caughtOffset = new Vector3(caughtOffset.x * 0.5f, -TipBelow + 0.04f, caughtOffset.z * 0.5f);
                slipAt = 0f;
                return;
            }
            caught = best;
            caughtOffset = new Vector3(0, -TipBelow + 0.04f, 0);
            audioSrc.PlayOneShot(grabClip, 0.5f);
        }

        void Slip()
        {
            audioSrc.PlayOneShot(loseClip, 0.4f);
            Restock(caught, keepXZ: true);
            caught = null;
            slipAt = -1f;
        }

        /// <summary>The won prize falls down the chute and out of the door onto the tray.</summary>
        void FallToDoor(float dt)
        {
            prizeFall += dt;
            float u = Mathf.Clamp01(prizeFall / 0.7f);
            Vector3 top = new Vector3(Chute.x, TopY - TipBelow, Chute.z);
            Vector3 p = u < 0.65f
                ? Vector3.Lerp(top, new Vector3(Chute.x, Door.y, Chute.z), (u / 0.65f) * (u / 0.65f))
                : Vector3.Lerp(new Vector3(Chute.x, Door.y, Chute.z), Tray, (u - 0.65f) / 0.35f);
            won.localPosition = p;
        }

        void Finish()
        {
            bool gotOne = won != null;
            if (gotOne)
            {
                prizesWon++;
                audioSrc.PlayOneShot(winClip, 0.8f);
                big.text = "YOU WON A PRIZE!";
                for (int h = 0; h < 2; h++) Rumble(h, 0.8f, 0.25f);
            }
            else
            {
                audioSrc.PlayOneShot(loseClip, 0.5f);
                big.text = "SO CLOSE!";
            }
            Go(Phase.Result);
        }

        void Restock(Transform t, bool keepXZ = false)
        {
            if (t == null) return;
            var home = prizeHome[t];
            if (keepXZ)
            {
                var p = t.localPosition;
                home = new Vector3(Mathf.Clamp(p.x, -0.5f, 0.5f), home.y, Mathf.Clamp(p.z, -0.42f, 0.42f));
                if (home.x < -0.28f && home.z > 0.18f) home.x = -0.2f;
            }
            t.localPosition = home;
        }

        void ReturnWonPrize()
        {
            if (won == null) return;
            Restock(won);
            won = null;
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
            Vector3 top = new Vector3(p.x, 2.36f, p.z);
            float len = Mathf.Max(0.01f, top.y - p.y);
            cable.localPosition = new Vector3(p.x, p.y + len * 0.5f, p.z);
            cable.localScale = new Vector3(0.008f, len * 0.5f, 0.008f);
        }

        void ShowAttract()
        {
            if (info == null) return;
            info.text = prizesWon > 0 ? $"PRIZES WON: {prizesWon}" : "Press PLAY on the console";
            big.text = "";
            dropButton?.Show(false);
            if (railX != null) UpdateGantry();
        }

        void LateUpdate()
        {
            // While nobody plays, the gantry follows the wandering claw
            if (ctx == null && claw != null && railX != null) UpdateGantry();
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
            var target = prizes.Count > 0 ? prizes[prizes.Count / 2].localPosition : Vector3.zero;
            claw.localPosition = new Vector3(target.x, 1.85f, target.z);
            SetProngs(45f);
            stick.localRotation = Quaternion.Euler(-18f, 0, 14f);
            dropButton.Show(true);
            info.text = "Trigger or DROP to drop  ·  14";
            UpdateGantry();
        }
    }
}
