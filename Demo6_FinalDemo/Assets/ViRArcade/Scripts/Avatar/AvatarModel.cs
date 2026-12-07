using System;
using System.Collections.Generic;
using UnityEngine;

namespace ViR
{
    /// <summary>
    /// The arcade's own player model, generated in code: a round, soft, simple character.
    ///  • big smooth head with a simple face (two little oval eyes, short brows in the hair colour,
    ///    a tiny nose bump and a thin smile), small round ears;
    ///  • a rounded pear-shaped body (shirt over shorts), smooth tapered arms with short sleeves,
    ///    ball hands, rounded legs and chunky rounded shoes;
    ///  • six hairstyles (crop, sweep, curls, bob, bun, none).
    /// It replaces the supplied model's meshes but keeps its skeleton (the VR_ bones), so
    /// <see cref="AvatarVRTracking"/> (IK, calibration, hiding your own head) and
    /// <see cref="AvatarAppearance"/> (colours by material name, hairstyles by object name) work unchanged.
    /// Meshes are built once and shared; each avatar only lays out its own bones.
    /// </summary>
    public static class AvatarModel
    {
        const float RefHeadHeight = 1.348f; // the supplied rig's head bone height: sets the unit
        static readonly Dictionary<string, Mesh> cache = new Dictionary<string, Mesh>();

        // Layout in metres (before calibration fits the body to the player)
        // Upper torso (waist → shoulders) is stretched by UpperStretch; the head (with face and hair) is scaled by HeadScale.
        const float Waist = 0.98f, UpperStretch = 1.35f, HeadScale = 0.84f;
        const float BodyWidth = 0.85f; // torso girth (1 = the original round body)
        static float Up(float y) => y <= Waist ? y : Waist + (y - Waist) * UpperStretch;
        const float HipY = 0.80f, SpineY = 0.95f, HeadY = 1.61f; // head sits right on the shoulders (no neck)
        static readonly float ChestY = Up(1.10f), NeckY = Up(1.29f);
        const float HeadRX = 0.215f, HeadRY = 0.25f, HeadRZ = 0.20f; // taller than wide
        static readonly (float y, float r)[] TorsoProfile =
        {
            (0.655f, 0.0f), (0.66f, 0.07f), (0.685f, 0.13f), (0.73f, 0.172f), (0.80f, 0.195f), (0.90f, 0.205f),
            (0.98f, 0.201f), (1.06f, 0.191f), (1.14f, 0.176f), (1.21f, 0.153f), (1.26f, 0.118f), (1.295f, 0.07f), (1.31f, 0.0f),
        };
        const float TorsoDepth = 0.82f;

        class Ctx
        {
            public Transform rt;
            public Vector3 right, up, fwd;
            public float u;     // avatar units per metre
            public float left;  // +1 if the Left bones are on +right
            public Transform[] bones;
            public Transform[] swingBones; // bones + the HairSwing pivot (long hair)
            public int swingIdx;
            public Dictionary<string, Transform> byName;
            public int Idx(string n) => byName.TryGetValue(n, out var t) ? Array.IndexOf(bones, t) : 0;
            public Vector3 P(float x, float y, float z) => (right * x + up * y + fwd * z) * u;
            public Vector3 Pos(string n) => rt.InverseTransformPoint(byName[n].position);
        }

        public static void Build(GameObject avatar, Func<string, Material> material)
        {
            var c = new Ctx { rt = avatar.transform, byName = new Dictionary<string, Transform>() };
            foreach (var t in avatar.GetComponentsInChildren<Transform>(true))
                if (t.name.StartsWith("VR_")) c.byName[t.name.Substring(3)] = t;
            var oldSmrs = avatar.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            if (!c.byName.ContainsKey("Head") || !c.byName.ContainsKey("Hips") || oldSmrs.Length == 0) { Debug.LogWarning("ViR: avatar rig not found; keeping the supplied model."); return; }
            foreach (var s in oldSmrs) if (s.bones != null && s.bones.Length > (c.bones?.Length ?? 0)) c.bones = s.bones;

            // Axes and unit from the supplied rig (whatever the FBX import did)
            c.up = Vector3.up;
            Vector3 head0 = c.Pos("Head");
            Vector3 nose = head0 + Vector3.forward;
            foreach (var s in oldSmrs) if (s.name == "HeadPart_Nose") nose = RestCentroid(s, c.rt);
            c.fwd = Vector3.ProjectOnPlane(nose - head0, c.up).normalized;
            if (c.fwd.sqrMagnitude < 0.5f) c.fwd = Vector3.forward;
            c.right = Vector3.Cross(c.up, c.fwd).normalized;
            c.u = Mathf.Max(0.01f, head0.y / RefHeadHeight);
            c.left = c.byName.ContainsKey("LeftUpperArm") && Vector3.Dot(c.Pos("LeftUpperArm") - c.Pos("Chest"), c.right) < 0 ? -1f : 1f;

            // Remove the supplied meshes and hairstyle groups
            Transform headVisuals = null, skeleton = null;
            foreach (var t in avatar.GetComponentsInChildren<Transform>(true))
            {
                if (t.name == "HeadVisuals") headVisuals = t;
                if (t.name == "AvatarSkeleton") skeleton = t;
            }
            foreach (var s in oldSmrs) UnityEngine.Object.DestroyImmediate(s.gameObject);
            if (skeleton == null) skeleton = c.byName["Hips"].parent != null ? c.byName["Hips"].parent.parent : avatar.transform;
            if (headVisuals == null) headVisuals = skeleton;
            foreach (var t in headVisuals.GetComponentsInChildren<Transform>(true))
                if (t != null && t != headVisuals && t.name.StartsWith("Hair_")) UnityEngine.Object.DestroyImmediate(t.gameObject);

            LayOutBones(c);

            // Long hair hangs from one extra pivot that HairSwing keeps hanging down (cheap sway, no cloth sim)
            var swing = new GameObject("HairSwing").transform;
            swing.SetParent(c.byName["Head"], false);
            swing.position = c.byName["Head"].position;
            swing.rotation = c.rt.rotation;
            c.swingBones = new Transform[c.bones.Length + 1];
            Array.Copy(c.bones, c.swingBones, c.bones.Length);
            c.swingBones[c.bones.Length] = swing;
            c.swingIdx = c.bones.Length;
            if (!avatar.TryGetComponent<HairSwing>(out var driver)) driver = avatar.AddComponent<HairSwing>();
            driver.Init(swing, c.byName["Head"]);

            // Body
            var body = skeleton;
            Part(c, body, "Torso_pants", "pants", material, m => Torso(c, m, 0.60f, 0.935f, 0.004f));
            Part(c, body, "Torso_shirt", "shirt", material, m => Torso(c, m, 0.875f, 1.4f, 0.008f));
            foreach (var side in new[] { "Left", "Right" })
            {
                Part(c, body, side + "Sleeve_shirt", "shirt", material, m => Sleeve(c, m, side));
                Part(c, body, side + "Arm_skin", "skin", material, m => Arm(c, m, side));
                Part(c, body, side + "Hand_skin", "skin", material, m =>
                {
                    Vector3 d = (c.Pos(side + "Hand") - c.Pos(side + "LowerArm")).normalized;
                    m.Ellipsoid(c.Pos(side + "Hand") + d * 0.035f * c.u, c.right, d, c.fwd, 0.058f * c.u, 0.064f * c.u, 0.056f * c.u, W(c.Idx(side + "Hand")), 14, 20);
                });
                Part(c, body, side + "Leg_pants", "pants", material, m => Leg(c, m, side));
                Part(c, body, side + "Shoe_shoes", "shoes", material, m =>
                {
                    Vector3 f = c.Pos(side + "Foot");
                    const float th = Mathf.PI * 0.62f, ry = 0.075f;
                    Vector3 center = new Vector3(f.x, 0, f.z) + c.up * (-ry * Mathf.Cos(th) + 0.003f) * c.u + c.fwd * 0.035f * c.u;
                    m.Ellipsoid(center, c.right, c.up, c.fwd, 0.072f * c.u, ry * c.u, 0.12f * c.u, W(c.Idx(side + "Foot")), 14, 22, th);
                    // flat sole closing the bottom
                    m.Disc(center, c.right, c.fwd, -c.up, 0.072f * c.u * Mathf.Sin(th), 0.12f * c.u * Mathf.Sin(th), ry * c.u * Mathf.Cos(th), W(c.Idx(side + "Foot")), 22);
                });
            }

            // Head and face (HeadPart_ = hidden from your own eyes)
            Vector3 hc = c.Pos("Head");
            int hb = c.Idx("Head");
            Part(c, headVisuals, "HeadPart_Head_skin", "skin", material, m => m.Ellipsoid(hc, c.right, c.up, c.fwd, HeadRX * c.u, HeadRY * c.u, HeadRZ * c.u, W(hb), 22, 32));
            foreach (float s in new[] { -1f, 1f })
            {
                string n = s < 0 ? "L" : "R";
                Part(c, headVisuals, "HeadPart_Ear" + n + "_skin", "skin", material, m =>
                {
                    var (p, nrm, t1, t2) = OnHead(c, hc, 90f * s, 0f);
                    m.Ellipsoid(p, nrm, t2, t1, 0.026f * c.u, 0.045f * c.u, 0.034f * c.u, W(hb), 10, 14);
                });
                Part(c, headVisuals, "HeadPart_Eye" + n + "_eyeblack", "eyeblack", material, m =>
                {
                    var (p, nrm, t1, t2) = OnHead(c, hc, 21f * s, 3f);
                    m.Ellipsoid(p, t1, t2, nrm, 0.019f * c.u, 0.03f * c.u, 0.011f * c.u, W(hb), 12, 16);
                });
                Part(c, headVisuals, "HeadPart_Brow" + n + "_hair", "hair", material, m =>
                {
                    var (p, nrm, t1, t2) = OnHead(c, hc, 21f * s, 18f);
                    Vector3 along = Quaternion.AngleAxis(-8f * s, nrm) * t1;
                    m.Ellipsoid(p, along, Vector3.Cross(nrm, along).normalized, nrm, 0.03f * c.u, 0.0075f * c.u, 0.008f * c.u, W(hb), 8, 14);
                });
            }
            Part(c, headVisuals, "HeadPart_Nose_skin", "skin", material, m =>
            {
                var (p, nrm, t1, t2) = OnHead(c, hc, 0f, -6f);
                m.Ellipsoid(p, t1, t2, nrm, 0.017f * c.u, 0.015f * c.u, 0.016f * c.u, W(hb), 10, 14);
            });
            Part(c, headVisuals, "HeadPart_Mouth_mouth", "mouth", material, m =>
            {
                var rings = new List<RingDef>();
                for (int i = 0; i <= 12; i++)
                {
                    float yaw = Mathf.Lerp(-12f, 12f, i / 12f);
                    float pitch = -19f + 4.5f * (yaw / 12f) * (yaw / 12f);
                    var (p, nrm, _, _) = OnHead(c, hc, yaw, pitch);
                    float r = 0.0055f * c.u * (i == 0 || i == 12 ? 0.6f : 1f);
                    rings.Add(Ring(p + nrm * 0.001f * c.u, r, W(hb)));
                }
                m.Tube(rings.ToArray(), c.fwd, 10, true, true);
            });

            // Hairstyles: Hair_<style> groups with HairPart_<style>_* parts (AvatarAppearance toggles them)
            foreach (var style in new[] { "crop", "sweep", "curls", "bob", "bun", "none", "long", "ponytail", "pigtails" })
            {
                var g = VisualKit.Group(headVisuals, "Hair_" + style);
                Hair(c, g, style, hc, hb, material);
            }

            // Accessories: Acc_<name> groups (AvatarAppearance shows the chosen one). Parts are HeadPart_ so
            // they're hidden from your own eyes (glasses would sit right in front of them) but everyone else sees them.
            foreach (var acc in new[] { "none", "headband", "glasses", "sunglasses", "bow", "partyhat", "necklace", "crown", "catears", "earrings", "bowtie" })
            {
                var g = VisualKit.Group(headVisuals, "Acc_" + acc);
                Accessory(c, g, acc, hc, hb, material);
                g.gameObject.SetActive(acc == "none");
            }

            foreach (var smr in avatar.GetComponentsInChildren<SkinnedMeshRenderer>(true)) smr.updateWhenOffscreen = true;
        }

        // ---------------------------------------------------------------- accessories

        /// <summary>The torso's radius at a (stretched) height, from the lathe profile.</summary>
        static float TorsoR(float y)
        {
            float raw = y <= Waist ? y : Waist + (y - Waist) / UpperStretch;
            for (int i = 0; i < TorsoProfile.Length - 1; i++)
                if (raw <= TorsoProfile[i + 1].y)
                    return Mathf.Lerp(TorsoProfile[i].r, TorsoProfile[i + 1].r, Mathf.InverseLerp(TorsoProfile[i].y, TorsoProfile[i + 1].y, raw)) * BodyWidth;
            return 0f;
        }

        static void Accessory(Ctx c, Transform g, string acc, Vector3 hc, int hb, Func<string, Material> material)
        {
            void Piece(string piece, string role, Action<MeshBuilder> build) => Part(c, g, "HeadPart_Acc_" + acc + "_" + piece, role, material, build);
            // Worn on the body (not hidden from your own eyes: look down and you see it)
            void BodyPiece(string piece, string role, Action<MeshBuilder> build) => Part(c, g, "BodyPart_Acc_" + acc + "_" + piece, role, material, build);
            RingDef R(Vector3 p, float r) => Ring(p, r * c.u, W(hb));

            switch (acc)
            {
                case "headband":
                    // A soft band around the head over the hair, a little higher at the front
                    Piece("Band", "accent", m =>
                    {
                        var rings = new List<RingDef>();
                        for (int i = 0; i <= 40; i++)
                        {
                            float yaw = i * 9f;
                            float pitch = Mathf.Lerp(36f, 18f, (1f - Mathf.Cos(yaw * Mathf.Deg2Rad)) * 0.5f);
                            var (p, n, _, _) = OnHead(c, hc, yaw, pitch);
                            p = hc + (p - hc) * 1.12f;
                            rings.Add(R(p, 0.016f));
                        }
                        m.Tube(rings.ToArray(), c.up, 12, false, false);
                    });
                    break;

                case "glasses":
                case "sunglasses":
                    bool shades = acc == "sunglasses";
                    float rimR = shades ? 0.038f : 0.034f;
                    foreach (float sgn in new[] { -1f, 1f })
                    {
                        string n = sgn < 0 ? "L" : "R";
                        var (eye, en, t1, t2) = OnHead(c, hc, 21f * sgn, 3f, 0.03f);
                        Piece("Rim" + n, "frame", m =>
                        {
                            var rings = new List<RingDef>();
                            for (int i = 0; i <= 28; i++)
                            {
                                float a = i * Mathf.PI * 2f / 28;
                                rings.Add(R(eye + (t1 * Mathf.Cos(a) * (shades ? 1.2f : 1f) + t2 * Mathf.Sin(a)) * rimR * c.u, 0.0055f));
                            }
                            m.Tube(rings.ToArray(), en, 8, false, false);
                        });
                        if (shades)
                            Piece("Lens" + n, "lens", m => m.Ellipsoid(eye, t1, t2, en, rimR * 1.2f * c.u, rimR * c.u, 0.006f * c.u, W(hb), 10, 20));
                        Piece("Arm" + n, "frame", m =>
                        {
                            Vector3 outer = eye + t1 * (rimR * (shades ? 1.2f : 1f) * c.u) * sgn;
                            var (mid, _, _, _) = OnHead(c, hc, 62f * sgn, 4f, 0.02f);
                            var (ear, _, _, _) = OnHead(c, hc, 92f * sgn, 4f, 0.03f);
                            m.Tube(new[] { R(outer, 0.0045f), R(mid, 0.0045f), R(ear, 0.0045f) }, c.up, 8, false, true);
                        });
                    }
                    Piece("Bridge", "frame", m =>
                    {
                        var (a, _, ta, _) = OnHead(c, hc, -21f, 3f, 0.03f);
                        var (b, _, tb, _) = OnHead(c, hc, 21f, 3f, 0.03f);
                        Vector3 pa = a + ta * (rimR * (shades ? 1.2f : 1f) * c.u), pb = b - tb * (rimR * (shades ? 1.2f : 1f) * c.u);
                        var (top, _, _, _) = OnHead(c, hc, 0f, 6f, 0.04f);
                        m.Tube(new[] { R(pa, 0.005f), R(top, 0.005f), R(pb, 0.005f) }, c.up, 8, false, false);
                    });
                    break;

                case "bow":
                    // A hair bow on one side of the head, above the hair
                    Piece("Bow", "accent", m =>
                    {
                        var (p, n, t1, t2) = OnHead(c, hc, 38f, 52f, 0.07f);
                        Vector3 along = Quaternion.AngleAxis(20f, n) * t1;
                        Vector3 across = Vector3.Cross(n, along).normalized;
                        m.Ellipsoid(p + along * 0.05f * c.u, along, across, n, 0.05f * c.u, 0.035f * c.u, 0.022f * c.u, W(hb), 10, 16);
                        m.Ellipsoid(p - along * 0.05f * c.u, along, across, n, 0.05f * c.u, 0.035f * c.u, 0.022f * c.u, W(hb), 10, 16);
                        m.Ellipsoid(p, along, across, n, 0.02f * c.u, 0.024f * c.u, 0.026f * c.u, W(hb), 8, 12);
                    });
                    break;

                case "partyhat":
                    // A little cone hat perched on top, tilted, with a pom-pom
                    var (hatBase, tn, tt1, _) = OnHead(c, hc, 15f, 72f, 0.035f);
                    Vector3 axis = (tn + c.up).normalized;
                    Piece("Hat", "accent2", m =>
                    {
                        var rings = new List<RingDef>();
                        for (int i = 0; i <= 10; i++)
                        {
                            float t = i / 10f;
                            rings.Add(R(hatBase + axis * (0.2f * t * c.u), Mathf.Lerp(0.085f, 0.006f, t)));
                        }
                        m.Tube(rings.ToArray(), tt1, 22, true, false);
                    });
                    Piece("Pom", "accent3", m => m.Ellipsoid(hatBase + axis * 0.21f * c.u, c.right, c.up, c.fwd, 0.025f * c.u, 0.025f * c.u, 0.025f * c.u, W(hb), 10, 14));
                    break;

                // ---- claw-machine prizes

                case "necklace":
                {
                    // A string of pearls draped round the top of the chest, lower at the front, with a gem
                    int chest = c.Idx("Chest");
                    const int beads = 30;
                    const float backY = 1.37f, frontY = 1.27f;
                    BodyPiece("Pearls", "pearl", m =>
                    {
                        for (int i = 0; i < beads; i++)
                        {
                            float a = i * Mathf.PI * 2f / beads, f = Mathf.Pow((1f + Mathf.Cos(a)) * 0.5f, 1.5f);
                            float y = Mathf.Lerp(backY, frontY, f), r = TorsoR(y) + 0.013f;
                            Vector3 p = c.P(r * Mathf.Sin(a), y, r * Mathf.Cos(a) * TorsoDepth);
                            m.Ellipsoid(p, c.right, c.up, c.fwd, 0.011f * c.u, 0.011f * c.u, 0.011f * c.u, W(chest), 6, 8);
                        }
                    });
                    BodyPiece("Gem", "accent2", m =>
                    {
                        float r = TorsoR(frontY - 0.03f) * TorsoDepth + 0.018f;
                        m.Ellipsoid(c.P(0, frontY - 0.032f, r), c.right, c.up, c.fwd, 0.017f * c.u, 0.024f * c.u, 0.009f * c.u, W(chest), 8, 12);
                    });
                    break;
                }

                case "bowtie":
                {
                    int chest = c.Idx("Chest");
                    float y = 1.335f, z = TorsoR(y) * TorsoDepth + 0.012f;
                    Vector3 knot = c.P(0, y, z);
                    BodyPiece("Tie", "accent", m =>
                    {
                        foreach (float s in new[] { -1f, 1f })
                            m.Ellipsoid(knot + c.right * (0.038f * s * c.u), c.right, c.up, c.fwd, 0.04f * c.u, 0.026f * c.u, 0.012f * c.u, W(chest), 8, 12);
                        m.Ellipsoid(knot + c.fwd * 0.006f * c.u, c.right, c.up, c.fwd, 0.015f * c.u, 0.017f * c.u, 0.012f * c.u, W(chest), 8, 10);
                    });
                    break;
                }

                case "crown":
                {
                    // A gold band on top of the hair with five points, each tipped with a pink gem
                    Vector3 P(float yaw, float pitch) { var (p, _, _, _) = OnHead(c, hc, yaw, pitch); return hc + (p - hc) * 1.13f; }
                    const float pitch = 60f;
                    Piece("Band", "gold", m =>
                    {
                        var rings = new List<RingDef>();
                        for (int i = 0; i <= 40; i++) rings.Add(R(P(i * 9f, pitch), 0.014f));
                        m.Tube(rings.ToArray(), c.up, 10, false, false);
                        var top = new List<RingDef>();
                        for (int i = 0; i <= 40; i++) top.Add(R(P(i * 9f, pitch) + c.up * 0.03f * c.u, 0.008f));
                        m.Tube(top.ToArray(), c.up, 8, false, false);
                    });
                    Piece("Points", "gold", m =>
                    {
                        for (int k = 0; k < 5; k++)
                        {
                            Vector3 b = P(k * 72f, pitch);
                            Vector3 outv = Vector3.ProjectOnPlane(b - hc, c.up).normalized;
                            m.Tube(new[] { R(b, 0.024f), R(b + c.up * 0.035f * c.u, 0.016f), R(b + c.up * 0.075f * c.u + outv * 0.004f * c.u, 0.003f) }, outv, 8, false, true);
                        }
                    });
                    Piece("Gems", "accent", m =>
                    {
                        for (int k = 0; k < 5; k++)
                            m.Ellipsoid(P(k * 72f, pitch) + c.up * 0.08f * c.u, c.right, c.up, c.fwd, 0.011f * c.u, 0.011f * c.u, 0.011f * c.u, W(hb), 6, 8);
                    });
                    break;
                }

                case "catears":
                    // Two pointed ears in your hair colour with pink insides
                    foreach (float s in new[] { -1f, 1f })
                    {
                        string n = s < 0 ? "L" : "R";
                        var (p, nrm, t1, _) = OnHead(c, hc, 38f * s, 58f, 0.06f);
                        Vector3 upish = (c.up * 1.4f + nrm).normalized;
                        Vector3 side = Vector3.Cross(upish, nrm).normalized;
                        Piece("Ear" + n, "hair", m => m.Tube(new[] { R(p, 0.05f), R(p + upish * 0.045f * c.u, 0.032f), R(p + upish * 0.095f * c.u, 0.004f) }, nrm, 3, true, true));
                        Piece("Inner" + n, "accent", m => m.Tube(new[] { R(p + upish * 0.01f * c.u + nrm * 0.012f * c.u, 0.032f), R(p + upish * 0.07f * c.u + nrm * 0.012f * c.u, 0.003f) }, nrm, 3, true, true));
                    }
                    break;

                case "earrings":
                    // Gold hoops hanging from both ears, with a pearl drop
                    foreach (float s in new[] { -1f, 1f })
                    {
                        string n = s < 0 ? "L" : "R";
                        var (lobe, nrm, _, _) = OnHead(c, hc, 92f * s, -14f, 0.012f);
                        Vector3 centre = lobe - c.up * 0.03f * c.u + nrm * 0.006f * c.u;
                        Piece("Hoop" + n, "gold", m =>
                        {
                            var rings = new List<RingDef>();
                            for (int i = 0; i <= 24; i++)
                            {
                                float a = i * Mathf.PI * 2f / 24;
                                rings.Add(R(centre + (c.fwd * Mathf.Sin(a) + c.up * Mathf.Cos(a)) * 0.03f * c.u, 0.004f));
                            }
                            m.Tube(rings.ToArray(), c.right, 6, false, false);
                        });
                        Piece("Drop" + n, "pearl", m => m.Ellipsoid(centre - c.up * 0.03f * c.u, c.right, c.up, c.fwd, 0.009f * c.u, 0.009f * c.u, 0.009f * c.u, W(hb), 6, 8));
                    }
                    break;
            }
        }

        // ---------------------------------------------------------------- skeleton

        static void LayOutBones(Ctx c)
        {
            var target = new Dictionary<string, Vector3>
            {
                { "Hips", c.P(0, HipY, 0) }, { "Spine", c.P(0, SpineY, 0) }, { "Chest", c.P(0, ChestY, 0) },
                { "Neck", c.P(0, NeckY, 0) }, { "Head", c.P(0, HeadY, 0) },
            };
            foreach (var side in new[] { "Left", "Right" })
            {
                float k = side == "Left" ? c.left : -c.left;
                // Arm joints sit inside the body for slim shoulders
                target[side + "Shoulder"] = c.P(k * 0.06f, Up(1.22f), 0);
                Vector3 ua = c.P(k * 0.135f, Up(1.205f), 0);
                Vector3 d = (c.right * (k * 0.46f) + c.up * -0.89f).normalized;
                target[side + "UpperArm"] = ua;
                target[side + "LowerArm"] = ua + d * 0.26f * c.u;
                target[side + "Hand"] = ua + d * 0.50f * c.u;
                target[side + "UpperLeg"] = c.P(k * 0.085f, 0.78f, 0);
                target[side + "LowerLeg"] = c.P(k * 0.09f, 0.43f, 0);
                target[side + "Foot"] = c.P(k * 0.09f, 0.10f, 0);
            }
            var order = new List<Transform>(c.byName.Values);
            order.Sort((a, b) => Depth(a).CompareTo(Depth(b)));
            foreach (var t in order)
                if (target.TryGetValue(t.name.Substring(3), out var p)) t.position = c.rt.TransformPoint(p);
        }

        static int Depth(Transform t) { int d = 0; for (var p = t.parent; p != null; p = p.parent) d++; return d; }

        static Vector3 RestCentroid(SkinnedMeshRenderer smr, Transform rt)
        {
            var mesh = smr.sharedMesh;
            if (mesh == null || !mesh.isReadable) return rt.InverseTransformPoint(smr.bounds.center);
            var v = mesh.vertices; var w = mesh.boneWeights; var bp = mesh.bindposes; var b = smr.bones;
            Vector3 sum = Vector3.zero;
            for (int i = 0; i < v.Length; i++)
            {
                int bi = w.Length > i ? w[i].boneIndex0 : 0;
                sum += rt.InverseTransformPoint((b[bi].localToWorldMatrix * bp[bi]).MultiplyPoint3x4(v[i]));
            }
            return v.Length > 0 ? sum / v.Length : Vector3.zero;
        }

        // ---------------------------------------------------------------- parts

        static void Part(Ctx c, Transform parent, string name, string role, Func<string, Material> material, Action<MeshBuilder> build, bool swing = false)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var smr = go.AddComponent<SkinnedMeshRenderer>();
            var boneSet = swing ? c.swingBones : c.bones;
            smr.bones = boneSet;
            smr.rootBone = c.byName["Hips"];
            smr.sharedMaterial = material(role);
            smr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            smr.receiveShadows = false;
            if (!cache.TryGetValue(name, out var mesh) || mesh == null)
            {
                var mb = new MeshBuilder();
                build(mb);
                bool headPart = (name.StartsWith("HeadPart_") && !name.StartsWith("HeadPart_Neck")) || name.StartsWith("HairPart_");
                if (headPart) mb.ScaleAbout(c.Pos("Head"), HeadScale);
                cache[name] = mesh = mb.ToMesh(name, go.transform, c.rt, boneSet);
            }
            smr.sharedMesh = mesh;
        }

        static BoneWeight W(int a) => new BoneWeight { boneIndex0 = a, weight0 = 1f };
        static BoneWeight W(int a, int b, float tb) => new BoneWeight { boneIndex0 = a, weight0 = 1f - tb, boneIndex1 = b, weight1 = tb };

        struct RingDef { public Vector3 center; public float radius; public BoneWeight bw; }
        static RingDef Ring(Vector3 p, float r, BoneWeight bw) => new RingDef { center = p, radius = r, bw = bw };

        static void Torso(Ctx c, MeshBuilder m, float y0, float y1, float grow)
        {
            int hips = c.Idx("Hips"), spine = c.Idx("Spine"), chest = c.Idx("Chest");
            BoneWeight At(float y)
            {
                if (y < 0.88f) return W(hips);
                if (y < 1.02f) return W(hips, spine, Mathf.SmoothStep(0, 1, (y - 0.88f) / 0.14f));
                if (y < 1.20f) return W(spine, chest, Mathf.SmoothStep(0, 1, (y - 1.02f) / 0.18f));
                return W(chest);
            }
            var profile = Array.ConvertAll(TorsoProfile, q => (Up(q.y), q.r * BodyWidth));
            m.Lathe(c, profile, y0, Up(y1), grow, TorsoDepth, At, 32);
        }

        static void Sleeve(Ctx c, MeshBuilder m, string side)
        {
            Vector3 ua = c.Pos(side + "UpperArm"), la = c.Pos(side + "LowerArm");
            Vector3 d = (la - ua).normalized;
            int b = c.Idx(side + "UpperArm"), sh = c.Idx(side + "Shoulder");
            m.Tube(new[]
            {
                Ring(ua - d * 0.05f * c.u, 0.07f * c.u, W(sh, b, 0.5f)),
                Ring(ua + d * 0.02f * c.u, 0.075f * c.u, W(b)),
                Ring(ua + d * 0.11f * c.u, 0.073f * c.u, W(b)),
                Ring(ua + d * 0.125f * c.u, 0.07f * c.u, W(b)),
            }, c.fwd, 22, true, false);
        }

        static void Arm(Ctx c, MeshBuilder m, string side)
        {
            Vector3 ua = c.Pos(side + "UpperArm"), la = c.Pos(side + "LowerArm"), h = c.Pos(side + "Hand");
            int up = c.Idx(side + "UpperArm"), lo = c.Idx(side + "LowerArm");
            var rings = new List<RingDef>();
            float upperLen = (la - ua).magnitude, lowerLen = (h - la).magnitude;
            for (int i = 0; i <= 16; i++)
            {
                float t = i / 16f;
                float along = Mathf.Lerp(0.06f * c.u, upperLen + lowerLen, t);
                Vector3 p = along <= upperLen ? ua + (la - ua) * (along / upperLen) : la + (h - la) * ((along - upperLen) / lowerLen);
                float r = Mathf.Lerp(0.058f, 0.046f, t) * c.u;
                float k = Mathf.Clamp01(((along - upperLen) / (0.06f * c.u) + 1f) * 0.5f);
                rings.Add(Ring(p, r, W(up, lo, Mathf.SmoothStep(0, 1, k))));
            }
            m.Tube(rings.ToArray(), c.fwd, 18, false, false);
        }

        static void Leg(Ctx c, MeshBuilder m, string side)
        {
            Vector3 hip = c.Pos(side + "UpperLeg"), knee = c.Pos(side + "LowerLeg"), foot = c.Pos(side + "Foot");
            int up = c.Idx(side + "UpperLeg"), lo = c.Idx(side + "LowerLeg");
            Vector3 top = hip + c.up * 0.06f * c.u, ankle = foot + c.up * -0.01f * c.u;
            float upperLen = (knee - top).magnitude, lowerLen = (ankle - knee).magnitude;
            var rings = new List<RingDef>();
            for (int i = 0; i <= 20; i++)
            {
                float t = i / 20f, along = t * (upperLen + lowerLen);
                Vector3 p = along <= upperLen ? top + (knee - top) * (along / upperLen) : knee + (ankle - knee) * ((along - upperLen) / lowerLen);
                float r = (t < 0.5f ? Mathf.Lerp(0.092f, 0.076f, Mathf.SmoothStep(0, 1, t / 0.5f)) : Mathf.Lerp(0.076f, 0.062f, Mathf.SmoothStep(0, 1, (t - 0.5f) / 0.5f))) * c.u;
                float k = Mathf.Clamp01(((along - upperLen) / (0.07f * c.u) + 1f) * 0.5f);
                rings.Add(Ring(p, r, W(up, lo, Mathf.SmoothStep(0, 1, k))));
            }
            m.Tube(rings.ToArray(), c.fwd, 22, false, false);
        }

        /// <summary>A point on the head's surface: yaw from the face toward +right, pitch up. Returns point, normal, tangent right, tangent up.</summary>
        static (Vector3 p, Vector3 n, Vector3 t1, Vector3 t2) OnHead(Ctx c, Vector3 hc, float yawDeg, float pitchDeg, float lift = 0f)
        {
            float y = yawDeg * Mathf.Deg2Rad, p = pitchDeg * Mathf.Deg2Rad;
            float dx = Mathf.Cos(p) * Mathf.Sin(y), dy = Mathf.Sin(p), dz = Mathf.Cos(p) * Mathf.Cos(y);
            Vector3 pos = hc + (c.right * (HeadRX * dx) + c.up * (HeadRY * dy) + c.fwd * (HeadRZ * dz)) * c.u;
            Vector3 n = (c.right * (dx / HeadRX) + c.up * (dy / HeadRY) + c.fwd * (dz / HeadRZ)).normalized;
            pos += n * lift * c.u;
            Vector3 t1 = Vector3.Cross(c.up, n).normalized;
            if (t1.sqrMagnitude < 0.5f) t1 = c.right;
            Vector3 t2 = Vector3.Cross(n, t1).normalized;
            return (pos, n, t1, t2);
        }

        // ---------------------------------------------------------------- hair

        static void Hair(Ctx c, Transform g, string style, Vector3 hc, int hb, Func<string, Material> material)
        {
            void Piece(string piece, Action<MeshBuilder> build) => Part(c, g, "HairPart_" + style + "_" + piece, "hair", material, build);
            void Hanging(string piece, Action<MeshBuilder> build) => Part(c, g, "HairPart_" + style + "_" + piece, "hair", material, build, swing: true);
            int sw = c.swingIdx;
            BoneWeight Hang(float t) => t < 0.12f ? W(hb) : W(hb, sw, Mathf.SmoothStep(0, 1, (t - 0.12f) / 0.5f));
            Vector3 back = -c.fwd, down = -c.up;
            switch (style)
            {
                case "long":
                    Piece("Cap", m => m.HairCap(c, hc, 1.08f, 58f, 112f, 116f, W(hb)));
                    Hanging("Curtain", m => m.Curtain(c, hc, 62f, 298f, -4f, 1.08f, 0.5f, Hang));
                    break;
                case "ponytail":
                    Piece("Cap", m => m.HairCap(c, hc, 1.05f, 62f, 92f, 104f, W(hb)));
                    Piece("Tie", m =>
                    {
                        var (p, n, t1, t2) = OnHead(c, hc, 180f, 22f, 0.035f);
                        m.Ellipsoid(p, t1, t2, n, 0.035f * c.u, 0.035f * c.u, 0.02f * c.u, W(hb), 8, 12);
                    });
                    Hanging("Tail", m =>
                    {
                        var (p0, n0, _, _) = OnHead(c, hc, 180f, 22f, 0.04f);
                        Vector3 p1 = p0 + (back * 0.07f + down * 0.03f) * c.u;
                        Vector3 p2 = p1 + (back * 0.03f + down * 0.13f) * c.u;
                        Vector3 p3 = p2 + (back * 0.0f + down * 0.15f) * c.u;
                        m.Tube(new[]
                        {
                            Ring(p0, 0.035f * c.u, Hang(0f)), Ring(p1, 0.05f * c.u, Hang(0.25f)),
                            Ring(p2, 0.046f * c.u, Hang(0.6f)), Ring(p3, 0.02f * c.u, Hang(1f)),
                        }, c.right, 16, true, true);
                    });
                    break;
                case "pigtails":
                    Piece("Cap", m => m.HairCap(c, hc, 1.05f, 62f, 96f, 104f, W(hb)));
                    foreach (float s in new[] { -1f, 1f })
                    {
                        string n = s < 0 ? "L" : "R";
                        Vector3 outSide = c.right * s;
                        Piece("Tie" + n, m =>
                        {
                            var (p, nn, t1, t2) = OnHead(c, hc, 100f * s, 8f, 0.035f);
                            m.Ellipsoid(p, t1, t2, nn, 0.03f * c.u, 0.03f * c.u, 0.02f * c.u, W(hb), 8, 12);
                        });
                        Hanging("Tail" + n, m =>
                        {
                            var (p0, _, _, _) = OnHead(c, hc, 100f * s, 8f, 0.035f);
                            Vector3 p1 = p0 + (outSide * 0.035f + down * 0.05f) * c.u;
                            Vector3 p2 = p1 + (outSide * 0.01f + down * 0.13f) * c.u;
                            Vector3 p3 = p2 + (down * 0.11f) * c.u;
                            m.Tube(new[]
                            {
                                Ring(p0, 0.034f * c.u, Hang(0f)), Ring(p1, 0.048f * c.u, Hang(0.3f)),
                                Ring(p2, 0.042f * c.u, Hang(0.65f)), Ring(p3, 0.018f * c.u, Hang(1f)),
                            }, c.fwd, 16, true, true);
                        });
                    }
                    break;
                case "crop":
                    Piece("Cap", m => m.HairCap(c, hc, 1.05f, 64f, 86f, 98f, W(hb)));
                    break;
                case "sweep":
                    Piece("Cap", m => m.HairCap(c, hc, 1.06f, 60f, 90f, 102f, W(hb)));
                    Piece("Fringe", m =>
                    {
                        // A flat swoop of bangs across the forehead, higher on one side
                        var (p, n, t1, t2) = OnHead(c, hc, -8f, 36f, 0.028f);
                        Vector3 along = Quaternion.AngleAxis(-18f, n) * t1;
                        m.Ellipsoid(p, along, Vector3.Cross(n, along).normalized, n, 0.15f * c.u, 0.05f * c.u, 0.026f * c.u, W(hb), 12, 24);
                    });
                    break;
                case "curls":
                    Piece("Cap", m => m.HairCap(c, hc, 1.05f, 62f, 92f, 104f, W(hb)));
                    Piece("Curls", m =>
                    {
                        for (int i = 0; i < 14; i++)
                        {
                            float yaw = i * 360f / 14f;
                            float cosY = Mathf.Cos(yaw * Mathf.Deg2Rad);
                            float pitch = 90f - (cosY > 0 ? Mathf.Lerp(78f, 62f, cosY) : Mathf.Lerp(78f, 100f, -cosY)) + 4f;
                            var (p, n, t1, t2) = OnHead(c, hc, yaw, pitch, 0.03f);
                            m.Ellipsoid(p, t1, t2, n, 0.05f * c.u, 0.05f * c.u, 0.04f * c.u, W(hb), 10, 14);
                        }
                        for (int i = 0; i < 6; i++)
                        {
                            var (p, n, t1, t2) = OnHead(c, hc, i * 60f + 30f, 58f, 0.035f);
                            m.Ellipsoid(p, t1, t2, n, 0.055f * c.u, 0.055f * c.u, 0.04f * c.u, W(hb), 10, 14);
                        }
                    });
                    break;
                case "bob":
                    Piece("Cap", m => m.HairCap(c, hc, 1.1f, 58f, 128f, 124f, W(hb)));
                    break;
                case "bun":
                    Piece("Cap", m => m.HairCap(c, hc, 1.05f, 62f, 90f, 100f, W(hb)));
                    Piece("Bun", m =>
                    {
                        var (p, n, t1, t2) = OnHead(c, hc, 180f, 52f, 0.055f);
                        m.Ellipsoid(p, t1, t2, n, 0.075f * c.u, 0.075f * c.u, 0.07f * c.u, W(hb), 14, 20);
                    });
                    break;
            }
        }

        // ---------------------------------------------------------------- mesh building

        class MeshBuilder
        {
            readonly List<Vector3> v = new List<Vector3>(), n = new List<Vector3>();
            readonly List<BoneWeight> w = new List<BoneWeight>();
            readonly List<int> t = new List<int>();

            void Grid(int start, int rows, int cols)
            {
                for (int r = 0; r < rows; r++)
                    for (int s = 0; s < cols; s++)
                    {
                        int i0 = start + r * (cols + 1) + s, i1 = i0 + 1, i2 = i0 + cols + 1, i3 = i2 + 1;
                        t.Add(i0); t.Add(i2); t.Add(i1);
                        t.Add(i1); t.Add(i2); t.Add(i3);
                    }
            }

            /// <summary>Ellipsoid with radii along ax/ay/az, from the +ay pole down to <paramref name="thetaMax"/>.</summary>
            public void Ellipsoid(Vector3 c, Vector3 ax, Vector3 ay, Vector3 az, float rx, float ry, float rz, BoneWeight bw, int lat, int lon, float thetaMax = Mathf.PI)
            {
                int start = v.Count;
                for (int i = 0; i <= lat; i++)
                {
                    float th = thetaMax * i / lat, st = Mathf.Sin(th), ct = Mathf.Cos(th);
                    for (int j = 0; j <= lon; j++)
                    {
                        float ph = Mathf.PI * 2f * j / lon, cp = Mathf.Cos(ph), sp = Mathf.Sin(ph);
                        v.Add(c + ax * (rx * st * cp) + ay * (ry * ct) + az * (rz * st * sp));
                        n.Add((ax * (st * cp / rx) + ay * (ct / ry) + az * (st * sp / rz)).normalized);
                        w.Add(bw);
                    }
                }
                Grid(start, lat, lon);
            }

            /// <summary>Flat elliptical disc (e.g. a shoe sole), offset along its normal.</summary>
            public void Disc(Vector3 c, Vector3 a, Vector3 b, Vector3 normal, float ra, float rb, float offset, BoneWeight bw, int seg)
            {
                int start = v.Count;
                Vector3 center = c - normal * offset;
                v.Add(center); n.Add(normal); w.Add(bw);
                for (int i = 0; i <= seg; i++)
                {
                    float ang = Mathf.PI * 2f * i / seg;
                    v.Add(center + a * (Mathf.Cos(ang) * ra) + b * (Mathf.Sin(ang) * rb)); n.Add(normal); w.Add(bw);
                }
                for (int i = 0; i < seg; i++) { t.Add(start); t.Add(start + 1 + i); t.Add(start + 2 + i); }
            }

            /// <summary>Smooth tube through rings, with optional rounded end caps.</summary>
            public void Tube(RingDef[] rings, Vector3 refSide, int sides, bool capStart, bool capEnd)
            {
                var list = new List<(Vector3 c, float r, BoneWeight bw, float tilt, Vector3 dir)>();
                Vector3 Dir(int i) => (rings[Mathf.Min(i + 1, rings.Length - 1)].center - rings[Mathf.Max(i - 1, 0)].center).normalized;
                const int capRings = 4;
                if (capStart)
                    for (int k = capRings; k >= 1; k--)
                    {
                        float a = k / (float)capRings * Mathf.PI * 0.5f;
                        var r0 = rings[0];
                        list.Add((r0.center - Dir(0) * (r0.radius * Mathf.Sin(a)), r0.radius * Mathf.Cos(a), r0.bw, -Mathf.Sin(a), Dir(0)));
                    }
                for (int i = 0; i < rings.Length; i++) list.Add((rings[i].center, rings[i].radius, rings[i].bw, 0f, Dir(i)));
                if (capEnd)
                    for (int k = 1; k <= capRings; k++)
                    {
                        float a = k / (float)capRings * Mathf.PI * 0.5f;
                        var r1 = rings[rings.Length - 1];
                        list.Add((r1.center + Dir(rings.Length - 1) * (r1.radius * Mathf.Sin(a)), r1.radius * Mathf.Cos(a), r1.bw, Mathf.Sin(a), Dir(rings.Length - 1)));
                    }
                int start = v.Count;
                foreach (var ring in list)
                {
                    Vector3 a = Vector3.Cross(ring.dir, refSide);
                    if (a.sqrMagnitude < 1e-6f) a = Vector3.Cross(ring.dir, Vector3.up);
                    a.Normalize();
                    Vector3 b = Vector3.Cross(ring.dir, a).normalized;
                    for (int s = 0; s <= sides; s++)
                    {
                        float ang = Mathf.PI * 2f * s / sides;
                        Vector3 radial = a * Mathf.Cos(ang) + b * Mathf.Sin(ang);
                        v.Add(ring.c + radial * ring.r);
                        n.Add((radial * Mathf.Sqrt(Mathf.Max(0f, 1f - ring.tilt * ring.tilt)) + ring.dir * ring.tilt).normalized);
                        w.Add(ring.bw);
                    }
                }
                Grid(start, list.Count - 1, sides);
            }

            /// <summary>Surface of revolution around the avatar's vertical axis (the torso), oval in depth.</summary>
            public void Lathe(Ctx c, (float y, float r)[] profile, float y0, float y1, float grow, float depth, Func<float, BoneWeight> weightAt, int sides)
            {
                var ys = new List<float>();
                for (int i = 0; i < profile.Length - 1; i++)
                    for (int k = 0; k < 6; k++) ys.Add(Mathf.Lerp(profile[i].y, profile[i + 1].y, k / 6f));
                ys.Add(profile[profile.Length - 1].y);
                ys.RemoveAll(y => y < y0 - 1e-4f || y > y1 + 1e-4f);
                if (ys.Count < 2) return;
                // Catmull-Rom through the profile points: smooth slope everywhere, so no shading bands
                float R(float y)
                {
                    int last = profile.Length - 1;
                    if (y <= profile[0].y) return profile[0].r;
                    if (y >= profile[last].y) return profile[last].r;
                    int i = 1;
                    while (i < last && y > profile[i].y) i++;
                    float r0 = profile[Mathf.Max(i - 2, 0)].r, r1 = profile[i - 1].r, r2 = profile[i].r, r3 = profile[Mathf.Min(i + 1, last)].r;
                    float u = (y - profile[i - 1].y) / Mathf.Max(1e-4f, profile[i].y - profile[i - 1].y);
                    float u2 = u * u, u3 = u2 * u;
                    return Mathf.Max(0f, 0.5f * (2f * r1 + (-r0 + r2) * u + (2f * r0 - 5f * r1 + 4f * r2 - r3) * u2 + (-r0 + 3f * r1 - 3f * r2 + r3) * u3));
                }
                int start = v.Count;
                foreach (float y in ys)
                {
                    float r = R(y) + (R(y) > 0.001f ? grow : 0f);
                    float slope = (R(y + 0.004f) - R(y - 0.004f)) / 0.008f;
                    for (int s = 0; s <= sides; s++)
                    {
                        float ang = Mathf.PI * 2f * s / sides, ca = Mathf.Cos(ang), sa = Mathf.Sin(ang);
                        v.Add((c.right * (r * ca) + c.fwd * (r * depth * sa) + c.up * y) * c.u + c.fwd * (-0.01f * c.u));
                        n.Add((c.right * ca + c.fwd * (sa / depth) - c.up * slope).normalized);
                        w.Add(weightAt(y));
                    }
                }
                Grid(start, ys.Count - 1, sides);
            }

            /// <summary>
            /// A hair shell over the head, cut lower at the sides/back than at the forehead
            /// (cut angles measured from the top of the head). Double-sided so the edge shows thickness.
            /// </summary>
            public void HairCap(Ctx c, Vector3 hc, float scale, float frontCut, float sideCut, float backCut, BoneWeight bw)
            {
                const int lat = 16, lon = 36;
                int start = v.Count;
                for (int pass = 0; pass < 2; pass++)
                {
                    float sc = pass == 0 ? scale : scale - 0.025f;
                    int s0 = v.Count;
                    for (int i = 0; i <= lat; i++)
                        for (int j = 0; j <= lon; j++)
                        {
                            float ph = Mathf.PI * 2f * j / lon; // 0 = front, toward +right
                            float cf = Mathf.Cos(ph);
                            float cut = (cf >= 0 ? Mathf.Lerp(sideCut, frontCut, cf * cf) : Mathf.Lerp(sideCut, backCut, cf * cf)) * Mathf.Deg2Rad;
                            float th = cut * i / lat, st = Mathf.Sin(th), ct = Mathf.Cos(th);
                            float dx = st * Mathf.Sin(ph), dy = ct, dz = st * cf;
                            v.Add(hc + (c.right * (HeadRX * dx) + c.up * (HeadRY * dy) + c.fwd * (HeadRZ * dz)) * (c.u * sc));
                            Vector3 nn = (c.right * (dx / HeadRX) + c.up * (dy / HeadRY) + c.fwd * (dz / HeadRZ)).normalized;
                            n.Add(pass == 0 ? nn : -nn);
                            w.Add(bw);
                        }
                    Grid(s0, lat, lon);
                }
            }

            public void ScaleAbout(Vector3 pivot, float s)
            {
                for (int i = 0; i < v.Count; i++) v[i] = pivot + (v[i] - pivot) * s;
            }

            /// <summary>
            /// Long hair falling from the head: a curved sheet around the back and sides (yaw range, 0 = face),
            /// starting just below the head's equator and hanging <paramref name="length"/> m, flaring a little
            /// and rounding off at the ends. Double-sided so it reads with thickness.
            /// </summary>
            public void Curtain(Ctx c, Vector3 hc, float yawFrom, float yawTo, float topPitch, float scale, float length, Func<float, BoneWeight> weightAt)
            {
                const int cols = 30, rows = 14;
                for (int pass = 0; pass < 2; pass++)
                {
                    int s0 = v.Count;
                    for (int i = 0; i <= rows; i++)
                    {
                        float t = i / (float)rows;
                        for (int j = 0; j <= cols; j++)
                        {
                            float u = j / (float)cols;
                            float yaw = Mathf.Lerp(yawFrom, yawTo, u) * Mathf.Deg2Rad;
                            // Front edges (by the face) are a little shorter, so it frames the face
                            float edge = Mathf.Min(u, 1f - u);
                            float len = length * Mathf.Lerp(0.72f, 1f, Mathf.SmoothStep(0f, 1f, edge * 4f));
                            float p = topPitch * Mathf.Deg2Rad;
                            float dx = Mathf.Cos(p) * Mathf.Sin(yaw), dy = Mathf.Sin(p), dz = Mathf.Cos(p) * Mathf.Cos(yaw);
                            Vector3 top = hc + (c.right * (HeadRX * dx) + c.up * (HeadRY * dy) + c.fwd * (HeadRZ * dz)) * (c.u * scale);
                            Vector3 h = Vector3.ProjectOnPlane(top - hc, c.up).normalized;
                            float flare = (0.025f * t + 0.012f * Mathf.Sin(t * Mathf.PI)) * c.u;
                            Vector3 pos = top - c.up * (len * t * c.u) + h * flare - h * (pass == 1 ? 0.02f * c.u : 0f);
                            v.Add(pos);
                            n.Add(pass == 0 ? h : -h);
                            w.Add(weightAt(t));
                        }
                    }
                    Grid(s0, rows, cols);
                }
            }

            public Mesh ToMesh(string name, Transform smrT, Transform rt, Transform[] bones)
            {
                var toLocal = smrT.worldToLocalMatrix * rt.localToWorldMatrix;
                var mv = new Vector3[v.Count];
                var mn = new Vector3[v.Count];
                for (int i = 0; i < v.Count; i++) { mv[i] = toLocal.MultiplyPoint3x4(v[i]); mn[i] = toLocal.MultiplyVector(n[i]).normalized; }
                // Wind every triangle to face along its normals, judged where it is drawn (world space)
                var toWorld = rt.localToWorldMatrix;
                var tris = t.ToArray();
                for (int i = 0; i < tris.Length; i += 3)
                {
                    Vector3 a = toWorld.MultiplyPoint3x4(v[tris[i]]), b = toWorld.MultiplyPoint3x4(v[tris[i + 1]]), cc = toWorld.MultiplyPoint3x4(v[tris[i + 2]]);
                    Vector3 nn = toWorld.MultiplyVector(n[tris[i]] + n[tris[i + 1]] + n[tris[i + 2]]);
                    bool flip = Vector3.Dot(Vector3.Cross(b - a, cc - a), nn) < 0f;
                    if (smrT.localToWorldMatrix.determinant < 0f) flip = !flip;
                    if (flip) { int tmp = tris[i + 1]; tris[i + 1] = tris[i + 2]; tris[i + 2] = tmp; }
                }
                var mesh = new Mesh { name = name };
                if (v.Count > 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
                mesh.vertices = mv;
                mesh.normals = mn;
                mesh.boneWeights = w.ToArray();
                mesh.triangles = tris;
                var bp = new Matrix4x4[bones.Length];
                for (int i = 0; i < bp.Length; i++) bp[i] = bones[i].worldToLocalMatrix * smrT.localToWorldMatrix;
                mesh.bindposes = bp;
                mesh.RecalculateBounds();
                return mesh;
            }
        }
    }
}
