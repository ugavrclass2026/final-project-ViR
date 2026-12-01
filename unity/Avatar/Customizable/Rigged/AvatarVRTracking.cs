using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

// No XR input-package dependency: assign tracked transforms from your existing XR rig.
[DefaultExecutionOrder(100)]
[DisallowMultipleComponent]
public sealed class AvatarVRTracking : MonoBehaviour
{
    public Transform headset, leftController, rightController, floorOrigin;
    [Tooltip("The AvatarSkeleton object inside the rigged FBX. Auto-detected.")]
    public Transform skeleton;
    public bool calibrateOnStart = true;
    public bool hideLocalHead = true;
    [Range(0, 20)] public float bodyTurnSpeed = 8;
    public Vector3 headPositionOffset = new Vector3(0, -0.02f, 0);
    public Vector3 headRotationOffset, leftHandRotationOffset, rightHandRotationOffset;
    public Vector3 leftHandPositionOffset, rightHandPositionOffset;
    [Tooltip("Estimated elbow direction in avatar-local coordinates.")]
    public Vector3 leftElbowDirection = new Vector3(-1, -0.3f, -0.5f);
    public Vector3 rightElbowDirection = new Vector3(1, -0.3f, -0.5f);
    [Tooltip("Disable an individual hand when its controller has lost tracking.")]
    public bool trackLeftHand = true, trackRightHand = true;
    [Range(0, .7f)] public float maximumCrouch = .4f;

    readonly Dictionary<string, Transform> bones = new Dictionary<string, Transform>();
    readonly List<RestPose> rest = new List<RestPose>();
    Transform hips, head;
    Chain leftArm, rightArm, leftLeg, rightLeg;
    Renderer[] headRenderers;
    ShadowCastingMode[] shadowModes;
    bool ready;
    Quaternion headBasis;

    struct RestPose { public Transform bone; public Vector3 position, scale; public Quaternion rotation; }
    sealed class Chain
    {
        public Transform upper, lower, end;
        public Quaternion endBasis;
        public Vector3 footLocal;
        public Quaternion footRotation;
    }

    void Start()
    {
        Bind();
        if (ready && calibrateOnStart) Calibrate();
    }

    [ContextMenu("Bind Skeleton")]
    public void Bind()
    {
        RestoreHead();
        ready = false; bones.Clear(); rest.Clear();
        if ((headset && headset.IsChildOf(transform)) ||
            (leftController && leftController.IsChildOf(transform)) ||
            (rightController && rightController.IsChildOf(transform)))
        {
            Debug.LogError("Keep the avatar separate from the XR camera/controller hierarchy.", this);
            return;
        }
        foreach (Transform part in GetComponentsInChildren<Transform>(true))
        {
            if (part.name == "AvatarSkeleton" && !skeleton) skeleton = part;
            if (!part.name.StartsWith("VR_", StringComparison.Ordinal)) continue;
            bones[part.name.Substring(3)] = part;
            rest.Add(new RestPose { bone = part, position = part.localPosition, rotation = part.localRotation, scale = part.localScale });
        }
        if (!skeleton || !bones.TryGetValue("Hips", out hips) || !bones.TryGetValue("Head", out head))
        { Debug.LogError("Use avatar-player-rigged.fbx; its VR_ bones were not found.", this); return; }
        leftArm = MakeChain("Left", "UpperArm", "LowerArm", "Hand");
        rightArm = MakeChain("Right", "UpperArm", "LowerArm", "Hand");
        leftLeg = MakeChain("Left", "UpperLeg", "LowerLeg", "Foot");
        rightLeg = MakeChain("Right", "UpperLeg", "LowerLeg", "Foot");
        if (leftArm == null || rightArm == null || leftLeg == null || rightLeg == null)
        { Debug.LogError("The avatar is missing an arm or leg bone.", this); return; }
        headBasis = Quaternion.Inverse(transform.rotation) * head.rotation;
        var headParts = new List<Renderer>();
        foreach (Renderer part in GetComponentsInChildren<Renderer>(true))
            if (part.name.StartsWith("HeadPart_", StringComparison.Ordinal) || part.name.StartsWith("HairPart_", StringComparison.Ordinal))
                headParts.Add(part);
        headRenderers = headParts.ToArray();
        if (headRenderers != null)
        {
            shadowModes = new ShadowCastingMode[headRenderers.Length];
            for (int i = 0; i < headRenderers.Length; i++) shadowModes[i] = headRenderers[i].shadowCastingMode;
        }
        // Explicit bounds avoid culling a limb that leaves its original rest-pose bounds.
        foreach (SkinnedMeshRenderer renderer in GetComponentsInChildren<SkinnedMeshRenderer>(true))
        { renderer.updateWhenOffscreen = true; }
        ready = true;
    }

    Chain MakeChain(string side, string upperName, string lowerName, string endName)
    {
        if (!bones.TryGetValue(side + upperName, out Transform upper) ||
            !bones.TryGetValue(side + lowerName, out Transform lower) ||
            !bones.TryGetValue(side + endName, out Transform end)) return null;
        return new Chain { upper = upper, lower = lower, end = end,
            endBasis = Quaternion.Inverse(transform.rotation) * end.rotation,
            footLocal = skeleton.InverseTransformPoint(end.position),
            footRotation = Quaternion.Inverse(transform.rotation) * end.rotation };
    }

    void ResetBones()
    {
        foreach (RestPose pose in rest)
        { pose.bone.localPosition = pose.position; pose.bone.localRotation = pose.rotation; pose.bone.localScale = pose.scale; }
    }

    [ContextMenu("Calibrate Standing Height")]
    public void Calibrate()
    {
        if (!ready || !headset || !floorOrigin) return;
        ResetBones();
        Vector3 up = floorOrigin.up;
        float measured = Vector3.Dot(headset.TransformPoint(headPositionOffset) - floorOrigin.position, up);
        float current = Vector3.Dot(head.position - transform.position, up);
        if (measured < .4f || current < .1f) return;
        // Call while standing. Recalibration is explicit after visual height changes.
        float ratio = Mathf.Clamp(measured / current, .5f, 2f);
        skeleton.localScale *= ratio;
    }

    void LateUpdate()
    {
        if (!ready || !headset || !floorOrigin) return;
        ResetBones();
        Vector3 up = floorOrigin.up;
        Vector3 forward = Vector3.ProjectOnPlane(headset.forward, up);
        if (forward.sqrMagnitude < .001f) forward = Vector3.ProjectOnPlane(transform.forward, up);
        if (forward.sqrMagnitude < .001f) return;
        Quaternion yaw = Quaternion.LookRotation(forward, up);
        transform.rotation = Quaternion.Slerp(transform.rotation, yaw,
            bodyTurnSpeed <= 0 ? 1 : 1 - Mathf.Exp(-bodyTurnSpeed * Time.deltaTime));
        Vector3 desiredHead = headset.TransformPoint(headPositionOffset);
        transform.position = desiredHead - up * Vector3.Dot(desiredHead - floorOrigin.position, up);
        // Feet follow the avatar's floor position/yaw, then stay there during crouch IK.
        Vector3 leftFoot = skeleton.TransformPoint(leftLeg.footLocal);
        Vector3 rightFoot = skeleton.TransformPoint(rightLeg.footLocal);
        float heightDelta = Vector3.Dot(desiredHead - head.position, up);
        hips.position += up * Mathf.Clamp(heightDelta, -maximumCrouch, .15f);
        Solve(leftLeg, leftFoot, transform.forward);
        Solve(rightLeg, rightFoot, transform.forward);
        leftLeg.end.rotation = transform.rotation * leftLeg.footRotation;
        rightLeg.end.rotation = transform.rotation * rightLeg.footRotation;
        // Head position follows tracking even past the small body's crouch range.
        // Extreme motion can stretch the neck; this is an intentionally simple body estimate.
        head.SetPositionAndRotation(desiredHead, headset.rotation * Quaternion.Euler(headRotationOffset) * headBasis);
        if (leftController && trackLeftHand)
            TrackHand(leftArm, leftController, leftHandPositionOffset, leftHandRotationOffset, leftElbowDirection);
        if (rightController && trackRightHand)
            TrackHand(rightArm, rightController, rightHandPositionOffset, rightHandRotationOffset, rightElbowDirection);
        if (headRenderers != null)
            for (int i = 0; i < headRenderers.Length; i++) if (headRenderers[i])
                headRenderers[i].shadowCastingMode = hideLocalHead ? ShadowCastingMode.ShadowsOnly : shadowModes[i];
    }

    void TrackHand(Chain chain, Transform target, Vector3 positionOffset, Vector3 rotationOffset, Vector3 pole)
    {
        Solve(chain, target.TransformPoint(positionOffset), transform.TransformDirection(pole));
        chain.end.rotation = target.rotation * Quaternion.Euler(rotationOffset) * chain.endBasis;
    }

    static void Solve(Chain chain, Vector3 target, Vector3 bendDirection)
    {
        Vector3 start = chain.upper.position;
        float a = Vector3.Distance(start, chain.lower.position);
        float b = Vector3.Distance(chain.lower.position, chain.end.position);
        if (a < .0001f || b < .0001f) return;
        Vector3 delta = target - start;
        Vector3 direction = delta.sqrMagnitude > 1e-8f ? delta.normalized : (chain.end.position - start).normalized;
        if (direction.sqrMagnitude < .5f) direction = Vector3.down;
        float distance = Mathf.Clamp(delta.magnitude, Mathf.Abs(a - b) + .0001f, a + b - .0001f);
        Vector3 bend = Vector3.ProjectOnPlane(bendDirection, direction);
        if (bend.sqrMagnitude < 1e-6f) bend = Vector3.ProjectOnPlane(chain.lower.position - start, direction);
        if (bend.sqrMagnitude < 1e-6f) bend = Vector3.Cross(direction, Mathf.Abs(direction.y) < .9f ? Vector3.up : Vector3.right);
        float along = (a * a + distance * distance - b * b) / (2 * distance);
        float perpendicular = Mathf.Sqrt(Mathf.Max(0, a * a - along * along));
        Vector3 elbow = start + direction * along + bend.normalized * perpendicular;
        chain.upper.rotation = Quaternion.FromToRotation(chain.lower.position - start, elbow - start) * chain.upper.rotation;
        Vector3 end = start + direction * distance;
        chain.lower.rotation = Quaternion.FromToRotation(chain.end.position - chain.lower.position, end - chain.lower.position) * chain.lower.rotation;
    }

    void RestoreHead()
    {
        if (headRenderers == null || shadowModes == null) return;
        for (int i = 0; i < headRenderers.Length; i++) if (headRenderers[i]) headRenderers[i].shadowCastingMode = shadowModes[i];
    }
    void OnDisable() { RestoreHead(); if (ready) ResetBones(); }
}
