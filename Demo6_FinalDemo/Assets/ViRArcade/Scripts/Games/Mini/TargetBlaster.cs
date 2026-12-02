using UnityEngine;

namespace ViR.Mini
{
    /// <summary>
    /// TARGET BLASTER: aim either controller at the neon targets popping up on the wall and pull the
    /// trigger. Small fast ones are worth more. 45 seconds.
    /// </summary>
    public class TargetBlaster : MiniGame
    {
        const float WallZ = -1.55f;

        class Target
        {
            public Transform t;
            public Vector3 home;
            public float life, size, speed, phase, pop;
            public bool live;
            public int points;
        }

        readonly Target[] targets = new Target[7];
        readonly LineRenderer[] beams = new LineRenderer[2];
        readonly float[] beamFade = new float[2];
        AudioClip zap, hit, miss;
        float spawnIn;

        protected override string HowTo => "Aim and pull the trigger!\nSmall fast targets = more points";

        protected override void BuildGame(Transform root)
        {
            Color a = cfg.primaryColor, b = cfg.secondaryColor;
            var dark = kit.Surface(Palette.Deep, Color.black, Env, 0.5f, b);
            zap = MiniAudio.Zap();
            hit = MiniAudio.Arp(new[] { 84, 91 }, 0.04f);
            miss = MiniAudio.Tone(55, 0.12f, 25f);

            // Target wall
            VisualKit.Box(root, "Wall", new Vector3(0, 1.55f, WallZ - 0.05f), new Vector3(2.6f, 2.1f, 0.06f), dark);
            kit.NeonFrame(root, new Vector3(0, 1.55f, WallZ - 0.01f), 2.6f, 2.1f, a, Env, 0.02f);
            for (int k = 1; k < 4; k++)
                kit.NeonTube(root, new Vector3(-1.25f, 0.5f + k * 0.52f, WallZ - 0.015f), new Vector3(1.25f, 0.5f + k * 0.52f, WallZ - 0.015f), Palette.WithAlpha(b, 0.4f), Env, 0.004f, halo: false);

            var ring1 = kit.Neon(a, Env, 1.3f);
            var ring2 = kit.Neon(Palette.White, Env, 1.5f);
            var bull = kit.Neon(Palette.Lemon, Env, 1.8f);
            for (int i = 0; i < targets.Length; i++)
            {
                var t = VisualKit.Group(root, "Target", new Vector3(0, 1.5f, WallZ + 0.03f));
                VisualKit.Primitive(PrimitiveType.Cylinder, t, "Outer", Vector3.zero, new Vector3(1f, 0.01f, 1f), ring1, Quaternion.Euler(90, 0, 0));
                VisualKit.Primitive(PrimitiveType.Cylinder, t, "Mid", new Vector3(0, 0, 0.006f), new Vector3(0.66f, 0.01f, 0.66f), ring2, Quaternion.Euler(90, 0, 0));
                VisualKit.Primitive(PrimitiveType.Cylinder, t, "Bull", new Vector3(0, 0, 0.012f), new Vector3(0.3f, 0.01f, 0.3f), bull, Quaternion.Euler(90, 0, 0));
                t.localScale = Vector3.zero;
                targets[i] = new Target { t = t };
            }

            var beamMat = kit.Additive(Palette.Cyan, VisualKit.GlowShape.Trail, Env, 2f);
            for (int h = 0; h < 2; h++)
            {
                var lr = new GameObject("Laser").AddComponent<LineRenderer>();
                lr.transform.SetParent(root, false);
                lr.sharedMaterial = beamMat;
                lr.positionCount = 2;
                lr.useWorldSpace = true;
                lr.widthMultiplier = 0.012f;
                lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                lr.enabled = false;
                beams[h] = lr;
            }
        }

        protected override void OnRoundStart() { spawnIn = 0.3f; }

        protected override void OnRoundTick(float dt)
        {
            float progress = 1f - timeLeft / Duration;
            spawnIn -= dt;
            if (spawnIn <= 0f) { Spawn(progress); spawnIn = Mathf.Lerp(0.9f, 0.4f, progress); }

            foreach (var t in targets) Animate(t, dt);

            for (int h = 0; h < 2; h++)
            {
                if (beamFade[h] > 0) { beamFade[h] -= dt; if (beamFade[h] <= 0) beams[h].enabled = false; }
                if (!TriggerDown(h) || HandTracking.Instance == null) continue;
                if (!HandTracking.Instance.TryGetPointer((HandSide)h, out var ray)) continue;
                Shoot(h, ray);
            }
        }

        void Shoot(int h, Ray ray)
        {
            Play(zap, 0.35f);
            Vector3 o = Local(ray.origin), d = transform.InverseTransformDirection(ray.direction).normalized;
            float bestT = 8f; Target best = null;
            foreach (var t in targets)
            {
                if (!t.live || t.pop < 0.6f) continue;
                Vector3 c = t.t.localPosition;
                float along = Vector3.Dot(c - o, d);
                if (along <= 0) continue;
                float miss2 = (o + d * along - c).sqrMagnitude;
                float r = t.size * 0.5f + 0.03f; // a little forgiveness
                if (miss2 < r * r && along < bestT) { bestT = along; best = t; }
            }
            Vector3 end = o + d * (best != null ? bestT : Mathf.Max(0.5f, (WallZ - o.z) / Mathf.Min(-0.05f, d.z)));
            var lr = beams[h];
            lr.SetPosition(0, ray.origin);
            lr.SetPosition(1, World(end));
            lr.enabled = true;
            beamFade[h] = 0.08f;
            if (best != null)
            {
                score += best.points;
                best.live = false;
                Play(hit, 0.7f);
            }
            else Play(miss, 0.2f);
        }

        void Spawn(float progress)
        {
            foreach (var t in targets)
            {
                if (t.live || t.pop > 0.01f) continue;
                bool small = Random.value < 0.25f + progress * 0.3f;
                t.size = small ? 0.16f : 0.28f;
                t.speed = Random.value < 0.3f + progress * 0.4f ? Random.Range(0.4f, 1.0f) * (Random.value < 0.5f ? -1 : 1) : 0f;
                t.points = 1 + (small ? 1 : 0) + (t.speed != 0 ? 1 : 0);
                t.home = new Vector3(Random.Range(-1.0f, 1.0f), Random.Range(0.75f, 2.35f), WallZ + 0.03f);
                t.phase = Random.value * 6f;
                t.life = Mathf.Lerp(2.6f, 1.6f, progress);
                t.live = true;
                t.t.localPosition = t.home;
                return;
            }
        }

        static void Animate(Target t, float dt)
        {
            if (t.live)
            {
                t.life -= dt;
                if (t.life <= 0) t.live = false;
                t.phase += dt;
                if (t.speed != 0)
                {
                    var p = t.home; p.x = Mathf.Clamp(t.home.x + Mathf.Sin(t.phase * 2f) * t.speed * 0.6f, -1.15f, 1.15f);
                    t.t.localPosition = p;
                }
            }
            t.pop = Mathf.MoveTowards(t.pop, t.live ? 1f : 0f, dt * 6f);
            t.t.localScale = Vector3.one * t.size * t.pop;
        }

        protected override void OnRoundStop()
        {
            foreach (var t in targets) { t.live = false; t.pop = 0; t.t.localScale = Vector3.zero; }
            foreach (var b in beams) b.enabled = false;
        }

        float attractIn;

        protected override void AttractTick(float dt)
        {
            attractIn -= dt;
            if (attractIn <= 0f) { Spawn(0f); attractIn = 1.2f; }
            foreach (var t in targets) Animate(t, dt);
        }
    }
}
