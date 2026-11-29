using UnityEngine;

namespace ViR
{
    /// <summary>
    /// Glowing outline over each tracked hand (finger bones as neon lines + a bright index fingertip),
    /// so you can see exactly where your hand is relative to a mallet knob or a button.
    /// Colour tells you what will happen: cyan = idle, yellow = something grabbable is in reach,
    /// pink = holding (hand closed). Games call <see cref="Hint"/> every frame for "in reach".
    /// Hidden when you're holding controllers.
    /// </summary>
    public class HandOutline : MonoBehaviour
    {
        public enum State { Idle = 0, CanGrab = 1 }

        static readonly State[] hints = new State[2];
        static readonly int[] hintFrame = new int[2];

        /// <summary>Call each frame while something grabbable/pressable is within reach of this hand.</summary>
        public static void Hint(HandSide side, State s)
        {
            hints[(int)side] = s;
            hintFrame[(int)side] = Time.frameCount;
        }

        static readonly OVRSkeleton.BoneId[][] Chains =
        {
            new[] { OVRSkeleton.BoneId.XRHand_Wrist, OVRSkeleton.BoneId.XRHand_ThumbMetacarpal, OVRSkeleton.BoneId.XRHand_ThumbProximal, OVRSkeleton.BoneId.XRHand_ThumbDistal, OVRSkeleton.BoneId.XRHand_ThumbTip },
            new[] { OVRSkeleton.BoneId.XRHand_Wrist, OVRSkeleton.BoneId.XRHand_IndexMetacarpal, OVRSkeleton.BoneId.XRHand_IndexProximal, OVRSkeleton.BoneId.XRHand_IndexIntermediate, OVRSkeleton.BoneId.XRHand_IndexDistal, OVRSkeleton.BoneId.XRHand_IndexTip },
            new[] { OVRSkeleton.BoneId.XRHand_Wrist, OVRSkeleton.BoneId.XRHand_MiddleMetacarpal, OVRSkeleton.BoneId.XRHand_MiddleProximal, OVRSkeleton.BoneId.XRHand_MiddleIntermediate, OVRSkeleton.BoneId.XRHand_MiddleDistal, OVRSkeleton.BoneId.XRHand_MiddleTip },
            new[] { OVRSkeleton.BoneId.XRHand_Wrist, OVRSkeleton.BoneId.XRHand_RingMetacarpal, OVRSkeleton.BoneId.XRHand_RingProximal, OVRSkeleton.BoneId.XRHand_RingIntermediate, OVRSkeleton.BoneId.XRHand_RingDistal, OVRSkeleton.BoneId.XRHand_RingTip },
            new[] { OVRSkeleton.BoneId.XRHand_Wrist, OVRSkeleton.BoneId.XRHand_LittleMetacarpal, OVRSkeleton.BoneId.XRHand_LittleProximal, OVRSkeleton.BoneId.XRHand_LittleIntermediate, OVRSkeleton.BoneId.XRHand_LittleDistal, OVRSkeleton.BoneId.XRHand_LittleTip },
            // Knuckle line across the back of the hand
            new[] { OVRSkeleton.BoneId.XRHand_IndexProximal, OVRSkeleton.BoneId.XRHand_MiddleProximal, OVRSkeleton.BoneId.XRHand_RingProximal, OVRSkeleton.BoneId.XRHand_LittleProximal },
        };

        static readonly Color Idle = Palette.Cyan, Reach = Palette.Lemon, Holding = Palette.Pink;

        class HandView
        {
            public LineRenderer[] lines;
            public Transform tip;
            public Renderer tipRenderer;
            public Transform[] bones = new Transform[(int)OVRSkeleton.BoneId.XRHand_End];
            public bool mapped;
        }

        readonly HandView[] views = new HandView[2];
        Material lineMat, tipIdle, tipReach, tipHold;

        public void Build(VisualKit kit)
        {
            lineMat = kit.Additive(Color.white, VisualKit.GlowShape.Trail, EnvironmentId.UI, 1.5f);
            tipIdle = kit.Neon(Idle, EnvironmentId.UI, 1.6f);
            tipReach = kit.Neon(Reach, EnvironmentId.UI, 1.8f);
            tipHold = kit.Neon(Holding, EnvironmentId.UI, 1.8f);
            for (int h = 0; h < 2; h++)
            {
                var root = new GameObject(h == 0 ? "HandOutlineLeft" : "HandOutlineRight").transform;
                root.SetParent(transform, false);
                var v = new HandView { lines = new LineRenderer[Chains.Length] };
                for (int c = 0; c < Chains.Length; c++)
                {
                    var lr = new GameObject("Bone").AddComponent<LineRenderer>();
                    lr.transform.SetParent(root, false);
                    lr.sharedMaterial = lineMat;
                    lr.positionCount = Chains[c].Length;
                    lr.widthMultiplier = c == Chains.Length - 1 ? 0.006f : 0.009f;
                    lr.numCapVertices = 3;
                    lr.numCornerVertices = 2;
                    lr.useWorldSpace = true;
                    lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    lr.receiveShadows = false;
                    lr.enabled = false;
                    v.lines[c] = lr;
                }
                var tip = VisualKit.Primitive(PrimitiveType.Sphere, root, "IndexTip", Vector3.zero, Vector3.one * 0.012f, tipIdle);
                v.tip = tip.transform;
                v.tipRenderer = tip.GetComponent<Renderer>();
                tip.SetActive(false);
                views[h] = v;
            }
        }

        void LateUpdate()
        {
            var ht = HandTracking.Instance;
            for (int h = 0; h < 2; h++)
            {
                var v = views[h];
                if (v == null) continue;
                var sk = ht != null ? ht.skeletons[h] : null;
                var s = ht != null ? ht.Get((HandSide)h) : default;
                bool show = DesktopRig.XRActive && s.tracked && !s.isController && sk != null && sk.IsDataValid && sk.Bones != null && sk.Bones.Count > 0;
                foreach (var lr in v.lines) lr.enabled = show;
                v.tip.gameObject.SetActive(show);
                if (!show) continue;

                if (!v.mapped)
                {
                    foreach (var b in sk.Bones)
                        if ((int)b.Id >= 0 && (int)b.Id < v.bones.Length) v.bones[(int)b.Id] = b.Transform;
                    v.mapped = true;
                }

                bool holding = s.GrabStrength > 0.7f;
                bool reach = hintFrame[h] >= Time.frameCount - 1 && hints[h] == State.CanGrab;
                Color col = holding ? Holding : reach ? Reach : Idle;
                for (int c = 0; c < Chains.Length; c++)
                {
                    var lr = v.lines[c];
                    lr.startColor = lr.endColor = col;
                    for (int k = 0; k < Chains[c].Length; k++)
                    {
                        var t = v.bones[(int)Chains[c][k]];
                        if (t != null) lr.SetPosition(k, t.position);
                    }
                }
                var tipBone = v.bones[(int)OVRSkeleton.BoneId.XRHand_IndexTip];
                if (tipBone != null) v.tip.position = tipBone.position;
                v.tipRenderer.sharedMaterial = holding ? tipHold : reach ? tipReach : tipIdle;
            }
        }
    }
}
