using System.IO;
using UnityEngine;

namespace ViR.Mini
{
    /// <summary>
    /// A booth game two headsets can play together (side by side, or as a team). Each headset runs its own round;
    /// over the arcade link they share who pressed START (both rounds count down together) and, a few times a
    /// second, each side's score, clock and a handful of game numbers (<see cref="SendState"/> /
    /// <see cref="OnFriendState"/>), so you see your friend's side move and the winner is called on both.
    /// Seat 0 is the first player (the left START), seat 1 the second (the right START).
    /// </summary>
    public abstract class VersusGame : MiniGame, ISharedGame
    {
        const byte MsgRestart = 1, MsgState = 2, MsgEvent = 3, MsgFinal = 4;

        /// <summary>Your friend's final score for this round has arrived (both sides then call the same result).</summary>
        protected bool FriendFinal { get; private set; }

        /// <summary>This game's own arcade-link channel (unique per game).</summary>
        protected abstract byte Channel { get; }
        /// <summary>Team games (the band) add both scores into one; versus games call a winner.</summary>
        protected virtual bool TeamGame => false;

        protected int friendScore;
        protected float friendTime;
        protected bool friendHere;
        float nextSend;
        bool hooked;

        static ArcadeSession Session => ArcadeSession.Instance;
        /// <summary>Your friend is at this same game right now (over the link).</summary>
        protected bool Versus => !PlaysAlone && FriendAround;
        /// <summary>A friend is connected and at this game (whether or not you chose to race them).</summary>
        protected bool FriendAround => Session != null && Session.Connected && ctx != null && (friendHere || ctx.friendHere());
        /// <summary>The game was set to 1 PLAYER: the computer plays the other side even with a friend around.</summary>
        protected virtual bool PlaysAlone => UsesPlayerCount && ctx != null && !ctx.twoPlayerMode;
        /// <summary>0 = player one's side, 1 = player two's.</summary>
        protected int Seat => ctx != null && ctx.secondPlayer ? 1 : 0;

        protected override void OnEnter() => Hook();

        public void FriendJoined()
        {
            Debug.Log($"[2P] {name}: FriendJoined (alone={PlaysAlone})");
            if (PlaysAlone) return;   // 1 PLAYER: the computer has the other side
            friendHere = true;
            Hook();
            OnFriendJoined();
            // Never knock a round back to READY: their START (or ours, once we see them) may already be counting down.
            // Waiting for them? The lobby sees them now and starts both rounds by itself.
            if (IsOver) EnterReady();
        }

        public void FriendLeft()
        {
            friendHere = false;
            OnFriendLeft();
        }

        protected virtual void OnFriendJoined() { }
        protected virtual void OnFriendLeft() { }

        protected override void StartCountdown()
        {
            base.StartCountdown();
            friendScore = 0;
            FriendFinal = false;
            CancelInvoke(nameof(FinalTimeout));
            if (!Versus) return;
            // GO! at one shared moment (the host's clock), sent so it can't be lost: both rounds start together
            float goAt = ShareGo();
            using var ms = new MemoryStream(8);
            using var w = new BinaryWriter(ms);
            w.Write(MsgRestart);
            w.Write(goAt);
            Session.SendReliable(Channel, ms.ToArray());
            Debug.Log($"[2P] {name}: sent START");
        }

        /// <summary>The round ended: tell your friend your final score (confirmed), and wait for theirs.</summary>
        protected override void OnGameOverShared()
        {
            if (!Versus) return;
            using var ms = new MemoryStream(8);
            using var w = new BinaryWriter(ms);
            w.Write(MsgFinal);
            w.Write((byte)Seat);
            w.Write(score);
            Session.SendReliable(Channel, ms.ToArray());
            if (!FriendFinal) Invoke(nameof(FinalTimeout), 4f);
        }

        /// <summary>Their final never came (they left?): call it on the last score we heard.</summary>
        void FinalTimeout() { if (!FriendFinal) { FriendFinal = true; RefreshResult(); } }

        /// <summary>Send your side (rate limited to ~20 a second unless forced).</summary>
        protected void SendState(bool force = false, params float[] extra)
        {
            if (!Versus || (!force && Time.unscaledTime < nextSend)) return;
            nextSend = Time.unscaledTime + 0.05f;
            using var ms = new MemoryStream(16 + extra.Length * 4);
            using var w = new BinaryWriter(ms);
            w.Write(MsgState);
            w.Write((byte)Seat);
            w.Write(score);
            w.Write(timeLeft);
            w.Write((byte)extra.Length);
            foreach (var f in extra) w.Write(f);
            Session.SendData(Channel, ms.ToArray());
        }

        /// <summary>A one-off happening (a swing, a jump, a hit) with a code and a value.</summary>
        protected void SendEvent(byte code, float value = 0f)
        {
            if (!Versus) return;
            using var ms = new MemoryStream(8);
            using var w = new BinaryWriter(ms);
            w.Write(MsgEvent);
            w.Write((byte)Seat);
            w.Write(code);
            w.Write(value);
            Session.SendData(Channel, ms.ToArray());
        }

        /// <summary>Your friend's side: their seat, score, clock and extra numbers.</summary>
        protected virtual void OnFriendState(int seat, int theirScore, float theirTime, float[] extra) { }
        protected virtual void OnFriendEvent(int seat, byte code, float value) { }

        void Hook()
        {
            if (hooked || Session == null) return;
            Session.DataReceived += OnData;
            hooked = true;
        }

        void OnDisable()
        {
            if (!hooked || Session == null) return;
            Session.DataReceived -= OnData;
            hooked = false;
        }

        void OnData(byte channel, byte[] data)
        {
            if (channel != Channel || data.Length < 1 || ctx == null || PlaysAlone) { if (channel == Channel) Debug.Log($"[2P] {name}: ignored msg {(data.Length > 0 ? data[0] : 0)} (ctx={(ctx != null)} alone={PlaysAlone})"); return; }
            friendHere = true;
            try
            {
                using var r = new BinaryReader(new MemoryStream(data, 1, data.Length - 1));
                switch (data[0])
                {
                    case MsgRestart:
                        {
                            // They pressed START: so do we (without echoing it back), GO! at the same shared moment.
                            // Both pressed at once: both use the later GO!.
                            float theirGo = r.BaseStream.Length - r.BaseStream.Position >= 4 ? r.ReadSingle() : -1f;
                            Debug.Log($"[2P] {name}: friend's START arrived (ready={IsReady} over={IsOver} counting={IsCountingDown} playing={playing})");
                            if (IsOver || IsReady || playing)
                            {
                                base.StartCountdown();
                                friendScore = 0;
                                FriendFinal = false;
                                CancelInvoke(nameof(FinalTimeout));
                                AdoptGo(theirGo);
                            }
                            else if (IsCountingDown) AdoptGo(theirGo);
                        }
                        break;
                    case MsgFinal:
                        {
                            r.ReadByte();
                            friendScore = r.ReadInt32();
                            FriendFinal = true;
                            CancelInvoke(nameof(FinalTimeout));
                            RefreshResult();   // (does nothing until our own round is over)
                        }
                        break;
                    case MsgState:
                        int seat = r.ReadByte();
                        int s = r.ReadInt32();
                        float t = r.ReadSingle();
                        int n = r.ReadByte();
                        var extra = new float[n];
                        for (int i = 0; i < n; i++) extra[i] = r.ReadSingle();
                        if (!FriendFinal) friendScore = s;   // a late live update never overwrites their final
                        friendTime = t;
                        OnFriendState(seat == Seat ? 1 - Seat : seat, s, t, extra); // both think they're P1: put them on the other side
                        break;
                    case MsgEvent:
                        int es = r.ReadByte();
                        byte code = r.ReadByte();
                        float v = r.ReadSingle();
                        OnFriendEvent(es == Seat ? 1 - Seat : es, code, v);
                        break;
                }
            }
            catch (EndOfStreamException) { }
        }

        protected override string OverLine(bool best)
        {
            if (!friendHere || PlaysAlone) return base.OverLine(best);
            if (!FriendFinal) return "<color=#7FE8FF>Waiting for your friend's final score…</color>";
            if (TeamGame) return $"<color=#FFE45C>BAND SCORE {score + friendScore}</color>";
            string result = score > friendScore ? "<color=#FFE45C>YOU WIN!</color>" : score < friendScore ? "YOUR FRIEND WINS" : "IT'S A TIE!";
            return $"{result}   {score} – {friendScore}";
        }
    }
}
