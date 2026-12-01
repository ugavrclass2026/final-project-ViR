# Rigged supplied model

Use **[Customizable/Rigged/VRPlayerAvatar.unitypackage](Customizable/Rigged/VRPlayerAvatar.unitypackage)** for the supplied model with a skeleton, VR tracking/IK, and appearance customization. Follow the **[setup guide](Customizable/Rigged/README.md)**. Older unrigged and procedural variants are documented below.

# Supplied avatar update

For the newly supplied `avatar.fbx`, use **Customizable/avatar-player.fbx** and **Customizable/AvatarAppearance.cs**. See [the customization instructions](Customizable/README.md). This model has UVs and color/hair controls, but no skeleton; the rigid-hand tracking adapter below applies only to the earlier generated `vir-avatar.glb`.

# Unity VR setup

1. Open the website locally, customize the avatar, and choose **Download 3D model**. A default example is included here as `vir-avatar.glb`.
2. Install Unity glTFast (`com.unity.cloud.gltfast`) using the Unity Package Manager, choosing a version compatible with your Unity editor. Then copy the GLB into your Unity project's Assets folder. glTFast imports it as a prefab with mesh and material subassets. See https://docs.unity3d.com/Packages/com.unity.cloud.gltfast@6.0/manual/ImportEditor.html . There are no companion texture files.
3. Copy `ArcadeAvatarTracking.cs` into Assets. Make an empty `PlayerAvatar` object at scale (1,1,1), instantiate the imported model beneath it, and attach the script to `PlayerAvatar`. Keep the model's import scale at 1. Keep PlayerAvatar outside the XR rig hierarchy.
4. Assign the XR camera to **Headset**, the tracked controller transforms to **Left Controller** and **Right Controller**, and a transform representing the tracking floor plane to **Floor Origin**. Use a floor-relative XR tracking configuration. The script only consumes these transforms, so it does not depend on a particular XR input package.
5. The adapter automatically finds the exported Head, LeftHand, RightHand, LeftArm, RightArm, LeftShoulder, and RightShoulder nodes at startup. You can also use the component’s **Bind Model Parts** context menu or assign references manually. Choose the group, not the Face/Mitten mesh. The body remains anchored to the floor beneath the camera and turns with headset yaw. The head and hands use tracked world poses. Capsule arms stretch and rotate between shoulder anchors and tracked hands; this is a simple straight-arm representation without elbows. Missing controller references leave the corresponding hand at its resting pose.
6. Adjust the exposed position/rotation offsets for your controller grip conventions. Leave **Hide Head For Local Player** enabled for first-person use. Disable it for a mirror/remote representation. This switch hides the head for all cameras; use a separate avatar instance or camera layer strategy for a first-person mirror.

This is a rigid-part player model with tracked head/hands and connected capsule arms. It is not a Unity Humanoid rig and does not provide IK, crouching legs, walk animation, tracking-loss detection, networking, or a player collider. Use your XR rig for movement and physical player dimensions; the visual height slider must not change headset calibration. The torso remains at its chosen visual height when crouching. For a remote avatar, drive the three source transforms from your network pose data.

The repository has no Unity project or editor test scene. Import/material appearance and device tracking must be checked in the actual project's render pipeline and headset. Verify: 1 unit = 1 meter; face follows camera forward; floor remains under the feet; head and hands track without moving the XR rig; local head is hidden; controller offsets suit your device. A different GLB importer may convert the forward axis differently; use the rotation offsets if necessary.

## Using this as the player model

Create a prefab containing PlayerAvatar, the imported GLB child, and the tracking component with its model references bound. Place one instance beside your existing XR Origin and assign that rig's camera, controllers, and floor origin. Save the scene references on the scene instance (an asset prefab cannot retain references to another scene object). Your XR Origin's movement, teleportation, input, and CharacterController remain the player controller. This component is the visible player body and must not move the camera or own a second locomotion controller. Disable any duplicate controller-hand visuals if they overlap the mitten meshes. Head hiding is enabled for the local first-person player; disable it on separate remote/mirror representations. Legs remain posed rather than walking; arms are straight capsules, not elbow IK. Keep the avatar/model parent chain at unit scale for tracking and arm lengths.
