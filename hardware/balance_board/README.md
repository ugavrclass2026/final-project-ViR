# Wii Balance Board → StickC → Mac

The original ESP32-based M5StickC receives Bluetooth Classic reports using
Bluepad32 4.1.0 and sends newline-delimited JSON over USB at 115200 baud.
No Wi-Fi network is needed. The screen is not initialized by this firmware.

## Firmware

Install the ESP32 + Bluepad32 board package following:
https://bluepad32.readthedocs.io/en/latest/plat_arduino/

Select **M5Stick-C** in that package and upload `BalanceBridge/BalanceBridge.ino`.
With Arduino CLI and the package installed:

```sh
arduino-cli compile --fqbn esp32-bluepad32:esp32:m5stick-c hardware/balance_board/BalanceBridge
arduino-cli upload --fqbn esp32-bluepad32:esp32:m5stick-c --port /dev/cu.usbserial-DD524F7B1E hardware/balance_board/BalanceBridge
```

Uploading replaces the existing application. Preserve a full flash backup first
with esptool `read-flash 0 0x400000 original.bin`. Keep backups private: they can
contain saved credentials. A backup can be restored with `write-flash 0 original.bin`.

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
