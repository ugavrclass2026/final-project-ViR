using System;
using System.Collections.Generic;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;
using ViR.AirHockey;

namespace ViR
{
    /// <summary>
    /// Two headsets in the same room share ONE arcade.
    ///
    ///  • When the arcade starts, look for a friend for a few seconds (Meta colocation over Bluetooth,
    ///    plus a Wi-Fi beacon as a fallback). Nobody there → host; found one → join.
    ///  • The host shares a spatial anchor at the arcade's origin (its play spot). The joiner loads it
    ///    and locks its whole arcade to it, so both see the track, machines and games in the same
    ///    real place.
    ///  • Moving around (hop, glide, track rides), PLAY and exit go over the link, so you get around and
    ///    enter games together: when either of you moves, both arcades shift the same way.
    ///    Games use the same link (air hockey state, ZAP-A-ZORB versus).
    /// Without a friend, everything works solo.
    /// </summary>
    public class ArcadeSession : IDisposable
    {
        public static ArcadeSession Instance { get; private set; }

        public enum Role { Searching, Host, Client }

        public Role role = Role.Searching;
        public AirHockeyNet Net { get; private set; }
        public bool Connected => Net != null && Net.Connected;
        public bool IsHost => role == Role.Host;
        /// <summary>The arcade is locked to the host's anchor (both see it in the same real place).</summary>
        public bool Aligned { get; private set; }
        /// <summary>Set by Settings → LINE UP: the players lined up by hand, so don't follow the shared anchor.</summary>
        public bool ManuallyLinedUp { get; set; }
        public string Status { get; private set; } = "Looking for a friend nearby…";

        public event Action PeerJoined;
        public event Action PeerLeft;
        public event Action<AirHockeyNet.EventMsg> EventReceived;
        /// <summary>Unreliable payloads (channel, bytes) from the other headset: 1 ZAP-A-ZORB board,
        /// 2 avatar poses, 3 avatar looks, 4 the shared arcade world position.</summary>
        public event Action<byte, byte[]> DataReceived;

        readonly Transform origin;
        float searchUntil;
        AirHockeyNet.BeaconListener beacon;
        IPEndPoint discovered;
        Guid group = Guid.Empty;
        OVRSpatialAnchor anchor;
        bool colocationRunning, advertising, disposed;
        readonly bool onDevice;
        string myAddress;
        const string Magic = "VIR-ARCADE";

        public ArcadeSession(Transform arcadeOrigin)
        {
            Instance = this;
            origin = arcadeOrigin;
            onDevice = DesktopRig.XRActive && Application.platform == RuntimePlatform.Android;
            AirHockeyNet.RefreshAndroidAddress(force: true);
            myAddress = AirHockeyNet.LocalAddress();
            // A random wait so two headsets started together don't both become hosts.
            searchUntil = Time.realtimeSinceStartup + UnityEngine.Random.Range(3f, 5.5f);
            try { beacon = new AirHockeyNet.BeaconListener(myAddress); }
            catch (Exception e) { Debug.LogWarning("[ArcadeSession] Wi-Fi discovery unavailable: " + e.Message); }
            if (onDevice) StartDiscovery();
        }

        public void Update()
        {
            if (disposed) return;
            AirHockeyNet.RefreshAndroidAddress();   // the Wi-Fi / hotspot can come up (or change) after the app starts
            Net?.Update();

            if (role == Role.Searching)
            {
                if (discovered == null && beacon?.Found != null) { discovered = beacon.Found; Debug.Log("[ArcadeSession] Heard a friend's arcade at " + discovered); }
                if (discovered != null) BecomeClient(discovered);
                else if (Time.realtimeSinceStartup > searchUntil) BecomeHost();
            }
            else if (role == Role.Host && !Connected)
            {
                Status = $"Solo ({Addr()}). A friend on the same Wi-Fi can open the arcade to join you.";
                Net.BroadcastBeacon();
                // Two hosts? The one with the higher address joins the other.
                // (Ties broken by each run's random id, so two headsets that see the same address still sort out.)
                var other = beacon?.Found;
                if (other != null)
                {
                    // Another copy on this same computer (heard on 127.0.0.1) has our address: the id decides
                    string theirs = IPAddress.IsLoopback(other.Address) ? Addr() : other.Address.ToString();
                    int c = string.CompareOrdinal(Addr(), theirs);
                    if (c > 0 || (c == 0 && beacon.FoundId != 0 && AirHockeyNet.Me > beacon.FoundId)) SwitchToClient(other);
                }
            }

            if (role == Role.Client && Aligned && !ManuallyLinedUp && anchor != null && anchor.Localized)
                origin.SetPositionAndRotation(anchor.transform.position, anchor.transform.rotation);
        }

        public void Send(AirHockeyNet.EventKind kind, byte a = 0, byte b = 0, byte c = 0)
        {
            if (Connected) Net.SendEvent(kind, a, b, c);
        }

        public void SendData(byte channel, byte[] payload)
        {
            if (Connected) Net.SendData(channel, payload);
        }

        /// <summary>Resent until your friend's headset confirms it (START, final scores): never lost.</summary>
        public void SendReliable(byte channel, byte[] payload)
        {
            if (Connected) Net.SendReliable(channel, payload);
        }

        /// <summary>One clock both headsets agree on (the host's), for starting rounds at the same moment.</summary>
        public float SharedTime => Net != null ? Net.SharedTime : Time.realtimeSinceStartup;

        /// <summary>The shared clock now (works with no session too).</summary>
        public static float Now => Instance != null ? Instance.SharedTime : Time.realtimeSinceStartup;

        /// <summary>A shared-clock moment squeezed into two bytes of an event (milliseconds, wraps every 65 s).</summary>
        public static void PackTime(float t, out byte hi, out byte lo)
        {
            int ms = Mathf.RoundToInt(t * 1000f) & 0xFFFF;
            hi = (byte)(ms >> 8); lo = (byte)ms;
        }

        /// <summary>The moment from <see cref="PackTime"/>: the one nearest to now. Falls back to now + fallback if the clocks
        /// clearly disagree (not synced yet).</summary>
        public static float UnpackTime(byte hi, byte lo, float fallback)
        {
            float now = Now;
            int ms = (hi << 8) | lo;
            int nowMs = Mathf.RoundToInt(now * 1000f) & 0xFFFF;
            int diff = ms - nowMs;
            if (diff > 32768) diff -= 65536;
            if (diff < -32768) diff += 65536;
            float t = now + diff / 1000f;
            return t < now - 1f || t > now + fallback + 2f ? now + fallback : t;
        }

        /// <summary>Ping, lost packets, last heard (for Settings / the debug panel).</summary>
        public string NetStats => Net != null && Connected ? Net.Stats : "not connected to a friend";

        // ---------------------------------------------------------------- discovery

        async void StartDiscovery()
        {
            try
            {
                OVRColocationSession.ColocationSessionDiscovered += OnSessionDiscovered;
                var r = await OVRColocationSession.StartDiscoveryAsync();
                colocationRunning = r.Success;
            }
            catch (Exception e) { Debug.LogWarning("[ArcadeSession] Colocation discovery unavailable: " + e.Message); }
        }

        void OnSessionDiscovered(OVRColocationSession.Data data)
        {
            if (data.Metadata == null) return;
            var parts = Encoding.UTF8.GetString(data.Metadata).Split('|');
            if (parts.Length < 3 || parts[0] != Magic) return;
            if (parts.Length >= 4 && parts[3] == AirHockeyNet.Me.ToString()) return;   // our own advertisement
            if (!IPAddress.TryParse(parts[1], out var ip) || !int.TryParse(parts[2], out int port)) return;
            // An address that means "this device" (it couldn't find its Wi-Fi address yet) would connect us to
            // ourselves: skip it and let the Wi-Fi beacon find them instead
            if (IPAddress.IsLoopback(ip) || parts[1] == "0.0.0.0" || parts[1] == Addr()) return;
            if (role == Role.Host)
            {
                int c = string.CompareOrdinal(Addr(), parts[1]);
                if (Connected || c < 0 || (c == 0 && (parts.Length < 4 || !uint.TryParse(parts[3], out uint theirs) || AirHockeyNet.Me <= theirs))) return;
            }
            group = data.AdvertisementUuid;
            discovered = new IPEndPoint(ip, port);
            if (role == Role.Host) SwitchToClient(discovered);
        }

        // ---------------------------------------------------------------- host

        void BecomeHost()
        {
            role = Role.Host;
            Debug.Log($"[ArcadeSession] No friend found: hosting at {myAddress}:{AirHockeyNet.GamePort}");
            Net = new AirHockeyNet(host: true);
            Hook();
            Status = $"Solo ({myAddress}). A friend on the same Wi-Fi can open the arcade to join you.";
            if (onDevice) AdvertiseAndShareOrigin();
        }

        async void AdvertiseAndShareOrigin()
        {
            try
            {
                string meta = $"{Magic}|{Addr()}|{Net.LocalPort}|{AirHockeyNet.Me}";
                var adv = await OVRColocationSession.StartAdvertisementAsync(Encoding.UTF8.GetBytes(meta));
                if (!adv.Success) { Debug.LogWarning("[ArcadeSession] Advertising failed: " + adv.Status); return; }
                advertising = true;
                group = adv.Value;
                var go = new GameObject("ArcadeOriginAnchor");
                go.transform.SetPositionAndRotation(origin.position, origin.rotation);
                anchor = go.AddComponent<OVRSpatialAnchor>();
                if (!await anchor.WhenCreatedAsync()) return;
                await anchor.SaveAnchorAsync();
                var share = await OVRSpatialAnchor.ShareAsync(new[] { anchor }, group);
                Aligned = share.Success;
                if (!share.Success) Debug.LogWarning("[ArcadeSession] Anchor share failed: " + share.Status + " (Enhanced Spatial Services on? Internet?)");
            }
            catch (Exception e) { Debug.LogWarning("[ArcadeSession] Advertise/share failed: " + e.Message); }
        }

        // ---------------------------------------------------------------- client

        void SwitchToClient(IPEndPoint host)
        {
            Unhook();
            Net?.Dispose();
            Net = null;
            if (advertising) { advertising = false; _ = StopAdvertising(); }
            BecomeClient(host);
        }

        static async Task StopAdvertising()
        {
            try { await OVRColocationSession.StopAdvertisementAsync(); } catch (Exception) { }
        }

        /// <summary>This headset's Wi-Fi address, looked up again if it wasn't known yet (the Wi-Fi / hotspot
        /// can come up after the app starts).</summary>
        string Addr()
        {
            if (string.IsNullOrEmpty(myAddress) || myAddress.StartsWith("127.") || myAddress == "0.0.0.0")
                myAddress = AirHockeyNet.LocalAddress();
            return myAddress;
        }

        void BecomeClient(IPEndPoint host)
        {
            role = Role.Client;
            Debug.Log($"[ArcadeSession] Joining {host} from {myAddress}");
            Net = new AirHockeyNet(host: false);
            Hook();
            Net.Connect(host);
            Status = "Joining your friend…";
            if (group != Guid.Empty) LoadSharedOrigin();
        }

        async void LoadSharedOrigin()
        {
            Status = "Lining up the arcade with your friend…";
            for (int attempt = 0; attempt < 10 && !disposed; attempt++)
            {
                try
                {
                    var unbound = new List<OVRSpatialAnchor.UnboundAnchor>();
                    var r = await OVRSpatialAnchor.LoadUnboundSharedAnchorsAsync(group, unbound);
                    if (r.Success && unbound.Count > 0 && await unbound[0].LocalizeAsync())
                    {
                        anchor = new GameObject("ArcadeOriginAnchor").AddComponent<OVRSpatialAnchor>();
                        unbound[0].BindTo(anchor);
                        Aligned = true;
                        return;
                    }
                }
                catch (Exception e) { Debug.LogWarning("[ArcadeSession] Anchor load failed: " + e.Message); }
                await Task.Delay(2000);
            }
            Debug.LogWarning("[ArcadeSession] No shared anchor; each player keeps their own arcade position.");
        }

        // ---------------------------------------------------------------- events

        void Hook()
        {
            Net.PeerJoined += OnJoined;
            Net.PeerLeft += OnLeft;
            Net.EventReceived += OnEvent;
            Net.DataReceived += OnData;
        }

        void Unhook()
        {
            if (Net == null) return;
            Net.PeerJoined -= OnJoined;
            Net.PeerLeft -= OnLeft;
            Net.EventReceived -= OnEvent;
            Net.DataReceived -= OnData;
        }

        void OnJoined()
        {
            Status = IsHost ? "Playing together! Your friend joined." : "Playing together!";
            Debug.Log("[ArcadeSession] Connected to " + Net.Peer);
            beacon?.Dispose();
            beacon = null;
            PeerJoined?.Invoke();
        }

        void OnLeft()
        {
            Status = "Your friend left. Playing solo.";
            Debug.Log("[ArcadeSession] Friend left");
            PeerLeft?.Invoke();
        }

        void OnEvent(AirHockeyNet.EventMsg e) => EventReceived?.Invoke(e);
        void OnData(byte channel, byte[] data) => DataReceived?.Invoke(channel, data);

        public async void Dispose()
        {
            if (disposed) return;
            disposed = true;
            Unhook();
            Net?.Dispose();
            beacon?.Dispose();
            if (colocationRunning)
            {
                OVRColocationSession.ColocationSessionDiscovered -= OnSessionDiscovered;
                try { await OVRColocationSession.StopDiscoveryAsync(); } catch (Exception) { }
            }
            if (advertising) await StopAdvertising();
            if (Instance == this) Instance = null;
        }
    }
}
