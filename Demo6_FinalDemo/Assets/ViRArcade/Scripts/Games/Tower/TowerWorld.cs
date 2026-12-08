using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using ViR.Mini;

namespace ViR.Tower
{
    /// <summary>
    /// TOWER TUMBLE in first person: the same tower as the booth's model (<see cref="TowerSim"/>), built life
    /// size around the players while a round runs. The arcade fades away and you're standing on it.
    ///
    ///  • CLIMBER: you're at the bottom. March on the Wii board to walk the way you're facing (or push the
    ///    stick). At a ladder, GRAB A RAIL with grip and keep stepping on the board to climb (or pull yourself
    ///    up hand over hand). Hop (or press A) to jump a drum. You won't see most drums coming: they roll down
    ///    from above, drop through the ladder holes and rumble up behind you. Listen.
    ///  • BOSS: you're at the top beside the DISPENSER, a machine with four buttons (BARREL, BOUNCY, FIREBALL,
    ///    SPIKY), each with its own cooldown. Press one: it drops out of the machine's hatch and slides down the
    ///    chute into the tray at your hand. Grab it with grip, carry it to the glowing edge and let it go (shove
    ///    it: a harder throw rolls faster). A live map beside you shows where the climber is.
    ///  • Both: the right stick (or leaning and holding on the board) turns you round, so you can walk either way.
    ///
    /// Tower space: x runs along the girders (the sim's x), y up, z out of the front of the tower. One sim
    /// unit is <see cref="S"/> metres. The tower is moved under you (you stay where you stand in your room).
    /// </summary>
    public class TowerWorld
    {
        public const float S = 12f;
        const EnvironmentId E = EnvironmentId.TowerWorld;
        const float Deep = 1.8f, Thick = 0.2f, LadderZ = -0.55f, LadderHalf = 0.26f, HoleHalf = 0.6f, HoleFront = 0.15f, RailH = 1.05f;

        readonly VisualKit kit;
        readonly TowerSim sim;
        public readonly Transform root;
        readonly List<Transform> drumViews = new List<Transform>();
        readonly List<AudioSource> rumbles = new List<AudioSource>();
        readonly List<Renderer> ladderGlow = new List<Renderer>();
        readonly Transform held, dropZone, trophy;
        readonly TowerMini climberFig, bossFig;
        readonly Material glowOff, glowOn, glowNear;
        Transform hud;
        TextMeshPro hudBig, hudLine, hudTip;
        GameObject redFlash, blackout;

        public bool Active { get; private set; }
        public int Seat { get; private set; }
        Transform rig;
        Camera cam;
        Vector3 anchor;
        Quaternion rot;
        float zShift;

        // climber input state
        int lastHops = -1;
        float headPrevY = float.NaN, jumpReadyAt;
        int gripHand = -1;
        float gripPrevY;
        bool aWas;
        // boss state
        public float bossX = -0.5f;
        int carryHand = -1;
        Vector3 carryPrev, carryVel;
        readonly System.Action<float, int> throwDrum;
        int carryKind;
        // The dispenser: a button each (with a cooldown), a hatch it drops out of, a chute it slides down, a tray
        static readonly int[] SpecialKinds = { TowerSim.Barrel, TowerSim.Bouncer, TowerSim.Fireball, TowerSim.Spiky };
        static readonly string[] SpecialNames = { "BARREL", "BOUNCY", "FIREBALL", "SPIKY" };
        static readonly float[] SpecialCooldown = { 2.5f, 6f, 10f, 14f };
        const int Buttons = 4;
        readonly float[] specialReadyAt = new float[Buttons];
        readonly PokeButton[] specialButtons = new PokeButton[Buttons];
        readonly TextMeshPro[] specialLabels = new TextMeshPro[Buttons];
        Transform special;            // the item on its way out of the machine and down the chute, or waiting in the tray
        int specialKind = -1;         // its kind, or -1 when there's none
        float specialT = -1f;         // 0..1 out of the hatch and down the chute; 1 = in the tray
        readonly AudioClip grabClip, dropClip;
        readonly AudioSource sfx;

        public TowerWorld(VisualKit kit, TowerSim sim, System.Action<float, int> throwDrum)
        {
            this.kit = kit;
            this.sim = sim;
            this.throwDrum = throwDrum;
            root = new GameObject("TowerWorld").transform;
            sfx = root.gameObject.AddComponent<AudioSource>();
            sfx.playOnAwake = false;
            grabClip = MiniAudio.Tone(64, 0.12f, 18f);
            dropClip = MiniAudio.Bonk();
            glowOff = kit.Neon(new Color(0.85f, 0.85f, 0.9f), E, 0.6f);
            glowOn = kit.Neon(Palette.Mint, E, 2f);
            glowNear = kit.Neon(Palette.Lemon, E, 1.4f);

            BuildScenery();
            BuildGirders();
            BuildLadders();

            // Trophy on the top ledge, a bin at the bottom, the boss's drum pile and drop zone
            var gold = kit.Surface(new Color(1f, 0.82f, 0.25f), new Color(0.35f, 0.25f, 0.02f), E, 1.3f, Palette.Lemon);
            trophy = VisualKit.Group(root, "Trophy", L(TowerSim.TrophyX + 0.04f, sim.girders[sim.Goal].Y(0.5f), -0.2f));
            VisualKit.Primitive(PrimitiveType.Cylinder, trophy, "Base", new Vector3(0, 0.1f, 0), new Vector3(0.6f, 0.1f, 0.6f), kit.Surface(Palette.Deep, Color.black, E, 0.5f, Palette.Lemon));
            VisualKit.Primitive(PrimitiveType.Cylinder, trophy, "Stem", new Vector3(0, 0.35f, 0), new Vector3(0.14f, 0.18f, 0.14f), gold);
            VisualKit.Primitive(PrimitiveType.Sphere, trophy, "Cup", new Vector3(0, 0.8f, 0), new Vector3(0.66f, 0.6f, 0.66f), gold);
            foreach (float s in new[] { -1f, 1f })
                VisualKit.Primitive(PrimitiveType.Sphere, trophy, "Handle", new Vector3(s * 0.38f, 0.85f, 0), new Vector3(0.16f, 0.28f, 0.12f), gold);
            kit.Halo(trophy, new Vector3(0, 0.8f, 0), 4f, Palette.Lemon, E, 0.9f);
            // (No pile of barrels behind you any more: everything comes out of the dispenser at your side)
            var top = sim.girders[sim.Goal - 1];
            var pileAt = L(-0.575f, top.Y(-0.575f), -0.2f);
            held = BuildDrum(root, "HeldDrum");
            held.gameObject.SetActive(false);
            dropZone = VisualKit.Group(root, "DropZone", L(sim.SpawnX, top.Y(sim.SpawnX), 0f));
            kit.Ring(dropZone, "Ring", new Vector3(0, 0.03f, 0), 0.7f, Palette.Pink, E, 0.03f).AddComponent<Pulse>().amount = 0.08f;
            var dz = VisualKit.Text(dropZone, "LET IT GO HERE", new Vector3(0, 1.6f, 0), 0.16f, Palette.Pink, 2f, true, Palette.Pink);
            dz.gameObject.AddComponent<Billboard>();
            for (int i = 0; i < TowerSim.MaxDrums + 1; i++)
            {
                var d = BuildDrum(root, "Drum");
                d.gameObject.SetActive(false);
                drumViews.Add(d);
                var a = d.gameObject.AddComponent<AudioSource>();
                a.clip = TowerAudio.Rumble();
                a.loop = true;
                a.spatialBlend = 1f;
                a.rolloffMode = AudioRolloffMode.Linear;
                a.minDistance = 1.5f;
                a.maxDistance = 16f;
                a.dopplerLevel = 0.4f;
                a.volume = 0f;
                rumbles.Add(a);
            }

            BuildSpecials(pileAt);

            // The other player, life size (you are your own body)
            climberFig = new TowerMini(kit, root, "Climber", 1.7f, E);
            bossFig = new TowerMini(kit, root, "Boss", 2.0f, E);
            root.gameObject.SetActive(false);
        }

        // The boss's console: it walks with you (just in front at your right hand, waist high), with the three
        // SPECIAL buttons, a little ramp the special rolls down and the tray it lands in. Over to your left, a live
        // MAP of the tower: where the climber is, every drum on the way down, and you.
        Transform console, map, mapClimber, mapYou;
        readonly List<Transform> mapDrums = new List<Transform>();
        Material[] mapKindMat;
        const float MapS = 0.44f;   // map metres per sim unit
        Vector3 consoleAt;
        /// <summary>The boss's console + map hang off this: fixed in the ROOM where you stand (not on the tower,
        /// which slides under you as you walk), so they never move once placed.</summary>
        Transform hudFrame;
        bool consolePlaced;

        // The dispenser (console space): the machine stands at your right of the button panel; the item comes out
        // of its hatch (Mouth), slides down a curving chute and stops in the tray at your hand.
        static readonly Vector3 MachineAt = new Vector3(-0.62f, 0f, -0.05f), Inside = new Vector3(-0.62f, 0.15f, -0.08f),
            Mouth = new Vector3(-0.62f, 0.15f, 0.24f), ChuteA = new Vector3(-0.66f, -0.02f, 0.42f), ChuteB = new Vector3(-0.38f, -0.2f, 0.4f),
            Tray = new Vector3(-0.2f, -0.3f, 0.24f);
        const float ItemScale = 0.5f, EmergeT = 0.28f, DispenseSeconds = 1.4f;
        Transform hatch, machineBase;
        Renderer[] machineLights;
        Material lightOff, lightOn;
        float chuteLength;

        /// <summary>A point on the chute, 0 at the hatch, 1 in the tray.</summary>
        static Vector3 Chute(float u)
        {
            float v = 1f - u;
            return v * v * v * Mouth + 3f * v * v * u * ChuteA + 3f * v * u * u * ChuteB + u * u * u * Tray;
        }

        void BuildSpecials(Vector3 pileAt)
        {
            var steel = kit.Surface(Palette.Deep, Color.black, E, 0.6f, Palette.Purple);
            var metal = kit.Surface(new Color(0.55f, 0.57f, 0.63f), Color.black, E, 1.1f, Color.white);
            var paint = kit.Surface(new Color(0.75f, 0.12f, 0.2f), new Color(0.1f, 0.01f, 0.02f), E, 0.8f, Palette.Pink);
            // Console space: +Z points back at you, +X is your left, y = 0 the middle row of buttons.
            // It's an upright panel flat against the handrail, the buttons facing you like a wall of arcade buttons.
            console = VisualKit.Group(root, "BossConsole");
            VisualKit.Box(console, "Panel", new Vector3(0.0f, 0.04f, -0.17f), new Vector3(0.74f, 0.42f, 0.03f), steel);
            kit.NeonFrame(console, new Vector3(0.0f, 0.04f, -0.15f), 0.74f, 0.42f, Palette.Lemon, E, 0.007f);
            var title = VisualKit.Text(console, "DISPENSER", new Vector3(0.0f, 0.2f, -0.145f), 0.045f, Palette.Lemon, 0.6f, true, Palette.Warm);
            title.transform.localRotation = Quaternion.Euler(0, 180, 0);
            Color[] cols = { new Color(0.95f, 0.5f, 0.15f), Palette.Pink, new Color(1f, 0.5f, 0.1f), new Color(1f, 0.25f, 0.3f) };
            for (int i = 0; i < Buttons; i++)
            {
                var pos = new Vector3((1.5f - i) * 0.17f, -0.02f, -0.14f);   // left to right as you see them, sticking out at you
                var go = VisualKit.Primitive(PrimitiveType.Cylinder, console, "Button_" + SpecialNames[i], pos, new Vector3(0.12f, 0.02f, 0.12f), kit.Neon(cols[i], E, 1.2f), Quaternion.Euler(90, 0, 0));
                var b = go.AddComponent<PokeButton>();
                b.radius = 0.075f;
                // its name just above it on the panel
                var label = VisualKit.Text(console, SpecialNames[i], new Vector3(pos.x, 0.1f, -0.148f), 0.03f, Palette.White, 0.16f, true, cols[i]);
                label.transform.localRotation = Quaternion.Euler(0, 180, 0);
                b.label = label;
                specialButtons[i] = b;
                specialLabels[i] = label;
                int k = i;
                b.Pressed += () => ReleaseSpecial(k);
            }

            // ---- The machine: a tall cabinet with a glass front full of stock, a hatch, warning lights
            var m = VisualKit.Group(console, "Dispenser", MachineAt);
            const float W = 0.48f, D = 0.4f, Y0 = -0.25f, Y1 = 1.1f;
            float H = Y1 - Y0, yc = (Y0 + Y1) * 0.5f;
            VisualKit.Box(m, "Back", new Vector3(0, yc, -D * 0.5f), new Vector3(W, H, 0.02f), paint);
            foreach (float sx in new[] { -1f, 1f })
            {
                VisualKit.Box(m, "Side", new Vector3(sx * W * 0.5f, yc, 0), new Vector3(0.02f, H, D), paint);
                kit.NeonTube(m, new Vector3(sx * (W * 0.5f + 0.012f), Y0, D * 0.5f), new Vector3(sx * (W * 0.5f + 0.012f), Y1, D * 0.5f), Palette.Lemon, E, 0.006f, halo: false);
            }
            VisualKit.Box(m, "Top", new Vector3(0, Y1, 0), new Vector3(W + 0.04f, 0.04f, D + 0.04f), metal);
            VisualKit.Box(m, "Shelf", new Vector3(0, 0.38f, 0), new Vector3(W, 0.02f, D), metal);
            // lower front with the hatch opening
            VisualKit.Box(m, "FrontLow", new Vector3(0, (Y0 - 0.04f) * 0.5f, D * 0.5f), new Vector3(W, -0.04f - Y0, 0.02f), paint);
            VisualKit.Box(m, "FrontMid", new Vector3(0, 0.37f, D * 0.5f), new Vector3(W, 0.06f, 0.02f), paint);
            VisualKit.Box(m, "Chamber", new Vector3(0, 0.15f, -0.02f), new Vector3(W - 0.04f, 0.36f, D - 0.06f), kit.Surface(new Color(0.03f, 0.02f, 0.05f), Color.black, E, 0.2f, Palette.Purple));
            kit.NeonFrame(VisualKit.Group(m, "HatchFrame", new Vector3(0, 0.16f, D * 0.5f + 0.012f)), Vector3.zero, W - 0.04f, 0.38f, Palette.Cyan, E, 0.008f);
            hatch = VisualKit.Group(m, "Hatch", new Vector3(0, 0.34f, D * 0.5f + 0.02f));   // hinged along its top edge
            VisualKit.Box(hatch, "Flap", new Vector3(0, -0.18f, 0), new Vector3(W - 0.06f, 0.36f, 0.015f), kit.Glass(Palette.WithAlpha(new Color(0.4f, 0.7f, 1f), 0.35f), Palette.Cyan, E, 0.6f));
            // the glass hopper on top, stocked: the barrels you'd have grabbed off the pile are in here now
            VisualKit.Box(m, "Window", new Vector3(0, 0.72f, D * 0.5f), new Vector3(W - 0.04f, 0.62f, 0.01f), kit.Glass(Palette.WithAlpha(new Color(0.6f, 0.8f, 1f), 0.12f), new Color(0.7f, 0.85f, 1f), E, 0.4f));
            float sr = TowerSim.DrumR * S * 0.32f;
            Vector3[] stock = { new Vector3(-0.11f, 0.39f + sr, 0), new Vector3(0.11f, 0.39f + sr, 0), new Vector3(0, 0.39f + sr * 2.75f, 0), new Vector3(-0.12f, 0.39f + sr * 4.5f, 0.02f), new Vector3(0.12f, 0.39f + sr * 4.5f, -0.02f) };
            int[] stockKind = { TowerSim.Barrel, TowerSim.Barrel, TowerSim.Bouncer, TowerSim.Fireball, TowerSim.Spiky };
            for (int i = 0; i < stock.Length; i++)
            {
                var d = TowerHazards.Build(kit, m, "Stock", TowerSim.DrumR * S * 0.32f, 0.45f, E);
                d.localPosition = stock[i];
                d.localRotation = Quaternion.Euler(0, 90, 0);
                TowerHazards.Show(d, stockKind[i]);
            }
            var sign = VisualKit.Text(m, "AMMO", new Vector3(0, Y1 + 0.09f, D * 0.5f), 0.07f, Palette.Lemon, 0.5f, true, Palette.Warm);
            sign.transform.localRotation = Quaternion.Euler(0, 180, 0);
            // warning lights either side of the hatch: they flash while it dispenses
            lightOff = kit.Surface(new Color(0.3f, 0.2f, 0.05f), Color.black, E, 0.4f, Palette.Warm);
            lightOn = kit.Neon(new Color(1f, 0.6f, 0.1f), E, 2.4f);
            machineLights = new Renderer[2];
            for (int i = 0; i < 2; i++)
                machineLights[i] = VisualKit.Primitive(PrimitiveType.Sphere, m, "Light", new Vector3((i == 0 ? -1f : 1f) * (W * 0.5f - 0.04f), 0.42f, D * 0.5f + 0.02f), Vector3.one * 0.05f, lightOff).GetComponent<Renderer>();
            // the stand down to the floor (its height is set for you when it's placed)
            machineBase = VisualKit.Box(m, "Base", new Vector3(0, Y0 - 0.4f, 0), new Vector3(W - 0.04f, 0.8f, D - 0.04f), metal).transform;

            // ---- The chute: a curving slide (bed + side rails) from the hatch down to the tray at your hand
            const int Segs = 14;
            float r = TowerSim.DrumR * S * ItemScale;
            chuteLength = 0f;
            for (int i = 0; i < Segs; i++)
            {
                Vector3 a = Chute(i / (float)Segs), b = Chute((i + 1) / (float)Segs);
                Vector3 dir = b - a;
                chuteLength += dir.magnitude;
                Vector3 side = Vector3.Cross(Vector3.up, dir).normalized;
                Vector3 up = Vector3.Cross(dir, side).normalized;
                if (up.y < 0f) up = -up;
                var rotation = Quaternion.LookRotation(dir, up);
                VisualKit.Box(console, "ChuteBed", (a + b) * 0.5f - up * (r + 0.01f), new Vector3(2f * r + 0.06f, 0.012f, dir.magnitude + 0.01f), metal, rotation);
                foreach (float sx in new[] { -1f, 1f })
                {
                    Vector3 off = side * sx * (r + 0.035f) - up * (r * 0.4f);
                    kit.NeonTube(console, a + off, b + off, Palette.Purple, E, 0.009f, halo: false);
                    VisualKit.Box(console, "ChuteWall", (a + b) * 0.5f + side * sx * (r + 0.03f) - up * (r * 0.55f), new Vector3(0.01f, r * 0.9f, dir.magnitude + 0.01f), steel, rotation);
                }
            }
            // The tray: a shallow bowl with a lip, glowing when something's waiting
            VisualKit.Box(console, "Tray", Tray + Vector3.down * (r + 0.02f), new Vector3(2f * r + 0.12f, 0.02f, 2f * r + 0.12f), metal);
            foreach (var (o, sz) in new[] { (new Vector3(0, 0, r + 0.06f), new Vector3(2f * r + 0.14f, 0.07f, 0.02f)), (new Vector3(0, 0, -(r + 0.06f)), new Vector3(2f * r + 0.14f, 0.07f, 0.02f)), (new Vector3(r + 0.06f, 0, 0), new Vector3(0.02f, 0.07f, 2f * r + 0.14f)) })
                VisualKit.Box(console, "TrayLip", Tray + Vector3.down * (r - 0.015f) + o, sz, metal);
            kit.Ring(console, "TrayGlow", Tray + Vector3.down * (r + 0.005f), r + 0.03f, Palette.Lemon, E, 0.008f);
            var tl = VisualKit.Text(console, "GRAB IT HERE", Tray + new Vector3(0, -r - 0.005f, r + 0.1f), 0.028f, Palette.Lemon, 0.4f, true);
            tl.transform.localRotation = Quaternion.Euler(70, 180, 0);

            special = BuildDrum(console, "Special");
            special.localScale = Vector3.one * ItemScale;   // hand-sized while you hold it
            special.gameObject.SetActive(false);
            BuildMap(steel);
            console.gameObject.SetActive(false);
            map.gameObject.SetActive(false);
        }

        /// <summary>The live map: the tower drawn front-on (girders, ladders, trophy), with dots that move.</summary>
        void BuildMap(Material steel)
        {
            map = VisualKit.Group(root, "BossMap");
            // Map space: faces you (you look along its +Z); +X is your right; the tower's middle at the origin
            float w = 1.25f * MapS + 0.08f, h = 1.15f * MapS + 0.14f;
            VisualKit.Box(map, "Back", new Vector3(0, 0, 0.012f), new Vector3(w, h, 0.01f), kit.Surface(new Color(0.03f, 0.02f, 0.07f), Color.black, E, 0.3f, Palette.Purple));
            kit.NeonFrame(map, Vector3.zero, w, h, Palette.Cyan, E, 0.006f);
            var title = VisualKit.Text(map, "TOWER MAP", new Vector3(0, h * 0.5f + 0.035f, 0), 0.04f, Palette.Cyan, 0.6f, true, Palette.Purple);
            var girderMat = kit.Neon(new Color(1f, 0.35f, 0.45f), E, 1.1f);
            var ladderMat = kit.Neon(Palette.Cyan, E, 0.9f);
            foreach (var g in sim.girders)
            {
                Vector3 a = M(g.x0, g.yLeft), b = M(g.x1, g.yRight);
                VisualKit.Box(map, "Girder", (a + b) * 0.5f, new Vector3((b - a).magnitude, 0.008f, 0.004f), girderMat, Quaternion.Euler(0, 0, g.AngleDeg));
            }
            foreach (var l in sim.ladders)
            {
                Vector3 a = M(l.x, sim.LadderBottom(l)), b = M(l.x, sim.LadderTop(l));
                VisualKit.Box(map, "Ladder", (a + b) * 0.5f, new Vector3(0.014f, (b - a).magnitude, 0.003f), ladderMat);
            }
            VisualKit.Primitive(PrimitiveType.Sphere, map, "Trophy", M(TowerSim.TrophyX, sim.girders[sim.Goal].Y(TowerSim.TrophyX) + 0.03f), Vector3.one * 0.028f, kit.Neon(Palette.Lemon, E, 2f));
            mapClimber = VisualKit.Group(map, "Climber");
            VisualKit.Primitive(PrimitiveType.Sphere, mapClimber, "Dot", Vector3.zero, Vector3.one * 0.04f, kit.Neon(Palette.Mint, E, 2.4f));
            kit.Halo(mapClimber, Vector3.zero, 0.5f, Palette.Mint, E, 0.8f);
            mapClimber.gameObject.AddComponent<Pulse>().amount = 0.2f;
            var cl = VisualKit.Text(mapClimber, "CLIMBER", new Vector3(0, 0.04f, -0.004f), 0.022f, Palette.Mint, 0.2f, true);
            mapYou = VisualKit.Group(map, "You");
            VisualKit.Primitive(PrimitiveType.Sphere, mapYou, "Dot", Vector3.zero, Vector3.one * 0.032f, kit.Neon(Palette.Pink, E, 2f));
            VisualKit.Text(mapYou, "YOU", new Vector3(0, 0.035f, -0.004f), 0.02f, Palette.Pink, 0.15f, true);
            mapKindMat = new[] { kit.Neon(new Color(0.95f, 0.5f, 0.15f), E, 1.8f), kit.Neon(Palette.Pink, E, 1.8f), kit.Neon(new Color(1f, 0.75f, 0.2f), E, 2.2f), kit.Neon(new Color(1f, 0.25f, 0.3f), E, 1.8f) };
            for (int i = 0; i < TowerSim.MaxDrums + 1; i++)
            {
                var d = VisualKit.Primitive(PrimitiveType.Sphere, map, "Drum", Vector3.zero, Vector3.one * 0.022f, mapKindMat[0]).transform;
                d.gameObject.SetActive(false);
                mapDrums.Add(d);
            }
        }

        /// <summary>A point on the map from sim units (slightly in front of the board, toward you).</summary>
        static Vector3 M(float x, float y) => new Vector3(x * MapS, (y - 0.55f) * MapS, -0.006f);

        /// <summary>
        /// Puts the console (and the map) in place once, when the round starts: just ahead of you at the drum pile,
        /// at waist height for YOUR height. They stay there (they don't follow you along the girder). Then moves
        /// the map's dots.
        /// </summary>
        /// <summary>Editor previews: put the boss's console and map up as if the round just started.</summary>
        public void PreviewBoss()
        {
            StepBossHud(0f);
            // a barrel on its way down the chute
            specialKind = TowerSim.Barrel;
            specialT = 0.62f;
            TowerHazards.Show(special, specialKind);
            special.gameObject.SetActive(true);
            StepSpecials(0f);
        }

        void StepBossHud(float dt)
        {
            var top = sim.girders[sim.Goal - 1];
            if (!consolePlaced)
            {
                consolePlaced = true;
                // Room space at your feet (floor y = 0), tower axes: you face +x, your right is -z.
                Vector3 h = hudFrame.InverseTransformPoint(cam.transform.position);
                // An upright panel just INSIDE the right-hand rail (so the rail never cuts through it), right
                // beside you, its middle row of buttons at about elbow height for how tall you are.
                float elbow = Mathf.Clamp(h.y * 0.62f, 0.85f, 1.3f);
                consoleAt = new Vector3(h.x + 0.1f, elbow, -Deep * 0.5f + 0.27f);
                console.localPosition = consoleAt;
                console.localRotation = Quaternion.identity;   // its +Z points in off the rail, at you
                // the dispenser's stand reaches down to the floor whatever your height
                float baseTop = -0.25f - MachineAt.y, baseBottom = -elbow - MachineAt.y;
                machineBase.localPosition = new Vector3(0, (baseTop + baseBottom) * 0.5f, 0);
                machineBase.localScale = new Vector3(machineBase.localScale.x, Mathf.Max(0.05f, baseTop - baseBottom), machineBase.localScale.z);
                // The map: out past the LEFT rail, a bit ahead, off to the side of where you look
                Vector3 mapAt = new Vector3(h.x + 0.35f, Mathf.Clamp(h.y - 0.1f, 1.2f, 1.75f), Deep * 0.5f + 0.25f);
                map.localPosition = mapAt;
                Vector3 look = mapAt - h; look.y = 0f;
                map.localRotation = Quaternion.LookRotation(look.sqrMagnitude > 1e-4f ? look.normalized : Vector3.forward);
            }
            Vector3 head = root.InverseTransformPoint(cam.transform.position);

            mapClimber.localPosition = M(sim.cx, sim.cy + 0.03f);
            var bs = sim.BossSpot;
            mapYou.localPosition = M(Mathf.Clamp(head.x / S, -0.6f, 0.5f), top.Y(Mathf.Clamp(head.x / S, -0.6f, 0.5f)) + 0.03f);
            int i = 0;
            foreach (var d in sim.drums)
            {
                if (!d.alive || i >= mapDrums.Count) continue;
                var v = mapDrums[i++];
                if (!v.gameObject.activeSelf) v.gameObject.SetActive(true);
                v.localPosition = M(d.x, d.y + TowerSim.Lift(d) + TowerSim.DrumR);
                var m = mapKindMat[Mathf.Clamp(d.kind, 0, mapKindMat.Length - 1)];
                var r = v.GetComponent<MeshRenderer>();
                if (r.sharedMaterial != m) r.sharedMaterial = m;
            }
            for (; i < mapDrums.Count; i++) if (mapDrums[i].gameObject.activeSelf) mapDrums[i].gameObject.SetActive(false);
        }

        /// <summary>A special's button: if it's off cooldown and the tray is free, it rolls down the ramp to you.</summary>
        void ReleaseSpecial(int i)
        {
            if (!Active || Seat != 1 || specialKind >= 0) return;   // one at a time: the tray has to be empty
            if (Time.time < specialReadyAt[i]) return;
            specialReadyAt[i] = Time.time + SpecialCooldown[i];
            specialKind = SpecialKinds[i];
            specialT = 0f;
            TowerHazards.Show(special, specialKind);
            special.gameObject.SetActive(true);
            special.localPosition = Inside;
            sfx.PlayOneShot(grabClip, 0.7f);
        }

        void StepSpecials(float dt)
        {
            for (int i = 0; i < Buttons; i++)
            {
                float wait = specialReadyAt[i] - Time.time;
                bool busy = specialKind >= 0;
                specialLabels[i].text = wait > 0f ? $"{SpecialNames[i]}\n<size=80%>{Mathf.CeilToInt(wait)}s</size>" : busy ? SpecialNames[i] : $"{SpecialNames[i]}\n<size=80%>READY</size>";
                specialLabels[i].alpha = wait > 0f || busy ? 0.45f : 1f;
            }
            bool moving = specialKind >= 0 && specialT >= 0f && specialT < 1f;
            // The hatch swings open and the lights flash while it dispenses
            float open = moving && specialT < EmergeT + 0.15f ? Mathf.Clamp01(specialT / (EmergeT * 0.5f)) : 0f;
            hatch.localRotation = Quaternion.Euler(-75f * open, 0, 0);   // swings up and out, hinged along its top
            var lm = moving && Mathf.Repeat(Time.time * 6f, 1f) < 0.5f ? lightOn : lightOff;
            foreach (var l in machineLights) if (l.sharedMaterial != lm) l.sharedMaterial = lm;
            if (!moving) return;
            float r = TowerSim.DrumR * S * ItemScale;
            float before = specialT;
            specialT = Mathf.Min(1f, specialT + dt / DispenseSeconds);
            if (specialT < EmergeT)
            {
                // pushed out of the machine through the hatch
                float u = Mathf.SmoothStep(0f, 1f, specialT / EmergeT);
                special.localPosition = Vector3.Lerp(Inside, Mouth, u);
                special.localRotation = Quaternion.LookRotation(Vector3.right, Vector3.up);
                if (before == 0f) sfx.PlayOneShot(dropClip, 0.3f);
            }
            else
            {
                // then down the chute, picking up speed, rolling as it goes
                float u = (specialT - EmergeT) / (1f - EmergeT);
                float along = u * u;
                Vector3 p = Chute(along), ahead = Chute(Mathf.Min(1f, along + 0.02f)) - Chute(Mathf.Max(0f, along - 0.02f));
                special.localPosition = p;
                Vector3 side = Vector3.Cross(Vector3.up, ahead.sqrMagnitude > 1e-6f ? ahead : Vector3.forward).normalized;
                float roll = along * chuteLength / Mathf.Max(0.01f, r) * Mathf.Rad2Deg;
                special.localRotation = Quaternion.LookRotation(side, Vector3.up) * Quaternion.Euler(0, 0, roll);
            }
            if (specialT >= 1f) { special.localPosition = Tray; sfx.PlayOneShot(dropClip, 0.5f); }
        }

        void ResetSpecials()
        {
            for (int i = 0; i < Buttons; i++) specialReadyAt[i] = 0f;
            specialKind = -1;
            specialT = -1f;
            consolePlaced = false;
            if (special != null) special.gameObject.SetActive(false);
        }

        /// <summary>A point in tower space from sim units (z in metres).</summary>
        static Vector3 L(float x, float y, float z) => new Vector3(x * S, y * S, z);

        // ---------------------------------------------------------------- building

        void BuildScenery()
        {
            // A neon floor out to the horizon, a city skyline, and stars
            var floor = VisualKit.Primitive(PrimitiveType.Plane, root, "Floor", new Vector3(0, -0.02f, 0), Vector3.one * 12f,
                kit.Grid(Palette.Pink, Palette.Lemon, Palette.WithAlpha(new Color(0.06f, 0.02f, 0.1f), 1f), 60f, 1.5f, E));
            var rng = new System.Random(4);
            float R() => (float)rng.NextDouble();
            var dark = kit.Surface(new Color(0.05f, 0.03f, 0.09f), Color.black, E, 0.8f, Palette.Purple);
            for (int i = 0; i < 44; i++)
            {
                float a = i / 44f * Mathf.PI * 2f + R() * 0.1f, dist = 32f + R() * 16f, h = 6f + R() * 22f, w = 3f + R() * 5f;
                var p = new Vector3(Mathf.Cos(a) * dist, h * 0.5f, Mathf.Sin(a) * dist);
                var tower = VisualKit.Box(root, "Skyline", p, new Vector3(w, h, w), dark, Quaternion.Euler(0, R() * 90f, 0));
                var win = kit.Neon(i % 3 == 0 ? Palette.Cyan : i % 3 == 1 ? Palette.Pink : Palette.Lemon, E, 0.8f);
                for (float y = 2f; y < h - 1f; y += 2.2f)
                    VisualKit.Box(tower.transform, "Windows", new Vector3(0, (y - h * 0.5f) / h, 0), new Vector3(1.02f, 0.03f, 1.02f), win);
            }
            for (int i = 0; i < 90; i++)
            {
                Vector3 d = new Vector3(R() * 2f - 1f, 0.25f + R(), R() * 2f - 1f).normalized * (70f + R() * 20f);
                VisualKit.Primitive(PrimitiveType.Sphere, root, "Star", d, Vector3.one * (0.15f + R() * 0.25f), kit.Neon(Color.white, E, 1.5f));
            }
        }

        void BuildGirders()
        {
            var steel = kit.Surface(new Color(0.75f, 0.16f, 0.2f), new Color(0.12f, 0.01f, 0.02f), E, 0.9f, Palette.Warm);
            var grate = kit.Glass(Palette.WithAlpha(new Color(0.3f, 0.32f, 0.4f), 0.35f), Palette.Cyan, E, 0.5f);
            var rail = kit.Surface(new Color(0.85f, 0.85f, 0.92f), Color.black, E, 1f, Color.white);
            for (int gi = 0; gi < sim.girders.Count; gi++)
            {
                var g = sim.girders[gi];
                // Holes where ladders come up through this girder (x ranges, in metres)
                var holes = new List<float>();
                foreach (var l in sim.ladders) if (l.upper == gi) holes.Add(l.x * S);
                holes.Sort();
                float x0 = g.x0 * S, x1 = g.x1 * S;
                // Solid front strip all along; the back is split around the holes
                Slab(g, x0, x1, HoleFront, Deep * 0.5f, grate);
                float from = x0;
                foreach (float hx in holes) { Slab(g, from, hx - HoleHalf, -Deep * 0.5f, HoleFront, grate); from = hx + HoleHalf; }
                Slab(g, from, x1, -Deep * 0.5f, HoleFront, grate);
                // The red I-beams front and back, a neon edge, railings
                foreach (float z in new[] { -Deep * 0.5f, Deep * 0.5f })
                {
                    Beam(g, x0, x1, z, new Vector3(0, 0, 0), new Vector3(0.12f, Thick + 0.12f), steel);
                    kit.NeonTube(root, L(g.x0, g.yLeft, z) + new Vector3(0, -Thick, z > 0 ? 0.07f : -0.07f), L(g.x1, g.yRight, z) + new Vector3(0, -Thick, z > 0 ? 0.07f : -0.07f), gi % 2 == 0 ? Palette.Lemon : Palette.Pink, E, 0.025f, halo: false);
                    if (gi == sim.Goal) continue;
                    // Handrails (none at the open end's last metre: drums roll off there)
                    float ra = x0 + (g.openSide < 0 ? 1.2f : 0f), rb = x1 - (g.openSide > 0 ? 1.2f : 0f);
                    for (float x = ra; x <= rb + 0.01f; x += 2f)
                        VisualKit.Primitive(PrimitiveType.Cylinder, root, "RailPost", At(g, x, RailH * 0.5f, z), new Vector3(0.05f, RailH * 0.5f, 0.05f), rail);
                    Tube(At(g, ra, RailH, z), At(g, rb, RailH, z), 0.035f, rail);
                    Tube(At(g, ra, RailH * 0.5f, z), At(g, rb, RailH * 0.5f, z), 0.025f, rail);
                }
                // A bumper at the closed end
                float cx = g.openSide < 0 ? x1 : g.openSide > 0 ? x0 : float.NaN;
                if (!float.IsNaN(cx)) VisualKit.Box(root, "EndWall", At(g, cx, 0.5f, 0), new Vector3(0.15f, 1f, Deep), steel);
                // Floor number
                var num = VisualKit.Text(root, gi == sim.Goal ? "TROPHY" : gi == sim.Goal - 1 ? "BOSS" : $"FLOOR {gi + 1}", At(g, (x0 + x1) * 0.5f, -Thick - 0.25f, Deep * 0.5f + 0.15f), 0.35f, gi % 2 == 0 ? Palette.Lemon : Palette.Pink, 4f, true);
                num.transform.localRotation = Quaternion.Euler(0, 180, -g.AngleDeg);
            }
        }

        /// <summary>The floor surface height at x (metres) on girder g, plus y.</summary>
        Vector3 At(Girder g, float x, float y, float z) => new Vector3(x, g.Y(x / S) * S + y, z);

        void Slab(Girder g, float xa, float xb, float za, float zb, Material m)
        {
            if (xb - xa < 0.05f) return;
            float xm = (xa + xb) * 0.5f;
            var c = At(g, xm, -Thick * 0.5f, (za + zb) * 0.5f);
            VisualKit.Box(root, "Grating", c, new Vector3((xb - xa) / Mathf.Cos(g.AngleDeg * Mathf.Deg2Rad), Thick, zb - za), m, Quaternion.Euler(0, 0, g.AngleDeg));
        }

        void Beam(Girder g, float xa, float xb, float z, Vector3 off, Vector2 size, Material m)
        {
            float xm = (xa + xb) * 0.5f;
            VisualKit.Box(root, "IBeam", At(g, xm, -size.y * 0.5f, z) + off, new Vector3((xb - xa) / Mathf.Cos(g.AngleDeg * Mathf.Deg2Rad), size.y, size.x), m, Quaternion.Euler(0, 0, g.AngleDeg));
        }

        void Tube(Vector3 a, Vector3 b, float r, Material m)
        {
            var d = b - a;
            VisualKit.Primitive(PrimitiveType.Cylinder, root, "Rail", (a + b) * 0.5f, new Vector3(r, d.magnitude * 0.5f, r), m, Quaternion.FromToRotation(Vector3.up, d.normalized));
        }

        void BuildLadders()
        {
            foreach (var l in sim.ladders)
            {
                float y0 = sim.LadderBottom(l) * S, y1 = sim.LadderTop(l) * S + 1.1f; // rails stick up above the top floor to hold on to
                var lad = VisualKit.Group(root, "Ladder", new Vector3(l.x * S, y0, LadderZ));
                var rails = new List<Renderer>();
                foreach (float s in new[] { -1f, 1f })
                    rails.Add(VisualKit.Primitive(PrimitiveType.Cylinder, lad, "Rail", new Vector3(s * LadderHalf, (y1 - y0) * 0.5f, 0), new Vector3(0.05f, (y1 - y0) * 0.5f, 0.05f), glowOff).GetComponent<Renderer>());
                for (float y = 0.3f; y < y1 - y0 - 1.1f; y += 0.3f)
                    VisualKit.Primitive(PrimitiveType.Cylinder, lad, "Rung", new Vector3(0, y, 0), new Vector3(0.04f, LadderHalf, 0.04f), glowOff, Quaternion.Euler(0, 0, 90));
                ladderGlow.AddRange(rails);
            }
        }

        Transform BuildDrum(Transform parent, string name) => TowerHazards.Build(kit, parent, name, TowerSim.DrumR * S, 0.45f, E);

        void BuildHud()
        {
            // Floating in front of you (never dissolves): the count-in, your lives / time, and tips
            hud = VisualKit.Group(cam.transform, "TowerHud", new Vector3(0, 0, 0));
            hudBig = VisualKit.Text(hud, "", new Vector3(0, 0.05f, 1.2f), 0.16f, Palette.Lemon, 1.2f, true, Palette.Warm);
            hudLine = VisualKit.Text(hud, "", new Vector3(0, -0.36f, 1.2f), 0.045f, Palette.White, 1.2f, true, Palette.Purple);
            hudTip = VisualKit.Text(hud, "", new Vector3(0, -0.27f, 1.2f), 0.04f, Palette.Mint, 1.2f, true, Palette.Mint);
            redFlash = VisualKit.Primitive(PrimitiveType.Quad, hud, "Hurt", new Vector3(0, 0, 0.2f), new Vector3(0.6f, 0.45f, 1f), kit.Additive(new Color(1f, 0.1f, 0.1f), VisualKit.GlowShape.SoftCircle, EnvironmentId.UI, 1.5f));
            redFlash.SetActive(false);
            blackout = VisualKit.Primitive(PrimitiveType.Quad, hud, "Blink", new Vector3(0, 0, 0.12f), new Vector3(0.5f, 0.4f, 1f), kit.Surface(Color.black, Color.black, EnvironmentId.UI, 0f, Color.black));
            blackout.SetActive(false);
        }

        // ---------------------------------------------------------------- in and out

        /// <summary>Step onto the tower: seat 0 at the bottom facing along the first girder, seat 1 at the top by the pile.</summary>
        public void Enter(int seat, string climberLook, string bossLook)
        {
            cam = Camera.main;
            if (cam == null) return;
            rig = cam.transform.parent;
            root.SetParent(rig, false);
            if (hud == null) BuildHud();
            hud.gameObject.SetActive(true);
            Seat = seat;
            Vector3 h = rig.InverseTransformPoint(cam.transform.position);
            anchor = new Vector3(h.x, 0f, h.z);
            Vector3 f = rig.InverseTransformDirection(cam.transform.forward); f.y = 0f;
            if (f.sqrMagnitude < 1e-4f) f = Vector3.forward;
            // Climber faces down the girder toward its first ladder (-x); the boss faces down the girder (+x)
            rot = Quaternion.LookRotation(f.normalized) * Quaternion.Euler(0, seat == 0 ? 90f : -90f, 0);
            bossX = -0.5f;
            zShift = 0f;
            carryHand = gripHand = -1;
            HoldJumps(1.5f);
            ResetSpecials();
            Locomotion.TurnsElsewhere = true;   // the right stick turns you on the tower, not the hidden arcade
            if (hudFrame == null)
            {
                hudFrame = new GameObject("TowerBossHud").transform;
                console.SetParent(hudFrame, false);
                map.SetParent(hudFrame, false);
            }
            hudFrame.SetParent(rig, false);
            hudFrame.localPosition = anchor;
            hudFrame.localRotation = rot;   // same axes as the tower: +x down the girder, the rails at z = ±Deep/2
            hudFrame.gameObject.SetActive(seat == 1);
            console.gameObject.SetActive(seat == 1);
            map.gameObject.SetActive(seat == 1);
            held.gameObject.SetActive(false);
            climberFig.SetLook(climberLook, AvatarAppearance.Accessory.headband);
            bossFig.SetLook(bossLook, AvatarAppearance.Accessory.sunglasses);
            root.gameObject.SetActive(true);
            Active = true;
            Place();
        }

        public void Exit()
        {
            Active = false;
            Locomotion.TurnsElsewhere = false;
            root.gameObject.SetActive(false);
            if (hudFrame != null) hudFrame.gameObject.SetActive(false);
            if (hud != null) hud.gameObject.SetActive(false);
            foreach (var a in rumbles) a.Stop();
        }

        /// <summary>Ignore hops for a moment (entering, the start of the round): a bob of your head isn't a jump.</summary>
        public void HoldJumps(float seconds)
        {
            jumpReadyAt = Time.time + seconds;
            lastHops = -1;
            headPrevY = float.NaN;
            aWas = true;
        }

        // ---------------------------------------------------------------- turning round

        bool turnHeld;
        float leanSince = -1f;
        bool leanTurned;

        /// <summary>
        /// On a board you can't turn your feet round, so: right stick left / right turns you 45°, pull it back to
        /// turn right round; on the board, lean to one side and hold it to turn round (the girders only go two ways).
        /// </summary>
        void TurnTick()
        {
            float deg = 0f;
            if (DesktopRig.XRActive)
            {
                Vector2 st = OVRInput.Get(OVRInput.Axis2D.PrimaryThumbstick, OVRInput.Controller.RTouch);
                if (!turnHeld && Mathf.Abs(st.x) > 0.7f) { turnHeld = true; deg = Mathf.Sign(st.x) * 45f; }
                else if (!turnHeld && st.y < -0.7f) { turnHeld = true; deg = 180f; }
                if (st.magnitude < 0.3f) turnHeld = false;
            }
            var kb = Keyboard.current;
            if (kb != null && kb.qKey.wasPressedThisFrame) deg = -45f;
            if (kb != null && kb.eKey.wasPressedThisFrame) deg = 45f;
            if (kb != null && kb.tKey.wasPressedThisFrame) deg = 180f;
            var board = BalanceBoard.Instance;
            if (deg == 0f && board != null && board.Live && board.Motion.OnBoard && !board.Motion.Calibrating
                && Locomotion.BoardLeanTurn(board.Motion, ref leanSince, ref leanTurned, out float lean)) deg = Mathf.Sign(lean) * 180f;
            if (deg != 0f) Turn(deg);
        }

        /// <summary>Turn you on the spot (positive = to your right): the tower swings round your head.</summary>
        void Turn(float degrees)
        {
            if (rig == null || cam == null) return;
            var q = Quaternion.Euler(0, degrees, 0);
            Vector3 h = rig.InverseTransformPoint(cam.transform.position); h.y = 0f;
            // the world turns the other way about your head: you end up facing `degrees` round from before
            var inv = Quaternion.Inverse(q);
            anchor = h + inv * (anchor - h);
            rot = inv * rot;
            if (hudFrame != null) hudFrame.SetLocalPositionAndRotation(anchor, rot);
            Place();
            sfx.PlayOneShot(grabClip, 0.25f);
        }

        /// <summary>Where your feet are on the tower right now (tower space).</summary>
        Vector3 Feet()
        {
            if (Seat == 1) return L(bossX, sim.girders[sim.Goal - 1].Y(bossX), 0f);
            return L(sim.cx, sim.cy, zShift);
        }

        void Place()
        {
            root.localRotation = rot;
            root.localPosition = anchor - rot * Feet();
        }

        // ---------------------------------------------------------------- each frame

        public void Hud(string big, string line, string tip)
        {
            if (hudBig == null) return;
            hudBig.text = big;
            hudLine.text = line;
            hudTip.text = tip;
        }

        /// <summary>Moves the tower under you and draws the drums and the other player.</summary>
        public void Render(float dt, bool bossHolding, float throwPose)
        {
            if (!Active) return;
            // Step toward the ladder while you're on one (so you go up through its hole), back out after
            float wantZ = sim.state == ClimberState.Climb ? LadderZ + 0.45f : 0f;
            zShift = Mathf.MoveTowards(zShift, wantZ, dt * 1.2f);
            Place();

            // Drums (rumbling as they roll)
            int i = 0;
            foreach (var d in sim.drums)
            {
                if (!d.alive || i >= drumViews.Count) continue;
                var v = drumViews[i];
                var a = rumbles[i++];
                if (!v.gameObject.activeSelf) { v.gameObject.SetActive(true); a.Play(); }
                bool onLadder = d.ladder >= 0;
                TowerHazards.Show(v, d.kind);
                v.localPosition = L(d.x, d.y + TowerSim.Lift(d) + TowerSim.DrumR, onLadder ? LadderZ : 0f);
                v.localRotation = Quaternion.Euler(0, 0, -d.spin * Mathf.Rad2Deg);
                float speed = Mathf.Abs(d.vx);
                a.volume = (d.girder >= 0 ? Mathf.Clamp01(0.35f + speed * 3f) : 0.25f) * (d.kind == TowerSim.Barrel ? 1f : 0.5f);
                a.pitch = 0.8f + speed * 1.5f;
            }
            for (; i < drumViews.Count; i++)
                if (drumViews[i].gameObject.activeSelf) { drumViews[i].gameObject.SetActive(false); rumbles[i].Stop(); }

            // The other player
            climberFig.Visible = Seat != 0 && !(sim.state == ClimberState.Won && !sim.ClimberWon && sim.stateTime > 1.2f);
            if (Seat != 0)
            {
                var cs = sim.state;
                MiniPose pose = cs switch
                {
                    ClimberState.Climb => MiniPose.Climb,
                    ClimberState.Jump or ClimberState.Fall => MiniPose.Jump,
                    ClimberState.Hit => MiniPose.Tumble,
                    ClimberState.Won => sim.ClimberWon ? MiniPose.Cheer : MiniPose.Tumble,
                    _ => MiniPose.Walk,
                };
                float yaw = pose == MiniPose.Climb ? 180f : sim.facing > 0 ? 90f : -90f;
                climberFig.Pose(L(sim.cx, sim.cy, sim.state == ClimberState.Climb ? LadderZ + 0.4f : 0f), yaw, pose, sim.walkPhase * 1.5f, sim.stateTime);
            }
            bossFig.Visible = Seat != 1;
            if (Seat != 1)
            {
                var bs = sim.BossSpot;
                MiniPose bp = bossHolding ? MiniPose.Hold : throwPose < 0.5f ? MiniPose.Throw : (sim.Over && !sim.ClimberWon ? MiniPose.Cheer : MiniPose.Idle);
                bossFig.Pose(L(bs.x, bs.y, 0f), 90f, bp, 0f, bp == MiniPose.Throw ? throwPose : Time.time);
            }
            trophy.localRotation = Quaternion.Euler(0, Time.time * 40f, 0);

            // Hurt: a red flash; the game then fades you slowly to black, back to the start, and slowly up again
            bool hurt = Seat == 0 && sim.state == ClimberState.Hit;
            Show(redFlash, hurt && sim.stateTime < 0.35f);
            Show(blackout, false);
        }

        static void Show(GameObject g, bool on) { if (g != null && g.activeSelf != on) g.SetActive(on); }

        // ---------------------------------------------------------------- the climber's controls

        /// <summary>
        /// The climber's input from your body: march on the board (or push the stick) to walk the way you face;
        /// grip a ladder rail and keep stepping (or pull yourself up) to climb; hop or press A to jump.
        /// </summary>
        public TowerInput ClimberInput(float dt, out string tip)
        {
            var input = new TowerInput();
            tip = "";
            if (!Active || cam == null) return input;
            float now = Time.realtimeSinceStartup;
            TurnTick();
            Vector3 fwd = root.InverseTransformDirection(cam.transform.forward);
            int way = fwd.x >= 0f ? 1 : -1;
            bool hop = false;

            // How hard you're "walking": board marching, the left stick, or the keyboard
            float effort = 0f;
            var board = BalanceBoard.Instance;
            bool boardOn = board != null && board.Live && board.Motion.OnBoard;
            if (boardOn)
            {
                var m = board.Motion;
                if (m.Marching(now)) effort = Mathf.Clamp01(Mathf.Max(0.6f, m.Cadence / 2f));
                if (lastHops < 0) lastHops = m.Hops;
                if (m.Hops != lastHops) { lastHops = m.Hops; hop = true; }
            }
            Vector2 stick = OVRInput.Get(OVRInput.Axis2D.PrimaryThumbstick, OVRInput.Controller.LTouch);
            if (Mathf.Abs(stick.y) > 0.3f) { effort = Mathf.Abs(stick.y); if (stick.y < 0) way = -way; }
            var kb = Keyboard.current;
            if (kb != null && (kb.wKey.isPressed || kb.upArrowKey.isPressed)) effort = 1f;
            bool aNow = OVRInput.Get(OVRInput.Button.One) || OVRInput.Get(OVRInput.Button.Three) || (kb != null && kb.spaceKey.isPressed);
            if (aNow && !aWas) hop = true;
            aWas = aNow;
            // A real hop: your head pops up fast (measured from the second frame on: never a jump just for starting)
            float hy = cam.transform.position.y;
            if (!float.IsNaN(headPrevY) && (hy - headPrevY) / Mathf.Max(1e-3f, dt) > 1.1f) hop = true;
            headPrevY = hy;
            // No jumps while jumps are held (the start of the round) and none straight after another
            if (hop && Time.time >= jumpReadyAt) { input.jump = true; jumpReadyAt = Time.time + 0.6f; }

            // Ladders: the one you're at (or on), and whether a hand is gripping it
            Ladder near = null;
            if (sim.state == ClimberState.Climb && sim.cLadder >= 0) near = sim.ladders[sim.cLadder];
            else
                foreach (var l in sim.ladders)
                    if ((l.lower == sim.cGirder || l.upper == sim.cGirder) && Mathf.Abs(sim.cx - l.x) < TowerSim.LadderReach * 1.6f) { near = l; break; }
            int grip = near != null ? GrippingHand(near) : -1;
            HighlightLadders(near, grip >= 0);

            if (near != null && grip >= 0)
            {
                // Pull yourself up (hand moving down, in your room) or step on the board: you go up
                float hyHand = rig.InverseTransformPoint(Hand(grip).palm).y;
                float pull = grip == gripHand ? -(hyHand - gripPrevY) / Mathf.Max(1e-3f, dt) : 0f;
                gripHand = grip;
                gripPrevY = hyHand;
                float climb = Mathf.Clamp(pull / (TowerSim.ClimbSpeed * S), -1f, 1f);
                if (effort > 0f) climb = Mathf.Max(climb, effort);
                if (kb != null && kb.sKey.isPressed) climb = -1f;
                if (sim.state != ClimberState.Climb && near.upper == sim.cGirder && climb > 0f) climb = 0f; // at the top of it: pull back up = nothing
                input.climb = climb;
                if (sim.state != ClimberState.Climb && Mathf.Abs(climb) > 0.3f) sim.cx = near.x; // lined up
                tip = sim.state == ClimberState.Climb ? "Keep stepping (or pull) to climb" : "";
                return input;
            }
            gripHand = -1;
            if (sim.state == ClimberState.Climb) { tip = "Hold the ladder rail (grip) to climb"; return input; }
            if (near != null) tip = "GRAB THE LADDER RAIL (grip) and step to climb";
            input.walk = way * effort;
            return input;
        }

        static HandSample Hand(int h) => HandTracking.Instance != null ? HandTracking.Instance.Get((HandSide)h) : default;

        /// <summary>A hand squeezing grip close to this ladder's rails or rungs, or -1.</summary>
        int GrippingHand(Ladder l)
        {
            for (int h = 0; h < 2; h++)
            {
                var s = Hand(h);
                if (!s.tracked || s.grip < 0.55f) continue;
                Vector3 p = root.InverseTransformPoint(s.palm);
                float y0 = sim.LadderBottom(l) * S - 0.2f, y1 = sim.LadderTop(l) * S + 1.3f;
                if (Mathf.Abs(p.x - l.x * S) < LadderHalf + 0.3f && Mathf.Abs(p.z - LadderZ) < 0.45f && p.y > y0 && p.y < y1) return h;
            }
            return -1;
        }

        Ladder lit;
        bool litOn;
        void HighlightLadders(Ladder near, bool held)
        {
            if (near == lit && held == litOn) return;
            lit = near; litOn = held;
            for (int i = 0; i < sim.ladders.Count; i++)
            {
                var m = sim.ladders[i] == near ? (held ? glowOn : glowNear) : glowOff;
                ladderGlow[i * 2].sharedMaterial = ladderGlow[i * 2 + 1].sharedMaterial = m;
            }
        }

        // ---------------------------------------------------------------- the boss's controls

        /// <summary>
        /// The boss walks along the top girder (board or stick), grabs a drum off the pile with grip, carries it,
        /// and lets go over the drop zone to send it (a hard shove rolls faster). Let go anywhere else and it
        /// thuds back onto the pile. Returns a tip for the HUD.
        /// </summary>
        public string BossTick(float dt, bool canThrow)
        {
            if (!Active || Seat != 1 || cam == null) return "";
            float now = Time.realtimeSinceStartup;
            Vector3 fwd = root.InverseTransformDirection(cam.transform.forward);
            int way = fwd.x >= 0f ? 1 : -1;
            float effort = 0f;
            var board = BalanceBoard.Instance;
            if (board != null && board.Live && board.Motion.OnBoard && board.Motion.Marching(now)) effort = 0.8f;
            Vector2 stick = OVRInput.Get(OVRInput.Axis2D.PrimaryThumbstick, OVRInput.Controller.LTouch);
            if (Mathf.Abs(stick.y) > 0.3f) { effort = Mathf.Abs(stick.y); if (stick.y < 0) way = -way; }
            var kb = Keyboard.current;
            if (kb != null && kb.aKey.isPressed) { effort = 1f; way = -1; }
            if (kb != null && kb.dKey.isPressed) { effort = 1f; way = 1; }
            bossX = Mathf.Clamp(bossX + way * effort * TowerSim.WalkSpeed * 0.8f * dt, -0.56f, sim.SpawnX + 0.02f);
            TurnTick();

            StepBossHud(dt);
            StepSpecials(dt);
            if (carryHand < 0)
            {
                for (int h = 0; h < 2; h++)
                {
                    var s = Hand(h);
                    if (!s.tracked || s.grip < 0.6f) continue;
                    Vector3 p = root.InverseTransformPoint(s.palm);
                    // What the dispenser gave you, waiting in the tray (or nearly there at the end of the chute)
                    bool trayReach = specialKind >= 0 && specialT > 0.85f && Vector3.Distance(p, root.InverseTransformPoint(special.position)) < 0.3f;
                    if (!trayReach) continue;
                    carryHand = h;
                    carryPrev = p;
                    carryVel = Vector3.zero;
                    carryKind = specialKind;
                    specialKind = -1; specialT = -1f; special.gameObject.SetActive(false);
                    held.gameObject.SetActive(true);
                    TowerHazards.Show(held, carryKind);
                    sfx.PlayOneShot(grabClip, 0.6f);
                    break;
                }
                if (specialKind >= 0 && specialT >= 1f) return $"Your {TowerSim.KindName(specialKind).ToLower()} is in the tray: grab it!";
                if (specialKind >= 0) return "Here it comes down the chute…";
                return "Press BARREL (or a special) on the dispenser";
            }
            var hs = Hand(carryHand);
            Vector3 hand = root.InverseTransformPoint(hs.palm);
            carryVel = Vector3.Lerp(carryVel, (hand - carryPrev) / Mathf.Max(1e-3f, dt), 0.4f);
            carryPrev = hand;
            held.localPosition = hand + root.InverseTransformDirection(cam.transform.forward) * 0.3f;
            held.localRotation = Quaternion.identity;
            if (hs.tracked && hs.grip > 0.3f)
                return Mathf.Abs(hand.x - sim.SpawnX * S) < 1.3f ? "LET IT GO! (shove it for a fast one)" : "Carry it to the pink ring";

            carryHand = -1;
            held.gameObject.SetActive(false);
            bool overEdge = Mathf.Abs(held.localPosition.x - sim.SpawnX * S) < 1.3f;
            if (overEdge && canThrow) throwDrum(Mathf.Clamp01(carryVel.magnitude / 3f), carryKind);
            else
            {
                sfx.PlayOneShot(dropClip, 0.5f);
                // Dropped anywhere else it goes back in the tray (you don't lose it)
                if (specialKind < 0) { specialKind = carryKind; specialT = 1f; TowerHazards.Show(special, specialKind); special.gameObject.SetActive(true); special.localPosition = Tray; }
            }
            return "";
        }

        public bool BossHolding => carryHand >= 0;
        /// <summary>What the boss picks up next (set by the game each frame; the human boss's pile is all barrels).</summary>
        public int NextKind { get; set; }
    }
}
