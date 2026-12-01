# ViR avatar customizer

Open `website/index.html` directly and scroll to Your arcade player. The editor now uses the supplied `unity/Avatar/avatar.fbx`, prepared as offline geometry in `imported-avatar.js`. No CDN, server, build step, or internet connection is required. WebGL provides drag/keyboard rotation; controls include six hairstyles, skin/hair/eye/shirt colors, and height. Local storage is optional. If WebGL is unavailable, settings and model export remain available.

Download 3D model exports the current look as a self-contained GLB with PBR colors and UV coordinates. Export settings saves versioned JSON; configuration is also stored in the GLB extras. The supplied body has eight separately tiled UV regions; the added face and hair have independent UVs. No skeleton is added.

Load the classic scripts in this order: `avatar-model.js`, `imported-avatar.js`, `avatar-3d.js`, `avatar-editor.js`. This avoids module restrictions for direct file previews. The bounded settings API is `window.ViRAvatarModel`; `window.ViRAvatar3D` provides buildAvatar(settings), exportGLB(settings) (ArrayBuffer), and AvatarPreview(canvas). The `<arcade-avatar>` editor emits bubbling `avatar-change` events. Without imported-avatar.js, the procedural model remains the fallback.

The supplied body is normalized to 1.6 m (plus added hair), floor origin, Y up, +Z forward. Height scaling keeps head size fixed. The new model is unrigged and does not support the old generated avatar's rigid-hand tracking adapter. Unity copies, the UV atlas/template, an appearance component, and setup instructions are in `unity/Avatar/Customizable/`.

Checks: `node website/avatar/imported-avatar.test.cjs` for the supplied model and `node website/avatar/avatar-3d.test.cjs` for the procedural fallback. Unity runtime and browser visual rendering have not been tested here; Blender renders and FBX round-trips validate the exported assets.
