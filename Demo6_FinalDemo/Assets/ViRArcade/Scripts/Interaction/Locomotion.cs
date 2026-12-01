using System;
using System.Collections;
using UnityEngine;

namespace ViR
{
    /// <summary>
    /// Getting around the arcade. You never move: the arcade world moves around you, so it works the same
    /// in any room and with two headsets (both shift by the same amount, see ArcadeManager's world sync).
    ///
    ///   Aim:   hold a hand out in front (or point a controller) at the floor; a glowing arc shows where.
    ///   Hop:   quick pinch (or trigger tap) = jump to the arc's ring. Near a game's play spot you land
    ///          right on it, facing the game.
    ///   Glide: pinch and hold (or hold the trigger) = glide where you point; reach further to go faster.
    ///   Stick: push a thumbstick forward, aim, release = hop.
    ///   Ride:  the bay consoles' ◀ ▶ fly you along the track to the next game (<see cref="RideTo"/>).
    /// A soft dark tunnel at the edge of your view while moving helps with motion sickness (Settings).
    /// Only on in the arcade (not in games, where your hands are busy).
    /// </summary>
    public class Locomotion : MonoBehaviour
    {
        public enum Mode { GlideAndHop = 0, HopOnly = 1, Off = 2 }
        public static readonly string[] ModeNames = { "GLIDE + HOP", "HOP ONLY", "OFF" };
        public static readonly string[] SpeedNames = { "SLOW", "NORMAL", "FAST" };
        static readonly float[] Speeds = { 0.9f, 1.5f, 2.2f };

        public float maxHop = 6f;
        public float tapSeconds = 0.28f;

        /// <summary>Movement input is on (the arcade lobby).</summary>
        public bool InputEnabled { get; set; }
        /// <summary>The world moved because of this player (to share with a friend).</summary>
        public event Action<Pose> WorldMoved;
        public bool Moving => gliding || animating;

        Transform origin, world;
        Func<Pose[]> spots;
        Vector3 hallCenter;
        float hallRadius;

        LineRenderer arc;
        Transform marker;
        Renderer markerRenderer;
        Material good, bad;
        AudioSource sfx;
        AudioClip hopClip, rideClip;
        Vignette vignette;

        // Per hand
        readonly float[] pressStart = { -1f, -1f };
        readonly bool[] pressed = new bool[2];
        readonly bool[] stickAiming = new bool[2];
        int aimHand = -1;
        Vector3 target;
        bool targetValid;
        bool gliding;
        Vector3 glideVel;
        bool animating;
        Coroutine anim;
        Camera cam;
        const int Points = 40;

        public void Build(VisualKit kit, Transform arcadeOrigin, Transform arcadeWorld, Func<Pose[]> bayspots, Vector3 center, float radius)
        {
            origin = arcadeOrigin;
            world = arcadeWorld;
            spots = bayspots;
            hallCenter = center;
            hallRadius = radius;

            arc = new GameObject("MoveArc").AddComponent<LineRenderer>();
            arc.transform.SetParent(transform, false);
            arc.sharedMaterial = kit.Additive(Color.white, VisualKit.GlowShape.Trail, EnvironmentId.UI, 1.5f);
            arc.widthMultiplier = 0.02f;
            arc.positionCount = Points;
            arc.useWorldSpace = true;
            arc.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            arc.enabled = false;
            good = kit.Neon(Palette.Mint, EnvironmentId.UI, 1.6f);
            bad = kit.Neon(new Color(1f, 0.25f, 0.2f), EnvironmentId.UI, 1.4f);
            marker = kit.Ring(transform, "MoveTarget", Vector3.zero, 0.25f, Palette.Mint, EnvironmentId.UI, 0.015f).transform;
            markerRenderer = marker.GetComponent<Renderer>();
            marker.gameObject.AddComponent<Pulse>().amount = 0.1f;
            marker.gameObject.SetActive(false);

            sfx = gameObject.AddComponent<AudioSource>();
            sfx.playOnAwake = false;
            hopClip = ProceduralAudio.Whoosh(0.35f);
            rideClip = ProceduralAudio.Whoosh(1.1f);
            vignette = Vignette.Create(kit);
        }

        // ---------------------------------------------------------------- pose math (pure, tested)

        /// <summary>
        /// The world pose (in the origin's space) that puts <paramref name="spot"/> (in world space) on
        /// <paramref name="floorPoint"/>, turned so the spot's forward points along <paramref name="yawDeg"/>.
        /// </summary>
        public static Pose Align(Pose spot, Vector3 floorPoint, float yawDeg)
        {
            float spotYaw = spot.rotation.eulerAngles.y;
            var rot = Quaternion.Euler(0, yawDeg - spotYaw, 0);
            Vector3 pos = floorPoint - rot * spot.position;
            pos.y = 0;
            return new Pose(pos, rot);
        }

        // ---------------------------------------------------------------- world pose

        public Pose WorldPose => new Pose(world.localPosition, world.localRotation);

        void SetWorld(Pose p, bool share)
        {
            world.localPosition = new Vector3(p.position.x, world.localPosition.y, p.position.z);
            world.localRotation = Quaternion.Euler(0, p.rotation.eulerAngles.y, 0);
            if (share) WorldMoved?.Invoke(WorldPose);
        }

        /// <summary>Instantly (editor previews, joining a friend).</summary>
        public void SetWorldImmediate(Pose p) { StopAnim(); SetWorld(p, false); }

        /// <summary>A friend moved the shared arcade: follow smoothly.</summary>
        public void FollowPeer(Pose p)
        {
            if (animating) return; // our own ride wins; theirs will be re-sent
            peerTarget = p;
            hasPeerTarget = true;
        }

        Pose peerTarget;
        bool hasPeerTarget;

        Vector3 HeadFloor
        {
            get
            {
                Vector3 h = origin.InverseTransformPoint(cam.transform.position);
                return new Vector3(h.x, 0, h.z);
            }
        }

        float HeadYaw
        {
            get
            {
                Vector3 f = origin.InverseTransformDirection(cam.transform.forward); f.y = 0;
                return f.sqrMagnitude < 1e-4f ? 0f : Quaternion.LookRotation(f).eulerAngles.y;
            }
        }

        /// <summary>Fly to a game's play spot (world space), ending up facing it.</summary>
        public IEnumerator RideTo(Pose spot, float seconds = 1.1f)
        {
            if (cam == null) cam = Camera.main;
            if (cam == null) yield break;
            if (seconds > 0.5f && sfx != null) sfx.PlayOneShot(rideClip, 0.5f);
            yield return Animate(Align(spot, HeadFloor, HeadYaw), seconds);
        }

        public void StartRide(Pose spot, float seconds = 1.1f)
        {
            StopAnim();
            anim = StartCoroutine(RideTo(spot, seconds));
        }

        IEnumerator Animate(Pose to, float seconds)
        {
            animating = true;
            gliding = false;
            hasPeerTarget = false;
            var from = WorldPose;
            float fromYaw = from.rotation.eulerAngles.y, toYaw = to.rotation.eulerAngles.y;
            // Turn about the player's head (not the world's origin) so the view doesn't swing sideways mid-ride.
            Vector3 pivot = HeadFloor;
            for (float t = 0; t < seconds; t += Time.deltaTime)
            {
                float e = Mathf.SmoothStep(0, 1, t / seconds);
                float yaw = Mathf.LerpAngle(fromYaw, toYaw, e);
                var rot = Quaternion.Euler(0, yaw, 0);
                // Where the pivot's world-space point should be at this moment, then solve for the position.
                Vector3 pivotWorldFrom = Quaternion.Inverse(from.rotation) * (pivot - from.position);
                Vector3 pivotWorldTo = Quaternion.Inverse(to.rotation) * (pivot - to.position);
                Vector3 pw = Vector3.Lerp(pivotWorldFrom, pivotWorldTo, e);
                SetWorld(new Pose(pivot - rot * pw, rot), share: true);
                vignette.Target = Mathf.Max(vignette.Target, 1f);
                yield return null;
            }
            SetWorld(to, share: true);
            animating = false;
            anim = null;
        }

        void StopAnim()
        {
            if (anim != null) StopCoroutine(anim);
            anim = null;
            animating = false;
        }

        // ---------------------------------------------------------------- input

        void Update()
        {
            if (cam == null) cam = Camera.main;
            if (cam == null || world == null) return;
            vignette.Follow(cam.transform);
            vignette.Target = 0f;

            if (hasPeerTarget && !animating)
            {
                var cur = WorldPose;
                float k = 1f - Mathf.Exp(-10f * Time.deltaTime);
                SetWorld(new Pose(Vector3.Lerp(cur.position, peerTarget.position, k), Quaternion.Slerp(cur.rotation, peerTarget.rotation, k)), false);
                if ((cur.position - peerTarget.position).sqrMagnitude < 1e-6f) hasPeerTarget = false;
                vignette.Target = 0.6f;
            }

            var mode = (Mode)GameSettings.MoveMode;
            var ht = HandTracking.Instance;
            if (!InputEnabled || mode == Mode.Off || ht == null || animating || SettingsMenu.AnyOpen)
            {
                ResetInput();
                if (animating) vignette.Target = 1f;
                return;
            }

            if (DesktopRig.XRActive) HandleHands(ht, mode);
            if (gliding) Glide(ht);
            if (gliding) vignette.Target = Mathf.Clamp01(glideVel.magnitude / 1.2f);
        }

        void ResetInput()
        {
            for (int h = 0; h < 2; h++) { pressed[h] = false; pressStart[h] = -1f; stickAiming[h] = false; }
            aimHand = -1;
            gliding = false;
            glideVel = Vector3.zero;
            HideArc();
        }

        void HandleHands(HandTracking ht, Mode mode)
        {
            // Keep aiming with the hand that started; otherwise pick whichever is pressing / aiming.
            int showArc = -1;
            for (int h = 0; h < 2; h++)
            {
                var s = ht.Get((HandSide)h);
                bool hasRay = ht.TryGetAimRay((HandSide)h, out var ray);
                bool onUi = ControllerPointer.OnButton[h] || PalmMenu.ShowingOn(h);
                float press = s.pinch;
                bool down = pressed[h] ? press > 0.5f : press > 0.85f;

                // Thumbstick forward: aim, release to hop
                float stickY = s.isController ? OVRInput.Get(OVRInput.Axis2D.PrimaryThumbstick, h == 0 ? OVRInput.Controller.LTouch : OVRInput.Controller.RTouch).y : 0f;
                if (s.isController && hasRay)
                {
                    if (stickY > 0.65f) stickAiming[h] = true;
                    if (stickAiming[h])
                    {
                        showArc = h;
                        Aim(ray);
                        if (stickY < 0.25f) { stickAiming[h] = false; if (targetValid) Hop(); }
                        continue;
                    }
                }

                if (!pressed[h] && down && hasRay && !onUi && (aimHand < 0 || aimHand == h))
                {
                    pressed[h] = true;
                    pressStart[h] = Time.time;
                    aimHand = h;
                }
                else if (pressed[h] && !down)
                {
                    pressed[h] = false;
                    bool tap = Time.time - pressStart[h] < tapSeconds;
                    if ((tap || mode == Mode.HopOnly) && !gliding && targetValid) Hop();
                    gliding = false;
                    if (aimHand == h) aimHand = -1;
                }

                if (pressed[h] && hasRay)
                {
                    bool holding = Time.time - pressStart[h] >= tapSeconds;
                    if (holding && mode == Mode.GlideAndHop) gliding = true;
                    if (!gliding) { showArc = h; Aim(ray); }
                }
                // Hint: the arc starts to show as your fingers come together (hands) or the trigger is touched
                else if (!pressed[h] && hasRay && !onUi && aimHand < 0 && press > (s.isController ? 0.1f : 0.45f) && ray.direction.y < -0.05f)
                {
                    showArc = h;
                    Aim(ray);
                }
            }
            if (showArc < 0) HideArc();
        }

        void Glide(HandTracking ht)
        {
            if (aimHand < 0 || !ht.TryGetAimRay((HandSide)aimHand, out var ray)) { gliding = false; return; }
            var s = ht.Get((HandSide)aimHand);
            Vector3 dir = origin.InverseTransformDirection(ray.direction); dir.y = 0;
            if (dir.sqrMagnitude < 0.05f) { glideVel = Vector3.MoveTowards(glideVel, Vector3.zero, 4f * Time.deltaTime); }
            else
            {
                // Reach further = faster
                Vector3 head = cam.transform.position;
                Vector3 hand = s.palm;
                float reach = new Vector2(hand.x - head.x, hand.z - head.z).magnitude;
                float speed = Speeds[Mathf.Clamp(GameSettings.MoveSpeed, 0, Speeds.Length - 1)] * Mathf.Lerp(0.35f, 1f, Mathf.InverseLerp(0.2f, 0.55f, reach));
                glideVel = Vector3.MoveTowards(glideVel, dir.normalized * speed, 3f * Time.deltaTime); // ease in, no jolts
            }
            var w = WorldPose;
            Vector3 pos = w.position - glideVel * Time.deltaTime;
            pos = KeepInsideHall(pos, w.rotation);
            SetWorld(new Pose(pos, w.rotation), share: true);
        }

        /// <summary>Stay inside the arcade (a circle a bit bigger than the track).</summary>
        Vector3 KeepInsideHall(Vector3 worldPos, Quaternion worldRot)
        {
            Vector3 head = HeadFloor;
            Vector3 inWorld = Quaternion.Inverse(worldRot) * (head - worldPos);   // you, in arcade coordinates
            Vector3 off = inWorld - hallCenter; off.y = 0;
            if (off.magnitude <= hallRadius) return worldPos;
            Vector3 clamped = hallCenter + off.normalized * hallRadius;
            return head - worldRot * clamped;
        }

        void Aim(Ray ray)
        {
            float floorY = origin.position.y;
            Vector3 v = ray.direction * 6.5f;
            Vector3 p = ray.origin;
            targetValid = false;
            int n = 0;
            const float dt = 0.03f;
            for (; n < Points; n++)
            {
                arc.SetPosition(n, p);
                Vector3 nextP = p + v * dt;
                v += Physics.gravity * dt;
                if (nextP.y <= floorY)
                {
                    float f = (p.y - floorY) / Mathf.Max(p.y - nextP.y, 1e-4f);
                    target = Vector3.Lerp(p, nextP, f);
                    target.y = floorY;
                    Vector3 flat = target - cam.transform.position; flat.y = 0;
                    targetValid = flat.magnitude <= maxHop && InsideHall(target);
                    n++;
                    break;
                }
                p = nextP;
            }
            for (int i = n; i < Points; i++) arc.SetPosition(i, arc.GetPosition(Mathf.Max(0, n - 1)));

            // Snap onto a play spot when close
            if (targetValid && NearSpot(target, out var spotWorld)) target = spotWorld;

            arc.enabled = true;
            arc.startColor = arc.endColor = targetValid ? Palette.Mint : new Color(1f, 0.3f, 0.25f);
            marker.gameObject.SetActive(n < Points);
            marker.position = target + Vector3.up * 0.01f;
            markerRenderer.sharedMaterial = targetValid ? good : bad;
        }

        bool InsideHall(Vector3 worldPoint)
        {
            Vector3 local = world.InverseTransformPoint(worldPoint) - hallCenter; local.y = 0;
            return local.magnitude <= hallRadius;
        }

        bool NearSpot(Vector3 worldPoint, out Vector3 spotPos)
        {
            spotPos = default;
            var list = spots?.Invoke();
            if (list == null) return false;
            Vector3 local = world.InverseTransformPoint(worldPoint);
            foreach (var s in list)
            {
                Vector3 d = local - s.position; d.y = 0;
                if (d.sqrMagnitude < 0.6f * 0.6f) { spotPos = world.TransformPoint(s.position); return true; }
            }
            return false;
        }

        void Hop()
        {
            HideArc();
            Vector3 local = world.InverseTransformPoint(target);
            var list = spots?.Invoke();
            if (list != null)
                foreach (var s in list)
                {
                    Vector3 d = local - s.position; d.y = 0;
                    if (d.sqrMagnitude < 0.01f) { sfx.PlayOneShot(hopClip, 0.4f); StopAnim(); anim = StartCoroutine(RideTo(s, 0.3f)); return; }
                }
            // Plain hop: keep facing the way you are, slide the target under your feet (very quickly).
            Vector3 tOrigin = origin.InverseTransformPoint(target); tOrigin.y = 0;
            var w = WorldPose;
            var to = new Pose(KeepInsideHall(w.position + (HeadFloor - tOrigin), w.rotation), w.rotation);
            sfx.PlayOneShot(hopClip, 0.4f);
            StopAnim();
            anim = StartCoroutine(Animate(to, 0.18f));
        }

        void HideArc()
        {
            if (arc == null) return;
            arc.enabled = false;
            marker.gameObject.SetActive(false);
        }

        void OnDestroy()
        {
            if (vignette != null) Destroy(vignette.gameObject);
        }
    }

    /// <summary>
    /// Comfort "tunnel": soft darkness around the edge of your view while you move, so your eyes see
    /// less motion than your body doesn't feel. Stacked translucent rings make the soft edge.
    /// </summary>
    public class Vignette : MonoBehaviour
    {
        public float Target { get; set; }
        Material[] layers;
        float amount;

        public static Vignette Create(VisualKit kit)
        {
            var go = new GameObject("ComfortVignette");
            var v = go.AddComponent<Vignette>();
            float[] inner = { 0.13f, 0.155f, 0.18f, 0.21f };
            v.layers = new Material[inner.Length];
            for (int i = 0; i < inner.Length; i++)
            {
                var mat = new Material(kit.Glass(new Color(0, 0, 0, 0), Color.black, EnvironmentId.UI, 0f)); // own copy per layer
                mat.renderQueue = 4000 + i;
                v.layers[i] = mat;
                var ring = new GameObject("Layer" + i);
                ring.transform.SetParent(go.transform, false);
                ring.transform.localPosition = new Vector3(0, 0, 0.25f);
                ring.AddComponent<MeshFilter>().sharedMesh = Annulus(inner[i], 0.9f, 48);
                var r = ring.AddComponent<MeshRenderer>();
                r.sharedMaterial = mat;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.receiveShadows = false;
                ring.SetActive(false);
            }
            return v;
        }

        public void Follow(Transform head)
        {
            if (head == null) return;
            transform.SetPositionAndRotation(head.position, head.rotation);
        }

        /// <summary>Editor previews: show the fade at a fixed strength (no Update there).</summary>
        public void PreviewAmount(float a)
        {
            amount = a;
            foreach (var m in layers) m.SetColor("_BaseColor", new Color(0, 0, 0, amount * 0.3f));
            for (int i = 0; i < transform.childCount; i++) transform.GetChild(i).gameObject.SetActive(a > 0f);
        }

        void LateUpdate()
        {
            float goal = GameSettings.ComfortFade ? Target : 0f;
            amount = Mathf.MoveTowards(amount, goal, Time.deltaTime * (goal > amount ? 4f : 2.5f));
            foreach (var m in layers) m.SetColor("_BaseColor", new Color(0, 0, 0, amount * 0.3f));
        }

        void Update()
        {
            // Only draw while needed.
            bool show = amount > 0.005f || (GameSettings.ComfortFade && Target > 0f);
            for (int i = 0; i < transform.childCount; i++)
            {
                var c = transform.GetChild(i).gameObject;
                if (c.activeSelf != show) c.SetActive(show);
            }
        }

        /// <summary>Flat ring facing -Z (toward the eye), both windings so it never culls away.</summary>
        static Mesh Annulus(float r0, float r1, int seg)
        {
            var m = new Mesh { name = "VignetteRing" };
            var v = new Vector3[seg * 2];
            var tris = new int[seg * 12];
            for (int i = 0; i < seg; i++)
            {
                float a = i * Mathf.PI * 2f / seg;
                var d = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0);
                v[i * 2] = d * r0;
                v[i * 2 + 1] = d * r1;
                int j = (i + 1) % seg, t = i * 12;
                int a0 = i * 2, a1 = i * 2 + 1, b0 = j * 2, b1 = j * 2 + 1;
                tris[t] = a0; tris[t + 1] = b0; tris[t + 2] = a1;
                tris[t + 3] = a1; tris[t + 4] = b0; tris[t + 5] = b1;
                tris[t + 6] = a0; tris[t + 7] = a1; tris[t + 8] = b0;
                tris[t + 9] = a1; tris[t + 10] = b1; tris[t + 11] = b0;
            }
            m.vertices = v;
            m.triangles = tris;
            var n = new Vector3[v.Length];
            for (int i = 0; i < n.Length; i++) n[i] = Vector3.back;
            m.normals = n;
            m.bounds = new Bounds(Vector3.zero, Vector3.one * 2f);
            return m;
        }
    }
}
