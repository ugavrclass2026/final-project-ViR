using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace ViR
{
    /// <summary>
    /// Your avatar and your friend's.
    ///
    ///  • Yours follows your headset and hands (IK body from <see cref="AvatarVRTracking"/>), with your
    ///    head hidden so it never blocks your view. Its look is saved on this headset.
    ///  • Over the arcade link (<see cref="ArcadeSession"/>) every headset streams its head and hand poses
    ///    ~30 times a second, in arcade-origin space (both arcades are locked to the same spatial anchor),
    ///    and its look (appearance + body size) whenever it changes and every 2 s, so a friend who joins
    ///    late or drops a packet still sees the right outfit.
    ///  • Your friend's avatar is driven by those poses and wears their look.
    /// </summary>
    public class PlayerAvatars : MonoBehaviour
    {
        public const byte PoseChannel = 2;
        public const byte LookChannel = 3;
        const string SaveKey = "vir.avatar.look";
        const float PoseRate = 30f;
        const float LookRepeat = 2f;

        public AvatarRig Local { get; private set; }
        /// <summary>
        /// Your own avatar lives on this (otherwise unused) layer, which your headset camera doesn't draw: you never
        /// see your own body or arms in your view, in games or anywhere. Other players still see it (they draw
        /// their copy of you as their Remote), the photo booth mirror shows a separate reflected copy, and the
        /// photo camera draws every layer, so you're still in your photos.
        /// </summary>
        public const int OwnBodyLayer = 30;
        public AvatarRig Remote { get; private set; }
        /// <summary>Hide your friend's arcade avatar (you're somewhere else: up a life-size tower).</summary>
        public bool HideRemote { get; set; }
        /// <summary>
        /// You're not in the arcade (the start menu, or watching from above): your body isn't streamed, so the
        /// people playing never see you (their copy of you fades out after a moment without poses).
        /// </summary>
        public bool Hidden { get; set; }
        /// <summary>Your look changed (booth buttons, or loaded).</summary>
        public event Action LookChanged;

        Transform origin;
        Camera cam;
        ArcadeSession session;
        Transform remoteHead, remoteLeft, remoteRight;
        AvatarPose remoteTarget;
        bool remoteHasPose;
        float lastRemotePose = -100f, nextPoseSend, nextLookSend;
        string remoteLook;
        float remoteScale = 1f;
        bool lookDirty = true;

        public void Build(VisualKit kit, Transform arcadeOrigin, Camera camera)
        {
            origin = arcadeOrigin;
            cam = camera;
            if (!AvatarRig.Available) return;

            Local = AvatarRig.Create(kit, transform, "LocalAvatar", tracked: true, EnvironmentId.UI);
            if (Local == null) return;
            var t = Local.tracking;
            t.headset = cam.transform;
            t.floorOrigin = origin;
            t.hideLocalHead = false;   // your whole body is on its own layer your eyes skip; the spectator view and mirrors still see your head
            t.calibrateOnStart = true;
            Local.Import(PlayerPrefs.GetString(SaveKey, ""));
            Local.SetLayer(OwnBodyLayer);
            if (cam != null) cam.cullingMask &= ~(1 << OwnBodyLayer);

            // Your friend lives IN the arcade world (it moves round you when you walk, teleport or turn), so they
            // move with it exactly, instead of gliding after it.
            Remote = AvatarRig.Create(kit, origin, "FriendAvatar", tracked: true, EnvironmentId.UI);
            if (Remote != null)
            {
                remoteHead = new GameObject("FriendHead").transform;
                remoteLeft = new GameObject("FriendLeftHand").transform;
                remoteRight = new GameObject("FriendRightHand").transform;
                foreach (var p in new[] { remoteHead, remoteLeft, remoteRight }) p.SetParent(origin, false);
                var rt = Remote.tracking;
                rt.headset = remoteHead;
                rt.leftController = remoteLeft;
                rt.rightController = remoteRight;
                rt.floorOrigin = origin;
                rt.hideLocalHead = false;
                rt.calibrateOnStart = false;
                Remote.SetVisible(false);
            }

            // Editor previews (no tracking): keep it out of the eye camera unless a shot places it.
            if (!Application.isPlaying) Local.SetVisible(false);
        }

        public void Attach(ArcadeSession s)
        {
            if (session != null) session.DataReceived -= OnData;
            session = s;
            if (session != null)
            {
                session.DataReceived += OnData;
                session.PeerJoined += () => lookDirty = true;
            }
        }

        void OnDestroy()
        {
            if (session != null) session.DataReceived -= OnData;
        }

        // ---------------------------------------------------------------- your look

        /// <summary>Edit your look (booth buttons). Saves it and sends it to your friend.</summary>
        public void ChangeLook(Action<AvatarAppearance> edit)
        {
            if (Local?.appearance == null) return;
            edit(Local.appearance);
            Local.ApplyAppearance();
            PlayerPrefs.SetString(SaveKey, Local.Export());
            PlayerPrefs.Save();
            lookDirty = true;
            LookChanged?.Invoke();
        }

        /// <summary>Fit the avatar's body to your standing height (stand up straight first).</summary>
        public void Recalibrate()
        {
            if (Local?.tracking == null) return;
            Local.tracking.Calibrate();
            lookDirty = true;
        }

        // ---------------------------------------------------------------- per frame

        void Update()
        {
            if (Local == null || !Application.isPlaying) return;
            UpdateLocalHands();
            bool connected = session != null && session.Connected;
            if (connected && !Hidden) Send();
            UpdateRemote(connected);
        }

        void UpdateLocalHands()
        {
            var ht = HandTracking.Instance;
            var t = Local.tracking;
            if (ht == null || !DesktopRig.XRActive) { t.leftController = t.rightController = null; return; }
            t.leftController = ht.anchors[0];
            t.rightController = ht.anchors[1];
            t.trackLeftHand = ht.Get(HandSide.Left).tracked;
            t.trackRightHand = ht.Get(HandSide.Right).tracked;
        }

        void Send()
        {
            float now = Time.realtimeSinceStartup;
            if (now >= nextPoseSend)
            {
                nextPoseSend = now + 1f / PoseRate;
                var t = Local.tracking;
                var pose = new AvatarPose
                {
                    head = origin.InverseTransformPoint(cam.transform.position),
                    headRot = Quaternion.Inverse(origin.rotation) * cam.transform.rotation,
                    leftTracked = t.leftController != null && t.trackLeftHand,
                    rightTracked = t.rightController != null && t.trackRightHand,
                };
                if (pose.leftTracked)
                {
                    pose.left = origin.InverseTransformPoint(t.leftController.position);
                    pose.leftRot = Quaternion.Inverse(origin.rotation) * t.leftController.rotation;
                }
                if (pose.rightTracked)
                {
                    pose.right = origin.InverseTransformPoint(t.rightController.position);
                    pose.rightRot = Quaternion.Inverse(origin.rotation) * t.rightController.rotation;
                }
                session.Net.SendData(PoseChannel, EncodePose(pose));
            }
            if (lookDirty || now >= nextLookSend)
            {
                lookDirty = false;
                nextLookSend = now + LookRepeat;
                session.Net.SendData(LookChannel, EncodeLook(Local.Export(), Local.SkeletonScale));
            }
        }

        void OnData(byte channel, byte[] data)
        {
            if (channel == PoseChannel && TryDecodePose(data, out var p))
            {
                remoteTarget = p;
                snaps.Add((Time.realtimeSinceStartup, p));
                if (snaps.Count > 40) snaps.RemoveRange(0, snaps.Count - 40);
                if (!remoteHasPose) SnapRemote();
                remoteHasPose = true;
                lastRemotePose = Time.realtimeSinceStartup;
            }
            else if (channel == LookChannel && TryDecodeLook(data, out var json, out float scale))
            {
                remoteLook = json;
                remoteScale = scale;
                Remote?.Import(json);
                if (Remote != null) Remote.SkeletonScale = scale;
            }
        }

        void SnapRemote()
        {
            if (remoteHead == null) return;
            remoteHead.SetLocalPositionAndRotation(remoteTarget.head, remoteTarget.headRot);
            if (remoteTarget.leftTracked) remoteLeft.SetLocalPositionAndRotation(remoteTarget.left, remoteTarget.leftRot);
            if (remoteTarget.rightTracked) remoteRight.SetLocalPositionAndRotation(remoteTarget.right, remoteTarget.rightRot);
        }

        void UpdateRemote(bool connected)
        {
            if (Remote == null) return;
            bool show = !HideRemote && connected && remoteHasPose && Time.realtimeSinceStartup - lastRemotePose < 1.5f;
            if (!show)
            {
                Remote.SetVisible(false);
                if (!connected) { remoteHasPose = false; snaps.Clear(); }
                return;
            }
            bool appearing = !Remote.Visible;
            // They teleported (or snap-turned): jump there instead of sliding across the arcade
            if (appearing || (remoteHead.localPosition - remoteTarget.head).sqrMagnitude > 0.6f * 0.6f) SnapRemote();
            // Shown a moment in the past, gliding between the two updates either side of that moment: smooth even
            // though updates arrive ~30 a second, unevenly, and sometimes not at all.
            var at = Sample(Time.realtimeSinceStartup - InterpDelay);
            float k = 1f - Mathf.Exp(-40f * Time.deltaTime);   // just rounds off the corners
            Follow(remoteHead, at.head, at.headRot, k);
            if (at.leftTracked) Follow(remoteLeft, at.left, at.leftRot, k);
            if (at.rightTracked) Follow(remoteRight, at.right, at.rightRot, k);
            Remote.tracking.trackLeftHand = remoteTarget.leftTracked;
            Remote.tracking.trackRightHand = remoteTarget.rightTracked;
            Remote.SetVisible(true);
            if (appearing)
            {
                // Re-apply the latest look on (re)appearing, in case one arrived while hidden.
                if (remoteLook != null) Remote.Import(remoteLook);
                Remote.SkeletonScale = remoteScale;
            }
        }

        const float InterpDelay = 0.1f;
        readonly List<(float t, AvatarPose p)> snaps = new List<(float, AvatarPose)>();

        /// <summary>The friend's pose at time t, between the two received updates around it (a teleport jumps).</summary>
        AvatarPose Sample(float t)
        {
            if (snaps.Count == 0) return remoteTarget;
            if (t <= snaps[0].t) return snaps[0].p;
            for (int i = snaps.Count - 1; i > 0; i--)
            {
                var (t0, a) = snaps[i - 1];
                var (t1, b) = snaps[i];
                if (t < t0) continue;
                if (t > t1) return b;   // newer than everything we have: hold the latest
                if ((b.head - a.head).sqrMagnitude > 0.6f * 0.6f) return b;   // teleported: no sliding
                float u = t1 - t0 > 1e-4f ? (t - t0) / (t1 - t0) : 1f;
                var o = b;
                o.head = Vector3.Lerp(a.head, b.head, u); o.headRot = Quaternion.Slerp(a.headRot, b.headRot, u);
                if (a.leftTracked && b.leftTracked) { o.left = Vector3.Lerp(a.left, b.left, u); o.leftRot = Quaternion.Slerp(a.leftRot, b.leftRot, u); }
                if (a.rightTracked && b.rightTracked) { o.right = Vector3.Lerp(a.right, b.right, u); o.rightRot = Quaternion.Slerp(a.rightRot, b.rightRot, u); }
                return o;
            }
            return snaps[snaps.Count - 1].p;
        }

        void Follow(Transform t, Vector3 localPos, Quaternion localRot, float k)
        {
            // Smoothed in arcade space (t is a child of the arcade world), so your own moving/turning never smears them
            t.localPosition = Vector3.Lerp(t.localPosition, localPos, k);
            t.localRotation = Quaternion.Slerp(t.localRotation, localRot, k);
        }

        // ---------------------------------------------------------------- wire format (unit-tested)

        public struct AvatarPose
        {
            public Vector3 head, left, right;
            public Quaternion headRot, leftRot, rightRot;
            public bool leftTracked, rightTracked;
        }

        const byte PoseVersion = 1, LookVersion = 1;

        public static byte[] EncodePose(AvatarPose p)
        {
            using var ms = new MemoryStream(96);
            using var w = new BinaryWriter(ms);
            w.Write(PoseVersion);
            w.Write((byte)((p.leftTracked ? 1 : 0) | (p.rightTracked ? 2 : 0)));
            Write(w, p.head); Write(w, p.headRot);
            if (p.leftTracked) { Write(w, p.left); Write(w, p.leftRot); }
            if (p.rightTracked) { Write(w, p.right); Write(w, p.rightRot); }
            return ms.ToArray();
        }

        public static bool TryDecodePose(byte[] data, out AvatarPose p)
        {
            p = default;
            try
            {
                using var r = new BinaryReader(new MemoryStream(data));
                if (r.ReadByte() != PoseVersion) return false;
                byte flags = r.ReadByte();
                p.leftTracked = (flags & 1) != 0;
                p.rightTracked = (flags & 2) != 0;
                p.head = ReadV3(r); p.headRot = ReadQ(r);
                if (p.leftTracked) { p.left = ReadV3(r); p.leftRot = ReadQ(r); }
                if (p.rightTracked) { p.right = ReadV3(r); p.rightRot = ReadQ(r); }
                return IsFinite(p.head) && IsFinite(p.left) && IsFinite(p.right);
            }
            catch (EndOfStreamException) { return false; }
        }

        public static byte[] EncodeLook(string json, float skeletonScale)
        {
            using var ms = new MemoryStream(160);
            using var w = new BinaryWriter(ms);
            w.Write(LookVersion);
            w.Write(skeletonScale);
            byte[] text = Encoding.UTF8.GetBytes(json ?? "");
            w.Write((ushort)Mathf.Min(text.Length, 900));
            w.Write(text, 0, Mathf.Min(text.Length, 900));
            return ms.ToArray();
        }

        public static bool TryDecodeLook(byte[] data, out string json, out float skeletonScale)
        {
            json = null;
            skeletonScale = 1f;
            try
            {
                using var r = new BinaryReader(new MemoryStream(data));
                if (r.ReadByte() != LookVersion) return false;
                skeletonScale = r.ReadSingle();
                if (float.IsNaN(skeletonScale) || skeletonScale < 0.5f || skeletonScale > 2f) skeletonScale = 1f;
                int len = r.ReadUInt16();
                json = Encoding.UTF8.GetString(r.ReadBytes(len));
                return true;
            }
            catch (EndOfStreamException) { return false; }
        }

        static void Write(BinaryWriter w, Vector3 v) { w.Write(v.x); w.Write(v.y); w.Write(v.z); }
        static void Write(BinaryWriter w, Quaternion q) { w.Write(q.x); w.Write(q.y); w.Write(q.z); w.Write(q.w); }
        static Vector3 ReadV3(BinaryReader r) => new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
        static Quaternion ReadQ(BinaryReader r)
        {
            var q = new Quaternion(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
            float m = Mathf.Sqrt(q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w);
            return m > 1e-4f && !float.IsNaN(m) ? new Quaternion(q.x / m, q.y / m, q.z / m, q.w / m) : Quaternion.identity;
        }
        static bool IsFinite(Vector3 v) => !(float.IsNaN(v.x) || float.IsNaN(v.y) || float.IsNaN(v.z) || float.IsInfinity(v.x) || float.IsInfinity(v.y) || float.IsInfinity(v.z));
    }
}
