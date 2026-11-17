# MR Arcade: Setup

## Verified versions (checked Nov 17, 2026)

| Item | Requirement | Your machine |
| --- | --- | --- |
| Unity | Meta XR SDK v209 needs **6000.0.66f2 or later**. Meta recommends 6.1+ for passthrough. | **6000.5.10f1** ✅ |
| Android Build Support | Needed to build for Quest | Installed ✅ |
| Meta XR All-in-One SDK | **v209.0** (Nov 10, 2026). Includes Core, Interaction, Platform, Audio, Haptics, Voice, and MRUK. | Not installed |
| XR backend | **Unity OpenXR Plugin**. Meta's older Oculus XR Plugin is deprecated. | Not installed |
| Render pipeline | URP (already set up by the template) | ✅ |
| Input | Unity Input System (already installed) | ✅ |
| Headset | Quest 3 on Horizon OS v60+ (needed for MRUK), Developer Mode on | — |

**Important for Mac:** Quest Link doesn't work on macOS, so you can't press Play in Unity and see it in the headset. Two ways to test:

1. **In the editor:** a desktop camera that you move with WASD and the mouse, plus keyboard interaction. Every feature will work this way.
2. **On the headset:** File → Build Profiles → Android → Build And Run, with the Quest plugged in over USB-C.

## One-time install steps

Do these in order. Close nothing; Unity will recompile between steps.

1. **Switch platform to Android:** File → Build Profiles → Android → *Switch Platform*.
2. **Install the Meta SDK:**
   - Open the [Meta XR All-in-One SDK](https://assetstore.unity.com/packages/tools/integration/meta-xr-all-in-one-sdk-269657) page, sign in, and click *Add to My Assets*.
   - In Unity, open Window → Package Manager → *My Assets*, find **Meta XR All-in-One SDK**, and click *Install*.
   - If it asks to restart or to enable the new Input System backend, click *Yes*.
3. **XR Plug-in Management:** go to Edit → Project Settings → XR Plug-in Management. On the **Android** tab, tick **OpenXR**, then under OpenXR → Feature Groups tick **Meta XR**.
4. **Project Setup Tool:** go to Meta → Tools → Project Setup Tool and click *Fix All* (and *Apply All*) until nothing important is left.
5. **Android manifest:** go to Meta → Tools → Update AndroidManifest.xml.
6. **Quest 3 target:** in Project Settings → Meta XR, tick **Quest 3** under target devices. Set **Passthrough Support** to *Supported*.
7. **Controller bindings:** in Project Settings → XR Plug-in Management → OpenXR (Android tab) → *Enabled Interaction Profiles*, add **Oculus Touch Controller Profile**. The arcade reads the A/B buttons and triggers through it.

## Milestone 1: try the arcade

### A. In the editor (no headset, works right now)

1. **Import the text resources (one time):** Window → TextMeshPro → **Import TMP Essential Resources**. Without them, labels and panels show no text.
2. Open `Assets/Scenes/SampleScene`.
3. Add the arcade to the scene: GameObject → Create Empty, name it `Arcade`, then Add Component → **Arcade Manager**. The five shader fields fill in by themselves. If any stays empty, check the Console for shader errors.
4. Select the **Main Camera** and set its Position to `0, 1.6, 0` and its Rotation to `0, 0, 0`.
5. Press **Play**.

Controls:

| Action | Keys |
| --- | --- |
| Walk | WASD (Shift to go faster) |
| Look around | Hold the right mouse button and move the mouse |
| Select / confirm | E, Enter, Space, or left click |
| Back / cancel | Esc, Backspace, or Q |
| Debug panel | F1 shows or hides it |

The debug panel has buttons for Select/Back, *Play now*, *Move here*, and *Reset station positions*.

What to check:

1. **Welcome:** a purple panel appears in front of you. Press E to close it.
2. **Look:** put the white crosshair on a cabinet. A chime plays, the cabinet's name grows, a spotlight and a glow switch on, and its screen speeds up. A prompt says "Walk closer to play".
3. **Approach:** walk onto the glowing ring in front of the cabinet. The prompt changes to "PLAY …  Press A · E · Trigger".
4. **Confirm:** press E and a confirmation panel appears. Esc cancels it. Pressing E again starts the game.
5. **Transform:** the machine powers up, then the arcade dissolves with glowing edges while particles burst and a whoosh plays. The dance stage (or prize room) builds itself around you, and the music changes.
6. **Return:** press Esc, then E to confirm. The arcade dissolves back in.
7. **Calibrate:** stand somewhere, look in a direction, and click *Move here* for a machine in the F1 panel. The machine moves so that you're standing on its ring. This position is saved.

### B. On the Quest 3 (after doing the install steps above)

1. Delete the template's **Main Camera**.
2. Meta → Tools → **Building Blocks**: add **Camera Rig**, then **Passthrough**.
3. Keep the `Arcade` object with Arcade Manager. It detects the headset and turns off the keyboard camera by itself.
4. Build And Run (see *Testing on the headset* below). Stand in a clear space before launching: the arcade builds around wherever you're standing and facing.

On the headset you select things by looking at them. Use **A** or the **trigger** to select and **B** to go back.

## Testing on the headset

1. Turn on Developer Mode for the headset in the Meta Horizon phone app.
2. Plug the Quest into the Mac and accept "Allow USB debugging" inside the headset.
3. File → Build Profiles → Android: the Quest should show under *Run Device*. Click **Build And Run**.

## Sources

- [Meta XR All-in-One SDK (UPM)](https://developers.meta.com/vr/downloads/package/meta-xr-sdk-all-in-one-upm/)
- [Meta release notes](https://developers.meta.com/vr/release-notes/)
- [Meta passthrough tutorial](https://developers.meta.com/horizon/documentation/unity/unity-passthrough-tutorial)
- [MRUK getting started](https://developers.meta.com/horizon/documentation/unity/unity-mr-utility-kit-gs/)
- [Manual setup (OpenXR vs Oculus XR plugin)](https://developers.meta.com/vr/documentation/unity/unity-tutorial-hello-world-manual-steps/)
