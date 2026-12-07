# Arcade Wi-Fi (M5Stack access point)

> The balance-board sketch (`hardware/balance_board/BalanceBridge`) now runs this same network too, so one
> StickC does both. Use this sketch only on a second M5 that's just the network.

Campus Wi-Fi (UGA-IoT) blocks devices from talking to each other, and some iPhone hotspots hand out a
shared placeholder address (192.0.0.4), so two Quests can't find each other on them. This sketch turns
an M5Stack (tested on an ESP32-PICO M5Stick) into a private network both headsets join.

- Network: **ViR-Arcade**, password **arcade1234**, addresses 192.168.4.x
- No internet: playing together works; lining the arcades up in the room (Meta's cloud) does not.

Flash it:

```bash
cd hardware/arcade_wifi
arduino-cli compile --fqbn m5stack:esp32:m5stack_stickc_plus ArcadeWifi
arduino-cli upload  --fqbn m5stack:esp32:m5stack_stickc_plus -p /dev/cu.usbserial-* ArcadeWifi
```
