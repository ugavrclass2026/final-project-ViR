# Rigged version available

For controller/headset-driven movement, import **[Rigged/VRPlayerAvatar.unitypackage](Rigged/VRPlayerAvatar.unitypackage)** and follow **[the rigged setup guide](Rigged/README.md)**. It preserves these UVs and customization options and adds a skeleton plus VR tracking/IK. The files described below remain the unrigged source variants.

# Your supplied avatar: UVs and customization

The original `../avatar.fbx` is preserved. It has eight low-poly mesh parts, existing UV coordinates, no materials, and no skeleton. These copies normalize its height to 1.6 m, place the feet on the floor, and rotate it to face forward. The original body topology is retained. No rig has been added.

## Files

- **avatar-player.fbx / avatar-player.blend**: your body model with added eyes, facial details, and five selectable hair meshes plus the no-hair option. Use this FBX with AvatarAppearance.cs.
- **avatar-with-features.glb**: default look with one hairstyle, UVs, and matching flat-color materials; website downloads export the currently selected look.
- **avatar-customizable.fbx / .blend / .glb**: just the supplied body model, with the colored UV atlas applied and no added face/hair.
- **avatar-base-color.png**: 1024 × 1024 default atlas. Eight padded tiles, in order across the bottom row then top row: arms, ears, feet, hands; head, legs, neck, torso. Skin is peach, shirt forest green, trousers dark gray, shoes dark green-gray.
- **avatar-uv-template.png**: corresponding body-only UV wire guide. Paint on a separate layer and hide the guide before exporting a color texture.
- **avatar-preview.png**: rendered check of the default complete appearance.

The source body UVs are packed into eight separate tiles. The arms tile is divided into shirt-colored upper sleeves and skin-colored lower arms; the torso tile is divided into shirt-colored upper torso and pants-colored lower torso. These follow the existing face bands. The web/featured model represents the eight original mesh parts as ten color sections, retaining the source topology. Sleeves share the shirt material so shirt customization updates them together, and the lower torso shares the trousers material. Added procedural face/hair parts have independent UVs and color materials; they are not mapped into the body atlas. The FBX contains all hair choices, so they may overlap until the appearance component applies its selected hairstyle.

## Website

Reopen `website/index.html` to customize this supplied model. It retains skin, hair, eye, shirt colors, hairstyles, and height controls, local saving, JSON settings export, and GLB model export. It works when opened directly with no server or CDN. The original generated avatar remains available in source as the fallback when imported-avatar.js is not loaded.

## Unity customization

1. Copy **avatar-player.fbx** and **AvatarAppearance.cs** into your Unity Assets folder. Instantiate the FBX beneath an empty avatar object at unit scale.
2. Add **AvatarAppearance** to the parent. It discovers the Body, Head, and Hair_* groups automatically. The material channels are skin, hair, eyes, and shirt. The provided model has no Animator or skin weights.
3. In Play mode, change the component's dropdowns and height slider. Or use its **Apply Appearance** context menu in edit mode. For a canvas/VR settings panel, bind dropdown events to SetSkin, SetHair, SetEyes, SetShirt, and SetHairstyle, and a 85–115 slider to SetHeight. The enum order is declared in the script and matches the website.
4. ImportSettings(string) accepts the website's exported JSON. ExportSettings() returns the same versioned schema for your game's save system. The component does not automatically load or save player profiles.
5. The component applies per-renderer property blocks without modifying shared materials. It supports Built-in `_Color` and URP `_BaseColor` tint properties. Use materials compatible with your Unity render pipeline; custom shaders must expose these properties. It defaults to white textures for tint-based customization. Enable Keep Painted Textures only if you intentionally want to multiply a custom texture by the chosen tint. To view the finished colored atlas unchanged, use the body-only FBX with white material tint and no appearance component.

The website and Unity height controls scale the body vertically and reposition the head while keeping head size fixed. This is visual height only; it must not change headset calibration. The earlier rigid-part ArcadeAvatarTracking script is for the older generated avatar, whose left/right hands are separate. Your supplied FBX combines both hands in one mesh and has no skeleton, so animation/VR tracking needs a separate rigging step before it can follow controllers independently. This task adds appearance customization, not tracking or locomotion.

## Rebuild / checks

From the repository root, using the installed Blender executable:

```sh
/Applications/Blender.app/Contents/MacOS/Blender --background --python tools/prepare_avatar.py
node tools/export_avatar_presets.cjs
/Applications/Blender.app/Contents/MacOS/Blender --background --python tools/package_custom_avatar.py
node website/avatar/imported-avatar.test.cjs
/Applications/Blender.app/Contents/MacOS/Blender --background --python tools/verify_custom_avatar.py
```

Checks cover source-part preservation, normals, eight UV tiles, all 18 hairstyle/height combinations, GLB UV attributes, and a Blender FBX round-trip preserving every hairstyle. Rendered appearance was inspected in Blender. Unity compilation, material import, and runtime UI have not been tested in a Unity project here.
