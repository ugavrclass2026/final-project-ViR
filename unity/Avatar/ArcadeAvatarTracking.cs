using UnityEngine;

// Rigid-part tracking for the exported avatar; no Animator or IK package needed.
// Place on an unscaled parent of the imported model, outside the XR camera rig.
public sealed class ArcadeAvatarTracking : MonoBehaviour
{
    [Header("Tracked transforms from the XR rig")]
    public Transform headset;
    public Transform leftController;
    public Transform rightController;
    public Transform floorOrigin;

    [Header("Imported GLB pivots (assign from model hierarchy)")]
    public Transform avatarHead;
    public Transform avatarLeftHand;
    public Transform avatarRightHand;
    public Transform avatarLeftArm;
    public Transform avatarRightArm;
    public Transform avatarLeftShoulder;
    public Transform avatarRightShoulder;

    [Header("Local offsets in each tracked transform's coordinates")]
    public Vector3 headPositionOffset = new Vector3(0f, -0.08f, -0.04f);
    public Vector3 headRotationOffset;
    public Vector3 leftHandPositionOffset;
    public Vector3 rightHandPositionOffset;
    public Vector3 leftHandRotationOffset;
    public Vector3 rightHandRotationOffset;
    [Tooltip("Hide the local player's head to avoid clipping into the camera.")]
    public bool hideHeadForLocalPlayer = true;

    Renderer[] headRenderers;

    void Start()
    {
        BindModelParts();
        if (avatarHead) headRenderers = avatarHead.GetComponentsInChildren<Renderer>();
        // The avatar's floor placement is handled by this component. It must not
        // be an ancestor of the tracked transforms, or tracking will feed back.
        if ((headset && headset.IsChildOf(transform)) ||
            (leftController && leftController.IsChildOf(transform)) ||
            (rightController && rightController.IsChildOf(transform)))
        {
            Debug.LogError("Place the avatar outside the XR tracking rig hierarchy.", this);
            enabled = false;
        }
    }

    void LateUpdate()
    {
        if (!headset || !floorOrigin) return;
        Vector3 up = floorOrigin.up;
        Vector3 forward = Vector3.ProjectOnPlane(headset.forward, up);
        if (forward.sqrMagnitude < 0.001f) forward = Vector3.ProjectOnPlane(transform.forward, up);
        Vector3 floorPosition = headset.position - up * Vector3.Dot(headset.position - floorOrigin.position, up);
        transform.SetPositionAndRotation(floorPosition, Quaternion.LookRotation(forward, up));
        // The body stays floor-anchored; head and mittens follow tracked world poses.
        Follow(avatarHead, headset, headPositionOffset, headRotationOffset);
        Follow(avatarLeftHand, leftController, leftHandPositionOffset, leftHandRotationOffset);
        Follow(avatarRightHand, rightController, rightHandPositionOffset, rightHandRotationOffset);
        if (leftController) ConnectArm(avatarLeftArm, avatarLeftShoulder, avatarLeftHand);
        if (rightController) ConnectArm(avatarRightArm, avatarRightShoulder, avatarRightHand);
        if (headRenderers != null)
            foreach (Renderer part in headRenderers) if (part) part.enabled = !hideHeadForLocalPlayer;
    }

    // Bind exported group names automatically; manual Inspector overrides win.
    [ContextMenu("Bind Model Parts")]
    public void BindModelParts()
    {
        foreach (Transform part in GetComponentsInChildren<Transform>(true))
        {
            switch (part.name)
            {
                case "Head": if (!avatarHead) avatarHead = part; break;
                case "LeftHand": if (!avatarLeftHand) avatarLeftHand = part; break;
                case "RightHand": if (!avatarRightHand) avatarRightHand = part; break;
                case "LeftArm": if (!avatarLeftArm) avatarLeftArm = part; break;
                case "RightArm": if (!avatarRightArm) avatarRightArm = part; break;
                case "LeftShoulder": if (!avatarLeftShoulder) avatarLeftShoulder = part; break;
                case "RightShoulder": if (!avatarRightShoulder) avatarRightShoulder = part; break;
            }
        }
    }

    static void ConnectArm(Transform arm, Transform shoulder, Transform hand)
    {
        if (!arm || !shoulder || !hand) return;
        Vector3 direction = hand.position - shoulder.position;
        float distance = direction.magnitude;
        if (distance < 0.001f) return;
        arm.SetPositionAndRotation((shoulder.position + hand.position) * 0.5f,
            Quaternion.FromToRotation(Vector3.up, direction));
        // The exported capsule spans -2 to +2 on Y. Keep arm thickness fixed.
        // Model and PlayerAvatar ancestors must retain unit scale.
        Vector3 scale = arm.localScale;
        scale.y = distance / 4f;
        arm.localScale = scale;
    }

    static void Follow(Transform part, Transform target, Vector3 positionOffset, Vector3 rotationOffset)
    {
        if (!part || !target) return;
        part.SetPositionAndRotation(target.TransformPoint(positionOffset), target.rotation * Quaternion.Euler(rotationOffset));
    }

    void OnDisable()
    {
        if (headRenderers != null)
            foreach (Renderer part in headRenderers) if (part) part.enabled = true;
    }
}
