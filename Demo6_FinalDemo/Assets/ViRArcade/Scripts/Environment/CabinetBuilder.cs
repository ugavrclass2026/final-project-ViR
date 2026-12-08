using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace ViR
{
    /// <summary>References to the parts of a built cabinet that interaction code animates.</summary>
    public class CabinetParts
    {
        public Transform root;
        public Transform focusPoint;          // where the player's gaze is tested against
        public Transform interactionPoint;    // where the player should stand (floor)
        public Transform controllerAnchor;    // where the physical controller will sit (pad / joystick)
        public Material screenMaterial;
        public TextMeshPro nameLabel;
        public TextMeshPro taglineLabel;
        public Transform labelGroup;
        public GameObject standRing;          // floor ring showing where to stand
        public GameObject focusBeam;          // spotlight shown while focused
        public GameObject focusHalo;          // soft glow behind the cabinet while focused
        public List<Transform> idleMovers = new List<Transform>();
        public Vector3 promptPosition = new Vector3(0, 1.0f, 0.55f);
    }

    /// <summary>Builds the two arcade cabinets out of primitives + ViR materials.</summary>
    public static class CabinetBuilder
    {
        const EnvironmentId Env = EnvironmentId.Arcade;

        /// <summary>Builds under `root`. Local +Z is the cabinet's front (faces the player).</summary>
        public static CabinetParts Build(VisualKit kit, Transform root, MachineConfig cfg)
        {
            var parts = new CabinetParts { root = root };
            var anchors = (stand: new Vector3(0, 0, 0.75f), focus: new Vector3(0, 1.35f, 0), label: new Vector3(0, 2.6f, 0.1f), halo: new Vector3(0, 1.3f, -0.7f));
            if (cfg.style == CabinetStyle.Dance) BuildDance(kit, root, cfg, parts);
            else if (cfg.style == CabinetStyle.Claw) BuildClaw(kit, root, cfg, parts);
            else if (ViR.Mini.MiniGame.IsMini(cfg.style))
            {
                ViR.Mini.MiniGame.Create(kit, root, cfg, parts);
                anchors = (new Vector3(0, 0, 0.75f), new Vector3(0, 1.1f, 0f), new Vector3(0, 3.0f, 0f), new Vector3(0, 1.3f, -0.9f));
                parts.promptPosition = new Vector3(0, 1.2f, 0.5f);
            }
            else if (cfg.style == CabinetStyle.ZapAZorb)
            {
                // ZAP-A-ZORB: the display saucer with Zorbs popping up on their own.
                var spec = new ViR.Zorb.ZorbSpec();
                var tableRoot = VisualKit.Group(root, "Saucer");
                var view = ViR.Zorb.ZorbTableBuilder.Build(kit, tableRoot, spec, Env, interactive: false);
                tableRoot.gameObject.AddComponent<ViR.Zorb.ZorbAttract>().view = view;
                anchors = (new Vector3(0, 0, 0.85f), new Vector3(0, 1.0f, 0f), new Vector3(0, 1.75f, 0f), new Vector3(0, 0.9f, -0.7f));
                parts.promptPosition = new Vector3(0, 1.2f, 0.6f);
                parts.controllerAnchor = tableRoot;
            }
            else
            {
                // Air hockey: a display table (attract mode). You stand at side A's end (+Z).
                var spec = new ViR.AirHockey.TableSpec();
                var tableRoot = VisualKit.Group(root, "Table");
                var view = ViR.AirHockey.AirHockeyTableBuilder.Build(kit, tableRoot, spec, Env, interactive: false);
                tableRoot.gameObject.AddComponent<ViR.AirHockey.AirHockeyAttract>().view = view;
                float endZ = spec.HalfLength + 0.45f;
                anchors = (new Vector3(0, 0, endZ), new Vector3(0, 0.95f, 0.3f), new Vector3(0, 1.9f, 0f), new Vector3(0, 0.9f, -spec.HalfLength - 0.5f)); // glow behind the far end, not over the table
                parts.promptPosition = new Vector3(0, 1.15f, spec.HalfLength + 0.15f);
                parts.controllerAnchor = tableRoot;
            }
            BuildCommon(kit, root, cfg, parts, anchors.stand, anchors.focus, anchors.label, anchors.halo);
            return parts;
        }

        static readonly Quaternion FaceFront = Quaternion.Euler(0, 180, 0); // quads & text face -Z by default

        // ---------------------------------------------------------------- shared

        static void BuildCommon(VisualKit kit, Transform root, MachineConfig cfg, CabinetParts p, Vector3 stand, Vector3 focus, Vector3 label, Vector3 halo)
        {
            Color a = cfg.primaryColor, b = cfg.secondaryColor;

            // Floating name + tagline
            p.labelGroup = VisualKit.Group(root, "Label", label);
            p.labelGroup.gameObject.AddComponent<Billboard>().yawOnly = true;
            p.nameLabel = VisualKit.Text(p.labelGroup, cfg.displayName, Vector3.zero, 0.16f, Palette.White, 2.2f, true, a);
            p.taglineLabel = VisualKit.Text(p.labelGroup, cfg.tagline, new Vector3(0, -0.17f, 0), 0.06f, b, 1.6f, false);

            // Where to stand
            p.interactionPoint = VisualKit.Group(root, "InteractionPoint", stand);
            p.standRing = kit.Ring(p.interactionPoint, "StandRing", new Vector3(0, 0.01f, 0), 0.45f, b, Env, 0.012f);
            p.standRing.AddComponent<Pulse>().amount = 0.04f;

            p.focusPoint = VisualKit.Group(root, "FocusPoint", focus);

            // Focus feedback (hidden until focused)
            p.focusBeam = kit.Beam(root, new Vector3(0, 3.1f, focus.z + 0.4f), Vector3.down, 3.1f, 0.9f, a, Env);
            p.focusHalo = kit.Halo(root, halo, 3.2f, a, Env, 0.5f);
            p.focusBeam.SetActive(false);
            p.focusHalo.SetActive(false);
        }

        // ---------------------------------------------------------------- dance

        static void BuildDance(VisualKit kit, Transform root, MachineConfig cfg, CabinetParts p)
        {
            Color a = cfg.primaryColor, b = cfg.secondaryColor;
            var body = kit.Surface(Palette.Plum, Color.black, Env, 0.8f, a);
            var dark = kit.Surface(Palette.Deep, Color.black, Env, 0.5f, b);

            // Main cabinet
            VisualKit.Box(root, "Body", new Vector3(0, 0.95f, -0.3f), new Vector3(0.9f, 1.9f, 0.6f), body);
            VisualKit.Box(root, "Bezel", new Vector3(0, 1.38f, -0.02f), new Vector3(0.82f, 0.68f, 0.06f), dark);

            // Screen
            var screen = VisualKit.Primitive(PrimitiveType.Quad, root, "Screen", new Vector3(0, 1.38f, 0.015f),
                new Vector3(0.72f, 0.56f, 1), null, FaceFront);
            p.screenMaterial = kit.Screen(CabinetStyle.Dance, a, b, Env);
            screen.GetComponent<MeshRenderer>().sharedMaterial = p.screenMaterial;
            kit.NeonFrame(root, new Vector3(0, 1.38f, 0.03f), 0.78f, 0.62f, b, Env, 0.014f);

            // Marquee
            VisualKit.Box(root, "Marquee", new Vector3(0, 2.05f, -0.2f), new Vector3(1.0f, 0.32f, 0.4f), dark);
            VisualKit.Box(root, "MarqueeFace", new Vector3(0, 2.05f, 0.005f), new Vector3(0.92f, 0.24f, 0.01f), kit.Neon(a, Env, 0.9f));
            var mq = VisualKit.Text(root, "DANCE!", new Vector3(0, 2.05f, 0.02f), 0.13f, Palette.White, 0.9f, true, b);
            mq.transform.localRotation = FaceFront;
            ArcadeDecor.MarqueeBulbs(kit, VisualKit.Group(root, "MarqueeBulbs", new Vector3(0, 2.05f, 0.03f), FaceFront), Vector3.zero, 0.98f, 0.3f, Palette.Lemon, Env, 0.065f);
            ArcadeDecor.CoinDoor(kit, root, new Vector3(0, 0.25f, 0.006f), Env);

            // Side neon strips
            foreach (float x in new[] { -0.46f, 0.46f })
            {
                kit.NeonTube(root, new Vector3(x, 0.05f, 0.01f), new Vector3(x, 1.88f, 0.01f), x < 0 ? a : b, Env, 0.02f);
                // Speaker
                var spk = VisualKit.Primitive(PrimitiveType.Cylinder, root, "Speaker", new Vector3(x * 0.55f, 0.55f, 0.005f),
                    new Vector3(0.26f, 0.01f, 0.26f), dark, Quaternion.Euler(90, 0, 0));
                var ring = kit.Ring(root, "SpeakerRing", new Vector3(x * 0.55f, 0.55f, 0.02f), 0.13f, x < 0 ? a : b, Env, 0.01f);
                ring.transform.localRotation = Quaternion.Euler(90, 0, 0);
                ring.AddComponent<Pulse>().speed = 12.566f; // 120 BPM thump
            }

            // Dance pad in front (where the balance board will sit)
            var pad = VisualKit.Group(root, "DancePad", new Vector3(0, 0, 0.8f));
            p.controllerAnchor = pad;
            VisualKit.Box(pad, "Platform", new Vector3(0, 0.03f, 0), new Vector3(1.2f, 0.06f, 1.2f), dark);
            // Neon border on the floor (NeonFrame is vertical, so the floor frame is built tube by tube)
            float h = 0.6f, y = 0.065f;
            kit.NeonTube(pad, new Vector3(-h, y, -h), new Vector3(h, y, -h), a, Env, 0.015f);
            kit.NeonTube(pad, new Vector3(h, y, -h), new Vector3(h, y, h), a, Env, 0.015f);
            kit.NeonTube(pad, new Vector3(h, y, h), new Vector3(-h, y, h), a, Env, 0.015f);
            kit.NeonTube(pad, new Vector3(-h, y, h), new Vector3(-h, y, -h), a, Env, 0.015f);

            // Arrow panels. Player stands on the pad facing the cabinet (-Z), so their left is +X.
            var arrows = new (string name, Vector3 pos, float yaw, Color col)[]
            {
                ("Left", new Vector3(0.38f, 0, 0), 90f, a),
                ("Right", new Vector3(-0.38f, 0, 0), -90f, a),
                ("Up", new Vector3(0, 0, -0.38f), 180f, b),
                ("Down", new Vector3(0, 0, 0.38f), 0f, b),
            };
            foreach (var ar in arrows)
            {
                VisualKit.Box(pad, ar.name + "Panel", ar.pos + new Vector3(0, 0.062f, 0), new Vector3(0.34f, 0.01f, 0.34f), body);
                VisualKit.MeshObject(pad, ar.name + "Arrow", MeshFactory.Arrow(), kit.Neon(ar.col, Env, 1.1f),
                    ar.pos + new Vector3(0, 0.07f, 0), Quaternion.Euler(0, ar.yaw, 0), Vector3.one * 0.26f);
            }
        }

        // ---------------------------------------------------------------- claw

        static void BuildClaw(VisualKit kit, Transform root, MachineConfig cfg, CabinetParts p)
        {
            Color a = cfg.primaryColor, b = cfg.secondaryColor;
            var body = kit.Surface(new Color(0.12f, 0.1f, 0.3f), Color.black, Env, 0.8f, b);
            var dark = kit.Surface(Palette.Deep, Color.black, Env, 0.5f, a);
            var chrome = kit.Surface(new Color(0.75f, 0.75f, 0.85f), Color.black, Env, 1.2f, Color.white);

            const float zc = -0.45f; // cabinet centre depth
            VisualKit.Box(root, "Base", new Vector3(0, 0.45f, zc), new Vector3(1.0f, 0.9f, 0.9f), body);
            VisualKit.Box(root, "Top", new Vector3(0, 2.07f, zc), new Vector3(1.04f, 0.28f, 0.94f), body);

            // Glass enclosure
            VisualKit.Box(root, "Glass", new Vector3(0, 1.41f, zc), new Vector3(0.96f, 1.02f, 0.86f),
                kit.Glass(Palette.WithAlpha(b, 0.06f), b, Env, 0.8f));
            float gx = 0.49f, gz = 0.44f;
            foreach (var c in new[] { new Vector2(-gx, -gz), new Vector2(gx, -gz), new Vector2(-gx, gz), new Vector2(gx, gz) })
                kit.NeonTube(root, new Vector3(c.x, 0.9f, zc + c.y), new Vector3(c.x, 1.93f, zc + c.y), c.y > 0 ? a : b, Env, 0.016f);

            // Marquee
            VisualKit.Box(root, "MarqueeFace", new Vector3(0, 2.07f, zc + 0.475f), new Vector3(0.94f, 0.2f, 0.01f), kit.Neon(a, Env, 0.9f));
            var mq = VisualKit.Text(root, "CLAW", new Vector3(0, 2.07f, zc + 0.49f), 0.12f, Palette.White, 0.9f, true, b);
            mq.transform.localRotation = FaceFront;

            // Attract screen on the base
            var screen = VisualKit.Primitive(PrimitiveType.Quad, root, "Screen", new Vector3(0, 0.52f, 0.006f),
                new Vector3(0.6f, 0.34f, 1), null, FaceFront);
            p.screenMaterial = kit.Screen(CabinetStyle.Claw, a, b, Env);
            screen.GetComponent<MeshRenderer>().sharedMaterial = p.screenMaterial;
            kit.NeonFrame(root, new Vector3(0, 0.52f, 0.02f), 0.64f, 0.38f, b, Env, 0.012f);

            // Prize pile
            var prizes = VisualKit.Group(root, "Prizes", new Vector3(0, 0.9f, zc));
            var rng = new System.Random(42);
            for (int i = 0; i < 18; i++)
            {
                float px = (float)(rng.NextDouble() * 0.7 - 0.35);
                float pz = (float)(rng.NextDouble() * 0.6 - 0.25);
                if (px < -0.2f && pz > 0.1f) continue; // keep the chute corner clear
                // Accessory capsules heaped in a pile (the prizes are things you can wear)
                int k = i % ViR.Claw.ClawGame.CapsuleColors.Length;
                var cap = ViR.Claw.ClawGame.CapsuleVisual(kit, prizes, "Capsule", ViR.Claw.ClawGame.CapsuleColors[k], Env, 0.05f);
                cap.localPosition = new Vector3(px, 0.05f + (float)rng.NextDouble() * 0.07f, pz);
                cap.localRotation = Quaternion.Euler((float)rng.NextDouble() * 40f - 20f, (float)rng.NextDouble() * 360f, 0f);
            }

            // Marquee chaser bulbs + coin door with a blinking INSERT COIN
            ArcadeDecor.MarqueeBulbs(kit, VisualKit.Group(root, "MarqueeBulbs", new Vector3(0, 2.07f, zc + 0.49f), FaceFront), Vector3.zero, 0.98f, 0.26f, Palette.Lemon, Env, 0.065f);
            ArcadeDecor.CoinDoor(kit, root, new Vector3(0.3f, 0.25f, 0.006f), Env);
            var insert = VisualKit.Text(root, "INSERT COIN", new Vector3(0, 0.78f, 0.01f), 0.04f, Palette.Lemon, 0.5f, true, Palette.Warm);
            insert.transform.localRotation = FaceFront;
            var blink = VisualKit.Group(root, "InsertCoinBlink");
            insert.transform.SetParent(blink, true);
            root.gameObject.AddComponent<Blinker>().target = insert.gameObject;

            // Prize chute (front-left)
            VisualKit.Box(root, "Chute", new Vector3(-0.32f, 0.95f, zc + 0.3f), new Vector3(0.26f, 0.12f, 0.24f),
                kit.Glass(Palette.WithAlpha(a, 0.2f), a, Env, 1.2f));
            VisualKit.Box(root, "PrizeDoor", new Vector3(-0.3f, 0.25f, 0.006f), new Vector3(0.24f, 0.18f, 0.01f), kit.Neon(a, Env, 0.6f));

            // Gantry + claw
            var rails = kit.Surface(new Color(0.3f, 0.3f, 0.4f), Color.black, Env, 0.6f, b);
            VisualKit.Box(root, "RailL", new Vector3(-0.44f, 1.86f, zc), new Vector3(0.02f, 0.02f, 0.82f), rails);
            VisualKit.Box(root, "RailR", new Vector3(0.44f, 1.86f, zc), new Vector3(0.02f, 0.02f, 0.82f), rails);
            var claw = VisualKit.Group(root, "Claw", new Vector3(0, 1.86f, zc));
            VisualKit.Box(claw, "Bridge", Vector3.zero, new Vector3(0.88f, 0.025f, 0.03f), rails);
            BuildClawHead(kit, claw, chrome, a, 1f);
            var mover = claw.gameObject.AddComponent<ClawIdleMover>();
            mover.range = new Vector2(0.32f, 0.28f);
            p.idleMovers.Add(claw);

            // Control panel with joystick + button (where the flight stick will sit)
            var panel = VisualKit.Group(root, "ControlPanel", new Vector3(0, 0.92f, 0.12f), Quaternion.Euler(-15, 0, 0));
            VisualKit.Box(panel, "Deck", Vector3.zero, new Vector3(1.0f, 0.06f, 0.3f), dark);
            kit.NeonTube(panel, new Vector3(-0.5f, 0.035f, 0.15f), new Vector3(0.5f, 0.035f, 0.15f), b, Env, 0.012f);
            var stick = VisualKit.Group(panel, "Joystick", new Vector3(0.1f, 0.03f, 0));
            VisualKit.Primitive(PrimitiveType.Cylinder, stick, "Shaft", new Vector3(0, 0.08f, 0), new Vector3(0.025f, 0.08f, 0.025f), chrome);
            VisualKit.Primitive(PrimitiveType.Sphere, stick, "Ball", new Vector3(0, 0.17f, 0), Vector3.one * 0.07f, kit.Surface(Palette.Pink, Palette.Pink * 0.4f, Env, 1f, Color.white));
            stick.gameObject.AddComponent<Sweeper>().angle = 12f;
            VisualKit.Primitive(PrimitiveType.Cylinder, panel, "Button", new Vector3(-0.15f, 0.04f, 0), new Vector3(0.08f, 0.015f, 0.08f), kit.Neon(Palette.Lemon, Env, 1f));
            p.controllerAnchor = stick;
        }

        /// <summary>A claw head: hub, cable, three prongs. Reused (scaled) for the giant claw in the prize room.</summary>
        public static Transform BuildClawHead(VisualKit kit, Transform parent, Material chrome, Color accent, float scale)
        {
            var head = VisualKit.Group(parent, "ClawHead");
            head.localScale = Vector3.one * scale;
            VisualKit.Primitive(PrimitiveType.Cylinder, head, "Cable", new Vector3(0, -0.1f, 0), new Vector3(0.008f, 0.1f, 0.008f), chrome);
            VisualKit.Primitive(PrimitiveType.Cylinder, head, "Hub", new Vector3(0, -0.22f, 0), new Vector3(0.07f, 0.025f, 0.07f), chrome);
            VisualKit.Primitive(PrimitiveType.Sphere, head, "Light", new Vector3(0, -0.2f, 0), Vector3.one * 0.03f, kit.Neon(accent, EnvironmentId.Arcade, 1.3f));
            for (int i = 0; i < 3; i++)
            {
                var prongRoot = VisualKit.Group(head, "Prong", new Vector3(0, -0.24f, 0), Quaternion.Euler(0, i * 120f, 0));
                var upper = VisualKit.Group(prongRoot, "Upper", new Vector3(0.03f, 0, 0), Quaternion.Euler(0, 0, 30));
                VisualKit.Box(upper, "Seg", new Vector3(0, -0.04f, 0), new Vector3(0.012f, 0.08f, 0.012f), chrome);
                var lower = VisualKit.Group(upper, "Lower", new Vector3(0, -0.08f, 0), Quaternion.Euler(0, 0, -50));
                VisualKit.Box(lower, "Seg", new Vector3(0, -0.035f, 0), new Vector3(0.012f, 0.07f, 0.012f), chrome);
            }
            return head;
        }
    }

    /// <summary>Attract-mode claw wander inside the cabinet.</summary>
    public class ClawIdleMover : MonoBehaviour
    {
        public Vector2 range = new Vector2(0.3f, 0.3f);
        public float speed = 0.35f;
        Vector3 basePos;
        void Start() => basePos = transform.localPosition;
        void Update()
        {
            float t = Time.time * speed;
            transform.localPosition = basePos + new Vector3(Mathf.Sin(t * 1.3f) * range.x, 0, Mathf.Sin(t * 0.9f + 1f) * range.y);
        }
    }
}
