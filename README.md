# Arcadium

**A mixed-reality neon arcade for Meta Quest 3.** Eighteen games stand around you in your real room. Walk up, press **SOLO** or **WITH A FRIEND**, and play, alone or with a friend on a second headset.

| | |
|---|---|
| 🌐 **Website** | https://vir-arcade.vcd44680.workers.dev/ |
| 🎬 **Video** (30 s commercial) | [`Commercial/Arcadium_Commercial.mp4`](Commercial/Arcadium_Commercial.mp4) · also [on the website](https://vir-arcade.vcd44680.workers.dev/#trailer) and attached to the release |
| 📦 **Release** (Quest APK) | [Releases → latest](https://github.com/ugavrclass2026/final-project-ViR/releases/latest) |

Final project for Virtual Reality, Fall 2026, University of Georgia. Played live at the MLC (Room 368) on December 8, 2026.

## Team

- **Vi Doan**: 4th-year computer science student at UGA (data science, web and game development)
- **Reagan Pastor**: 4th-year computer science student at UGA (AI and sports data science)

## What it is

Arcadium turns a real room into a blacklight arcade in mixed-reality passthrough: confetti carpet, cabinets, a prize counter, a photo booth and eighteen games. Small games stand in **pods** of three facing outward (CLASSIC, BALANCE BOARD, CARNIVAL). Big games (Air Hockey, the Dance stage, Boss Forge, Claw Machine, Tower Tumble…) stand on their own. Every game is always set up where it stands, so there's no loading and nothing teleports you.

**Games:** Air Hockey · ZAP-A-ZORB · Hoop Shot · Dance Revolution · Target Blaster · Skee-Ball · Tower Tumble · Claw Machine · Neon Pinball · Jump Rope · Splash Race · Hammer Tower · Neon Jam (drums / keys) · Ring Fling · Axe Throw · Board Surfer · Boss Forge (build a boss with AI, then battle) · DJ Battle

**Also:** avatars that follow your head and hands, a photo booth to style them (hair, accessories, height), accessories you win from the claw and wear from the MY PRIZES shelf, a Wii Balance Board for the board games, and a live spectator web page for anyone watching on a laptop.

## How to run it

### Devices
- **Meta Quest 3** with developer mode on (one per player; two for two-headset games)
- Optional: **Wii Balance Board** + an **M5StickC** running [`hardware/balance_board`](hardware/balance_board) (Tower Tumble, Jump Rope, Board Surfer). The same StickC also hosts a small Wi-Fi network (see below).
- Optional: any **laptop / phone browser** to watch (spectator page)
- **No headset?** Run it in the Unity editor on a Mac or PC (below).

### Install the APK
1. Download `ViRArcade.apk` from the [latest release](https://github.com/ugavrclass2026/final-project-ViR/releases/latest).
2. Plug in the Quest and allow USB debugging in the headset, then install it with Meta Quest Developer Hub, SideQuest, or:
   ```bash
   adb install -r ViRArcade.apk
   ```
3. On the Quest: **Library → Unknown Sources → Arcadium**.

If the install fails with `INSTALL_FAILED_UPDATE_INCOMPATIBLE`, the headset has a copy built on another computer. Uninstall it first (`adb uninstall com.reaganpastor.virarcade`).

### Play
- **Move:** walk with the left thumbstick (or point a finger), hop with thumbstick-forward or left palm up → **HOP**
- **Start a game:** walk up to it and poke **SOLO** (vs. the CPU) or **WITH A FRIEND**
- **Grab** balls, mallets, rings and axes by closing your hand on them (or grip on a controller)
- **Leave:** walk away (the game ends by itself), or left palm up → **EXIT**
- **Settings:** the gear by your left hip, or the Menu button (height, movement, comfort fade, LINE UP, FAKE LAG, network info)

### Play together (how to join)
1. Put both headsets on the **same Wi-Fi**. Campus Wi-Fi (UGA) blocks devices from talking to each other, so use a home network or phone hotspot, or the **ViR-Arcade** network the M5StickC creates (password `arcade1234`).
2. Open Arcadium on both. They find each other automatically: one hosts, the other joins, and the start screen says *"Playing together!"* (*"Solo (address)"* means they haven't found each other yet).
3. In the same room, poke **Settings → LINE UP** so both arcades sit in the same place.
4. At a two-player game, one of you pokes **WITH A FRIEND**. The screen shows a lobby card, and the other headset sees a *"YOUR FRIEND IS HERE"* sign over that machine. When the second player pokes **WITH A FRIEND** too, you both count down to the same GO!

With only one headset, **WITH A FRIEND** means two people taking turns on it (e.g. Axe Throw, Hammer Tower).

### Watch on a laptop (any other device)
While Arcadium runs, any browser on the same Wi-Fi can watch live at the address shown in **Settings** (`http://<headset-ip>:8090`). The page has Follow / Above / Player's eyes / Wide views and quality presets. No install needed.

### From source / on a computer
- Unity **6000.5.10f1** (Unity 6), URP, Meta XR SDK. Open `Demo6_FinalDemo/` and the scene `Assets/ViRArcade/Scenes/Arcade.unity` (or **ViR Arcade → Open Arcade Scene**).
- **Press Play to play on the computer:** WASD walk, arrow keys (or hold right mouse) to look, R looks straight ahead, Shift is faster. The mouse is your hand: click a glowing button to press it, hold left-click to grab (or to squirt in Splash Race). F2 Settings.
- **Two players on one computer:** *Window → Multiplayer → Multiplayer Play Mode*, tick **Player 2**, press Play. The two windows link up like two headsets. **F3** adds fake lag / packet loss for testing.
- **ViR Arcade** menu: *Build Quest APK* (`Builds/Quest/ViRArcade.apk`), *Install APK on Headset*, *Restart USB Connection (adb)*, *Capture Previews* (editor screenshots of every game in `Builds/Previews`).

### Repo map
| Path | What |
|---|---|
| `Demo6_FinalDemo/Assets/ViRArcade/` | The game: `Scripts/Core` (arcade, networking, layout, spectator), `Scripts/Games/*` (one folder per game), `Scripts/Avatar`, `Editor` (build / preview tools) |
| `website/` | The project website (deployed to the link above) |
| `Commercial/` | The commercial and the scripts that render it from the preview shots |
| `hardware/` | M5StickC firmware for the Wii Balance Board bridge + arcade Wi-Fi, and the Mac board reader |
| `tools/`, `unity/Avatar` | Avatar rigging / packaging scripts |

## Design decisions

- **Mixed reality, and the world moves around you.** The arcade is drawn over passthrough in your real room. Walking and hopping move the *arcade* around you rather than moving a camera, with an optional comfort fade, so your real body, hands and room boundary stay where they are.
- **Every game is always set up where it stands.** Early on, pressing PLAY dissolved the room into a separate game world for each game. We switched to building every game in place, so there's no wait and you never leave the arcade: you just walk up to a game. The **pods** layout (three small games in a ring facing outward, big games standalone, similar games near each other) keeps 18 games walkable in one room.
- **Built from code, not assets.** Cabinets, games, avatars' accessories and almost all sounds are generated procedurally (`VisualKit`, `ProceduralAudio`). That gave us one consistent neon look, a small APK, and let us iterate on any game by editing code.
- **Hands first, controllers too.** Everything is a poke button or a grab, so it works with bare hands. Controllers get the same actions on trigger/grip.
- **Real-body games with a Wii Balance Board.** Quests can't read a balance board, so an M5StickC reads it over Bluetooth and serves it over Wi-Fi. Because campus Wi-Fi blocks device-to-device traffic, that StickC also runs the arcade's own Wi-Fi network.
- **Simple local networking.** Two headsets find each other on the Wi-Fi with UDP beacons (no server, no accounts). Each headset runs its own copy of a round and they share the important moments. START and final scores are confirmed (resent until acknowledged), both count down to one shared clock, and the friend's avatar is shown 0.1 s behind so it moves smoothly. Meta spatial anchors line up two headsets in one room.
- **Anyone can watch.** The spectator view is a plain web page (MJPEG over HTTP) served by the headset itself, so onlookers need nothing installed.
- **Testable without a headset.** A desktop rig (keyboard + mouse hand), an editor screenshot tool for every game, and Multiplayer Play Mode let us build and check most changes on a laptop.

## AI usage

**Tools and models.** We used **Claude** for nearly everything: code, debugging, the website, the commercial pipeline, the README. Mostly this was agentic Claude sessions (Claude Opus models) that edited the Unity project on our Mac, compiled it, captured editor screenshots, built and installed the APK, and drove GitHub Desktop. Inside the game, **Boss Forge** and the original claw prizes use the class's **VelChat** service (an AI chat model, plus TRELLIS for 3D models).

**How much.** A lot: several long multi-day sessions over the last month. In the final week alone we sent well over a hundred prompts, often short follow-ups after testing in the headset ("install", "do it again", "still in an awkward position…").

**What it got right quickly:**
- New games and features from a one-paragraph description (Ring Fling, Axe Throw, DJ Battle, the claw accessory shelf, the spectator stream) usually worked on the first build.
- Layout and look changes, such as the pods layout from a sketched description, website updates, and screenshots for the team.
- Tooling: one-click build / install menu items, the preview screenshot tool, the commercial renderer.

**What took many tries:**
- **Two headsets on an iPhone hotspot.** It took four builds to find the real cause: Android reported a shared translation address (192.0.0.4), then .NET couldn't see the Wi-Fi at all (127.0.0.1). The final fix asks Android directly for the Wi-Fi address and gives every run its own ID.
- **The Tower Tumble boss buttons.** It took four rounds to get them stationary, flat against the railing, facing the player and out of the railing.
- **Rhythm-game notes** (Neon Jam / DJ Battle): several rounds on how notes travel to the drums, keys and turntable.
- **Multiplayer feel** (avatars drifting on teleport, rounds not starting together, disagreeing winners), and headset installs (USB debugging prompts, APK signature conflicts).

**Some real prompts we used:**
1. > "give me a picture of a proposed map of a new layout of the arcade, make the smaller machines in groups of 3, and the bigger machines (like boss fight, photo booth, etc) standalone. try to place the similar machines near each other."
2. > "for the dj set, make it actually line up with the buttons and turn table. and make it have a wavy thing for the scratch disk like before, and have a point on the disk that the player tries to line up with the line so its still wavy."
3. > "for donkey kong, the buttons should not move with the player. they should be stationary. maybe adjust to players height, but it still shouldn't move with the player."
4. > "multiplayer: other players look weird when player changes perspective (could be by teleporting or rotating). other players position doesn't look fully synced with the map from player perspective when changing it."
5. > "can you make it so the headsets arent read as the same person when we enter an iphone hotspot"
