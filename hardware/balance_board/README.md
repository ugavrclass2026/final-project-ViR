# Wii Balance Board → StickC → Mac

The original ESP32-based M5StickC receives Bluetooth Classic reports using
Bluepad32 4.1.0 and sends newline-delimited JSON over USB at 115200 baud.
No Wi-Fi network is needed. The screen is not initialized by this firmware.

## Firmware

Install the ESP32 + Bluepad32 board package following:
https://bluepad32.readthedocs.io/en/latest/plat_arduino/

Select **M5Stick-C** in that package and upload `BalanceBridge/BalanceBridge.ino`. The StickC's screen
needs the **M5Unified** library (Library Manager, or `arduino-cli lib install M5Unified`); without it, set
`HAS_SCREEN` to 0 at the top of the sketch. With Arduino CLI and the package installed:

```sh
arduino-cli compile --fqbn esp32-bluepad32:esp32:m5stick-c:PartitionScheme=no_ota hardware/balance_board/BalanceBridge
arduino-cli upload --fqbn esp32-bluepad32:esp32:m5stick-c:PartitionScheme=no_ota --port /dev/cu.usbserial-DD524F7B1E hardware/balance_board/BalanceBridge
```

Uploading replaces the existing application. Preserve a full flash backup first
with esptool `read-flash 0 0x400000 original.bin`. Keep backups private: they can
contain saved credentials. A backup can be restored with `write-flash 0 original.bin`.

## It's also the arcade Wi-Fi

BalanceBridge also runs the **ViR-Arcade** network (password **arcade1234**, addresses 192.168.4.x) that used
to be its own sketch (`hardware/arcade_wifi`). Join both Quests to it: the headsets find each other on it, and
**get their board straight from the StickC** (no Mac needed). `board_relay.py` is only for a headset plugged into
the Mac by USB (or `--wifi` with old firmware). Bluetooth and Wi-Fi share the radio, so Wi-Fi runs with
modem sleep on (a few ms more latency than the Wi-Fi-only sketch). Build with the "No OTA (Large APP)" partition scheme (as below): it doesn't fit the default one.

## What the StickC shows

- **Screen:** top line "WiFi ViR-Arcade  N dev" (devices on the network), then how many boards are connected ("2 boards"), a weight bar for each one (step on it and the bar
  fills), and the last event ("Board 2 connected"). With no board: "Press red SYNC in the board's battery door".
- **Red LED:** blinks once per connected board every 2 seconds (no blinks = no board).
- **Over USB:** the same events as JSON lines (`{"event":"connected","board":1,"boards":2}`, plus a
  `{"event":"status","boards":N}` heartbeat every 5 s). `board_relay.py` prints them, e.g.
  `M5: board 2 CONNECTED (2 boards connected)`.

## Connecting a board

1. Plug the StickC into the Mac (USB-C) and start `board_relay.py` (below). The screen says "Ready: press SYNC".
2. Put batteries in the board, open the battery door underneath, and press the small red **SYNC** button.
   The board's blue power light blinks while it searches. Keep any Wii console nearby turned off.
3. Within a few seconds the screen says **"Board 1 connected"**, and the LED blinks once every 2 seconds.
4. For a second board, do the same: **"Board 2 connected"**, "2 boards", two blinks.
5. A paired board reconnects by itself after a power cycle (press its front power button). If it won't,
   run the relay once with `--reset-pairing` and press SYNC again.

## Mac reader

From the repository root:

```sh
python3 -m venv hardware/balance_board/.venv
hardware/balance_board/.venv/bin/pip install pyserial
hardware/balance_board/.venv/bin/python hardware/balance_board/read_board.py
```

Keep the StickC connected by USB. Put fresh batteries in the Balance Board,
leave it unloaded initially, and press its red SYNC button inside the battery
compartment. Keep a nearby Wii console turned off during pairing.

The reader prints connection events and sensor samples as JSON. Corner values
are the library's calibrated sensor values, passed through without conversion;
do not treat them as kilograms. Inspect and validate units/calibration before
using them for weight calculations. `ms` is time since the StickC booted.

Use `--port /dev/cu.usbserial-...` if more than one adapter is connected.
Use `--reset-pairing` to clear saved Bluetooth keys, then press SYNC again.
Stop with Ctrl-C. Close other serial monitors before running the reader.

## Playing with the board in the headset

`board_relay.py` passes the boards' readings on to the Quest headsets:

```sh
hardware/balance_board/.venv/bin/python hardware/balance_board/board_relay.py
```

When the arcade starts, after the welcome card, it asks **WII BALANCE BOARD?**
- **NO BOARD:** play with the controllers / headset as usual.
- **YES, CONNECT:** the headset asks the relay for a board and shows how it's going:
  - **BOARD CONNECTED!** That board is yours: only your headset gets its readings. Press LET'S GO.
  - **NO BOARD FOR YOU YET / You need another Wii board to connect:** every board is already taken by
    another headset. Pair a second board (press its SYNC button) and you get it automatically.
  - **no board is on:** the relay is running, but no board is paired: press the board's SYNC button.
  - **Looking for the board relay:** the headset can't reach the Mac (see below).

Boards go first come, first served, and two boards can be paired to the StickC at once (one per headset).
A board is freed when its headset skips, quits or goes quiet for 4 seconds.

With a board, **march in place** (step up and down, foot to foot) to walk around the arcade the way you're
facing; stop marching to stop. In Tower Tumble you march, lean and hop to climb; in Dance Revolution you step
left/right on it.

How the headset reaches the relay (it uses whichever works):
- **Over Wi-Fi:** the Mac and the Quest on the same network (the ViR-Arcade access point works; campus Wi-Fi
  that blocks device-to-device traffic does not). Headsets ask on UDP port 47813; the relay answers and streams
  on port 47811, and broadcasts a hello every second so headsets find it.
- **Over USB:** plug the Quest into the Mac. The relay runs `adb reverse tcp:47812 tcp:47812` for you,
  so the headset talks to it at 127.0.0.1:47812, whatever the network.

Options:
- `--demo` (or `--demo 2` for two boards) sends pretend marching without any hardware.
- `--flip` if you stand on the board the other way round (toes and heels, left and right swapped).
- `--self-test` checks the first-come-first-served rules.

Re-upload `BalanceBridge.ino` to use two boards: it now tags every reading with its board number (the old firmware still works with one board).
