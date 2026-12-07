// BalanceBridge: Wii Balance Boards -> M5StickC (Bluetooth, Bluepad32) -> USB serial JSON -> board_relay.py on the Mac.
// It is also the arcade's Wi-Fi: the ViR-Arcade network (password arcade1234, 192.168.4.x) that both Quests and
// the Mac join, so the headsets find each other (Bluetooth and Wi-Fi share the radio).
//
// Headsets get their board straight from the StickC over that Wi-Fi (no Mac needed), first come first served:
//   headset -> UDP 47813:  "CLAIM <id>" (every second while it wants a board), "RELEASE <id>"
//   StickC -> headset UDP 47811:  "BOARD GRANT <id> <board 1..> <boards on>" / "BOARD BUSY <id> <boards on>" /
//                                 "BOARD NONE <id>", then that board's readings "BB ms tl tr bl br";
//                                 "BOARD HELLO <boards on>" broadcast every second so headsets find it.
// A headset that stops asking for 4 s gives its board back. (board_relay.py on the Mac does the same over USB.)
//
// The StickC shows what's connected:
//   * the screen: how many boards are connected, each board's slot and the weight on it, and the last event
//     ("Board 2 connected"); "Press SYNC" when there are none;
//   * the red LED: blinks once per connected board every 2 seconds (no blink = no board).
// The same events go over USB as JSON lines, with the count: {"event":"connected","board":1,"boards":2}.
//
// Each board keeps its slot while connected; the slot number is its "board" in every reading (0, 1, ...),
// so the Mac relay can give each headset its own board.

#include <Bluepad32.h>
#include <WiFi.h>
#include <WiFiUdp.h>
#include <esp_coexist.h>

// The screen needs the M5Unified library (Arduino Library Manager: M5Unified, which brings M5GFX).
// Without it, set HAS_SCREEN to 0: the LED and the USB log still work.
#define HAS_SCREEN 1
#if HAS_SCREEN
#include <M5Unified.h>
#endif

const char* WIFI_NAME = "ViR-Arcade";
const char* WIFI_PASS = "arcade1234";  // 8+ characters
int lastHeadsets = -1;
const uint16_t HEADSET_PORT = 47811, CLAIM_PORT = 47813;
WiFiUDP udp;
String owner[BP32_MAX_GAMEPADS];                 // headset id that has each board ("" = free)
IPAddress ownerIp[BP32_MAX_GAMEPADS];
unsigned long ownerSeenMs[BP32_MAX_GAMEPADS] = {};
unsigned long lastDataMs[BP32_MAX_GAMEPADS] = {};
unsigned long lastHelloMs = 0;
// Searching for new boards hogs the radio the Wi-Fi shares, so it only runs when needed: the first minute after
// power-on, whenever no board is connected, and for a minute after you press button A (the big front button).
// Boards already paired reconnect by themselves without it.
unsigned long pairingUntil = 60000;
bool pairingOn = true;
// Over Wi-Fi each headset gets its board's newest reading at most every 33 ms: one small packet, never a backlog
// (a packet per reading, ~100/s, swamped the radio it shares with Bluetooth: seconds of delay)
const unsigned long SEND_EVERY_MS = 33;
unsigned long lastSentMs[BP32_MAX_GAMEPADS] = {};
bool pending[BP32_MAX_GAMEPADS] = {};
uint16_t latest[BP32_MAX_GAMEPADS][4];

const int LED_PIN = 10;  // M5StickC red LED (on when LOW)

ControllerPtr controllers[BP32_MAX_GAMEPADS] = {};
uint32_t load[BP32_MAX_GAMEPADS] = {};  // last total of the four sensors, per board (for the screen)
String lastEvent = "Starting...";
bool screenDirty = true;
unsigned long lastStatusMs = 0, lastDrawMs = 0;

int boardCount() {
  int n = 0;
  for (auto ctl : controllers)
    if (ctl && ctl->isConnected() && ctl->isBalanceBoard()) n++;
  return n;
}

int controllerCount() {
  int n = 0;
  for (auto ctl : controllers)
    if (ctl && ctl->isConnected()) n++;
  return n;
}

// ---- Handing boards to headsets over Wi-Fi

bool boardLive(int i, unsigned long now) {
  auto ctl = controllers[i];
  return ctl && ctl->isConnected() && ctl->isBalanceBoard() && now - lastDataMs[i] < 3000;
}

int liveCount(unsigned long now) {
  int n = 0;
  for (int i = 0; i < BP32_MAX_GAMEPADS; i++) if (boardLive(i, now)) n++;
  return n;
}

void freeBoard(int i, const char* why) {
  if (owner[i].length() == 0) return;
  Serial.printf("{\"event\":\"released\",\"board\":%d,\"headset\":\"%s\",\"why\":\"%s\"}\n", i, owner[i].c_str(), why);
  lastEvent = "Board " + String(i + 1) + " free";
  screenDirty = true;
  owner[i] = "";
}

void expireOwners(unsigned long now) {
  for (int i = 0; i < BP32_MAX_GAMEPADS; i++) {
    if (owner[i].length() == 0) continue;
    if (!boardLive(i, now)) freeBoard(i, "board off");
    else if (now - ownerSeenMs[i] > 4000) freeBoard(i, "headset gone");
  }
}

void sendTo(IPAddress ip, const String& line) {
  udp.beginPacket(ip, HEADSET_PORT);
  udp.print(line);
  udp.print('\n');
  udp.endPacket();
}

void handleRequest(const String& line, IPAddress from, unsigned long now) {
  int sp = line.indexOf(' ');
  if (sp < 0) return;
  String cmd = line.substring(0, sp), who = line.substring(sp + 1);
  who.trim();
  if (who.length() == 0 || who.length() > 40) return;
  if (cmd == "RELEASE") {
    for (int i = 0; i < BP32_MAX_GAMEPADS; i++) if (owner[i] == who) freeBoard(i, "headset left");
    return;
  }
  if (cmd != "CLAIM") return;
  expireOwners(now);
  int live = liveCount(now);
  for (int i = 0; i < BP32_MAX_GAMEPADS; i++)
    if (owner[i] == who) {
      ownerSeenMs[i] = now;
      ownerIp[i] = from;
      sendTo(from, "BOARD GRANT " + who + " " + String(i + 1) + " " + String(live));
      return;
    }
  if (live == 0) { sendTo(from, "BOARD NONE " + who); return; }
  for (int i = 0; i < BP32_MAX_GAMEPADS; i++)
    if (boardLive(i, now) && owner[i].length() == 0) {
      owner[i] = who;
      ownerIp[i] = from;
      ownerSeenMs[i] = now;
      Serial.printf("{\"event\":\"claimed\",\"board\":%d,\"headset\":\"%s\",\"ip\":\"%s\"}\n", i, who.c_str(), from.toString().c_str());
      lastEvent = "Board " + String(i + 1) + " -> headset";
      screenDirty = true;
      sendTo(from, "BOARD GRANT " + who + " " + String(i + 1) + " " + String(live));
      return;
    }
  sendTo(from, "BOARD BUSY " + who + " " + String(live));
}

void sendReadings(unsigned long now) {
  for (int i = 0; i < BP32_MAX_GAMEPADS; i++) {
    if (!pending[i] || owner[i].length() == 0 || now - lastSentMs[i] < SEND_EVERY_MS) continue;
    pending[i] = false;
    lastSentMs[i] = now;
    char line[64];
    snprintf(line, sizeof(line), "BB %lu %u %u %u %u", now, latest[i][0], latest[i][1], latest[i][2], latest[i][3]);
    sendTo(ownerIp[i], line);
  }
}

void serveHeadsets(unsigned long now) {
  sendReadings(now);
  int size;
  while ((size = udp.parsePacket()) > 0) {
    char buf[128];
    int n = udp.read(buf, sizeof(buf) - 1);
    if (n <= 0) continue;
    buf[n] = 0;
    String text(buf);
    IPAddress from = udp.remoteIP();
    int start = 0;
    while (start < (int)text.length()) {
      int end = text.indexOf('\n', start);
      if (end < 0) end = text.length();
      String line = text.substring(start, end);
      line.trim();
      if (line.length()) handleRequest(line, from, now);
      start = end + 1;
    }
  }
  if (now - lastHelloMs > 1000) {
    lastHelloMs = now;
    expireOwners(now);
    sendTo(IPAddress(192, 168, 4, 255), "BOARD HELLO " + String(liveCount(now)));
  }
}

void onConnected(ControllerPtr ctl) {
  int board = -1;
  for (int i = 0; i < BP32_MAX_GAMEPADS; i++) {
    if (!controllers[i]) { controllers[i] = ctl; board = i; break; }
  }
  bool isBoard = ctl->isBalanceBoard();
  Serial.printf("{\"event\":\"connected\",\"board\":%d,\"balance_board\":%s,\"boards\":%d}\n",
                board, isBoard ? "true" : "false", boardCount());
  lastEvent = isBoard ? "Board " + String(board + 1) + " connected" : "Not a board: slot " + String(board + 1);
  screenDirty = true;
}

void onDisconnected(ControllerPtr ctl) {
  int board = -1;
  for (int i = 0; i < BP32_MAX_GAMEPADS; i++) {
    if (controllers[i] == ctl) { controllers[i] = nullptr; load[i] = 0; board = i; }
  }
  Serial.printf("{\"event\":\"disconnected\",\"board\":%d,\"boards\":%d}\n", board, boardCount());
  lastEvent = "Board " + String(board + 1) + " disconnected";
  screenDirty = true;
}

void drawScreen() {
#if HAS_SCREEN
  auto &d = M5.Display;
  int n = boardCount();
  d.startWrite();
  d.fillScreen(TFT_BLACK);
  d.setTextSize(1);
  d.setTextColor(TFT_CYAN, TFT_BLACK);
  d.setCursor(2, 2);
  d.printf("WiFi %s  %d dev", WIFI_NAME, WiFi.softAPgetStationNum());
  d.setTextSize(2);
  d.setTextColor(n > 0 ? TFT_GREEN : TFT_YELLOW, TFT_BLACK);
  d.setCursor(2, 14);
  d.printf("%d board%s", n, n == 1 ? "" : "s");
  d.setTextSize(1);
  int y = 34;
  if (pairingOn && n > 0) {
    d.setTextColor(TFT_YELLOW, TFT_BLACK);
    d.setCursor(100, 18);
    d.print("PAIRING");
  } else if (n > 0) {
    d.setTextColor(TFT_DARKGREY, TFT_BLACK);
    d.setCursor(100, 18);
    d.print("A: pair+");
  }
  if (n == 0) {
    d.setTextColor(TFT_YELLOW, TFT_BLACK);
    d.setCursor(2, y);
    d.print("Press red SYNC in the");
    d.setCursor(2, y + 10);
    d.print("board's battery door");
    y += 22;
  } else {
    for (int i = 0; i < BP32_MAX_GAMEPADS; i++) {
      auto ctl = controllers[i];
      if (!ctl || !ctl->isConnected() || !ctl->isBalanceBoard()) continue;
      d.setTextColor(TFT_WHITE, TFT_BLACK);
      d.setCursor(2, y);
      d.printf("#%d", i + 1);
      // A bar for the weight on it (raw sensor units; full bar ~ a grown-up)
      int w = (int)min<uint32_t>(load[i] / 40, 120);
      d.drawRect(22, y, 122, 8, TFT_DARKGREY);
      d.fillRect(23, y + 1, w, 6, TFT_GREEN);
      y += 11;
      if (y > 60) break;
    }
  }
  d.setTextColor(TFT_MAGENTA, TFT_BLACK);
  d.setCursor(2, 70);
  d.print(lastEvent);
  d.endWrite();
#endif
}

void blinkLed(unsigned long now) {
  // Every 2 s: one 150 ms blink per connected board
  int n = boardCount();
  unsigned long t = now % 2000;
  bool on = false;
  for (int i = 0; i < n; i++)
    if (t >= (unsigned long)i * 300 && t < (unsigned long)i * 300 + 150) on = true;
  digitalWrite(LED_PIN, on ? LOW : HIGH);
}

// The arcade's Wi-Fi network. Bluetooth is on too, so the radio keeps Wi-Fi modem sleep (required for sharing).
void startWifi() {
  WiFi.mode(WIFI_AP);
  WiFi.softAPConfig(IPAddress(192, 168, 4, 1), IPAddress(192, 168, 4, 1), IPAddress(255, 255, 255, 0));
  WiFi.softAP(WIFI_NAME, WIFI_PASS, 6 /*channel*/, 0 /*visible*/, 4 /*max clients*/);
  Serial.printf("{\"event\":\"wifi\",\"name\":\"%s\",\"ip\":\"%s\",\"devices\":0}\n", WIFI_NAME, WiFi.softAPIP().toString().c_str());
  udp.begin(CLAIM_PORT);
  esp_coex_preference_set(ESP_COEX_PREFER_WIFI);  // the headsets' traffic first; the board's reports cope
}

void setup() {
#if HAS_SCREEN
  auto cfg = M5.config();
  cfg.serial_baudrate = 115200;
  M5.begin(cfg);
  M5.Display.setRotation(1);  // landscape, 160 x 80
#else
  Serial.begin(115200);
#endif
  pinMode(LED_PIN, OUTPUT);
  digitalWrite(LED_PIN, HIGH);
  startWifi();
  BP32.setup(&onConnected, &onDisconnected);
  BP32.enableVirtualDevice(false);
  BP32.enableNewBluetoothConnections(true);  // stays on: a second board can pair any time
  Serial.println("{\"event\":\"ready\",\"boards\":0}");
  lastEvent = "Ready: press SYNC";
}

void loop() {
  if (Serial.available() && Serial.peek() == 'p') { Serial.read(); pairingUntil = millis() + 60000; }
  if (Serial.available() && Serial.read() == 'r') {
    BP32.forgetBluetoothKeys();
    BP32.enableNewBluetoothConnections(true);
    lastEvent = "Pairing reset";
    screenDirty = true;
  }
  if (BP32.update()) {
    for (int i = 0; i < BP32_MAX_GAMEPADS; i++) {
      auto ctl = controllers[i];
      if (!ctl || !ctl->isConnected() || !ctl->hasData() || !ctl->isBalanceBoard()) continue;
      load[i] = (uint32_t)ctl->topLeft() + ctl->topRight() + ctl->bottomLeft() + ctl->bottomRight();
      lastDataMs[i] = millis();
      latest[i][0] = ctl->topLeft(); latest[i][1] = ctl->topRight();
      latest[i][2] = ctl->bottomLeft(); latest[i][3] = ctl->bottomRight();
      pending[i] = true;
      Serial.printf("{\"type\":\"balance\",\"board\":%d,\"ms\":%lu,\"top_left\":%u,\"top_right\":%u,\"bottom_left\":%u,\"bottom_right\":%u}\n",
                    i, millis(), ctl->topLeft(), ctl->topRight(), ctl->bottomLeft(), ctl->bottomRight());
    }
  }
  unsigned long now = millis();
  if (now - lastStatusMs > 5000) {  // a heartbeat with the count, for the relay's log
    lastStatusMs = now;
    Serial.printf("{\"event\":\"status\",\"boards\":%d,\"controllers\":%d}\n", boardCount(), controllerCount());
  }
  serveHeadsets(now);
#if HAS_SCREEN
  M5.update();
  if (M5.BtnA.wasPressed()) { pairingUntil = now + 60000; lastEvent = "Pairing: press SYNC"; screenDirty = true; }
#endif
  bool wantPairing = boardCount() == 0 || now < pairingUntil;
  if (wantPairing != pairingOn) {
    pairingOn = wantPairing;
    BP32.enableNewBluetoothConnections(pairingOn);
    Serial.printf("{\"event\":\"pairing\",\"on\":%s}\n", pairingOn ? "true" : "false");
    screenDirty = true;
  }
  int headsets = WiFi.softAPgetStationNum();
  if (headsets != lastHeadsets) {
    lastHeadsets = headsets;
    Serial.printf("{\"event\":\"wifi\",\"name\":\"%s\",\"devices\":%d}\n", WIFI_NAME, headsets);
    lastEvent = String(headsets) + " on Wi-Fi";
    screenDirty = true;
  }
  if (screenDirty || now - lastDrawMs > 500) {  // weights change all the time: redraw twice a second
    screenDirty = false;
    lastDrawMs = now;
    drawScreen();
  }
  blinkLed(now);
  delay(5);
}
