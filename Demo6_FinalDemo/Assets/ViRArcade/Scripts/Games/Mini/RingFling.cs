using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace ViR.Mini
{
    /// <summary>
    /// RING FLING: ring toss on a field of glowing bottles. Grab a ring from your basket (grip), toss it underhand
    /// with a flick (it spins like a frisbee), and land it over a bottle's neck. Rings are real physics: they bounce,
    /// wobble and slide down the shoulders, and a ring can knock another off. The farther the row, the more it's
    /// worth (100 / 250 / 500). A ring counts while it's resting around a neck, so watch out for knocks. 60 seconds.
    ///
    /// Two players each have their own colour and basket; your friend's rings come over the link as solid ghosts,
    /// so theirs can knock yours off (and yours theirs).
    /// </summary>
    public class RingFling : VersusGame
    {
        const int PerPlayer = 10, Spheres = 14;
        const float RingR = 0.068f, Tube = 0.009f;
        const float BottleR = 0.075f, BodyH = 0.17f, NeckR = 0.014f, NeckH = 0.11f;
        static readonly float[] RowZ = { -0.85f, -1.25f, -1.65f }, RowTop = { 0.72f, 0.9f, 1.08f };
        static readonly int[] RowCount = { 5, 4, 3 }, RowPoints = { 100, 250, 500 };
        static readonly float[] BasketX = { -0.38f, 0.38f };

        class Ring
        {
            public Rigidbody rb;
            public Transform t;
            public int held = -1, ringedOn = -1, owner;
            public bool thrown, gone, parked;
            public float restFor, outFor;
            // Rolling home: along a path (gutter, return tube, peg) at a steady pace
            public List<Vector3> path;
            public int leg;
            public float legT, delay, spin;
            public bool Returning => path != null;
            public bool parkAfter;
        }
        class Bottle { public Vector3 neckTop, shoulder; public int points; public Transform glow; }

        protected override byte Channel => 12;
        protected override float Duration => 60f;
        protected override string HowTo => "Grab a ring, toss it over a bottle neck!\nFar rows score more.";
        protected override string[] HowToSteps => new[]
        {
            "Your 10 rings hang on the peg in your tray on the counter.",
            "Grab a ring (grip), and toss it underhand toward the bottles.",
            "Land it around a bottle's neck: front row 100, middle 250, back 500.",
            "Misses slide into the gutter. A ring knocked off doesn't count!",
            "After the round every ring rolls back up the return tube to your peg.",
        };
        protected override float ResetSeconds => 7f;
        const float GutterZ = -0.5f, GutterY = 0.05f, TubeX = 0.7f, Speed = 1.3f;
        static float SideOf(int p) => BasketX[p] < 0f ? -TubeX : TubeX;
        static Vector3 PegSpot(int p, int i) => new Vector3(BasketX[p], 0.935f + i * 0.019f, 0.12f);
        protected override Vector3[] StartPosts => new[] { new Vector3(-0.8f, 0f, 0.45f), new Vector3(0.8f, 0f, 0.45f) };
        protected override bool UsesPlayerCount => true;   // 1 PLAYER / 2 PLAYER
        /// <summary>A circle behind each tray: P1 (pink tray) and P2 (blue tray).</summary>
        protected override Vector3[] SeatSpots => new[] { new Vector3(BasketX[0] - 0.04f, 0f, 0.85f), new Vector3(BasketX[1] + 0.04f, 0f, 0.85f) };

        readonly Ring[][] rings = { new Ring[PerPlayer], new Ring[PerPlayer] };
        readonly List<Bottle> bottles = new List<Bottle>();
        readonly Vector3[] palmPrev = new Vector3[2];
        readonly Queue<(Vector3 p, float t)>[] trail = { new Queue<(Vector3, float)>(), new Queue<(Vector3, float)>() };
        PhysicsMaterial ringMat, bottleMat;
        AudioClip clink, ringer, whoosh;
        TextMeshPro ringsLeftText;
        int Me => Seat;

        // ---------------------------------------------------------------- build

        protected override void BuildGame(Transform root)
        {
            Color a = cfg.primaryColor, b = cfg.secondaryColor;
            MoveScorePost(new Vector3(1.05f, 0, -0.5f), -25f);
            clink = MiniAudio.Make("Clink", 0.25f, t => 0.25f * (Mathf.Sin(2 * Mathf.PI * 2600f * t) + 0.6f * Mathf.Sin(2 * Mathf.PI * 3900f * t)) * Mathf.Exp(-t * 22f));
            ringer = MiniAudio.Arp(new[] { 76, 81, 88 }, 0.07f);
            whoosh = MiniAudio.Make("Toss", 0.25f, t => 0.15f * (Mathf.PerlinNoise(t * 2000f, 0.5f) - 0.5f) * Mathf.Sin(Mathf.PI * t / 0.25f));
            ringMat = new PhysicsMaterial("Ring") { bounciness = 0.35f, dynamicFriction = 0.35f, staticFriction = 0.45f, bounceCombine = PhysicsMaterialCombine.Average };
            bottleMat = new PhysicsMaterial("Bottle") { bounciness = 0.3f, dynamicFriction = 0.25f, staticFriction = 0.3f };

            var wood = kit.Surface(new Color(0.3f, 0.14f, 0.32f), Color.black, Env, 0.6f, a);
            var dark = kit.Surface(Palette.Deep, Color.black, Env, 0.5f, b);
            // The stepped stand: three tiers, each a bit higher and farther
            for (int r = 0; r < 3; r++)
            {
                float z = RowZ[r], top = RowTop[r];
                var tier = VisualKit.Box(root, "Tier", new Vector3(0, top * 0.5f, z), new Vector3(1.5f, top, 0.4f), wood);
                tier.AddComponent<BoxCollider>().material = bottleMat;
                kit.NeonTube(root, new Vector3(-0.75f, top + 0.003f, z + 0.2f), new Vector3(0.75f, top + 0.003f, z + 0.2f), r == 0 ? Palette.Mint : r == 1 ? Palette.Cyan : Palette.Lemon, Env, 0.008f, halo: false);
                var lbl = VisualKit.Text(root, RowPoints[r].ToString(), new Vector3(-0.68f, top - 0.06f, z + 0.205f), 0.05f, Palette.White, 0.2f, true, Palette.Pink);
                lbl.transform.localRotation = Quaternion.Euler(0, 180, 0);
                for (int i = 0; i < RowCount[r]; i++)
                {
                    float x = (i - (RowCount[r] - 1) * 0.5f) * 0.27f;
                    BuildBottle(root, new Vector3(x, top, z), RowPoints[r], (r * 5 + i) % 4);
                }
            }
            // Side walls and a back net catch strays
            VisualKit.Box(root, "Back", new Vector3(0, 1.1f, -1.9f), new Vector3(1.6f, 2.2f, 0.04f), dark).AddComponent<BoxCollider>();
            foreach (float s in new[] { -1f, 1f })
            {
                var w = VisualKit.Box(root, "Side", new Vector3(s * 0.8f, 1.1f, -1.25f), new Vector3(0.04f, 2.2f, 1.3f), kit.Glass(Palette.WithAlpha(Palette.Purple, 0.12f), a, Env, 0.4f));
                w.AddComponent<BoxCollider>();
            }
            var floor = VisualKit.Box(root, "Floor", new Vector3(0, 0.01f, -1.0f), new Vector3(1.6f, 0.02f, 2.0f), dark);
            floor.AddComponent<BoxCollider>().material = ringMat;
            var counterTop = root.Find("Counter");
            if (counterTop != null) counterTop.gameObject.AddComponent<BoxCollider>();

            // Baskets on the counter, one per player, with ten rings each
            for (int p = 0; p < 2; p++)
            {
                Color col = p == 0 ? a : b;
                // A tray with a peg the rings stack on (where the return chute drops them)
                VisualKit.Primitive(PrimitiveType.Cylinder, root, "Tray", new Vector3(BasketX[p], 0.865f, 0.12f), new Vector3(0.24f, 0.025f, 0.24f), kit.Surface(new Color(0.18f, 0.1f, 0.26f), Color.black, Env, 0.5f, col));
                kit.Ring(root, "TrayRim", new Vector3(BasketX[p], 0.89f, 0.12f), 0.12f, col, Env, 0.008f);
                VisualKit.Primitive(PrimitiveType.Cylinder, root, "Peg", new Vector3(BasketX[p], 1.0f, 0.12f), new Vector3(0.022f, 0.12f, 0.022f), kit.Surface(new Color(0.85f, 0.85f, 0.9f), Color.black, Env, 1.2f, Color.white));
                VisualKit.Primitive(PrimitiveType.Sphere, root, "PegCap", new Vector3(BasketX[p], 1.125f, 0.12f), Vector3.one * 0.035f, kit.Neon(col, Env, 1.6f));
                var mat = kit.Neon(col, Env, 1.6f);
                for (int i = 0; i < PerPlayer; i++) { rings[p][i] = BuildRing(root, mat, p == Me ? false : true); rings[p][i].owner = p; }

                // The return: a clear tube up the side of the counter, and a little chute over to the peg
                float side = SideOf(p);
                var glass = kit.Glass(Palette.WithAlpha(Palette.Cyan, 0.18f), col, Env, 0.9f);
                GlassTube(root, new Vector3(side, 0.04f, -0.34f), new Vector3(side, 1.12f, 0.0f), 0.085f, glass);
                GlassTube(root, new Vector3(side, 1.12f, 0.0f), new Vector3(BasketX[p] + Mathf.Sign(side) * 0.05f, 1.16f, 0.12f), 0.085f, glass);
                kit.NeonTube(root, new Vector3(side, 1.12f, 0.0f), new Vector3(side, 1.12f, 0.0f) + Vector3.up * 0.002f, col, Env, 0.05f, halo: false);
            }
            // The gutter at the foot of the stand: misses slide in and wait for the end of the round
            var trough = kit.Surface(new Color(0.1f, 0.06f, 0.16f), Color.black, Env, 0.6f, b);
            VisualKit.Box(root, "Gutter", new Vector3(0, 0.02f, GutterZ), new Vector3(1.5f, 0.02f, 0.24f), trough);
            VisualKit.Box(root, "GutterLip", new Vector3(0, 0.06f, GutterZ + 0.12f), new Vector3(1.5f, 0.1f, 0.015f), trough);
            kit.NeonTube(root, new Vector3(-0.74f, 0.11f, GutterZ + 0.12f), new Vector3(0.74f, 0.11f, GutterZ + 0.12f), b, Env, 0.006f, halo: false);
            var gl = VisualKit.Text(root, "◀  RETURN  ▶", new Vector3(0, 0.07f, GutterZ + 0.13f), 0.035f, Palette.Cyan, 0.6f, true);
            gl.transform.localRotation = Quaternion.Euler(0, 180, 0);
            ringsLeftText = VisualKit.Text(root, "", new Vector3(0, 0.86f, 0.33f), 0.04f, Palette.Lemon, 0.6f, true, Palette.Deep);
            ringsLeftText.transform.localRotation = Quaternion.Euler(60, 180, 0);
            ResetRings();
        }

        void GlassTube(Transform root, Vector3 from, Vector3 to, float d, Material mat)
        {
            Vector3 mid = (from + to) * 0.5f, dir = to - from;
            VisualKit.Primitive(PrimitiveType.Cylinder, root, "ReturnTube", mid, new Vector3(d, dir.magnitude * 0.5f, d), mat, Quaternion.FromToRotation(Vector3.up, dir.normalized));
        }

        void BuildBottle(Transform root, Vector3 baseAt, int points, int colour)
        {
            Color[] cols = { Palette.Cyan, Palette.Pink, Palette.Mint, Palette.Lemon };
            var glass = kit.Glass(Palette.WithAlpha(cols[colour], 0.55f), cols[colour], Env, 1.2f);
            var g = VisualKit.Group(root, "Bottle", baseAt);
            var body = VisualKit.Primitive(PrimitiveType.Cylinder, g, "Body", new Vector3(0, BodyH * 0.5f, 0), new Vector3(BottleR * 2f, BodyH * 0.5f, BottleR * 2f), glass);
            var shoulder = VisualKit.Primitive(PrimitiveType.Sphere, g, "Shoulder", new Vector3(0, BodyH, 0), new Vector3(BottleR * 2f, 0.07f, BottleR * 2f), glass);
            var neck = VisualKit.Primitive(PrimitiveType.Cylinder, g, "Neck", new Vector3(0, BodyH + NeckH * 0.5f, 0), new Vector3(NeckR * 2f, NeckH * 0.5f, NeckR * 2f), kit.Neon(cols[colour], Env, 1.5f));
            var glow = VisualKit.Primitive(PrimitiveType.Sphere, g, "Cap", new Vector3(0, BodyH + NeckH + 0.008f, 0), Vector3.one * 0.03f, kit.Neon(Palette.White, Env, 2f)).transform;
            // Colliders: the body, a rounded shoulder (rings slide down it), the neck
            var c1 = g.gameObject.AddComponent<CapsuleCollider>(); c1.center = new Vector3(0, BodyH * 0.5f, 0); c1.radius = BottleR; c1.height = BodyH; c1.material = bottleMat;
            var c2 = g.gameObject.AddComponent<SphereCollider>(); c2.center = new Vector3(0, BodyH - 0.02f, 0); c2.radius = BottleR * 0.85f; c2.material = bottleMat;
            var c3 = g.gameObject.AddComponent<CapsuleCollider>(); c3.center = new Vector3(0, BodyH + NeckH * 0.5f, 0); c3.radius = NeckR; c3.height = NeckH + 0.02f; c3.material = bottleMat;
            bottles.Add(new Bottle { neckTop = baseAt + Vector3.up * (BodyH + NeckH), shoulder = baseAt + Vector3.up * BodyH, points = points, glow = glow });
        }

        Ring BuildRing(Transform root, Material mat, bool ghost)
        {
            var go = VisualKit.MeshObject(root, "Ring", MeshFactory.Torus(1f, Tube / RingR), mat, Vector3.zero, Quaternion.identity, Vector3.one * RingR);
            // A ring of small spheres makes a ring-shaped collider (a hole a neck fits through)
            for (int i = 0; i < Spheres; i++)
            {
                float ang = i * Mathf.PI * 2f / Spheres;
                var sc = go.AddComponent<SphereCollider>();
                sc.center = new Vector3(Mathf.Cos(ang), 0, Mathf.Sin(ang)); // in ring space (scaled by RingR)
                sc.radius = Tube / RingR * 1.2f;
                sc.material = ringMat;
            }
            var rb = go.AddComponent<Rigidbody>();
            rb.mass = 0.06f;
            rb.linearDamping = 0.05f;
            rb.angularDamping = 0.3f;
            rb.interpolation = RigidbodyInterpolation.None;
            rb.collisionDetectionMode = ghost ? CollisionDetectionMode.ContinuousSpeculative : CollisionDetectionMode.ContinuousDynamic;
            rb.maxDepenetrationVelocity = 0.4f;
            rb.isKinematic = true;
            return new Ring { rb = rb, t = go.transform };
        }

        /// <summary>
        /// Held, on the peg or rolling home: kinematic and NOT interpolated. (An interpolated body keeps drawing
        /// at its last physics pose, so a ring moved by hand while interpolated showed where it was built, inside
        /// the counter: the "missing rings" on a first game.)
        /// </summary>
        static void Freeze(Ring r)
        {
            r.rb.interpolation = RigidbodyInterpolation.None;
            r.rb.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative; // (the only mode a kinematic body has)
            r.rb.isKinematic = true;
        }

        static void Free(Ring r)
        {
            r.rb.position = r.t.position;
            r.rb.rotation = r.t.rotation;
            r.rb.isKinematic = false;
            // Thrown: full continuous collisions, whichever tray it came from (the second tray's rings used to be
            // built as network ghosts, so a P2 toss could pass straight through the bottle necks)
            r.rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            r.rb.interpolation = RigidbodyInterpolation.Interpolate;
        }

        void ResetRings()
        {
            for (int p = 0; p < 2; p++)
                for (int i = 0; i < PerPlayer; i++)
                {
                    var r = rings[p][i];
                    r.held = -1; r.ringedOn = -1; r.thrown = false; r.gone = false; r.parked = false; r.restFor = 0f; r.outFor = 0f; r.path = null;
                    Freeze(r);
                    // Stacked flat on the peg, ten high (both trays always stocked)
                    r.t.SetLocalPositionAndRotation(PegSpot(p, i), Quaternion.Euler(0, i * 37f, 0));
                    r.t.gameObject.SetActive(true);
                }
        }

        // ---------------------------------------------------------------- round

        protected override void OnRoundStart()
        {
            // The rings are already back on the peg (the reset rolled them home); just make sure
            ResetRings();
        }

        protected override void OnRoundTick(float dt)
        {
            for (int h = 0; h < 2; h++) Hands(h, dt);
            score = 0;
            int left = 0;
            foreach (var r in rings[Me])
            {
                if (r.held >= 0 || !r.thrown) { if (!r.thrown) left++; continue; }
                if (r.Returning) { Roll(r, dt); continue; }
                if (r.parked) continue;
                Settle(r, dt);
                if (r.ringedOn >= 0) score += bottles[r.ringedOn].points;
            }
            ringsLeftText.text = left > 0 ? $"{left} RING{(left == 1 ? "" : "S")} LEFT" : "OUT OF RINGS";
            if (left == 0 && System.Array.TrueForAll(rings[Me], r => r.parked || r.ringedOn >= 0 || (!r.Returning && r.rb.IsSleeping())) && timeLeft > 3f) timeLeft = 3f; // all thrown and settled: wrap up
            SendRings();
            foreach (var bt in bottles) bt.glow.localScale = Vector3.one * 0.03f;
            foreach (var r in rings[Me]) if (r.ringedOn >= 0) bottles[r.ringedOn].glow.localScale = Vector3.one * (0.045f + Mathf.Sin(Time.time * 8f) * 0.008f);
        }

        void Hands(int h, float dt)
        {
            var s = Hand(h);
            if (!s.tracked) { DropFrom(h, Vector3.zero); return; }
            Vector3 p = Local(s.palm);
            var q = trail[h];
            q.Enqueue((p, Time.time));
            while (q.Count > 0 && Time.time - q.Peek().t > 0.12f) q.Dequeue();
            Ring holding = System.Array.Find(rings[Me], r => r.held == h);
            if (holding == null && s.GrabStrength > 0.6f && !grabWas[h])
            {
                Ring best = null; float bd = 0.12f;
                foreach (var r in rings[Me])
                {
                    if (r.held >= 0 || r.gone || r.Returning || r.parked || (r.thrown && r.ringedOn < 0 && r.t.localPosition.z < -0.3f)) continue;
                    float d = (r.t.localPosition - p).magnitude;
                    if (d < bd) { bd = d; best = r; }
                }
                if (best != null)
                {
                    best.held = h;
                    Freeze(best);
                    if (best.ringedOn >= 0) best.ringedOn = -1;
                    holding = best;
                }
            }
            grabWas[h] = s.GrabStrength > 0.6f;
            if (holding == null) return;
            if (s.GrabStrength < 0.35f)
            {
                // Let go: it flies with your hand's speed (averaged over the last moment) and spins flat
                Vector3 v = Vector3.zero;
                if (q.Count >= 2) { var first = q.Peek(); v = (p - first.p) / Mathf.Max(0.02f, Time.time - first.t); }
                DropFrom(h, v * 1.15f);
                return;
            }
            // Held flat in front of your palm
            Vector3 fwd = transform.InverseTransformDirection(s.fingerAxis); fwd.y = 0;
            if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.back;
            holding.t.localPosition = p + fwd.normalized * (RingR * 0.8f);
            holding.t.localRotation = Quaternion.LookRotation(fwd.normalized) * Quaternion.Euler(-10f, 0, 0);
        }
        readonly bool[] grabWas = new bool[2];

        void DropFrom(int h, Vector3 localVel)
        {
            var r = System.Array.Find(rings[Me], x => x.held == h);
            if (r == null) return;
            r.held = -1;
            r.thrown = true;
            r.restFor = 0f;
            Free(r);
            r.rb.linearVelocity = transform.TransformDirection(localVel);
            r.rb.angularVelocity = r.t.up * 9f + Random.insideUnitSphere * 0.5f;
            if (localVel.magnitude > 1f) Play(whoosh, 0.4f);
        }

        /// <summary>Is a resting ring around a neck? Checked whenever it's nearly still.</summary>
        void Settle(Ring r, float dt)
        {
            Vector3 p = r.t.localPosition;
            bool still = r.rb.linearVelocity.sqrMagnitude < 0.01f;
            // Fell way out (off the stand): straight to the gutter
            if (p.y < -0.5f || Mathf.Abs(p.x) > 1.2f) { ToGutter(r); return; }
            r.restFor = still ? r.restFor + dt : 0f;
            int was = r.ringedOn;
            r.ringedOn = -1;
            for (int i = 0; i < bottles.Count; i++)
            {
                var bt = bottles[i];
                Vector2 flat = new Vector2(p.x - bt.neckTop.x, p.z - bt.neckTop.z);
                if (flat.magnitude < RingR - NeckR * 0.6f && p.y < bt.neckTop.y + 0.01f && p.y > bt.shoulder.y - 0.08f)
                {
                    if (r.restFor > 0.3f || was == i) r.ringedOn = i;
                    break;
                }
            }
            if (r.ringedOn >= 0 && was < 0) { Play(ringer, 0.7f); Play(clink, 0.5f); }
            // Resting anywhere that isn't a bottle neck: it slides off into the gutter (the stand's beds tip forward)
            if (r.ringedOn < 0 && r.restFor > 0.9f) ToGutter(r);
        }

        // ---------------------------------------------------------------- rolling home

        /// <summary>A miss: slide forward off its tier, drop into the gutter, and wait there.</summary>
        void ToGutter(Ring r)
        {
            r.ringedOn = -1;
            var path = new List<Vector3> { r.t.localPosition };
            Vector3 p = r.t.localPosition;
            if (p.z > -0.36f && p.y > 0.5f)
            {
                // Dropped on the counter: it slides down the counter's lip back into your tray
                int slot = 0;
                foreach (var o in rings[r.owner]) if (!o.thrown && !o.Returning) slot++;
                path.Add(PegSpot(r.owner, slot) + Vector3.up * 0.08f);
                path.Add(PegSpot(r.owner, slot));
                StartPath(r, path, 0f, park: false);
                return;
            }
            if (p.z < GutterZ - 0.15f && p.y > 0.3f)
            {
                // the front edge of whichever tier it's on, then down
                float edge = GutterZ - 0.15f;
                for (int i = 0; i < RowZ.Length; i++) if (p.z > RowZ[i] - 0.2f && p.z < RowZ[i] + 0.2f) edge = RowZ[i] + 0.21f;
                path.Add(new Vector3(p.x, p.y, edge));
            }
            path.Add(new Vector3(Mathf.Clamp(p.x, -0.68f, 0.68f), GutterY + 0.02f, GutterZ));
            path.Add(GutterSlot(r));
            StartPath(r, path, 0f, park: true);
        }

        Vector3 GutterSlot(Ring r)
        {
            int k = 0;
            foreach (var o in rings[r.owner]) { if (o == r) break; if (o.parked || (o.Returning && o.parkAfter)) k++; }
            float side = SideOf(r.owner);
            return new Vector3(side - Mathf.Sign(side) * (0.08f + k * 0.13f), GutterY, GutterZ);
        }

        /// <summary>The trip home: along the gutter to the tube, up it, over the chute and down onto the peg.</summary>
        List<Vector3> HomePath(Ring r, Vector3 from, int slot)
        {
            float side = SideOf(r.owner);
            var path = new List<Vector3> { from };
            if (from.y > GutterY + 0.1f) path.Add(new Vector3(Mathf.Clamp(from.x, -0.68f, 0.68f), GutterY + 0.02f, GutterZ));
            path.Add(new Vector3(side, GutterY + 0.02f, GutterZ));
            path.Add(new Vector3(side, 0.08f, -0.34f));
            path.Add(new Vector3(side, 1.12f, 0.0f));
            path.Add(new Vector3(BasketX[r.owner] + Mathf.Sign(side) * 0.05f, 1.2f, 0.12f));
            path.Add(PegSpot(r.owner, slot) + Vector3.up * 0.08f);
            path.Add(PegSpot(r.owner, slot));
            return path;
        }

        void StartPath(Ring r, List<Vector3> path, float delay, bool park)
        {
            Freeze(r);
            r.path = path;
            r.leg = 0;
            r.legT = 0f;
            r.delay = delay;
            r.parkAfter = park;
            r.parked = false;
            r.t.gameObject.SetActive(true);
        }

        /// <summary>Moves a ring along its path: rolling on edge along the gutter, sliding up the tube, flat onto the peg.</summary>
        void Roll(Ring r, float dt)
        {
            if (r.delay > 0f) { r.delay -= dt; return; }
            var a = r.path[r.leg];
            var b = r.path[r.leg + 1];
            float len = Mathf.Max(0.001f, (b - a).magnitude);
            bool falling = b.y < a.y - 0.05f && Mathf.Abs(b.y - a.y) > new Vector2(b.x - a.x, b.z - a.z).magnitude;
            r.legT += dt * (falling ? 2.2f : Speed) / len;
            float u = Mathf.Clamp01(r.legT);
            if (falling) u = u * u;   // drops speed up
            Vector3 pos = Vector3.Lerp(a, b, u);
            r.t.localPosition = pos;
            Vector3 dir = b - a; dir.y = 0;
            bool lastLegs = r.leg >= r.path.Count - 3;
            if (!lastLegs && dir.sqrMagnitude > 1e-4f)
            {
                // on edge, rolling the way it's going
                r.spin += dt * Speed / RingR * Mathf.Rad2Deg;
                r.t.localRotation = Quaternion.LookRotation(dir.normalized) * Quaternion.Euler(0, 0, 90) * Quaternion.Euler(0, r.spin, 0);
            }
            else r.t.localRotation = Quaternion.Slerp(r.t.localRotation, Quaternion.Euler(0, r.spin, 0), Mathf.Clamp01(dt * 20f)); // levelling out over the peg
            if (r.legT < 1f) return;
            r.legT = 0f;
            r.leg++;
            if (r.leg == r.path.Count - 1 && r.parkAfter) Play(clink, 0.15f);
            if (r.leg < r.path.Count - 1) return;
            r.path = null;
            r.t.localRotation = Quaternion.Euler(0, r.spin, 0);   // lands lying flat (in the gutter or on the peg)
            if (r.parkAfter) r.parked = true;
            else { r.thrown = false; r.parked = false; r.ringedOn = -1; Play(clink, 0.2f); }
        }

        /// <summary>
        /// The reset: the bottles' collars push every ringer up off its neck, they drop into the gutter with the
        /// misses, and one by one the rings roll to the side, ride up the return tube and drop back onto your peg.
        /// </summary>
        protected override void ResetTick(float t01)
        {
            if (t01 <= 0f)
            {
                int n = 0, onPeg = 0;
                foreach (var r in rings[Me]) if (!r.thrown && !r.Returning) r.t.localPosition = PegSpot(Me, onPeg++);
                foreach (var r in rings[Me])
                {
                    if (!r.thrown) continue;
                    Vector3 from = r.t.localPosition;
                    var path = new List<Vector3> { from };
                    if (r.ringedOn >= 0)
                    {
                        // up and off the neck first
                        var bt = bottles[r.ringedOn];
                        path.Add(bt.neckTop + Vector3.up * 0.06f);
                        path.Add(new Vector3(bt.neckTop.x, bt.neckTop.y + 0.06f, RowFront(bt.neckTop.z)));
                    }
                    var home = HomePath(r, path[path.Count - 1], onPeg++);
                    home.RemoveAt(0);
                    path.AddRange(home);
                    r.ringedOn = -1;
                    r.parked = false;
                    Freeze(r);
                    StartPath(r, path, 0.25f + n * 0.4f, park: false);
                    n++;
                }
                return;
            }
            foreach (var r in rings[Me]) if (r.Returning) Roll(r, Time.deltaTime);
            SendRings();
            if (t01 >= 1f) ResetRings();   // anything still on its way pops onto the peg
        }

        static float RowFront(float z)
        {
            for (int i = 0; i < RowZ.Length; i++) if (Mathf.Abs(z - RowZ[i]) < 0.21f) return RowZ[i] + 0.22f;
            return z + 0.2f;
        }

        void OnCollisionSound() => Play(clink, 0.25f);

        // ---------------------------------------------------------------- the link

        void SendRings()
        {
            if (!Versus) return;
            // Only rings at rest go over the link (on the peg, on a bottle, parked, or settled where they fell):
            // your friend sees where each ring ENDS UP, not a choppy flight. A ring in the air sends a "skip".
            var f = new float[PerPlayer * 8];
            for (int i = 0; i < PerPlayer; i++)
            {
                var r = rings[Me][i];
                var t = r.t;
                bool rest = r.gone || r.held < 0 && !r.Returning && (!r.thrown || r.parked || r.ringedOn >= 0 || r.rb.IsSleeping());
                Vector3 p = r.gone ? new Vector3(0, -5f, 0) : t.localPosition;
                Quaternion q = t.localRotation;
                f[i * 8] = p.x; f[i * 8 + 1] = p.y; f[i * 8 + 2] = p.z;
                f[i * 8 + 3] = q.x; f[i * 8 + 4] = q.y; f[i * 8 + 5] = q.z; f[i * 8 + 6] = q.w;
                f[i * 8 + 7] = rest ? 1f : 0f;
            }
            SendState(false, f);
        }

        protected override void OnFriendState(int seat, int theirScore, float theirTime, float[] extra)
        {
            if (extra.Length < PerPlayer * 8) return;
            int other = 1 - Me;
            for (int i = 0; i < PerPlayer; i++)
            {
                var r = rings[other][i];
                if (extra[i * 8 + 7] < 0.5f) continue;   // in the air on their side: keep showing where it last rested
                var p = new Vector3(extra[i * 8], extra[i * 8 + 1], extra[i * 8 + 2]);
                var q = new Quaternion(extra[i * 8 + 3], extra[i * 8 + 4], extra[i * 8 + 5], extra[i * 8 + 6]);
                if (!r.t.gameObject.activeSelf) r.t.gameObject.SetActive(true);
                Freeze(r);
                // Solid ghosts: moved kinematically, so they shove your rings around
                r.rb.MovePosition(transform.TransformPoint(p));
                r.rb.MoveRotation(transform.rotation * q.normalized);
            }
        }

        protected override void OnFriendJoined()
        {
            foreach (var r in rings[1 - Me]) r.t.gameObject.SetActive(true);
        }

        protected override void OnRoundStop()
        {
            foreach (var r in rings[Me]) { if (r.held >= 0) { r.held = -1; r.thrown = true; Free(r); } }
        }

        protected override void ShowScore()
        {
            scoreText.text = score.ToString();
            int ringers = 0;
            foreach (var r in rings[Me]) if (r.ringedOn >= 0) ringers++;
            infoText.text = $"TIME {Mathf.CeilToInt(timeLeft)}   ·   {ringers} RINGERS" + (Versus ? $"\nFRIEND {friendScore}" : $"   ·   HIGH {HighScore}");
        }

        protected override void ShowAttract()
        {
            base.ShowAttract();
            if (rings[0][0] != null && !Resetting) ResetRings();
            if (ringsLeftText != null) ringsLeftText.text = "10 RINGS";
        }

        /// <summary>Editor stills: a few rings on the bottles, one in the air.</summary>
        public void PreviewPlaying()
        {
            int[] on = { 1, 6, 10 };
            for (int k = 0; k < on.Length; k++)
            {
                var bt = bottles[on[k]];
                var r = rings[0][k];
                r.t.SetLocalPositionAndRotation(bt.shoulder + new Vector3(0.01f, 0.03f, 0), Quaternion.Euler(8f, k * 40f, 0));
                r.ringedOn = on[k];
                bt.glow.localScale = Vector3.one * 0.045f;
            }
            rings[0][3].t.SetLocalPositionAndRotation(new Vector3(0.1f, 1.35f, -0.4f), Quaternion.Euler(-12f, 20f, 0));
            rings[0][4].t.SetLocalPositionAndRotation(new Vector3(0.45f, 0.75f, -0.7f), Quaternion.Euler(70f, 10f, 0));
            scoreText.text = "850";
            infoText.text = "TIME 22   ·   3 RINGERS   ·   HIGH 1,350";
            ringsLeftText.text = "7 RINGS";
        }
    }
}
