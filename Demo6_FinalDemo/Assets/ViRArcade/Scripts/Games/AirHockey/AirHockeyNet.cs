using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using UnityEngine;

namespace ViR.AirHockey
{
    /// <summary>
    /// Small UDP link between two headsets on the same Wi-Fi. All positions are in table space, so the
    /// two headsets never need to agree on world coordinates.
    ///
    /// Unreliable, every frame: <see cref="StateMsg"/> (your mallet, and the puck while you own it).
    /// Reliable (resent until acknowledged): <see cref="EventMsg"/> (goals, serves, game over, rematch).
    /// Also pings for round-trip time. LAN beacons let the client find the host when Meta's
    /// colocation discovery isn't available (the editor).
    /// </summary>
    public class AirHockeyNet : IDisposable
    {
        public const int GamePort = 47777;
        /// <summary>How many copies of the arcade can run on one computer (each gets the next beacon / game port).</summary>
        public const int LocalCopies = 4;
        public const int BeaconPort = 47778;
        const byte Protocol = 5;

        public enum Kind : byte { Hello = 1, Welcome = 2, State = 3, Event = 4, Ack = 5, Ping = 6, Pong = 7, Bye = 8, Data = 9, RData = 10, RAck = 11 }

        public struct StateMsg
        {
            public float time;
            public Vector2 malletPos, malletVel;
            public bool malletOnTable;
            public bool hasPuck;          // sender currently simulates the puck
            public PuckState puck;
            public bool puckHeld;
            public ushort puckSeq;        // increases on every authority change / reset
            // Latest puck contact on the sender's side, so the other headset hears every hit
            public byte contactSeq;
            public ContactKind contactKind;
            public float contactSpeed;
            public Vector2 contactPoint;
        }

        public enum EventKind : byte { Countdown = 1, Goal = 2, Serve = 3, GameOver = 4, Rematch = 5, Leave = 6,
            // arcade-level
            TrackSelect = 10, Play = 11, ExitToArcade = 12, ZorbStart = 13 }

        public struct EventMsg
        {
            public ushort id;
            public EventKind kind;
            public byte a, b, c;          // event-specific (side, scoreA, scoreB, ...)
        }

        public bool IsHost { get; }
        // Judged against the last time WE ran: if this copy was frozen (an editor window in the background, the headset
        // taken off) the friend's packets are waiting in the inbox, not missing. Without this, the first frame back
        // thought the friend had gone, and a WITH A FRIEND press started a round for one.
        // In the editor (two copies on one laptop) the copy in the background window gets frozen by the OS while you
        // click in the other one, so it goes quiet for a while without having left: give it much longer there.
        // (Stopping Play still says goodbye right away.)
        public bool Connected => peer != null && Mathf.Min(Time.realtimeSinceStartup, lastUpdate + 0.5f) - lastHeard < QuietLimit;
        static float QuietLimit => Application.isEditor ? 60f : 4f;
        float lastUpdate = -100f;
        public float RoundTrip { get; private set; } = 0.03f;
        public IPEndPoint Peer => peer;

        public event Action<StateMsg> StateReceived;
        public event Action<EventMsg> EventReceived;
        /// <summary>Unreliable game-specific payload (channel, bytes).</summary>
        public event Action<byte, byte[]> DataReceived;
        public event Action PeerJoined;
        public event Action PeerLeft;

        readonly UdpClient socket;
        readonly Thread receiver;
        readonly ConcurrentQueue<(IPEndPoint from, byte[] data)> inbox = new ConcurrentQueue<(IPEndPoint, byte[])>();
        volatile bool running = true;
        IPEndPoint peer;
        float lastHeard = -100f, lastPing, lastBeacon;
        ushort nextEventId = 1;
        readonly Dictionary<ushort, (EventMsg msg, float sentAt)> unacked = new Dictionary<ushort, (EventMsg, float)>();
        readonly HashSet<ushort> seenEvents = new HashSet<ushort>();

        // ---- Confirmed data: resent until the other side acknowledges (START, final scores, results)
        ushort nextDataId = 1;
        readonly Dictionary<ushort, (byte[] packet, float sentAt)> unackedData = new Dictionary<ushort, (byte[], float)>();
        readonly HashSet<ushort> seenData = new HashSet<ushort>();

        // ---- Shared clock: the host's Time.realtimeSinceStartup, estimated from ping / pong
        float clockOffset; bool haveClock; float bestRtt = 9f;
        /// <summary>The same clock on both headsets (the host's), to a few milliseconds: start rounds together.</summary>
        public float SharedTime => Time.realtimeSinceStartup + (IsHost ? 0f : clockOffset);
        public bool ClockSynced => IsHost || haveClock;

        // ---- Connection quality
        int pingsSent, pongsBack, windowPings, windowPongs; float windowStart;
        /// <summary>Share of pings that got no answer over the last ~10 s.</summary>
        public float Loss { get; private set; }
        public float SinceHeard => Time.realtimeSinceStartup - lastHeard;
        public string Stats => peer == null ? "not connected"
            : $"ping {Mathf.RoundToInt(RoundTrip * 1000f)} ms · lost {Mathf.RoundToInt(Loss * 100f)}% · heard {SinceHeard:0.0} s ago"
              + (SimDelay > 0f || SimLoss > 0f ? $" · <color=#FF7AB8>FAKE LAG {Mathf.RoundToInt(SimDelay * 1000f)} ms / {Mathf.RoundToInt(SimLoss * 100f)}%</color>" : "");

        // ---- Testing: pretend the Wi-Fi is bad (added delay + dropped packets), on this side's sends
        public static float SimDelay, SimLoss;
        static readonly System.Random simRng = new System.Random();
        readonly List<(float at, byte[] data, IPEndPoint to)> simQueue = new List<(float, byte[], IPEndPoint)>();
        UdpClient beacon;

        public AirHockeyNet(bool host, int port = GamePort)
        {
            IsHost = host;
            // Two copies on one computer (Multiplayer Play Mode): the second host takes the next free port
            socket = null;
            for (int k = 0; host && k < LocalCopies && socket == null; k++)
                try { socket = new UdpClient(port + k); } catch (SocketException) { }
            socket ??= new UdpClient(host ? 0 : 0);
            receiver = new Thread(Receive) { IsBackground = true, Name = "AirHockeyNet" };
            receiver.Start();
        }

        public int LocalPort => ((IPEndPoint)socket.Client.LocalEndPoint).Port;

        /// <summary>Client: say hello to the host. Resent by <see cref="Update"/> until welcomed.</summary>
        /// <summary>This app run's own random id: two headsets are never mistaken for one (or one for itself),
        /// even when their network addresses come out the same (e.g. both 127.0.0.1 on a hotspot).</summary>
        public static readonly uint Me = (uint)Guid.NewGuid().GetHashCode() | 1u;

        public void Connect(IPEndPoint host)
        {
            peer = host;
            Send(w => { w.Write((byte)Kind.Hello); w.Write(Protocol); w.Write(Me); });
        }

        // ---------------------------------------------------------------- sending

        public void SendState(StateMsg s)
        {
            if (peer == null) return;
            Send(w =>
            {
                w.Write((byte)Kind.State);
                w.Write(s.time);
                Write(w, s.malletPos); Write(w, s.malletVel);
                byte flags = (byte)((s.malletOnTable ? 1 : 0) | (s.hasPuck ? 2 : 0) | (s.puckHeld ? 4 : 0));
                w.Write(flags);
                if (s.hasPuck)
                {
                    Write(w, s.puck.position); Write(w, s.puck.velocity); w.Write(s.puck.spin);
                    w.Write(s.puckSeq);
                    w.Write(s.contactSeq); w.Write((byte)s.contactKind); w.Write(s.contactSpeed); Write(w, s.contactPoint);
                }
            });
        }

        public void SendEvent(EventKind kind, byte a = 0, byte b = 0, byte c = 0)
        {
            var e = new EventMsg { id = nextEventId++, kind = kind, a = a, b = b, c = c };
            unacked[e.id] = (e, -1f);
            SendEventNow(e);
        }

        void SendEventNow(EventMsg e)
        {
            if (peer == null) return;
            unacked[e.id] = (e, Time.realtimeSinceStartup);
            Send(w => { w.Write((byte)Kind.Event); w.Write(e.id); w.Write((byte)e.kind); w.Write(e.a); w.Write(e.b); w.Write(e.c); });
        }

        /// <summary>Unreliable game-specific payload (e.g. the rival's ZAP-A-ZORB board), at most ~1 KB.</summary>
        public void SendData(byte channel, byte[] payload)
        {
            if (peer == null) return;
            Send(w => { w.Write((byte)Kind.Data); w.Write(channel); w.Write((ushort)payload.Length); w.Write(payload); });
        }

        public void SendBye()
        {
            if (peer != null) Send(w => w.Write((byte)Kind.Bye));
        }

        void Send(Action<BinaryWriter> write)
        {
            try
            {
                using var ms = new MemoryStream(64);
                using var w = new BinaryWriter(ms);
                write(w);
                SendRaw(ms.ToArray(), peer);
            }
            catch (Exception e) { Debug.LogWarning("[AirHockeyNet] send failed: " + e.Message); }
        }

        void SendRaw(byte[] data, IPEndPoint to)
        {
            if (SimLoss > 0f && simRng.NextDouble() < SimLoss) return;   // "lost on the Wi-Fi"
            if (SimDelay > 0f) { simQueue.Add((Time.realtimeSinceStartup + SimDelay * (0.8f + 0.4f * (float)simRng.NextDouble()), data, to)); return; }
            socket.Send(data, data.Length, to);
        }

        void FlushSim(float now)
        {
            for (int i = 0; i < simQueue.Count; i++)
                if (simQueue[i].at <= now)
                {
                    try { socket.Send(simQueue[i].data, simQueue[i].data.Length, simQueue[i].to); } catch (Exception) { }
                    simQueue.RemoveAt(i--);
                }
        }

        /// <summary>Like <see cref="SendData"/>, but resent until it arrives (once): for things that must not be lost.</summary>
        public void SendReliable(byte channel, byte[] payload)
        {
            if (peer == null) return;
            ushort id = nextDataId++;
            using var ms = new MemoryStream(payload.Length + 8);
            using var w = new BinaryWriter(ms);
            w.Write((byte)Kind.RData); w.Write(id); w.Write(channel); w.Write((ushort)payload.Length); w.Write(payload);
            var pkt = ms.ToArray();
            unackedData[id] = (pkt, Time.realtimeSinceStartup);
            try { SendRaw(pkt, peer); } catch (Exception) { }
        }

        static void Write(BinaryWriter w, Vector2 v) { w.Write(v.x); w.Write(v.y); }
        static Vector2 ReadV2(BinaryReader r) => new Vector2(r.ReadSingle(), r.ReadSingle());

        // ---------------------------------------------------------------- receiving

        void Receive()
        {
            var any = new IPEndPoint(IPAddress.Any, 0);
            while (running)
            {
                try
                {
                    byte[] data = socket.Receive(ref any);
                    inbox.Enqueue((new IPEndPoint(any.Address, any.Port), data));
                }
                catch (SocketException) { if (!running) return; }
                catch (ObjectDisposedException) { return; }
            }
        }

        /// <summary>Call every frame on the main thread: dispatches messages, resends, pings.</summary>
        public void Update()
        {
            float now = Time.realtimeSinceStartup;
            FlushSim(now);
            while (inbox.TryDequeue(out var item)) Handle(item.from, item.data, now);
            lastUpdate = now;
            if (now - windowStart > 10f)
            {
                Loss = windowPings > 2 ? Mathf.Clamp01(1f - windowPongs / (float)windowPings) : 0f;
                windowPings = windowPongs = 0; windowStart = now;
            }

            if (peer == null) return;
            if (!IsHost && !Connected && now - lastPing > 0.5f)
            {
                lastPing = now;
                Connect(peer); // keep knocking until the host welcomes us
            }
            else if (now - lastPing > 0.5f)
            {
                lastPing = now;
                Send(w => { w.Write((byte)Kind.Ping); w.Write(now); });
                pingsSent++; windowPings++;
            }
            foreach (var id in new List<ushort>(unackedData.Keys))
            {
                var (pkt, sentAt) = unackedData[id];
                if (now - sentAt > Mathf.Max(0.08f, RoundTrip * 2f)) { unackedData[id] = (pkt, now); try { SendRaw(pkt, peer); } catch (Exception) { } }
            }
            foreach (var id in new List<ushort>(unacked.Keys))
            {
                var (msg, sentAt) = unacked[id];
                if (now - sentAt > Mathf.Max(0.08f, RoundTrip * 2f)) SendEventNow(msg);
            }
        }

        void Handle(IPEndPoint from, byte[] data, float now)
        {
            try
            {
                using var r = new BinaryReader(new MemoryStream(data));
                var kind = (Kind)r.ReadByte();
                if (kind == Kind.Hello)
                {
                    if (!IsHost || r.ReadByte() != Protocol) return;
                    if (r.BaseStream.Length - r.BaseStream.Position >= 4 && r.ReadUInt32() == Me) return;   // our own hello: we're talking to ourselves
                    bool fresh = peer == null || !peer.Equals(from) || !Connected;
                    peer = from;
                    lastHeard = now;
                    Send(w => w.Write((byte)Kind.Welcome));
                    if (fresh) { seenData.Clear(); seenEvents.Clear(); PeerJoined?.Invoke(); }   // a (re)joined friend numbers their messages from 1 again
                    return;
                }
                if (peer == null || !from.Address.Equals(peer.Address)) return;
                bool wasConnected = Connected;
                lastHeard = now;
                switch (kind)
                {
                    case Kind.Welcome:
                        if (!wasConnected) { seenData.Clear(); seenEvents.Clear(); PeerJoined?.Invoke(); }
                        break;
                    case Kind.State:
                        var s = new StateMsg { time = r.ReadSingle(), malletPos = ReadV2(r), malletVel = ReadV2(r) };
                        byte flags = r.ReadByte();
                        s.malletOnTable = (flags & 1) != 0;
                        s.hasPuck = (flags & 2) != 0;
                        s.puckHeld = (flags & 4) != 0;
                        if (s.hasPuck)
                        {
                            s.puck = new PuckState { position = ReadV2(r), velocity = ReadV2(r), spin = r.ReadSingle() };
                            s.puckSeq = r.ReadUInt16();
                            s.contactSeq = r.ReadByte(); s.contactKind = (ContactKind)r.ReadByte(); s.contactSpeed = r.ReadSingle(); s.contactPoint = ReadV2(r);
                        }
                        StateReceived?.Invoke(s);
                        break;
                    case Kind.Event:
                        var e = new EventMsg { id = r.ReadUInt16(), kind = (EventKind)r.ReadByte(), a = r.ReadByte(), b = r.ReadByte(), c = r.ReadByte() };
                        Send(w => { w.Write((byte)Kind.Ack); w.Write(e.id); });
                        if (seenEvents.Add(e.id)) EventReceived?.Invoke(e);
                        break;
                    case Kind.Ack:
                        unacked.Remove(r.ReadUInt16());
                        break;
                    case Kind.Ping:
                        float t = r.ReadSingle();
                        Send(w => { w.Write((byte)Kind.Pong); w.Write(t); w.Write(now); });   // + our clock, for the shared clock
                        break;
                    case Kind.Pong:
                        float rtt = now - r.ReadSingle();
                        pongsBack++; windowPongs++;
                        if (rtt >= 0 && rtt < 2f)
                        {
                            RoundTrip = Mathf.Lerp(RoundTrip, rtt, 0.2f);
                            // The host's clock as of now = their stamp + half the round trip. Trust the quickest
                            // round trips most (least queueing); drift slowly toward newer ones.
                            if (!IsHost && r.BaseStream.Length - r.BaseStream.Position >= 4)
                            {
                                float sample = r.ReadSingle() + rtt * 0.5f - now;
                                bestRtt = Mathf.Min(bestRtt + 0.002f, rtt);
                                if (!haveClock) { clockOffset = sample; haveClock = true; }
                                else if (rtt <= bestRtt * 1.5f + 0.005f) clockOffset = Mathf.Lerp(clockOffset, sample, 0.3f);
                            }
                        }
                        break;
                    case Kind.RData:
                        ushort did = r.ReadUInt16();
                        byte rch = r.ReadByte();
                        int rlen = r.ReadUInt16();
                        byte[] rpl = r.ReadBytes(rlen);
                        Send(w => { w.Write((byte)Kind.RAck); w.Write(did); });
                        if (seenData.Add(did)) DataReceived?.Invoke(rch, rpl);
                        break;
                    case Kind.RAck:
                        unackedData.Remove(r.ReadUInt16());
                        break;
                    case Kind.Data:
                        byte ch = r.ReadByte();
                        int len = r.ReadUInt16();
                        DataReceived?.Invoke(ch, r.ReadBytes(len));
                        break;
                    case Kind.Bye:
                        lastHeard = -100f;
                        PeerLeft?.Invoke();
                        break;
                }
            }
            catch (EndOfStreamException) { /* truncated packet: ignore */ }
        }

        // ---------------------------------------------------------------- LAN beacon (fallback discovery)

        Thread beaconThread;

        /// <summary>
        /// Host: announce this game on the LAN once a second until someone joins (call every frame; cheap).
        /// The sending runs on a background thread: knocking on every address of the subnet can block
        /// for a moment on some networks (phone hotspots), which must never stall the game.
        /// </summary>
        public void BroadcastBeacon()
        {
            if (beaconThread != null || peer != null) return;
            int port = LocalPort;
            beaconThread = new Thread(() => BeaconLoop(port)) { IsBackground = true, Name = "AirHockeyBeaconSend" };
            beaconThread.Start();
        }

        void BeaconLoop(int port)
        {
            byte[] msg = { (byte)'V', (byte)'I', (byte)'R', Protocol, (byte)(port >> 8), (byte)port,
                           (byte)(Me >> 24), (byte)(Me >> 16), (byte)(Me >> 8), (byte)Me };
            try
            {
                beacon ??= new UdpClient { EnableBroadcast = true };
                while (running && peer == null)
                {
                    try { beacon.Send(msg, msg.Length, new IPEndPoint(IPAddress.Broadcast, BeaconPort)); } catch (Exception) { }
                    // Other copies on this same computer (Multiplayer Play Mode / a second build window)
                    for (int k = 0; k < LocalCopies; k++)
                        try { beacon.Send(msg, msg.Length, new IPEndPoint(IPAddress.Loopback, BeaconPort + k)); } catch (Exception) { }
                    // Some networks and headsets drop broadcasts, so also knock on every address of this /24.
                    var me = IPAddress.Parse(LocalAddress()).GetAddressBytes();
                    if (me.Length == 4 && me[0] != 127)
                        for (int i = 1; i < 255 && running && peer == null; i++)
                        {
                            if (i == me[3]) continue;
                            try { beacon.Send(msg, msg.Length, new IPEndPoint(new IPAddress(new byte[] { me[0], me[1], me[2], (byte)i }), BeaconPort)); }
                            catch (Exception) { /* unreachable address: skip */ }
                        }
                    Thread.Sleep(1000);
                }
            }
            catch (Exception e) { Debug.LogWarning("[AirHockeyNet] beacon failed: " + e.Message); }
            finally { beaconThread = null; }
        }

        /// <summary>Client: listens for a host's beacon in the background.</summary>
        public sealed class BeaconListener : IDisposable
        {
            readonly UdpClient udp;
            volatile IPEndPoint found;
            public IPEndPoint Found => found;
            /// <summary>The id in the beacon we heard (0 for an old build).</summary>
            public uint FoundId { get; private set; }

            /// <param name="ignoreAddress">This headset's own address, so it doesn't find its own beacon.</param>
            public BeaconListener(string ignoreAddress = null)
            {
                // On a headset: the beacon port, shared. On a computer running several copies (Multiplayer Play
                // Mode), each copy listens on its own port (the first free of BeaconPort..+3) and hosts on this
                // computer knock on all of them at 127.0.0.1.
                udp = null;
                if (Application.platform == RuntimePlatform.Android)
                {
                    udp = new UdpClient();
                    udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                    udp.Client.Bind(new IPEndPoint(IPAddress.Any, BeaconPort));
                }
                else
                    for (int k = 0; k < LocalCopies && udp == null; k++)
                        try { udp = new UdpClient(new IPEndPoint(IPAddress.Any, BeaconPort + k)); } catch (SocketException) { }
                if (udp == null) throw new SocketException();
                new Thread(() =>
                {
                    var any = new IPEndPoint(IPAddress.Any, 0);
                    try
                    {
                        while (found == null)
                        {
                            byte[] d = udp.Receive(ref any);
                            if (d.Length < 6 || d[0] != 'V' || d[1] != 'I' || d[2] != 'R' || d[3] != Protocol) continue;
                            if (d.Length >= 10 && (((uint)d[6] << 24) | ((uint)d[7] << 16) | ((uint)d[8] << 8) | d[9]) == Me) continue;   // our own beacon
                            if (d.Length < 10 && (IPAddress.IsLoopback(any.Address) || any.Address.ToString() == ignoreAddress)) continue;   // old build: can't tell it's not us
                            if (d.Length >= 10) FoundId = ((uint)d[6] << 24) | ((uint)d[7] << 16) | ((uint)d[8] << 8) | d[9];
                            found = new IPEndPoint(any.Address, (d[4] << 8) | d[5]);
                        }
                    }
                    catch (Exception) { /* closed */ }
                }) { IsBackground = true, Name = "AirHockeyBeacon" }.Start();
            }

            public void Dispose() => udp.Close();
        }

        /// <summary>This device's LAN address (no packets are sent: connecting a UDP socket just picks a route).</summary>
        static volatile string androidAddr;
        static float nextAndroidLookup;

        /// <summary>
        /// Main thread only (JNI): asks Android itself for the Wi-Fi adapter's IPv4 address (java.net.NetworkInterface).
        /// On the Quest .NET's own lookups can come back empty, and the route trick picks the 464XLAT adapter
        /// (192.0.0.4) on IPv6-only hotspots. Throttled; the result is cached for <see cref="LocalAddress"/>.
        /// </summary>
        public static void RefreshAndroidAddress(bool force = false)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (!force && Time.realtimeSinceStartup < nextAndroidLookup) return;
            nextAndroidLookup = Time.realtimeSinceStartup + 2f;
            try
            {
                string best = null, wifi = null;
                using var cls = new AndroidJavaClass("java.net.NetworkInterface");
                using var ifs = cls.CallStatic<AndroidJavaObject>("getNetworkInterfaces");
                while (ifs != null && ifs.Call<bool>("hasMoreElements"))
                {
                    using var ni = ifs.Call<AndroidJavaObject>("nextElement");
                    if (ni == null || !ni.Call<bool>("isUp") || ni.Call<bool>("isLoopback")) continue;
                    string name = (ni.Call<string>("getName") ?? "").ToLowerInvariant();
                    if (name.StartsWith("clat") || name.StartsWith("v4-") || name.StartsWith("rmnet") || name.StartsWith("tun")) continue;
                    using var addrs = ni.Call<AndroidJavaObject>("getInetAddresses");
                    while (addrs != null && addrs.Call<bool>("hasMoreElements"))
                    {
                        using var ia = addrs.Call<AndroidJavaObject>("nextElement");
                        string a = ia?.Call<string>("getHostAddress");
                        if (a == null || a.Contains(":") || !Usable(a)) continue;   // IPv4 only
                        if (name.StartsWith("wlan") || name.StartsWith("wl") || name.StartsWith("ap")) wifi ??= a;
                        best ??= a;
                    }
                }
                string pick = wifi ?? best;
                if (pick != null) androidAddr = pick;
            }
            catch (Exception e) { Debug.LogWarning("[AirHockeyNet] Android address lookup failed: " + e.Message); }
#endif
        }

        public static string LocalAddress()
        {
            // 0) What Android says the Wi-Fi address is (looked up on the main thread)
            var aa = androidAddr;
            if (Usable(aa)) return aa;
            // 1) The Wi-Fi adapter's own IPv4 address (wlan0 on the Quest). First, because on an IPv6-only network
            //    (e.g. an iPhone hotspot on some carriers) the route below picks Android's 464XLAT translation
            //    adapter, 192.0.0.4, which is the same on every headset and not on the Wi-Fi at all.
            try
            {
                string best = null;
                foreach (var ni in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != System.Net.NetworkInformation.OperationalStatus.Up &&
                        ni.OperationalStatus != System.Net.NetworkInformation.OperationalStatus.Unknown) continue;
                    string n = ni.Name.ToLowerInvariant();
                    if (n.StartsWith("clat") || n.StartsWith("v4-") || n.StartsWith("rmnet") || n.StartsWith("tun") || n.StartsWith("lo")) continue;
                    foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                    {
                        if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                        string a = ua.Address.ToString();
                        if (!Usable(a)) continue;
                        if (n.StartsWith("wlan") || n.StartsWith("en") || n.StartsWith("wl")) return a;   // Wi-Fi first
                        best ??= a;
                    }
                }
                if (best != null) return best;
            }
            catch (Exception) { }
            // 2) The address the OS would route out of
            try
            {
                using var s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
                s.Connect("10.255.255.255", 1);
                string a = ((IPEndPoint)s.LocalEndPoint).Address.ToString();
                if (Usable(a)) return a;
            }
            catch (Exception) { }
            // 3) Whatever the host name resolves to
            try
            {
                foreach (var ip in Dns.GetHostAddresses(Dns.GetHostName()))
                    if (ip.AddressFamily == AddressFamily.InterNetwork && Usable(ip.ToString())) return ip.ToString();
            }
            catch (Exception) { }
            return "127.0.0.1";
        }

        /// <summary>Not loopback, link-local, or the 464XLAT / DS-Lite range (192.0.0.0/29: not a real Wi-Fi address).</summary>
        static bool Usable(string a) => !string.IsNullOrEmpty(a) && !a.StartsWith("127.") && a != "0.0.0.0" && !a.StartsWith("169.254.") && !a.StartsWith("192.0.0.");

        static void Unused()
        {
        }

        public void Dispose()
        {
            running = false;
            try { SendBye(); } catch (Exception) { }
            socket.Close();
            beacon?.Close();
        }
    }
}
