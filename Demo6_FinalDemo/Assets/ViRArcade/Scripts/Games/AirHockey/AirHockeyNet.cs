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
        public const int BeaconPort = 47778;
        const byte Protocol = 5;

        public enum Kind : byte { Hello = 1, Welcome = 2, State = 3, Event = 4, Ack = 5, Ping = 6, Pong = 7, Bye = 8, Data = 9 }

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
        public bool Connected => peer != null && Time.realtimeSinceStartup - lastHeard < 4f;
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
        UdpClient beacon;

        public AirHockeyNet(bool host, int port = GamePort)
        {
            IsHost = host;
            socket = new UdpClient(host ? port : 0);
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
                socket.Send(ms.GetBuffer(), (int)ms.Length, peer);
            }
            catch (Exception e) { Debug.LogWarning("[AirHockeyNet] send failed: " + e.Message); }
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
            while (inbox.TryDequeue(out var item)) Handle(item.from, item.data, now);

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
                    if (fresh) PeerJoined?.Invoke();
                    return;
                }
                if (peer == null || !from.Address.Equals(peer.Address)) return;
                bool wasConnected = Connected;
                lastHeard = now;
                switch (kind)
                {
                    case Kind.Welcome:
                        if (!wasConnected) PeerJoined?.Invoke();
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
                        Send(w => { w.Write((byte)Kind.Pong); w.Write(t); });
                        break;
                    case Kind.Pong:
                        float rtt = now - r.ReadSingle();
                        if (rtt >= 0 && rtt < 2f) RoundTrip = Mathf.Lerp(RoundTrip, rtt, 0.2f);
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
                udp = new UdpClient();
                udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                udp.Client.Bind(new IPEndPoint(IPAddress.Any, BeaconPort));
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
                            if (IPAddress.IsLoopback(any.Address) || any.Address.ToString() == ignoreAddress && d.Length < 10) continue;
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
