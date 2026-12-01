# Rigged VR player avatar

## Import and connect

1. Import **VRPlayerAvatar.unitypackage** into your Unity project (Assets → Import Package → Custom Package). It contains the rigged FBX, AvatarAppearance, AvatarVRTracking, and a configured **VRPlayerAvatar** prefab.
2. Drag `Assets/Avatar/VRPlayerAvatar.prefab` into your scene. Keep it separate from the XR Origin camera/controller hierarchy. Keep its transform and parent scales at 1. The prefab auto-binds its own skeleton; you do not need to assign bones manually.
3. Assign your XR camera to **Headset**, tracked controller/grip transforms to **Left Controller / Right Controller**, and a floor-plane transform from your XR Origin to **Floor Origin**. Use floor-relative tracking. The component reads those transforms without requiring a specific XR input package. Existing XR locomotion, teleportation, input, and collision remain on your XR rig.
4. Start while standing. **Calibrate On Start** fits the visual skeleton to headset height. Use the component's **Calibrate Standing Height** context menu after recentering or changing visual height. Set the controller position/rotation offsets if the mittens do not align with your device's grip pose.
5. **Hide Local Head** hides the head/face/hair from rendering while preserving its shadows. This affects every camera; use a separate avatar instance or camera-layer strategy for mirrors/remote players.
6. Use AvatarAppearance for the same skin, hair, eye, shirt, hairstyle, height, and JSON settings options as before. Both sleeve and torso shirt sections share the shirt tint. Hair choices are saved in the FBX with stable HairPart_* names so selection works despite FBX skin-mesh reparenting.

If importing manually, use `avatar-player-rigged.fbx` plus `AvatarVRTracking.cs` and the parent folder's `AvatarAppearance.cs`. Put the model under an empty player-avatar object, add both components to that parent, and use the same setup above. Use **Generic**, not Humanoid, in the FBX rig settings and disable any Animator that would also write to these bones. The supplied prefab uses the imported bone hierarchy directly; it is not configured for Humanoid animation retargeting.

## Behavior and limits

- 20-bone deforming skeleton: hips, spine, chest, neck, head, shoulders, upper/lower arms, hands, upper/lower legs, and feet.
- Head position/orientation and hand rotations follow the tracked targets. Two-bone IK places reachable hands and estimates elbow bend using configurable local pole directions. Unreachable hands stop at the arm's reach rather than stretching the mesh.
- Body yaw and floor position follow the headset. Hip height estimates crouching; knee IK keeps feet planted during that crouch. Feet follow the avatar's translation and yaw during locomotion; there is no walking/stepping animation or tracked foot motion. Head motion beyond the crouch range can stretch the simple neck.
- Track Left Hand / Track Right Hand can be disabled when your XR input layer reports tracking loss. A missing controller leaves that arm in its resting pose. The component cannot infer tracking loss from a transform that has stopped updating.
- Height changes scale this rigged variant uniformly, including its head, while leaving headset calibration unchanged. Calibration scales the skeleton separately from the appearance setting.
- UVs, clothing channels, and all five hair presets plus no-hair are preserved. The source model's low-poly, disconnected topology is retained; extreme bends can pinch or show intersections. There are no finger bones, facial animation, networking, full-body trackers, or automatic locomotion.

The website still customizes and exports the lightweight unrigged model. These separate rigged assets are for Unity; no browser pose preview or runtime rig export was added.

## Player-only smoothing

The rigged player now uses smooth shading, one subdivision pass plus spherical projection for the head silhouette, and small two-segment bevels on ears and hands. Arm and torso normals match across clothing-material cuts. UV coordinates, material channels, and the skeleton are retained. All-hair mesh geometry increases from 21,664 to 22,832 triangles (about 5.4%); only one hairstyle is active at a time. The source FBX, unrigged assets, and website geometry are unchanged. The Unity package contains this updated player mesh and passed the same tracking/customization tests after smoothing.

## Files and validation

`avatar-player-rigged.blend` is editable source; `.fbx` is the Unity asset; `.glb` is a portable skinned export. `rigged-preview.png` shows a bent-arm test pose. `validation.json` records the skeleton and checks.

Verified with Blender 4.5.3 and Unity 6000.3.22f1 in a disposable project:

- Both FBX and GLB reimport with 20 bones, 70 skinned mesh parts, UVs, and normalized vertex weights.
- Head/arm/leg pose tests deform the mesh and return to the original rest pose.
- Unity imports the skin and bones, compiles both scripts, and passes actual Transform-based head tracking, reachable two-hand IK, crouch foot placement, out-of-reach handling, missing controller, six hairstyle, sleeve/torso color, and local-head hiding/restoration checks.
- The Unity package includes the prefab, model, and both scripts without the editor test utility.

No physical headset test has been run. Check device grip offsets, floor origin, extreme reaches, and first-person comfort in your actual XR project.

Rebuild the rig with `Blender --background --python tools/rig_custom_avatar.py`; verify/preview it with `tools/verify_rigged_avatar.py`. `tools/AvatarRigSmokeTest.cs` is an Editor-only integration check intended for a disposable Unity project, not a runtime component. The importable package is generated by that test using its `-avatarOutput` command-line option after successful checks.
