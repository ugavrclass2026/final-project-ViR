using System;
using TMPro;
using UnityEngine;

namespace ViR.AirHockey
{
    /// <summary>
    /// The built table: references to everything the game moves or lights up, and conversions between
    /// world space and table space. Table space (x, y): x across, y along; side A's end is at local +Z
    /// (toward the player who walked up to it), so table y = -localZ.
    /// </summary>
    public class AirHockeyTableView : MonoBehaviour
    {
        public TableSpec spec;
        public float surfaceY = 0.80f;
        public Transform puck;
        public Transform[] mallets = new Transform[2];
        public Material surface;
        public TextMeshPro[] scoreBoards = new TextMeshPro[2];   // [side] faces that side's player
        public TextMeshPro[] status = new TextMeshPro[2];        // [side] message at that end
        public Renderer[] goalLights = new Renderer[2];           // [side] light over that side's goal
        public Material[] goalLightOn = new Material[2], goalLightOff = new Material[2];
        public PokeButton[] practiceButtons = new PokeButton[2], rematchButtons = new PokeButton[2], exitButtons = new PokeButton[2];
        public ParticleSystem sparks;
        public ParticleSystem[] goalBursts = new ParticleSystem[2];
        public TrailRenderer trail;

        public Vector3 ToWorld(Vector2 t, float height = 0f) => transform.TransformPoint(new Vector3(t.x, surfaceY + height, -t.y));

        public Vector2 ToTable(Vector3 world)
        {
            var l = transform.InverseTransformPoint(world);
            return new Vector2(l.x, -l.z);
        }

        public float HeightAboveSurface(Vector3 world) => transform.InverseTransformPoint(world).y - surfaceY;

        public Plane SurfacePlane => new Plane(transform.up, ToWorld(Vector2.zero));

        public void ShowPuck(Vector2 p, float height = 0f)
        {
            puck.position = ToWorld(p, 0.003f + height);
        }

        public void ShowMallet(int i, Vector2 p, float lift = 0f) => mallets[i].position = ToWorld(p, lift);

        public void SetGoalLight(Side side, bool on) => goalLights[(int)side].sharedMaterial = on ? goalLightOn[(int)side] : goalLightOff[(int)side];
    }

    /// <summary>Builds a futuristic arcade air hockey table from primitives and ViR materials.</summary>
    public static class AirHockeyTableBuilder
    {
        public static readonly Color ColorA = Palette.Cyan;
        public static readonly Color ColorB = Palette.Pink;

        public static AirHockeyTableView Build(VisualKit kit, Transform root, TableSpec spec, EnvironmentId env, bool interactive)
        {
            var view = root.gameObject.AddComponent<AirHockeyTableView>();
            view.spec = spec;
            float W = spec.width, L = spec.length, H = view.surfaceY;
            var dark = kit.Surface(Palette.Deep, Color.black, env, 0.7f, Palette.Purple);
            var body = kit.Surface(new Color(0.12f, 0.1f, 0.22f), Color.black, env, 0.9f, Palette.Cyan);
            var chrome = kit.Surface(new Color(0.7f, 0.72f, 0.8f), Color.black, env, 1.2f, Color.white);

            // Body: a slab under the deck, a waisted pedestal, and a glowing base plate.
            // Top sits 5 mm under the playing surface: coplanar faces z-fight and the deck would hide the surface.
            VisualKit.Box(root, "Deck", new Vector3(0, H - 0.055f, 0), new Vector3(W + 0.16f, 0.1f, L + 0.2f), body);
            VisualKit.Box(root, "Pedestal", new Vector3(0, (H - 0.1f) * 0.5f, 0), new Vector3(W * 0.55f, H - 0.1f, L * 0.62f), dark);
            VisualKit.Box(root, "Base", new Vector3(0, 0.02f, 0), new Vector3(W * 0.8f, 0.04f, L * 0.78f), body);
            float bx = W * 0.4f, bz = L * 0.39f, by = 0.045f;
            kit.NeonTube(root, new Vector3(-bx, by, -bz), new Vector3(bx, by, -bz), ColorB, env, 0.012f);
            kit.NeonTube(root, new Vector3(-bx, by, bz), new Vector3(bx, by, bz), ColorA, env, 0.012f);
            kit.NeonTube(root, new Vector3(-bx, by, -bz), new Vector3(-bx, by, bz), Palette.Purple, env, 0.012f);
            kit.NeonTube(root, new Vector3(bx, by, -bz), new Vector3(bx, by, bz), Palette.Purple, env, 0.012f);
            var under = VisualKit.Primitive(PrimitiveType.Quad, root, "UnderGlow", new Vector3(0, 0.005f, 0), new Vector3(W * 1.6f, L * 1.3f, 1),
                kit.Additive(Palette.Purple, VisualKit.GlowShape.SoftCircle, env, 0.45f), Quaternion.Euler(90, 0, 0));
            // Skirt light strips along the deck edges
            float sx = W * 0.5f + 0.081f, sz = L * 0.5f + 0.101f, sy = H - 0.095f;
            kit.NeonTube(root, new Vector3(-sx, sy, -sz), new Vector3(-sx, sy, sz), Palette.Purple, env, 0.008f);
            kit.NeonTube(root, new Vector3(sx, sy, -sz), new Vector3(sx, sy, sz), Palette.Purple, env, 0.008f);

            // Playing surface
            var surfaceGo = VisualKit.Primitive(PrimitiveType.Quad, root, "Surface", new Vector3(0, H, 0), new Vector3(W, L, 1), null, Quaternion.Euler(90, 0, 0));
            view.surface = new Material(kit.airTable) { name = "AirTableSurface" };
            view.surface.SetVector("_Size", new Vector4(W, L, 0, 0));
            view.surface.SetFloat("_EnvChannel", (float)env);
            surfaceGo.GetComponent<MeshRenderer>().sharedMaterial = view.surface;

            // Rails: one box per physics wall segment, so what you see is exactly what the puck bounces off.
            var sim = new AirHockeySim(spec);
            const float railW = 0.05f, railH = 0.035f;
            foreach (var w in sim.Walls)
            {
                Vector2 mid = (w.a + w.b) * 0.5f, dir = (w.b - w.a);
                float len = dir.magnitude;
                Vector2 outward = new Vector2(-dir.y, dir.x).normalized;
                if (Vector2.Dot(outward, mid) < 0) outward = -outward;
                Vector2 c = mid + outward * railW * 0.5f;
                Vector3 local = new Vector3(c.x, H + railH * 0.5f, -c.y);
                Vector3 along = new Vector3(dir.x, 0, -dir.y).normalized;
                VisualKit.Box(root, "Rail", local, new Vector3(railW, railH, len + 0.012f), body, Quaternion.LookRotation(along));
                Color col = mid.y < 0 ? ColorA : ColorB;
                Vector3 inner = new Vector3(mid.x + outward.x * 0.004f, H + railH + 0.003f, -(mid.y + outward.y * 0.004f));
                kit.NeonTube(root, inner - along * len * 0.5f, inner + along * len * 0.5f, col, env, 0.007f, halo: false);
            }

            // Goal slots + the light bar over each goal
            for (int s = 0; s < 2; s++)
            {
                float zEnd = (s == 0 ? 1 : -1) * (L * 0.5f + 0.05f);
                VisualKit.Box(root, "GoalSlot", new Vector3(0, H - 0.01f, zEnd), new Vector3(spec.goalWidth, 0.03f, 0.1f), kit.Surface(Color.black, Color.black, env, 0f));
                Color col = s == 0 ? ColorA : ColorB;
                view.goalLightOff[s] = kit.Surface(col * 0.25f, col * 0.2f, env, 0.3f, col);
                view.goalLightOn[s] = kit.Neon(col, env, 2.2f);
                var bar = VisualKit.Box(root, "GoalLight", new Vector3(0, H + 0.07f, zEnd + (s == 0 ? 0.03f : -0.03f)), new Vector3(spec.goalWidth + 0.04f, 0.018f, 0.018f), view.goalLightOff[s]);
                view.goalLights[s] = bar.GetComponent<Renderer>();
                foreach (float x in new[] { -1f, 1f })
                    VisualKit.Box(root, "GoalPost", new Vector3(x * (spec.goalWidth * 0.5f + 0.02f), H + 0.035f, zEnd + (s == 0 ? 0.03f : -0.03f)), new Vector3(0.014f, 0.07f, 0.014f), chrome);
            }

            // Puck: thin Lexan disc that glows, with a halo on the deck
            var puck = VisualKit.Group(root, "Puck", new Vector3(0, H + 0.003f, 0));
            VisualKit.Primitive(PrimitiveType.Cylinder, puck, "Disc", Vector3.zero, new Vector3(spec.puckRadius * 2f, 0.003f, spec.puckRadius * 2f), kit.Neon(Palette.Lemon, env, 1.4f));
            kit.Ring(puck, "Rim", new Vector3(0, 0.0035f, 0), spec.puckRadius * 0.8f, Color.white, env, 0.0035f);
            VisualKit.Primitive(PrimitiveType.Quad, puck, "Halo", new Vector3(0, -0.002f, 0), Vector3.one * spec.puckRadius * 6f,
                kit.Additive(Palette.Lemon, VisualKit.GlowShape.SoftCircle, env, 0.9f), Quaternion.Euler(90, 0, 0));
            view.puck = puck;

            // Mallets
            for (int s = 0; s < 2; s++)
            {
                Color col = s == 0 ? ColorA : ColorB;
                var m = VisualKit.Group(root, s == 0 ? "MalletA" : "MalletB");
                float r = spec.malletRadius;
                VisualKit.Primitive(PrimitiveType.Cylinder, m, "Base", new Vector3(0, 0.012f, 0), new Vector3(r * 2f, 0.012f, r * 2f), kit.Surface(col * 0.55f, col * 0.25f, env, 1f, Color.white));
                kit.Ring(m, "Ring", new Vector3(0, 0.024f, 0), r * 0.92f, col, env, 0.006f);
                VisualKit.Primitive(PrimitiveType.Cylinder, m, "Neck", new Vector3(0, 0.045f, 0), new Vector3(0.036f, 0.022f, 0.036f), chrome);
                VisualKit.Primitive(PrimitiveType.Sphere, m, "Knob", new Vector3(0, 0.08f, 0), Vector3.one * 0.05f, kit.Surface(col * 0.6f, col * 0.35f, env, 1.2f, Color.white));
                VisualKit.Primitive(PrimitiveType.Quad, m, "Halo", new Vector3(0, 0.002f, 0), Vector3.one * r * 4.5f,
                    kit.Additive(col, VisualKit.GlowShape.SoftCircle, env, 0.6f), Quaternion.Euler(90, 0, 0));
                view.mallets[s] = m;
            }
            view.ShowPuck(Vector2.zero);
            view.ShowMallet(0, new Vector2(0, -L * 0.35f));
            view.ShowMallet(1, new Vector2(0, L * 0.35f));

            if (!interactive) return view;

            // Scoreboard hanging over the centre line on two cables, one face toward each player
            var board = VisualKit.Group(root, "Scoreboard", new Vector3(0, 1.5f, 0));
            var cableMat = kit.Surface(new Color(0.7f, 0.7f, 0.75f), Color.black, env, 1f, Color.white);
            foreach (float cx in new[] { -0.28f, 0.28f })
                VisualKit.Primitive(PrimitiveType.Cylinder, board, "Cable", new Vector3(cx, 0.65f, 0), new Vector3(0.006f, 0.5f, 0.006f), cableMat);
            VisualKit.Box(board, "TopBar", new Vector3(0, 0.165f, 0), new Vector3(0.74f, 0.03f, 0.04f), cableMat);
            kit.NeonFrame(board, Vector3.zero, 0.7f, 0.3f, Palette.Purple, env, 0.008f);
            // Opaque backing: each player must not see the other face's mirrored numbers through it.
            VisualKit.Box(board, "Backing", Vector3.zero, new Vector3(0.7f, 0.3f, 0.01f), kit.Surface(Palette.Deep, Color.black, env, 0.6f, Palette.Purple));
            for (int s = 0; s < 2; s++)
            {
                var t = VisualKit.Text(board, "0 : 0", new Vector3(0, 0, s == 0 ? 0.008f : -0.008f), 0.16f, Palette.White, 0.66f, true, Palette.Purple);
                t.transform.localRotation = s == 0 ? Quaternion.Euler(0, 180, 0) : Quaternion.identity; // A looks toward -Z
                view.scoreBoards[s] = t;
            }

            // Each end: status line + a console with poke buttons
            for (int s = 0; s < 2; s++)
            {
                float dirZ = s == 0 ? 1f : -1f;
                Color col = s == 0 ? ColorA : ColorB;
                // Above the scoreboard, so messages never sit between you and the table.
                var st = VisualKit.Text(root, "", new Vector3(0, 1.86f, dirZ * 0.02f), 0.05f, Palette.White, 1.1f, true, col);
                st.transform.localRotation = s == 0 ? Quaternion.Euler(0, 180, 0) : Quaternion.identity;
                view.status[s] = st;

                var console = VisualKit.Group(root, "Console", new Vector3(0, H + 0.02f, dirZ * (L * 0.5f + 0.17f)),
                    Quaternion.Euler(s == 0 ? 25f : -25f, 0, 0));
                VisualKit.Box(console, "Panel", Vector3.zero, new Vector3(W * 0.9f + (interactive ? 0.2f : 0f), 0.025f, 0.12f), body);
                view.practiceButtons[s] = MakeButton(kit, console, "START", new Vector3(-0.28f, 0.02f, 0), Palette.Lemon, env, s);
                view.rematchButtons[s] = MakeButton(kit, console, "REMATCH", new Vector3(0, 0.02f, 0), Palette.Mint, env, s);
                view.exitButtons[s] = MakeButton(kit, console, "EXIT", new Vector3(0.28f, 0.02f, 0), Palette.Warm, env, s);
                if (interactive)
                    HowToPlay.AttachAt(kit, root, console, new Vector3(-0.45f, 0.019f, 0), (s == 0 ? Quaternion.identity : Quaternion.Euler(0, 180, 0)) * Quaternion.Euler(-90, 0, 0),
                        new Vector3(s == 0 ? 0.95f : -0.95f, 1.5f, dirZ * (L * 0.5f - 0.1f)), new Vector3(0, 0, dirZ * (L * 0.5f + 0.6f)), env, col, "AIR HOCKEY", () => new[]
                        {
                            "Press START to play the computer, or have a friend stand at the other end",
                            "Your mallet follows your hand across your half of the table",
                            "Hit the puck into the goal at the far end; guard your own",
                            "Bank shots off the side rails are hard to stop!",
                            "REMATCH plays again; EXIT leaves the table",
                        });
            }

            // FX: impact sparks, goal bursts, puck trail
            view.sparks = kit.Burst(root, "Sparks", Palette.Lemon, Color.white);
            var main = view.sparks.main;
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.4f, 1.4f);
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.15f, 0.4f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.006f, 0.016f);
            main.gravityModifier = 0.6f;
            var em = view.sparks.emission;
            em.SetBursts(new[] { new ParticleSystem.Burst(0f, 14) });
            var shape = view.sparks.shape;
            shape.shapeType = ParticleSystemShapeType.Hemisphere;
            shape.radius = 0.01f;
            shape.rotation = new Vector3(-90, 0, 0);
            for (int s = 0; s < 2; s++)
            {
                var b = kit.Burst(root, "GoalBurst", s == 0 ? ColorA : ColorB, Color.white);
                b.transform.localPosition = new Vector3(0, H + 0.05f, (s == 0 ? 1 : -1) * L * 0.5f);
                view.goalBursts[s] = b;
            }
            view.trail = puck.gameObject.AddComponent<TrailRenderer>();
            view.trail.time = 0.18f;
            view.trail.minVertexDistance = 0.01f;
            view.trail.widthMultiplier = spec.puckRadius * 1.6f;
            view.trail.sharedMaterial = kit.Additive(Color.white, VisualKit.GlowShape.Trail, env, 1.2f);
            var grad = new Gradient();
            grad.SetKeys(new[] { new GradientColorKey(Palette.Lemon, 0), new GradientColorKey(Palette.Pink, 1) },
                new[] { new GradientAlphaKey(0.8f, 0), new GradientAlphaKey(0f, 1) });
            view.trail.colorGradient = grad;
            view.trail.alignment = LineAlignment.View;
            view.trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            view.trail.emitting = false;
            return view;
        }

        static PokeButton MakeButton(VisualKit kit, Transform parent, string text, Vector3 pos, Color col, EnvironmentId env, int side)
        {
            var go = VisualKit.Primitive(PrimitiveType.Cylinder, parent, "Button_" + text, pos, new Vector3(0.1f, 0.008f, 0.1f), kit.Neon(col, env, 0.9f));
            var b = go.AddComponent<PokeButton>();
            var label = VisualKit.Text(parent, text, pos + new Vector3(0, 0.012f, side == 0 ? 0.075f : -0.075f), 0.022f, Palette.White, 0.3f, true, col);
            label.transform.localRotation = Quaternion.Euler(90, side == 0 ? 180 : 0, 0);
            b.label = label; // sibling, not child: the button is squashed flat and would distort its label
            return b;
        }
    }
}
