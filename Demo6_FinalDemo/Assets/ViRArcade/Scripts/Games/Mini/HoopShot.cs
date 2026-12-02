using System.Collections.Generic;
using UnityEngine;

namespace ViR.Mini
{
    /// <summary>
    /// HOOP SHOT, 1-2 players: two hoops side by side. Grab a ball off your rack (grip or trigger) and throw
    /// it through your hoop: 2 points, 3 from behind the line. 45 seconds. When your friend presses PLAY here
    /// they take the second hoop, both rounds restart together, and each of you sees the other's balls and
    /// score live (channel 5). Highest score wins.
    /// </summary>
    public class HoopShot : MiniGame, ISharedGame
    {
        /// <summary>Machine-local x of the second hoop (player two stands in front of it).</summary>
        public const float LaneTwoX = -1.3f;
        static readonly float[] LaneX = { 0f, LaneTwoX };
        const float BallR = 0.1f, RimR = 0.21f, Gravity = 9.81f, RimY = 2.0f, RimZ = -1.25f;
        const float BoardZ = -1.52f, HalfLane = 0.65f, FarZ = -1.9f, ThreeZ = 1.35f;
        const byte Channel = 5;
        const byte MsgState = 0, MsgRestart = 1;

        class Ball
        {
            public Transform t;
            public Vector3 pos, vel;
            public int held = -1;          // hand holding it, or -1
            public bool flying, scored, fromThree;
            public float life;
            public int lane, slot;
            public readonly List<(Vector3 p, float t)> trail = new List<(Vector3, float)>();
        }

        readonly Ball[] balls = new Ball[6];     // lane 0: 0-2, lane 1: 3-5
        readonly bool[] grabWas = new bool[2];
        readonly Transform[] nets = new Transform[2];
        readonly float[] netFlash = new float[2];
        readonly TMPro.TextMeshPro[] boardScore = new TMPro.TextMeshPro[2];
        AudioClip swish, bounce, grab;
        int myLane;
        int friendScore;
        float friendTime;
        bool friendHere;
        float sendIn;

        static ArcadeSession Session => ArcadeSession.Instance;
        bool Versus => Session != null && Session.Connected && ctx != null && ctx.friendHere();

        protected override string HowTo => "Grab a ball (grip or trigger), throw it in!\n2 points · 3 from behind the line";

        static Vector3 RackPos(int lane, int i) => new Vector3(LaneX[lane] + (i - 1) * 0.22f, 0.84f + BallR + 0.01f, 0.18f);
        static Vector3 Rim(int lane) => new Vector3(LaneX[lane], RimY, RimZ);

        protected override void BuildGame(Transform root)
        {
            Color a = cfg.primaryColor, b = cfg.secondaryColor;
            var dark = kit.Surface(Palette.Deep, Color.black, Env, 0.5f, b);
            var body = kit.Surface(Palette.Plum, Color.black, Env, 0.8f, b);
            swish = MiniAudio.Swish();
            bounce = MiniAudio.Bonk();
            grab = MiniAudio.Tone(72, 0.1f, 25f);
            var ballMat = new[] { kit.Neon(Palette.Warm, Env, 1.2f), kit.Neon(Palette.Cyan, Env, 1.2f) };
            var seam = kit.Neon(Palette.Deep, Env, 0.3f);

            for (int lane = 0; lane < 2; lane++)
            {
                float x = LaneX[lane];
                Color col = lane == 0 ? a : b;
                // Lane two gets its own counter (lane one uses the booth's)
                if (lane == 1)
                {
                    VisualKit.Box(root, "Counter2", new Vector3(x, 0.42f, 0), new Vector3(1.2f, 0.84f, 0.7f), body);
                    kit.NeonTube(root, new Vector3(x - 0.6f, 0.845f, 0.355f), new Vector3(x + 0.6f, 0.845f, 0.355f), b, Env, 0.012f, halo: false);
                    ArcadeDecor.CoinDoor(kit, root, new Vector3(x, 0.35f, 0.356f), Env);
                }
                // Backboard on a pole
                VisualKit.Box(root, "Pole", new Vector3(x, 1.3f, -1.62f), new Vector3(0.08f, 2.6f, 0.08f), dark);
                VisualKit.Box(root, "Board", new Vector3(x, 2.25f, BoardZ - 0.02f), new Vector3(1.1f, 0.75f, 0.03f), kit.Glass(Palette.WithAlpha(Palette.Deep, 0.5f), col, Env));
                kit.NeonFrame(root, new Vector3(x, 2.25f, BoardZ), 1.1f, 0.75f, col, Env, 0.015f);
                kit.NeonFrame(root, new Vector3(x, 2.13f, BoardZ + 0.005f), 0.4f, 0.3f, Palette.White, Env, 0.008f);
                // Big score on top of the board (everyone can read it, spectators too)
                boardScore[lane] = VisualKit.Text(root, "0", new Vector3(x, 2.85f, BoardZ), 0.26f, Palette.White, 1f, true, col);
                boardScore[lane].transform.localRotation = Quaternion.Euler(0, 180, 0);
                var tag = VisualKit.Text(root, lane == 0 ? "P1" : "P2", new Vector3(x - 0.42f, 2.52f, BoardZ + 0.01f), 0.07f, col, 0.3f, true);
                tag.transform.localRotation = Quaternion.Euler(0, 180, 0);
                // Rim + net
                kit.Ring(root, "Rim", Rim(lane), RimR, Palette.Warm, Env, 0.012f);
                VisualKit.Box(root, "RimArm", new Vector3(x, RimY, (RimZ + BoardZ) * 0.5f), new Vector3(0.04f, 0.02f, Mathf.Abs(BoardZ - RimZ) - RimR), dark);
                nets[lane] = VisualKit.Group(root, "Net", Rim(lane));
                for (int k = 0; k < 10; k++)
                {
                    float ang = k * 36f * Mathf.Deg2Rad;
                    Vector3 top = new Vector3(Mathf.Sin(ang), 0, Mathf.Cos(ang)) * RimR;
                    Vector3 bottom = new Vector3(Mathf.Sin(ang + 0.5f), 0, Mathf.Cos(ang + 0.5f)) * RimR * 0.6f + Vector3.down * 0.3f;
                    kit.NeonTube(nets[lane], top, bottom, Palette.White, Env, 0.005f, halo: false);
                }
                // Three-point line
                kit.NeonTube(root, new Vector3(x - 0.55f, 0.01f, ThreeZ), new Vector3(x + 0.55f, 0.01f, ThreeZ), Palette.Lemon, Env, 0.012f, halo: false);
                var three = VisualKit.Text(root, "3 PT", new Vector3(x, 0.012f, ThreeZ + 0.15f), 0.08f, Palette.Lemon, 0.5f, true);
                three.transform.localRotation = Quaternion.Euler(90, 180, 0);
                // Rack + balls
                VisualKit.Box(root, "Rack", new Vector3(x, 0.86f, 0.18f), new Vector3(0.75f, 0.03f, 0.2f), dark);
                for (int i = 0; i < 3; i++)
                {
                    var t = VisualKit.Group(root, "Ball", RackPos(lane, i));
                    VisualKit.Primitive(PrimitiveType.Sphere, t, "Sphere", Vector3.zero, Vector3.one * BallR * 2f, ballMat[lane]);
                    VisualKit.Primitive(PrimitiveType.Cylinder, t, "Seam", Vector3.zero, new Vector3(BallR * 2.02f, 0.002f, BallR * 2.02f), seam);
                    VisualKit.Primitive(PrimitiveType.Cylinder, t, "Seam2", Vector3.zero, new Vector3(BallR * 2.02f, 0.002f, BallR * 2.02f), seam, Quaternion.Euler(90, 0, 0));
                    balls[lane * 3 + i] = new Ball { t = t, pos = RackPos(lane, i), lane = lane, slot = i };
                }
            }
        }

        // ---------------------------------------------------------------- round

        protected override void OnRoundStart()
        {
            myLane = ctx != null && ctx.secondPlayer ? 1 : 0;
            friendScore = 0;
            foreach (var b in balls) Rack(b);
            Hook();
        }

        protected override void OnRoundTick(float dt)
        {
            for (int h = 0; h < 2; h++)
            {
                var s = Hand(h);
                bool holding = s.tracked && (s.grip > 0.6f || s.pinch > 0.6f);
                bool released = s.tracked && s.grip < 0.3f && s.pinch < 0.3f;
                var mine = Held(h);
                if (holding && !grabWas[h] && mine == null)
                {
                    var b = Nearest(Local(s.palm), 0.25f);
                    if (b != null) { b.held = h; b.flying = false; b.trail.Clear(); Play(grab, 0.3f); }
                }
                if (mine != null)
                {
                    mine.pos = Local(s.palm);
                    mine.trail.Add((mine.pos, Time.time));
                    while (mine.trail.Count > 0 && Time.time - mine.trail[0].t > 0.1f) mine.trail.RemoveAt(0);
                    if (released || !s.tracked) Throw(mine);
                }
                if (holding) grabWas[h] = true; else if (released) grabWas[h] = false;
            }

            foreach (var b in balls)
            {
                if (b.lane != myLane) continue; // the friend's balls come over the network
                if (b.flying) Fly(b, dt);
                b.t.localPosition = b.pos;
            }
            for (int l = 0; l < 2; l++)
                if (netFlash[l] > 0) { netFlash[l] -= dt; nets[l].localScale = new Vector3(1f, 1f + Mathf.Max(0, netFlash[l]), 1f); }

            boardScore[myLane].text = score.ToString();
            sendIn -= dt;
            if (sendIn <= 0f) { sendIn = 0.05f; SendState(); }
        }

        protected override void ShowScore()
        {
            scoreText.text = Mathf.CeilToInt(timeLeft).ToString();
            infoText.text = friendHere ? $"YOU {score}   ·   FRIEND {friendScore}" : $"SCORE {score}   ·   HIGH {HighScore}";
        }

        protected override string OverLine(bool best)
        {
            if (!friendHere) return base.OverLine(best);
            string result = score > friendScore ? "<color=#FFE45C>YOU WIN!</color>" : score < friendScore ? "YOUR FRIEND WINS" : "IT'S A TIE!";
            return $"{result}   {score} – {friendScore}";
        }

        Ball Held(int h) { foreach (var b in balls) if (b.held == h) return b; return null; }

        Ball Nearest(Vector3 p, float within)
        {
            Ball best = null; float bd = within * within;
            foreach (var b in balls)
            {
                if (b.held >= 0 || b.lane != myLane) continue;
                float d = (b.pos - p).sqrMagnitude;
                if (d < bd) { bd = d; best = b; }
            }
            return best;
        }

        void Throw(Ball b)
        {
            b.held = -1;
            b.flying = true;
            b.life = 0;
            b.scored = false;
            if (b.trail.Count >= 2)
            {
                var (p0, t0) = b.trail[0];
                var (p1, t1) = b.trail[b.trail.Count - 1];
                b.vel = (p1 - p0) / Mathf.Max(0.016f, t1 - t0) * 1.15f;
            }
            else b.vel = Vector3.zero;
            if (b.vel.magnitude > 10f) b.vel = b.vel.normalized * 10f;
            b.trail.Clear();
            b.fromThree = Local(Camera.main != null ? Camera.main.transform.position : transform.position).z > ThreeZ;
        }

        void Fly(Ball b, float dt)
        {
            b.life += dt;
            Vector3 prev = b.pos;
            b.vel += Vector3.down * Gravity * dt;
            b.pos += b.vel * dt;
            Vector3 rim = Rim(b.lane);
            float lx = LaneX[b.lane];

            // Basket: falling through the rim's circle
            if (!b.scored && prev.y >= RimY && b.pos.y < RimY && b.vel.y < 0)
            {
                Vector2 off = new Vector2(b.pos.x - rim.x, b.pos.z - rim.z);
                if (off.magnitude < RimR - BallR * 0.4f)
                {
                    b.scored = true;
                    score += b.fromThree ? 3 : 2;
                    netFlash[b.lane] = 0.6f;
                    Play(swish, 0.8f);
                    b.vel *= 0.3f;
                }
                else if (off.magnitude < RimR + BallR) { b.vel = new Vector3(-b.vel.x * 0.5f + off.x * 2f, -b.vel.y * 0.4f, -b.vel.z * 0.5f + off.y * 2f); Play(bounce, 0.4f); } // off the rim
            }
            // Backboard
            if (b.pos.z < BoardZ + BallR && prev.z >= BoardZ + BallR && Mathf.Abs(b.pos.x - lx) < 0.55f && Mathf.Abs(b.pos.y - 2.25f) < 0.38f)
            {
                b.pos.z = BoardZ + BallR;
                b.vel.z = -b.vel.z * 0.6f;
                Play(bounce, 0.3f);
            }
            // Floor, counter top, lane walls, back
            if (b.pos.y < BallR) { b.pos.y = BallR; b.vel.y = -b.vel.y * 0.55f; b.vel.x *= 0.8f; b.vel.z *= 0.8f; if (b.vel.y > 0.4f) Play(bounce, 0.2f); }
            if (Mathf.Abs(b.pos.x - lx) < 0.6f && Mathf.Abs(b.pos.z) < 0.35f && b.pos.y < 0.84f + BallR && prev.y >= 0.84f + BallR) { b.pos.y = 0.84f + BallR; b.vel.y = -b.vel.y * 0.4f; }
            if (b.pos.z < 0.4f && Mathf.Abs(b.pos.x - lx) > HalfLane) { b.pos.x = lx + Mathf.Sign(b.pos.x - lx) * HalfLane; b.vel.x = -b.vel.x * 0.5f; }
            if (b.pos.z < FarZ) { b.pos.z = FarZ; b.vel.z = -b.vel.z * 0.5f; }

            if (b.life > 3.5f || b.pos.z > 3f || (b.pos.y <= BallR + 0.001f && b.vel.sqrMagnitude < 0.05f)) Rack(b);
        }

        void Rack(Ball b)
        {
            b.flying = false;
            b.held = -1;
            b.vel = Vector3.zero;
            b.pos = RackPos(b.lane, b.slot);
            b.t.localPosition = b.pos;
        }

        protected override void OnRoundStop()
        {
            foreach (var b in balls) Rack(b);
            for (int h = 0; h < 2; h++) grabWas[h] = false;
            foreach (var n in nets) n.localScale = Vector3.one;
            SendState();
        }

        void OnDisable() => Unhook();

        // ---------------------------------------------------------------- two players

        public void FriendJoined()
        {
            friendHere = true;
            Hook();
            StartCountdown(); // both rounds start together
        }

        public void FriendLeft()
        {
            friendHere = false;
            int other = 1 - myLane;
            for (int i = 0; i < 3; i++) Rack(balls[other * 3 + i]);
            boardScore[other].text = "0";
        }

        protected override void StartCountdown()
        {
            if (ctx != null) myLane = ctx.secondPlayer ? 1 : 0;
            base.StartCountdown();
            if (Versus) Session.SendData(Channel, new[] { MsgRestart });
        }

        bool hooked;
        void Hook()
        {
            if (hooked || Session == null) return;
            Session.DataReceived += OnData;
            hooked = true;
            friendHere = Versus;
        }

        void Unhook()
        {
            if (!hooked || Session == null) return;
            Session.DataReceived -= OnData;
            hooked = false;
        }

        void SendState()
        {
            if (!Versus) return;
            using var ms = new System.IO.MemoryStream(64);
            using var w = new System.IO.BinaryWriter(ms);
            w.Write(MsgState);
            w.Write((byte)myLane);
            w.Write(score);
            w.Write(timeLeft);
            for (int i = 0; i < 3; i++)
            {
                var p = balls[myLane * 3 + i].pos;
                w.Write(p.x); w.Write(p.y); w.Write(p.z);
            }
            Session.SendData(Channel, ms.ToArray());
        }

        void OnData(byte channel, byte[] data)
        {
            if (channel != Channel || data.Length < 1 || ctx == null) return;
            friendHere = true;
            if (data[0] == MsgRestart)
            {
                if (IsOver || playing) base.StartCountdown(); // they pressed play again: so do we (no echo back)
                return;
            }
            if (data[0] != MsgState || data.Length < 1 + 1 + 4 + 4 + 36) return;
            using var r = new System.IO.BinaryReader(new System.IO.MemoryStream(data, 1, data.Length - 1));
            int lane = r.ReadByte();
            if (lane == myLane) lane = 1 - myLane; // both think they're P1 (joined at once): show them on the other hoop
            int s = r.ReadInt32();
            friendTime = r.ReadSingle();
            if (s > friendScore) netFlash[lane] = 0.6f;
            friendScore = s;
            boardScore[lane].text = s.ToString();
            for (int i = 0; i < 3; i++)
            {
                var b = balls[lane * 3 + i];
                Vector3 p = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                if (lane != (p.x < LaneTwoX * 0.5f ? 1 : 0)) p.x += LaneX[lane] - LaneX[1 - lane]; // mirrored lanes
                b.pos = p;
                b.t.localPosition = p;
            }
        }
    }
}
