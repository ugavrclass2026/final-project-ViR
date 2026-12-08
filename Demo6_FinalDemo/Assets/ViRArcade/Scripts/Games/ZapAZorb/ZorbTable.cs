using TMPro;
using UnityEngine;
using ViR.AirHockey;

namespace ViR.Zorb
{
    /// <summary>
    /// The built saucer table. Table space (same as ZorbSim): x right, y up from the deck, z away from
    /// the player. Locally the player stands at +Z, so local = (x, deck + y, -z).
    /// </summary>
    public class ZorbTableView : MonoBehaviour
    {
        public ZorbSpec spec;
        public float deckY = 0.85f;
        public Transform[] slots = new Transform[7];
        public Transform[,] creatures = new Transform[7, 5];   // [portal, kind] (root: pivot at the bottom)
        public Transform[,] bodies = new Transform[7, 5];      // squashable part
        public GameObject[] bubbleShells = new GameObject[7];
        public Renderer[] portalRings = new Renderer[7];
        public Material portalIdle, portalFlash;
        public Transform mallet;                                // pivot = where your fist holds it (the one in play)
        public Transform spare;                                 // the other mallet, waiting in the other holster
        public Transform[] holsters = new Transform[2];
        public float headOffset = 0.22f;                        // grip → head centre along the handle
        public TextMeshPro scoreText, timeText, comboText, boardText;
        public TextMeshPro[] popups = new TextMeshPro[6];
        public PokeButton startButton, exitButton;
        public ParticleSystem goo, sparkle, boom;

        public Vector3 ToWorld(Vector3 t) => transform.TransformPoint(new Vector3(t.x, deckY + t.y, -t.z));

        public Vector3 ToTable(Vector3 world)
        {
            var l = transform.InverseTransformPoint(world);
            return new Vector3(l.x, l.y - deckY, -l.z);
        }

        public Vector3 HeadPosition => mallet.TransformPoint(new Vector3(0, headOffset, 0));

        /// <summary>Positions one portal's creature: height 0..1, squash 0..1, wiggle time.</summary>
        public void ShowCreature(int portal, CreatureKind kind, float height, float squash, float time, bool bubbleIntact)
        {
            for (int k = 0; k < 5; k++)
            {
                var c = creatures[portal, k];
                bool on = k == (int)kind && height > 0.01f;
                if (c.gameObject.activeSelf != on) c.gameObject.SetActive(on);
                if (!on) continue;
                c.localPosition = new Vector3(0, -0.12f + 0.12f * height, 0);
                float wiggle = squash > 0 ? 0 : Mathf.Sin(time * (kind == CreatureKind.Zip ? 22f : 9f) + portal) * (kind == CreatureKind.Bomb ? 4f : 10f);
                c.localRotation = Quaternion.Euler(0, 0, wiggle);
                bodies[portal, k].localScale = new Vector3(1f + 0.6f * squash, 1f - 0.65f * squash, 1f + 0.6f * squash);
            }
            if (bubbleShells[portal] != null) bubbleShells[portal].SetActive(kind == CreatureKind.Bubble && bubbleIntact && height > 0.01f && squash <= 0f);
        }

        public void HideAll()
        {
            for (int i = 0; i < 7; i++)
                for (int k = 0; k < 5; k++) creatures[i, k].gameObject.SetActive(false);
        }
    }

    public static class ZorbTableBuilder
    {
        public static readonly Color ZorbGreen = new Color(0.4f, 1f, 0.35f);

        public static ZorbTableView Build(VisualKit kit, Transform root, ZorbSpec spec, EnvironmentId env, bool interactive)
        {
            var v = root.gameObject.AddComponent<ZorbTableView>();
            v.spec = spec;
            float H = v.deckY, R = 0.48f;
            Color a = Palette.Mint, b = Palette.Purple;
            var hull = kit.Surface(new Color(0.55f, 0.58f, 0.68f), Color.black, env, 1.2f, Palette.Cyan);
            var dark = kit.Surface(Palette.Deep, Color.black, env, 0.6f, b);

            // Saucer: deck, rounded rim, underside dome, stem, legs, glowing base
            VisualKit.Primitive(PrimitiveType.Cylinder, root, "Deck", new Vector3(0, H - 0.035f, 0), new Vector3(R * 2f, 0.035f, R * 2f), dark);
            kit.Ring(root, "Rim", new Vector3(0, H - 0.01f, 0), R, Palette.Cyan, env, 0.03f).GetComponent<Renderer>().sharedMaterial = hull;
            kit.Ring(root, "RimNeon", new Vector3(0, H + 0.022f, 0), R - 0.01f, a, env, 0.008f);
            VisualKit.Primitive(PrimitiveType.Sphere, root, "Underside", new Vector3(0, H - 0.09f, 0), new Vector3(R * 1.9f, 0.16f, R * 1.9f), hull);
            VisualKit.Primitive(PrimitiveType.Cylinder, root, "Stem", new Vector3(0, (H - 0.12f) * 0.5f, 0), new Vector3(0.16f, (H - 0.12f) * 0.5f, 0.16f), dark);
            for (int i = 0; i < 3; i++)
            {
                float ang = i * 120f * Mathf.Deg2Rad;
                var foot = new Vector3(Mathf.Cos(ang), 0, Mathf.Sin(ang)) * 0.42f;
                var top = new Vector3(Mathf.Cos(ang), 0, Mathf.Sin(ang)) * 0.25f + Vector3.up * (H - 0.12f);
                kit.NeonTube(root, foot + Vector3.up * 0.02f, top, Palette.Mint, env, 0.016f, halo: false);
                VisualKit.Primitive(PrimitiveType.Sphere, root, "Foot", foot + Vector3.up * 0.02f, new Vector3(0.07f, 0.025f, 0.07f), kit.Neon(a, env, 1.2f));
            }
            var glow = VisualKit.Primitive(PrimitiveType.Quad, root, "BaseGlow", new Vector3(0, 0.005f, 0), Vector3.one * 1.6f,
                kit.Additive(a, VisualKit.GlowShape.SoftCircle, env, 0.5f), Quaternion.Euler(90, 0, 0));
            // Rim chaser lights
            var bulbs = new System.Collections.Generic.List<Renderer>();
            for (int i = 0; i < 24; i++)
            {
                float ang = i / 24f * Mathf.PI * 2f;
                var p = new Vector3(Mathf.Cos(ang) * (R + 0.012f), H - 0.03f, Mathf.Sin(ang) * (R + 0.012f));
                bulbs.Add(VisualKit.Primitive(PrimitiveType.Sphere, root, "RimBulb", p, Vector3.one * 0.022f, kit.Neon(i % 2 == 0 ? Palette.Lemon : Palette.Pink, env, 1.5f)).GetComponent<Renderer>());
            }
            var chaser = root.gameObject.AddComponent<Chaser>();
            chaser.bulbs = bulbs.ToArray();
            chaser.on = kit.Neon(Palette.Lemon, env, 1.8f);
            chaser.off = kit.Surface(Palette.Pink * 0.3f, Palette.Pink * 0.15f, env, 0.2f, Palette.Pink);

            // Portals + their creatures
            v.portalIdle = kit.Neon(b, env, 1.1f);
            v.portalFlash = kit.Neon(Palette.Lemon, env, 2.2f);
            var sim = new ZorbSim(spec, 1);
            for (int i = 0; i < 7; i++)
            {
                var tp = sim.portals[i];
                var slot = VisualKit.Group(root, "Portal" + i, new Vector3(tp.x, H, -tp.y));
                v.slots[i] = slot;
                VisualKit.Primitive(PrimitiveType.Cylinder, slot, "Hole", new Vector3(0, 0.002f, 0), new Vector3(spec.portalRadius * 2f, 0.002f, spec.portalRadius * 2f), kit.Surface(Color.black, new Color(0.08f, 0.02f, 0.15f), env, 0f));
                var ring = kit.Ring(slot, "PortalRing", new Vector3(0, 0.006f, 0), spec.portalRadius + 0.006f, b, env, 0.008f);
                ring.AddComponent<Spinner>().degreesPerSecond = new Vector3(0, 40 + i * 7, 0);
                v.portalRings[i] = ring.GetComponent<Renderer>();
                v.portalRings[i].sharedMaterial = v.portalIdle;
                for (int k = 0; k < 5; k++)
                {
                    var c = BuildCreature(kit, slot, (CreatureKind)k, env, out var body, out var shell);
                    v.creatures[i, k] = c;
                    v.bodies[i, k] = body;
                    if (shell != null) v.bubbleShells[i] = shell;
                    c.gameObject.SetActive(false);
                }
            }

            // Holsters on both sides; the plasma mallet starts in the right one
            for (int s = 0; s < 2; s++)
            {
                var hol = VisualKit.Group(root, s == 0 ? "HolsterLeft" : "HolsterRight", new Vector3(s == 0 ? -0.58f : 0.58f, H - 0.05f, 0.12f));
                VisualKit.Primitive(PrimitiveType.Cylinder, hol, "Cup", Vector3.zero, new Vector3(0.07f, 0.05f, 0.07f), hull);
                kit.Ring(hol, "CupGlow", new Vector3(0, 0.05f, 0), 0.036f, Palette.Pink, env, 0.006f);
                kit.NeonTube(root, hol.localPosition + new Vector3(s == 0 ? 0.04f : -0.04f, -0.02f, 0), new Vector3(s == 0 ? -0.44f : 0.44f, H - 0.04f, 0.12f), Palette.Pink, env, 0.012f, halo: false);
                v.holsters[s] = hol;
            }
            v.mallet = BuildMallet(kit, root, env);
            v.mallet.position = v.holsters[1].position + Vector3.up * 0.02f;
            v.mallet.rotation = root.rotation;
            // A mallet in BOTH holsters, so left- and right-handed players each have one on their side
            v.spare = BuildMallet(kit, root, env);
            v.spare.position = v.holsters[0].position + Vector3.up * 0.02f;
            v.spare.rotation = root.rotation;

            if (!interactive) return v;

            // Scoreboard behind the saucer on two posts, facing the player
            var board = VisualKit.Group(root, "Scoreboard", new Vector3(0, 1.62f, -0.62f));
            foreach (float px in new[] { -0.4f, 0.4f })
                VisualKit.Box(root, "BoardPost", new Vector3(px, 0.705f, -0.64f), new Vector3(0.04f, 1.41f, 0.04f), kit.Surface(Palette.Deep, Color.black, env, 0.6f, a));
            VisualKit.Box(board, "Backing", new Vector3(0, 0, -0.01f), new Vector3(0.9f, 0.42f, 0.01f), kit.Surface(Palette.Deep, Color.black, env, 0.6f, a));
            kit.NeonFrame(board, Vector3.zero, 0.9f, 0.42f, a, env, 0.009f);
            ArcadeDecor.MarqueeBulbs(kit, VisualKit.Group(board, "Bulbs", new Vector3(0, 0, 0.005f)), Vector3.zero, 0.98f, 0.5f, Palette.Lemon, env, 0.06f);
            TextMeshPro T(string s, Vector3 p, float h, Color c, float w = 0.8f)
            {
                var t = VisualKit.Text(board, s, p, h, c, w, true, a);
                t.transform.localRotation = Quaternion.Euler(0, 180, 0);
                return t;
            }
            T("ZAP-A-ZORB", new Vector3(0, 0.15f, 0.006f), 0.055f, Palette.White);
            v.scoreText = T("0", new Vector3(-0.18f, -0.01f, 0.006f), 0.11f, Palette.Lemon, 0.4f);
            v.timeText = T("60", new Vector3(0.24f, -0.01f, 0.006f), 0.09f, Palette.Cyan, 0.3f);
            v.comboText = T("", new Vector3(0, -0.14f, 0.006f), 0.045f, Palette.Pink);
            v.boardText = T("", new Vector3(0, 0.42f, 0.006f), 0.04f, Palette.White, 1.2f);

            // Floating "+100" popups
            for (int i = 0; i < v.popups.Length; i++)
            {
                v.popups[i] = VisualKit.Text(root, "", Vector3.zero, 0.04f, Palette.Lemon, 0.4f, true, Palette.Warm);
                v.popups[i].gameObject.AddComponent<Billboard>().yawOnly = true;
                v.popups[i].gameObject.SetActive(false);
            }

            // Start / exit pads on the rim in front of you
            var console = VisualKit.Group(root, "Console", new Vector3(0, H + 0.01f, R + 0.06f), Quaternion.Euler(28, 0, 0));
            VisualKit.Box(console, "Panel", Vector3.zero, new Vector3(interactive ? 0.6f : 0.42f, 0.02f, 0.1f), dark);
            v.startButton = Pad(kit, console, "START", new Vector3(-0.1f, 0.015f, 0), Palette.Mint, env);
            v.exitButton = Pad(kit, console, "EXIT", new Vector3(0.1f, 0.015f, 0), Palette.Warm, env);
            if (interactive)
                HowToPlay.AttachAt(kit, root, console, new Vector3(0.23f, 0.017f, 0), Quaternion.Euler(-90, 0, 0),
                    new Vector3(R + 0.45f, 1.5f, 0.25f), new Vector3(0, 0, R + 0.6f), env, a, "ZAP-A-ZORB", () => new[]
                    {
                        "Grab the mallet, then touch START",
                        "Zorbs pop up out of the portals: swing DOWN on them before they duck away",
                        "Hit them fast, one after another, for a combo multiplier",
                        "Bubbles take two hits; zippy ones are quick; gold ones give bonus time",
                        "Don't hit the bombs! They cost points and break your combo",
                    });

            v.goo = kit.Burst(root, "Goo", ZorbGreen, Palette.Mint);
            var m = v.goo.main;
            m.startSpeed = new ParticleSystem.MinMaxCurve(0.3f, 1.2f);
            m.startLifetime = new ParticleSystem.MinMaxCurve(0.3f, 0.7f);
            m.startSize = new ParticleSystem.MinMaxCurve(0.01f, 0.03f);
            m.gravityModifier = 1f;
            var sh = v.goo.shape;
            sh.shapeType = ParticleSystemShapeType.Hemisphere;
            sh.radius = 0.03f;
            sh.rotation = new Vector3(-90, 0, 0);
            v.sparkle = kit.Burst(root, "Sparkle", Palette.Lemon, Color.white);
            v.boom = kit.Burst(root, "Boom", new Color(1f, 0.3f, 0.1f), Palette.Warm);
            return v;
        }

        static PokeButton Pad(VisualKit kit, Transform parent, string text, Vector3 pos, Color col, EnvironmentId env)
        {
            var go = VisualKit.Primitive(PrimitiveType.Cylinder, parent, "Button_" + text, pos, new Vector3(0.08f, 0.008f, 0.08f), kit.Neon(col, env, 0.9f));
            var b = go.AddComponent<PokeButton>();
            var label = VisualKit.Text(parent, text, pos + new Vector3(0, 0.012f, 0.06f), 0.022f, Palette.White, 0.2f, true, col);
            label.transform.localRotation = Quaternion.Euler(90, 180, 0);
            b.label = label;
            return b;
        }

        /// <summary>Plasma mallet: pivot at the grip; handle along local +Y; head (axis local Z) at the top.</summary>
        public static Transform BuildMallet(VisualKit kit, Transform parent, EnvironmentId env)
        {
            var m = VisualKit.Group(parent, "PlasmaMallet");
            var handle = kit.Surface(new Color(0.15f, 0.12f, 0.25f), Color.black, env, 0.9f, Palette.Pink);
            VisualKit.Primitive(PrimitiveType.Cylinder, m, "Handle", new Vector3(0, 0.06f, 0), new Vector3(0.026f, 0.16f, 0.026f), handle);
            VisualKit.Primitive(PrimitiveType.Cylinder, m, "Grip", new Vector3(0, 0f, 0), new Vector3(0.032f, 0.06f, 0.032f), kit.Neon(Palette.Pink, env, 0.8f));
            var head = VisualKit.Group(m, "Head", new Vector3(0, 0.22f, 0), Quaternion.Euler(90, 0, 0));
            VisualKit.Primitive(PrimitiveType.Cylinder, head, "Barrel", Vector3.zero, new Vector3(0.075f, 0.06f, 0.075f), kit.Glass(Palette.WithAlpha(Palette.Mint, 0.25f), Palette.Mint, env, 1.5f));
            VisualKit.Primitive(PrimitiveType.Cylinder, head, "Core", Vector3.zero, new Vector3(0.04f, 0.055f, 0.04f), kit.Neon(Palette.Mint, env, 1.6f));
            foreach (float y in new[] { -0.062f, 0.062f })
                VisualKit.Primitive(PrimitiveType.Cylinder, head, "Cap", new Vector3(0, y, 0), new Vector3(0.08f, 0.006f, 0.08f), kit.Neon(Palette.Pink, env, 1.3f));
            kit.Halo(head, Vector3.zero, 0.2f, Palette.Mint, env, 0.5f);
            return m;
        }

        /// <summary>One creature, facing the player (+Z). Pivot at its bottom; `body` is the part that squashes.</summary>
        public static Transform BuildCreature(VisualKit kit, Transform parent, CreatureKind kind, EnvironmentId env, out Transform body, out GameObject shell, Color? tint = null)
        {
            shell = null;
            var root = VisualKit.Group(parent, kind.ToString());
            body = VisualKit.Group(root, "Body");
            var white = kit.Neon(Color.white, env, 1f);
            var pupil = kit.Surface(Color.black, Color.black, env, 0f);
            Color col; float r;
            switch (kind)
            {
                case CreatureKind.Zip: col = Palette.Cyan; r = 0.042f; break;
                case CreatureKind.Bubble: col = Palette.Pink; r = 0.048f; break;
                case CreatureKind.Golden: col = Palette.Lemon; r = 0.05f; break;
                case CreatureKind.Bomb: col = new Color(0.9f, 0.12f, 0.1f); r = 0.048f; break;
                default: col = ZorbTableBuilder.ZorbGreen; r = 0.05f; break;
            }
            if (tint.HasValue) col = tint.Value;
            var skin = kind == CreatureKind.Bomb ? kit.Surface(col * 0.6f, col * 0.25f, env, 1.2f, Palette.Warm) : kit.Surface(col * 0.75f, col * 0.35f, env, 1.3f, Color.white);
            VisualKit.Primitive(PrimitiveType.Sphere, body, "Blob", new Vector3(0, r, 0), new Vector3(r * 2.1f, r * 2.3f, r * 2f), skin);

            if (kind == CreatureKind.Bomb)
            {
                for (int i = 0; i < 6; i++)
                {
                    var dir = Quaternion.Euler(i % 2 == 0 ? 30 : -20, i * 60f, 0) * Vector3.forward;
                    VisualKit.Primitive(PrimitiveType.Cylinder, body, "Spike", new Vector3(0, r, 0) + dir * r * 1.1f, new Vector3(0.012f, 0.018f, 0.012f), kit.Surface(new Color(0.3f, 0.3f, 0.35f), Color.black, env, 1f, Color.white), Quaternion.FromToRotation(Vector3.up, dir));
                }
                var fuse = VisualKit.Primitive(PrimitiveType.Sphere, body, "Fuse", new Vector3(0, r * 2.35f, 0), Vector3.one * 0.022f, kit.Neon(Palette.Warm, env, 2f));
                body.gameObject.AddComponent<Blinker>().target = fuse;
                fuse.transform.SetParent(body, true);
                // Angry slit eyes
                foreach (float x in new[] { -0.018f, 0.018f })
                    VisualKit.Box(body, "AngryEye", new Vector3(x, r * 1.25f, r * 0.95f), new Vector3(0.018f, 0.006f, 0.004f), kit.Neon(Palette.Lemon, env, 1.8f), Quaternion.Euler(0, 0, x < 0 ? -20 : 20));
                return root;
            }

            // Big googly eyes
            float eyeR = kind == CreatureKind.Zip ? 0.014f : 0.017f;
            foreach (float x in new[] { -0.019f, 0.019f })
            {
                var eye = new Vector3(x, r * 1.35f, r * 0.85f);
                VisualKit.Primitive(PrimitiveType.Sphere, body, "Eye", eye, Vector3.one * eyeR * 2f, white);
                VisualKit.Primitive(PrimitiveType.Sphere, body, "Pupil", eye + new Vector3(0, -0.002f, eyeR * 0.7f), Vector3.one * eyeR * 1.0f, pupil);
            }
            // Smile
            VisualKit.Box(body, "Smile", new Vector3(0, r * 0.95f, r * 0.98f), new Vector3(0.022f, 0.005f, 0.004f), pupil);

            switch (kind)
            {
                case CreatureKind.Zorb:
                    VisualKit.Primitive(PrimitiveType.Cylinder, body, "Antenna", new Vector3(0, r * 2.4f, 0), new Vector3(0.005f, 0.018f, 0.005f), skin);
                    VisualKit.Primitive(PrimitiveType.Sphere, body, "AntennaBall", new Vector3(0, r * 2.4f + 0.02f, 0), Vector3.one * 0.016f, kit.Neon(Palette.Lemon, env, 1.6f));
                    break;
                case CreatureKind.Zip:
                    // A headband just above the eyes (not through them)
                    kit.Ring(body, "Goggles", new Vector3(0, r * 1.35f + eyeR + 0.007f, 0), r * 0.9f, Palette.Purple, env, 0.006f);
                    foreach (float x in new[] { -0.022f, 0.022f })
                        VisualKit.Primitive(PrimitiveType.Sphere, body, "Streak", new Vector3(x * 2.6f, r, -r * 0.8f), new Vector3(0.006f, 0.006f, 0.05f), kit.Neon(Palette.Cyan, env, 1.4f));
                    break;
                case CreatureKind.Bubble:
                    shell = VisualKit.Primitive(PrimitiveType.Sphere, root, "Shell", new Vector3(0, r * 1.1f, 0), Vector3.one * r * 3.2f, kit.Glass(Palette.WithAlpha(Palette.Pink, 0.12f), Palette.Pink, env, 1.6f));
                    break;
                case CreatureKind.Golden:
                    for (int i = 0; i < 3; i++)
                        VisualKit.Primitive(PrimitiveType.Sphere, body, "Crown", new Vector3((i - 1) * 0.018f, r * 2.25f + (i == 1 ? 0.01f : 0f), 0), Vector3.one * 0.014f, kit.Neon(Palette.Warm, env, 1.8f));
                    kit.Halo(body, new Vector3(0, r, 0), 0.22f, Palette.Lemon, env, 0.7f);
                    break;
            }
            return root;
        }
    }

    /// <summary>Arcade attract mode: creatures pop up and duck down on the display saucer.</summary>
    public class ZorbAttract : MonoBehaviour
    {
        public ZorbTableView view;
        ZorbSim sim;

        void Start()
        {
            sim = new ZorbSim(new ZorbSpec { roundSeconds = 100000f }, 99);
            sim.StartRound();
        }

        void Update()
        {
            if (sim == null || view == null) return;
            sim.Step(Time.deltaTime * 0.8f);
            for (int i = 0; i < 7; i++)
            {
                var c = sim.creatures[i];
                view.ShowCreature(i, c.kind, sim.Height(i), 0f, Time.time, true);
            }
        }
    }

    /// <summary>The crash site: a glowing crater, a smoking wrecked saucer, Zorb balloons, stars.</summary>
    public static class ZorbArena
    {
        public static ZorbTableView Build(VisualKit kit, Transform root, ZorbSpec spec, out ZorbTableView rival)
        {
            const EnvironmentId E = EnvironmentId.ZapAZorb;
            Color g = ZorbTableBuilder.ZorbGreen, p = Palette.Purple;

            VisualKit.Primitive(PrimitiveType.Plane, root, "CraterFloor", new Vector3(0, 0.003f, -0.3f), Vector3.one * 0.7f,
                kit.Grid(g, p, Palette.WithAlpha(new Color(0.03f, 0.06f, 0.04f), 0.45f), 3.4f, 0.4f, E));
            for (int i = 0; i < 4; i++)
            {
                var ring = kit.Ring(root, "Crater", new Vector3(0, 0.012f + i * 0.002f, -0.3f), 0.8f + i * 0.45f, i % 2 == 0 ? g : p, E, 0.012f);
                var pulse = ring.AddComponent<Pulse>();
                pulse.speed = 2f + i;
                pulse.amount = 0.02f;
            }

            // Wrecked saucer, nose-down in the floor behind the table, smoking and blinking
            var wreck = VisualKit.Group(root, "Wreck", new Vector3(-1.7f, 0.35f, -2.3f), Quaternion.Euler(18, 30, -24));
            var hull = kit.Surface(new Color(0.5f, 0.52f, 0.6f), Color.black, E, 1.2f, g);
            VisualKit.Primitive(PrimitiveType.Sphere, wreck, "Hull", Vector3.zero, new Vector3(1.6f, 0.32f, 1.6f), hull);
            VisualKit.Primitive(PrimitiveType.Sphere, wreck, "Dome", new Vector3(0, 0.14f, 0), new Vector3(0.6f, 0.4f, 0.6f), kit.Glass(Palette.WithAlpha(g, 0.2f), g, E, 1.4f));
            kit.Ring(wreck, "HullRim", Vector3.zero, 0.8f, Palette.Cyan, E, 0.02f);
            var lights = new System.Collections.Generic.List<Renderer>();
            for (int i = 0; i < 16; i++)
            {
                float ang = i / 16f * Mathf.PI * 2f;
                lights.Add(VisualKit.Primitive(PrimitiveType.Sphere, wreck, "HullLight", new Vector3(Mathf.Cos(ang) * 0.78f, -0.02f, Mathf.Sin(ang) * 0.78f), Vector3.one * 0.05f, kit.Neon(Palette.Lemon, E, 1.6f)).GetComponent<Renderer>());
            }
            var chase = wreck.gameObject.AddComponent<Chaser>();
            chase.bulbs = lights.ToArray();
            chase.on = kit.Neon(Palette.Lemon, E, 1.8f);
            chase.off = kit.Surface(Palette.Warm * 0.2f, Color.black, E, 0.2f, Palette.Warm);
            chase.interval = 0.25f;
            var smoke = kit.Sparkles(root, new Vector3(-1.55f, 1.0f, -2.2f), new Vector3(0.6f, 1.2f, 0.6f), new Color(0.6f, 0.65f, 0.7f), g, E, 40);
            var sm = smoke.main;
            sm.startSize = new ParticleSystem.MinMaxCurve(0.08f, 0.2f);
            sm.startSpeed = new ParticleSystem.MinMaxCurve(0.1f, 0.25f);

            // Zorb balloons drifting around
            var rng = new System.Random(5);
            for (int i = 0; i < 8; i++)
            {
                float ang = (i / 8f) * Mathf.PI * 2f + 0.4f;
                var pos = new Vector3(Mathf.Cos(ang) * 1.6f, 1.7f + (float)rng.NextDouble() * 0.6f, Mathf.Sin(ang) * 1.4f - 0.4f);
                var balloon = VisualKit.Group(root, "ZorbBalloon", pos, Quaternion.LookRotation(new Vector3(-pos.x, 0, -pos.z + 1f)));
                // golden, green, zippy blue and purple Zorbs
                var kind = i % 4 == 0 ? CreatureKind.Golden : i % 4 == 2 ? CreatureKind.Zip : CreatureKind.Zorb;
                ZorbTableBuilder.BuildCreature(kit, balloon, kind, E, out var body, out _, i % 4 == 3 ? Palette.Purple : (Color?)null);
                balloon.localScale = Vector3.one * 3.5f;
                balloon.gameObject.AddComponent<Bobber>().amplitude = 0.08f;
                kit.NeonTube(root, pos + Vector3.down * 0.02f, pos + Vector3.down * 0.9f, Palette.White, E, 0.003f, halo: false);
            }

            // Searchlights sweeping up and away (never across the table)
            foreach (float x in new[] { -1.6f, 1.6f })
            {
                var head = VisualKit.Group(root, "Searchlight", new Vector3(x, 0.05f, -1.2f));
                kit.Beam(head, Vector3.zero, new Vector3(x * 0.25f, 1f, -0.4f), 3.2f, 0.5f, x < 0 ? g : p, E);
                var sw = head.gameObject.AddComponent<Sweeper>();
                sw.angle = 14f;
                sw.speed = 0.5f;
                sw.phase = x;
            }

            kit.Sparkles(root, new Vector3(0, 2.2f, -0.5f), new Vector3(6f, 1.6f, 5f), Color.white, Palette.Cyan, E, 120);

            var table = VisualKit.Group(root, "Saucer");
            var mine = ZorbTableBuilder.Build(kit, table, spec, E, interactive: true);
            // Versus: a second saucer 1.5 m to the host's right for the friend (hidden when solo)
            var rivalRoot = VisualKit.Group(root, "RivalSaucer", new Vector3(-1.5f, 0, 0));
            rival = ZorbTableBuilder.Build(kit, rivalRoot, spec, E, interactive: true);
            rivalRoot.gameObject.SetActive(false);
            return mine;
        }
    }
}
