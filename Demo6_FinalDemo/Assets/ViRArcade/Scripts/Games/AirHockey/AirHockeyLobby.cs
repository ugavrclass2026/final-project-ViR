using System;
using System.Collections.Generic;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;

namespace ViR.AirHockey
{
    /// <summary>
    /// Finds the other headset and puts both players at ONE table in the real room.
    ///
    ///  1. Look for a game for a few seconds: Meta colocation discovery (Bluetooth, headsets in the same
    ///     room) and, as a fallback, a UDP beacon on the Wi-Fi.
    ///  2. Nobody there → become the host (side A): open the game port, advertise a colocation session
    ///     whose metadata carries this headset's IP, and share a spatial anchor at the table to the
    ///     session's group.
    ///  3. Found a host → become side B: connect, load the shared anchor, and lock the table to it,
    ///     so the table appears in the same physical spot for both players.
    ///
    /// If the anchor can't be shared or found (no internet, Enhanced Spatial Services off, editor), the
    /// client places its own copy of the table in front of itself. The game still works over Wi-Fi;
    /// the two tables just aren't in the same physical place.
    /// </summary>
    public class AirHockeyLobby : IDisposable
    {
        public enum Role { Searching, Host, Client }

        public Role role = Role.Searching;
        public AirHockeyNet Net { get; private set; }
        /// <summary>The table is locked to the shared anchor (both players see it in the same place).</summary>
        public bool SharedTable { get; private set; }
        public string Status { get; private set; } = "Looking for a game nearby…";

        readonly Transform tableRoot;
        readonly Transform head;
        readonly float searchUntil;
        AirHockeyNet.BeaconListener beacon;
        IPEndPoint discovered;
        Guid group = Guid.Empty;
        OVRSpatialAnchor anchor;
        bool colocationRunning, advertising, disposed;
        readonly bool onDevice;
        const string Magic = "VIR-AIRHOCKEY";

        public AirHockeyLobby(Transform tableRoot, Transform head, float searchSeconds = 3.5f)
        {
            this.tableRoot = tableRoot;
            this.head = head;
            onDevice = DesktopRig.XRActive && Application.platform == RuntimePlatform.Android;
            searchUntil = Time.realtimeSinceStartup + searchSeconds;
            try { beacon = new AirHockeyNet.BeaconListener(); }
            catch (Exception e) { Debug.LogWarning("[AirHockeyLobby] LAN discovery unavailable: " + e.Message); }
            if (onDevice) StartDiscovery();
        }

        public void Update()
        {
            if (disposed) return;
            Net?.Update();

            if (role == Role.Searching)
            {
                if (discovered == null && beacon?.Found != null) discovered = beacon.Found;
                if (discovered != null) BecomeClient(discovered);
                else if (Time.realtimeSinceStartup > searchUntil) BecomeHost();
            }
            else if (role == Role.Host) Net.BroadcastBeacon();

            // The anchor keeps being refined by tracking; keep the table glued to it.
            if (role == Role.Client && SharedTable && anchor != null && anchor.Localized)
                tableRoot.SetPositionAndRotation(anchor.transform.position, anchor.transform.rotation);
        }

        // ---------------------------------------------------------------- discovery

        async void StartDiscovery()
        {
            try
            {
                OVRColocationSession.ColocationSessionDiscovered += OnSessionDiscovered;
                var r = await OVRColocationSession.StartDiscoveryAsync();
                colocationRunning = r.Success;
                if (!r.Success) Debug.LogWarning("[AirHockeyLobby] Colocation discovery failed: " + r.Status);
            }
            catch (Exception e) { Debug.LogWarning("[AirHockeyLobby] Colocation discovery unavailable: " + e.Message); }
        }

        void OnSessionDiscovered(OVRColocationSession.Data data)
        {
            if (role != Role.Searching || data.Metadata == null) return;
            var parts = Encoding.UTF8.GetString(data.Metadata).Split('|');
            if (parts.Length < 3 || parts[0] != Magic) return;
            if (!IPAddress.TryParse(parts[1], out var ip) || !int.TryParse(parts[2], out int port)) return;
            group = data.AdvertisementUuid;
            discovered = new IPEndPoint(ip, port);
            Debug.Log($"[AirHockeyLobby] Found colocated game at {discovered} (group {group})");
        }

        // ---------------------------------------------------------------- host

        void BecomeHost()
        {
            role = Role.Host;
            StopDiscovery();
            Net = new AirHockeyNet(host: true);
            Status = "Waiting for player 2…\nAsk a friend in this room to open AIR HOCKEY.";
            if (onDevice) AdvertiseAndShareTable();
        }

        async void AdvertiseAndShareTable()
        {
            try
            {
                string meta = $"{Magic}|{AirHockeyNet.LocalAddress()}|{Net.LocalPort}";
                var adv = await OVRColocationSession.StartAdvertisementAsync(Encoding.UTF8.GetBytes(meta));
                if (!adv.Success) { Debug.LogWarning("[AirHockeyLobby] Advertising failed: " + adv.Status); return; }
                advertising = true;
                group = adv.Value;

                var go = new GameObject("AirHockeyTableAnchor");
                go.transform.SetPositionAndRotation(tableRoot.position, tableRoot.rotation);
                anchor = go.AddComponent<OVRSpatialAnchor>();
                if (!await anchor.WhenCreatedAsync()) { Debug.LogWarning("[AirHockeyLobby] Couldn't create the table anchor"); return; }
                var save = await anchor.SaveAnchorAsync();
                if (!save.Success) Debug.LogWarning("[AirHockeyLobby] Anchor save failed: " + save.Status);
                var share = await OVRSpatialAnchor.ShareAsync(new[] { anchor }, group);
                if (share.Success) { SharedTable = true; Debug.Log("[AirHockeyLobby] Table anchor shared with group " + group); }
                else Debug.LogWarning("[AirHockeyLobby] Anchor share failed: " + share.Status + " (Enhanced Spatial Services on? Internet?)");
            }
            catch (Exception e) { Debug.LogWarning("[AirHockeyLobby] Advertise/share failed: " + e.Message); }
        }

        // ---------------------------------------------------------------- client

        void BecomeClient(IPEndPoint host)
        {
            role = Role.Client;
            StopDiscovery();
            Net = new AirHockeyNet(host: false);
            Net.Connect(host);
            Status = "Joining…";
            if (group != Guid.Empty) LoadSharedTable();
            else PlaceTableInFrontOfMe();
        }

        async void LoadSharedTable()
        {
            Status = "Lining up the table…";
            for (int attempt = 0; attempt < 10 && !disposed; attempt++)
            {
                try
                {
                    var unbound = new List<OVRSpatialAnchor.UnboundAnchor>();
                    var r = await OVRSpatialAnchor.LoadUnboundSharedAnchorsAsync(group, unbound);
                    if (r.Success && unbound.Count > 0)
                    {
                        var u = unbound[0];
                        if (await u.LocalizeAsync())
                        {
                            var go = new GameObject("AirHockeyTableAnchor");
                            anchor = go.AddComponent<OVRSpatialAnchor>();
                            u.BindTo(anchor);
                            SharedTable = true;
                            Status = "";
                            Debug.Log("[AirHockeyLobby] Table locked to the shared anchor");
                            return;
                        }
                    }
                }
                catch (Exception e) { Debug.LogWarning("[AirHockeyLobby] Anchor load failed: " + e.Message); }
                await Task.Delay(2000);
            }
            Debug.LogWarning("[AirHockeyLobby] No shared anchor; using a local table.");
            PlaceTableInFrontOfMe();
        }

        /// <summary>Fallback: side B's end of the table right in front of this player.</summary>
        void PlaceTableInFrontOfMe()
        {
            if (head == null) return;
            Vector3 fwd = head.forward;
            fwd.y = 0;
            if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
            fwd.Normalize();
            var spec = tableRoot.GetComponentInChildren<AirHockeyTableView>()?.spec ?? new TableSpec();
            Vector3 feet = new Vector3(head.position.x, tableRoot.position.y, head.position.z);
            // Side B is at local -Z, so the table's +Z points away from this player.
            tableRoot.SetPositionAndRotation(feet + fwd * (spec.HalfLength + 0.5f), Quaternion.LookRotation(fwd));
            Status = "";
        }

        // ---------------------------------------------------------------- cleanup

        async void StopDiscovery()
        {
            beacon?.Dispose();
            beacon = null;
            OVRColocationSession.ColocationSessionDiscovered -= OnSessionDiscovered;
            if (!colocationRunning) return;
            colocationRunning = false;
            try { await OVRColocationSession.StopDiscoveryAsync(); } catch (Exception) { }
        }

        public async void Dispose()
        {
            if (disposed) return;
            disposed = true;
            Net?.Dispose();
            StopDiscovery();
            if (anchor != null) UnityEngine.Object.Destroy(anchor.gameObject);
            if (advertising)
            {
                advertising = false;
                try { await OVRColocationSession.StopAdvertisementAsync(); } catch (Exception) { }
            }
        }
    }
}
