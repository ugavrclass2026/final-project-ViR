using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace ViR
{
    /// <summary>
    /// Getting around the arcade, comfortably: you only ever HOP (a quick blink to a spot), never glide.
    /// You don't move: the arcade world moves around you, so it works in any room.
    ///
    ///   Controllers: push a thumbstick forward, aim the arc at the floor, release = hop.
    ///   Hands:       left palm up → tap HOP → point your right hand at the floor → pinch once = hop.
    ///                (Pinching does nothing otherwise, so it never moves you by accident.)
    ///   Ride:        the bay consoles' ◀ ▶ fly you to the next game (<see cref="RideTo"/>).
    /// Near a game's play spot you land right on it, facing the game. Each player moves on their own;
    /// starting a game lines both players up at it (ArcadeManager). Only on in the arcade, not in games.
    /// </summary>
    public class Locomotion : MonoBehaviour
    {
        /// <summary>Hop = right stick hop only; Walk = hop, plus left stick to walk; Off = neither.</summary>
        public enum Mode { Hop = 0, Walk = 1, Off = 2 }
        public const float WalkSpeed = 1.0f;

        public float maxHop = 6f;

        /// <summary>Movement input is on (the arcade lobby).</summary>
        public bool InputEnabled { get; set; }
        /// <summary>Marching on the balance board walks you (the arcade, not games: there the board is the game's).</summary>
        public bool BoardWalkEnabled { get; set; }
        /// <summary>Walking pace when marching on the board (steps per second scale it a little).</summary>
        public const float BoardWalkSpeed = 0.75f;
        /// <summary>The world moved because of this player (to share with a friend).</summary>
        public event Action<Pose> WorldMoved;
        public bool Moving => animating || walkVel.sqrMagnitude > 0.01f;
        readonly float[] pointSince = { -1f, -1f };
        Vector3 walkVel;
        int walkHand = -1;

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

        readonly bool[] stickAiming = new bool[2];
        int handHop = -1;          // hand aiming a palm-menu HOP, or -1
        float handHopUntil;
        bool armed;
        Vector3 target;
        bool targetValid;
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

        /// <summary>Raise or lower the arcade under you (the view from above sinks it far below; 0 = normal).</summary>
        public void SetHeight(float y) => world.localPosition = new Vector3(world.localPosition.x, y, world.localPosition.z);
        public float Height => world.localPosition.y;

        /// <summary>Glide the world to a pose (origin space), turning about your head, with the comfort fade.</summary>
        public void GlideTo(Pose worldPose, float seconds)
        {
            StopAnim();
            if (cam == null) cam = Camera.main;
            if (cam == null || seconds <= 0f) { SetWorld(worldPose, false); return; }
            anim = StartCoroutine(Animate(worldPose, seconds));
        }

        /// <summary>Where your head is over the floor, and the way you face (origin space).</summary>
        public Vector3 HeadFloorPoint { get { if (cam == null) cam = Camera.main; return cam == null ? Vector3.zero : HeadFloor; } }
        public float HeadYawDeg { get { if (cam == null) cam = Camera.main; return cam == null ? 0f : HeadYaw; } }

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

        /// <summary>Instantly stand on a spot (world space), facing its forward (e.g. a joining player's pad).</summary>
        public void PlaceOn(Pose spot)
        {
            if (cam == null) cam = Camera.main;
            if (cam == null) return;
            SetWorldImmediate(Align(spot, HeadFloor, HeadYaw));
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

            var ht = HandTracking.Instance;
            // (Settings being open doesn't stop the sticks: people leave it up to read the spectator address)
            if (!InputEnabled || GameSettings.MoveMode == (int)Mode.Off || ht == null || animating)
            {
                ResetInput();
                if (animating) vignette.Target = 1f;
                return;
            }
            // Right stick left / right: snap turn 30° (the comfortable way to turn), marching or not
            if (DesktopRig.XRActive && !TurnsElsewhere)
            {
                float stickX = OVRInput.Get(OVRInput.Axis2D.PrimaryThumbstick, OVRInput.Controller.RTouch).x;
                if (!stickAiming[1] && !turnHeld && Mathf.Abs(stickX) > 0.7f) { turnHeld = true; SnapTurn(Mathf.Sign(stickX) * 30f); }
                if (Mathf.Abs(stickX) < 0.3f) turnHeld = false;
            }
            // On the board you can't turn your feet: lean right or left (and hold it) to snap turn that way
            BoardTurn();
            // Marching in place on the balance board walks you the way you're facing
            if (BoardWalk()) return;
            if (!DesktopRig.XRActive) return;

            // Controllers only. Right stick forward = aim, release = hop.
            // In WALK + HOP, the left stick walks you smoothly (head-relative) at a calm pace.
            bool aiming = false;
            var rs = ht.Get(HandSide.Right);
            if (rs.isController && ht.TryGetPointer(HandSide.Right, out var ray))
            {
                float stickY = OVRInput.Get(OVRInput.Axis2D.PrimaryThumbstick, OVRInput.Controller.RTouch).y;
                if (stickY > 0.65f) stickAiming[1] = true;
                if (stickAiming[1])
                {
                    aiming = true;
                    Aim(ray);
                    if (stickY < 0.25f) { stickAiming[1] = false; if (targetValid) Hop(); else HideArc(); }
                }
            }
            else stickAiming[1] = false;
            if (!aiming) HideArc();
            if (!aiming && GameSettings.MoveMode == (int)Mode.Walk) StickWalk();
            else walkVel = Vector3.zero;
        }

        bool turnHeld;
        /// <summary>A game is doing its own turning (the life-size tower): the arcade's snap turn waits.</summary>
        public static bool TurnsElsewhere;

        float leanSince = -1f;
        bool leanTurned;
        /// <summary>
        /// Lean all the way to one side on the board and hold it (about a third of a second): a 45° snap turn that
        /// way. Come back to the middle before the next one. Works marching or standing.
        /// </summary>
        void BoardTurn()
        {
            var board = BalanceBoard.Instance;
            if (!BoardWalkEnabled || TurnsElsewhere || board == null || !board.Live || !board.Motion.OnBoard || board.Motion.Calibrating) { leanSince = -1f; return; }
            if (BoardLeanTurn(board.Motion, ref leanSince, ref leanTurned, out float deg)) SnapTurn(deg);
        }

        /// <summary>The board lean-to-turn rule, shared with the games: true (and how far) once a held lean says turn.</summary>
        public static bool BoardLeanTurn(BoardMotion m, ref float since, ref bool turned, out float degrees)
        {
            degrees = 0f;
            float x = m.LeanX;
            float now = Time.realtimeSinceStartup;
            if (Mathf.Abs(x) < 0.3f) { turned = false; since = -1f; return false; }
            if (turned || Mathf.Abs(x) < 0.7f) { since = -1f; return false; }
            if (since < 0f) { since = now; return false; }
            if (now - since < 0.35f) return false;
            turned = true;
            since = -1f;
            degrees = Mathf.Sign(x) * 45f;
            return true;
        }

        /// <summary>Turn you on the spot by this many degrees (positive = right), around your head.</summary>
        void SnapTurn(float degrees)
        {
            var q = Quaternion.Euler(0, -degrees, 0);
            var w = WorldPose;
            Vector3 pivot = HeadFloor;
            if (sfx != null) sfx.PlayOneShot(hopClip, 0.2f);
            SetWorldImmediate(new Pose(pivot + q * (w.position - pivot), q * w.rotation));
        }

        /// <summary>
        /// The balance board: march in place (stepping up and down, foot to foot) and you walk the way your head
        /// faces, a bit faster for quicker steps. Stop marching and you ease to a stop. Returns true while it's
        /// moving you (the sticks wait).
        /// </summary>
        bool BoardWalk()
        {
            var board = BalanceBoard.Instance;
            if (!BoardWalkEnabled || board == null || !board.Live || board.Motion.Calibrating) { boardWalking = false; return false; }
            var m = board.Motion;
            float now = Time.realtimeSinceStartup;
            bool marching = m.Marching(now);
            if (!marching && !boardWalking) return false;
            Vector3 fwd = cam.transform.forward; fwd.y = 0;
            Vector3 want = Vector3.zero;
            if (marching && fwd.sqrMagnitude > 1e-4f)
            {
                Vector3 local = origin.InverseTransformDirection(fwd.normalized); local.y = 0;
                want = local.normalized * BoardWalkSpeed;   // one steady pace: speed changes are what make you queasy
            }
            // Quick to start, quicker to stop: no sliding on after your feet stop
            walkVel = Vector3.MoveTowards(walkVel, want, (want == Vector3.zero ? 8f : 4f) * Time.deltaTime);
            boardWalking = walkVel.sqrMagnitude > 1e-5f;
            if (!boardWalking) return false;
            HideArc();
            var w = WorldPose;
            SetWorld(new Pose(KeepInsideHall(w.position - walkVel * Time.deltaTime, w.rotation), w.rotation), share: false);
            vignette.Target = Mathf.Clamp01(walkVel.magnitude / WalkSpeed);
            return true;
        }
        bool boardWalking;

        /// <summary>Left thumbstick: walk the way you're looking, easing in and out.</summary>
        void StickWalk()
        {
            Vector2 stick = OVRInput.Get(OVRInput.Axis2D.PrimaryThumbstick, OVRInput.Controller.LTouch);
            if (stick.magnitude < 0.2f) stick = Vector2.zero;
            Vector3 fwd = cam.transform.forward; fwd.y = 0;
            Vector3 right = cam.transform.right; right.y = 0;
            Vector3 dir = fwd.normalized * stick.y + right.normalized * stick.x;
            Vector3 want = Vector3.zero;
            if (dir.sqrMagnitude > 1e-4f)
            {
                Vector3 local = origin.InverseTransformDirection(dir); local.y = 0;
                want = local.normalized * WalkSpeed * Mathf.Clamp01(stick.magnitude);
            }
            walkVel = Vector3.MoveTowards(walkVel, want, (want == Vector3.zero ? 3f : 2f) * Time.deltaTime);
            if (walkVel.sqrMagnitude < 1e-5f) return;
            var w = WorldPose;
            SetWorld(new Pose(KeepInsideHall(w.position - walkVel * Time.deltaTime, w.rotation), w.rotation), share: false);
            vignette.Target = Mathf.Clamp01(walkVel.magnitude / WalkSpeed);
        }

        /// <summary>
        /// Point to walk: hold your index finger out (other fingers curled) for a moment and you walk the way
        /// it points, along the floor, at a calm pace. Relax your hand and you ease to a stop. Never near a
        /// button (that's a poke), and never with the hand the palm menu floats over.
        /// </summary>
        void Walk(HandTracking ht)
        {
            Vector3 want = Vector3.zero;
            for (int h = 0; h < 2; h++)
            {
                var s = ht.Get((HandSide)h);
                bool ok = s.Pointing && !PalmMenu.ShowingOn(h) && !NearButton(s.indexTip);
                Vector3 dir = s.indexDir; dir.y = 0;
                if (!ok || dir.sqrMagnitude < 0.25f) { pointSince[h] = -1f; if (walkHand == h) walkHand = -1; continue; }
                if (pointSince[h] < 0) pointSince[h] = Time.time;
                if (Time.time - pointSince[h] < 0.25f) continue;                 // a quick point isn't a walk
                if (walkHand < 0) walkHand = h;
                if (walkHand != h) continue;
                Vector3 local = origin.InverseTransformDirection(dir.normalized); local.y = 0;
                want = local.normalized * WalkSpeed;
            }
            walkVel = Vector3.MoveTowards(walkVel, want, (want == Vector3.zero ? 3f : 2f) * Time.deltaTime); // gentle start / stop
            if (walkVel.sqrMagnitude < 1e-5f) return;
            var w = WorldPose;
            SetWorld(new Pose(KeepInsideHall(w.position - walkVel * Time.deltaTime, w.rotation), w.rotation), share: false);
            vignette.Target = Mathf.Clamp01(walkVel.magnitude / WalkSpeed);
        }

        static bool NearButton(Vector3 tip)
        {
            foreach (var b in PokeButton.Active)
                if (b != null && (b.transform.position - tip).sqrMagnitude < 0.35f * 0.35f) return true;
            return false;
        }

        /// <summary>Palm menu → HOP: the next pinch (for a few seconds) hops you where your right hand points.</summary>
        public void StartHandHop()
        {
            var ht = HandTracking.Instance;
            if (ht == null || GameSettings.MoveMode == (int)Mode.Off) return;
            handHop = ht.Get(HandSide.Right).tracked ? 1 : 0;
            handHopUntil = Time.time + 8f;
            armed = false;
        }

        public bool HandHopActive => handHop >= 0;

        void EndHandHop()
        {
            handHop = -1;
            HideArc();
        }

        void ResetInput()
        {
            for (int h = 0; h < 2; h++) { stickAiming[h] = false; pointSince[h] = -1f; }
            handHop = -1;
            walkHand = -1;
            walkVel = Vector3.zero;
            HideArc();
        }

        /// <summary>Something solid on the floor: a box (x, z) in its own space, and the way from arcade space into it.</summary>
        public struct Obstacle { public Matrix4x4 toLocal; public Rect rect; public string name; }
        readonly List<Obstacle> obstacles = new List<Obstacle>();
        const float BodyR = 0.22f;   // how far your body reaches out from the middle of your head

        public void SetObstacles(List<Obstacle> list) { obstacles.Clear(); if (list != null) obstacles.AddRange(list); }

        /// <summary>Is this point (arcade space) inside something solid?</summary>
        public bool Blocked(Vector3 p)
        {
            foreach (var o in obstacles)
            {
                Vector3 q = o.toLocal.MultiplyPoint3x4(p);
                if (q.x > o.rect.xMin - BodyR && q.x < o.rect.xMax + BodyR && q.z > o.rect.yMin - BodyR && q.z < o.rect.yMax + BodyR) return true;
            }
            return false;
        }

        /// <summary>Slides a point (arcade space) out of anything solid it's in, the shortest way.</summary>
        Vector3 PushOut(Vector3 p)
        {
            for (int pass = 0; pass < 3; pass++)
            {
                bool moved = false;
                foreach (var o in obstacles)
                {
                    Vector3 q = o.toLocal.MultiplyPoint3x4(p);
                    float x0 = o.rect.xMin - BodyR, x1 = o.rect.xMax + BodyR, z0 = o.rect.yMin - BodyR, z1 = o.rect.yMax + BodyR;
                    if (q.x <= x0 || q.x >= x1 || q.z <= z0 || q.z >= z1) continue;
                    float dl = q.x - x0, dr = x1 - q.x, db = q.z - z0, df = z1 - q.z, m = Mathf.Min(Mathf.Min(dl, dr), Mathf.Min(db, df));
                    if (m == dl) q.x = x0 - 0.001f; else if (m == dr) q.x = x1 + 0.001f; else if (m == db) q.z = z0 - 0.001f; else q.z = z1 + 0.001f;
                    p = o.toLocal.inverse.MultiplyPoint3x4(q);
                    moved = true;
                }
                if (!moved) break;
            }
            return p;
        }

        /// <summary>
        /// Stay inside the arcade (a circle a bit bigger than the track) and out of the machines and scenery:
        /// walking slides you along them, a hop that would land in one stops just outside it.
        /// </summary>
        Vector3 KeepInsideHall(Vector3 worldPos, Quaternion worldRot)
        {
            Vector3 head = HeadFloor;
            Vector3 inWorld = Quaternion.Inverse(worldRot) * (head - worldPos);   // you, in arcade coordinates
            Vector3 off = inWorld - hallCenter; off.y = 0;
            Vector3 fixedPos = off.magnitude <= hallRadius ? inWorld : hallCenter + off.normalized * hallRadius;
            fixedPos = PushOut(fixedPos);
            Vector3 o2 = fixedPos - hallCenter; o2.y = 0;
            if (o2.magnitude > hallRadius) fixedPos = hallCenter + o2.normalized * hallRadius;   // never pushed out of the hall
            if ((fixedPos - inWorld).sqrMagnitude < 1e-10f) return worldPos;
            return head - worldRot * fixedPos;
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

        /// <summary>A hop target is good if it's on the arcade floor inside the hall and not inside a machine or scenery.</summary>
        bool InsideHall(Vector3 worldPoint)
        {
            Vector3 inWorld = world.InverseTransformPoint(worldPoint);
            Vector3 local = inWorld - hallCenter; local.y = 0;
            return local.magnitude <= hallRadius && !Blocked(new Vector3(inWorld.x, 0f, inWorld.z));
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
            // Regular teleport: you're simply there, facing the same way (no sliding, no snapping to games).
            Vector3 tOrigin = origin.InverseTransformPoint(target); tOrigin.y = 0;
            var w = WorldPose;
            var to = new Pose(KeepInsideHall(w.position + (HeadFloor - tOrigin), w.rotation), w.rotation);
            sfx.PlayOneShot(hopClip, 0.4f);
            StopAnim();
            SetWorldImmediate(to);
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
