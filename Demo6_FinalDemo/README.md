# ViR Arcade

A mixed-reality arcade for the Meta Quest 3. A neon arcade appears around you in your real room: blacklight carpet,
rows of cabinets, a token machine, a prize counter, and a neon hover-track that brings each game to you:
**Air Hockey**, **ZAP-A-ZORB**, **Dance Revolution** and a **Claw Machine**. Press PLAY and your room
dissolves into that game's world.

**Status**

| Game | State |
|---|---|
| **Air Hockey** | Playable: two players on two Quest 3s in the same room, or you vs a practice bot |
| **ZAP-A-ZORB** | Playable: whack-a-Zorb solo or versus (two saucers side by side) |
| **Skee-Ball** | Playable, 1 player: a real-height alley (ramp tops out at 69 cm) with black side rails and light bars. PLAY releases all 9 balls down a return chute into a waist-high trough on the right. Roll over the hump into raised rings that the ball bounces off and rolls inside, with a visible hole at the bottom of each ring (10-50, corner cups 100). VR extras: a floating x2 gate, neon ball trails, and a golden last ball worth double. High score saved |
| Dance Revolution | Environment and selection; gameplay is Milestone 2 |
| Claw Machine | Environment and selection; gameplay is Milestone 3 |

## Air Hockey

Two players stand at the two ends of one virtual table in the real room. Each plays with their **bare hands**: close
your hand around your mallet's knob to pick it up, and it slides with your hand until you open your hand. On your own
half you can also pick up the puck (to serve, or to get it out of a corner) and set it down or throw it. First to 7.

**Two headsets:** both players open the arcade and choose AIR HOCKEY. The first one becomes the host (cyan end); the
second finds them automatically and joins (pink end). The table is shared through a Meta spatial anchor, so both see
it in the same physical spot. While waiting, the host can touch **PRACTICE** to play the bot.

What two-headset play needs:
- Both Quests in the same room, on the **same Wi-Fi**. Campus Wi-Fi often blocks headsets from talking to each other;
  a phone hotspot or home router works.
- **Enhanced Spatial Services** on (Settings → Privacy & Safety → Device Permissions) and internet access, for the
  shared table. Without it, the second player gets their own copy of the table in front of them and the game still
  works over Wi-Fi.

**Physics** (`AirHockeySim`, unit-tested): a real 3.25" Lexan puck on an air cushion, stepped 1000 times a second.
Rails return 86% of the impact speed; mallet hits use restitution 0.78 with the mallet's real velocity from your hand;
rail and mallet friction spin the puck (english); the air cushion barely slows it (0.08 m/s²) and with the blower off
it stops within a second. Nothing can tunnel through a rail even at 14 m/s.

**Networking:** each headset simulates the puck while it's on that player's half, so your own hits are instant; the
other headset takes over when it crosses the centre line. Mallets stream every frame; goals and serves are reliable.

**Sound:** synthesized from the materials: clacky Lexan-on-plastic mallet hits, rubber rail thuds, a metal post ping,
the puck dropping into the slot and rattling down the return, the blower motor spinning up and down, air hiss that
rises with puck speed, and an arena horn.

## How it works

**Controllers or hands.** With controllers, squeeze **grip** to hold things (mallets jump into your hand),
pull the **trigger** to press any button you point at, and feel a rumble on every hit. With bare hands,
touch buttons with a fingertip, or hold your hand out, aim and **pinch**.

**The arcade.** The games hover around a big neon track loop, spread out with room around each one. Every
game has a glowing **PLAY SPOT** on the floor and a console at your left hand: **PLAY** starts the game,
**<** / **>** ride the track to the previous / next game (you fly there and land facing it). You start on
the first game's spot.

**Moving around.** You hop (a quick blink to a spot); there's no gliding, so it's comfortable.
- **Controllers:** push a thumbstick forward, aim the glowing arc at the floor, let go.
- **Hands:** turn your left palm up, tap **HOP**, point your right hand at the floor, pinch once. Pinching
  never moves you otherwise, so it's free for buttons and games.
- Aim near a game's play spot and you land right on it, facing the game. Flick a thumbstick (or use < >)
  to ride the track to the next game.
- Moving is only on in the arcade, not in games.

**Menu on your palm.** Turn your left palm up toward your face and buttons float above it: **HOP** and
**SETTINGS** in the arcade, **EXIT** in a game. Poke it with your right finger. Controllers use **B** (exit) and the menu
button (settings).

**Settings.** Volume, height / set floor, and **MOVE** (hop on/off), **COMFORT FADE** (on/off), and **LINE UP** (below). Saved on the headset.

**Playing together.** Two Quests on the same Wi-Fi find each other when the arcade starts (campus Wi-Fi
blocks this; use the M5 network in `hardware/arcade_wifi`). In the arcade you each move on your own; pressing
PLAY lines you both up at that game. To put both arcades in the same real place, either let the shared
spatial anchor do it (needs internet and Enhanced Spatial Services), or use **Settings → LINE UP**: each of
you touches the same two real spots (say two table corners) in the same order.
- **Air hockey:** whoever presses PLAY, the first headset that opened the arcade lands on the play spot (cyan end); the friend walks to the pink end.
- **ZAP-A-ZORB versus:** two saucers side by side with the same creatures popping on both; highest score wins.

| | Controllers | Hands | Editor |
|---|---|---|---|
| Hop | Thumbstick forward, aim, release | Left palm up > HOP, point, pinch | WASD walks |
| Next / previous game | < > on the console, or flick a thumbstick | Touch < > | Arrow keys |
| Play | Point at PLAY + trigger | Touch PLAY (or aim + pinch) | Enter |
| Grab mallet | Grip | Close your hand on it | Hold left mouse |
| Leave a game | B | Left palm up, poke EXIT | Esc |
| Settings | Menu button | Left palm up, poke SETTINGS | F2 |

## Avatars and the photo booth

Everyone in the arcade has a body: a round, simple character (smooth head, simple face, soft rounded body)
whose head follows your headset and whose arms reach for your hands or controllers (elbows and crouching are
estimated). Your own head is hidden so it never
blocks your view.

**Photo booth.** A neon booth stands just outside the track on your front-left when you start. Step onto
STAND HERE and the mirror shows you (and your friend, if they squeeze in). The **YOUR LOOK** panel on the side
wall changes skin, hair colour, hairstyle (nine, including long hair, a ponytail and pigtails that sway as you
move), shirt and height. Accessories (headband, glasses, sunglasses, bow, party hat) are on a
shelf on the opposite wall, and you can wear as many as you like (glasses and sunglasses replace each other):
squeeze grip near one and it snaps into your hand; bring it to your head and it snaps on. Reach to your head
and squeeze to take the nearest one off; let go and it floats back. Pointing the laser and pulling the trigger
toggles one; TAKE OFF removes them all. Press **A** or **X** in the booth (or SNAP!) for a real
photo: a camera behind the mirror takes it after a 3-2-1, the print appears beside the mirror, and it's saved as
a PNG in the app's `files/Photos` folder on the headset (Android/data/com.reaganpastor.virarcade/files/Photos).
Height (touch the arrows, or point and pull the
trigger). **SURPRISE ME** picks a random look, **FIT MY HEIGHT** resizes the body to you (stand up straight),
and **SNAP!** counts down and fires a camera flash. Your look is saved on the headset.

**Your friend sees it.** Each headset streams its head and hand poses ~30 times a second over the arcade link,
in arcade-origin space (both arcades share one spatial anchor), plus its look whenever it changes and every
2 s. The mirror is real geometry (a reflected copy of the booth and avatars behind the glass), not a second
camera, so it costs almost nothing on Quest.

Code: `Scripts/Avatar` (`AvatarModel` = the character's meshes and six hairstyles, generated in code;
`HairSwing` = the cheap sway for long hair; `PlayerAvatars` = yours + your friend's + networking;
`Photobooth`; `AvatarRig`; and the supplied
`AvatarAppearance` / `AvatarVRTracking`). The skeleton comes from `Resources/Avatar/VRPlayerAvatar.prefab`
(from `unity/Avatar/Customizable/Rigged`); its original meshes are replaced at load.

## Project

- **Engine:** Unity 6000.5.10f1, URP, Meta XR Core SDK 209 (passthrough, hand tracking, colocation, shared spatial
  anchors), OpenXR. Built for Android (Quest 3).
- **Scene:** `Assets/ViRArcade/Scenes/Arcade.unity` (OVRCameraRig + hands + passthrough + `ArcadeManager`). The arcade,
  cabinets, game environments and UI are generated by code when the scene starts, around wherever you're standing.
- **Code:** `Assets/ViRArcade/Scripts`, by area: `Core` (arcade flow, environments, stations, games), `Games/AirHockey`
  (physics, table, game, networking, colocation lobby, audio, bot), `Environment` (builders, decor), `Interaction`,
  `Input` (hands, controllers, keyboard), `UI`, `Data`. Editor tools are in `Assets/ViRArcade/Editor`; tests in
  `Assets/ViRArcade/Tests`; shaders in `Assets/ViRArcade/Shaders`.
- **Prizes:** the claw machine and prize-counter toys are 3D models generated with **VelChat** (TRELLIS) by
  `Tools/arcade.sh prizes`, reduced to ~1,400 triangles each. Without them the arcade uses simple shapes.
- **Audio:** all sounds and music are synthesized in code (`ProceduralAudio`, `AirHockeyAudio`).

## Build and run

1. Install Unity 6000.5.10f1 with Android Build Support.
2. On the headset, turn on Developer Mode.
3. Optional (prizes): put the VelChat host in the git-ignored `Secrets/velchat.local.json` (`{"host": "…"}`).

### Command line

Close the Unity Editor first, then run these from `Demo6_FinalDemo`:

```bash
Tools/arcade.sh setup        # Quest/XR/passthrough/hands/anchors settings, TMP resources, Arcade scene (--rebuild to regenerate)
Tools/arcade.sh prizes       # generate the prize toys with VelChat and render Builds/Previews/prizes.png
Tools/arcade.sh test         # physics + networking tests
Tools/arcade.sh preview      # render screenshots to Builds/Previews/ (no headset needed)
Tools/arcade.sh build        # build Builds/Quest/ViRArcade.apk
Tools/arcade.sh install      # install on a connected Quest and launch it (do this on both headsets)
```

Also: `compile` (compile only), `validate` (check settings), `logcat` (stream logs from the headset).
