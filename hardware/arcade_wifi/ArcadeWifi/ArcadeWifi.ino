// ViR Arcade Wi-Fi: turns an M5Stack (M5StickC / Plus / Plus2, Atom, Core...) into a tiny Wi-Fi network
// that both Quests join, so the two headsets can find each other (no campus Wi-Fi or phone hotspot needed).
// No internet: playing together works; lining the two arcades up in the room needs Meta's cloud, so it won't.
#include <WiFi.h>
#include <esp_wifi.h>
#include <M5Unified.h>

const char* NAME = "ViR-Arcade";
const char* PASS = "arcade1234";   // 8+ characters

int lastCount = -1;

void draw(int count) {
  auto& d = M5.Display;
  if (d.width() == 0) return;          // boards without a screen
  d.fillScreen(TFT_BLACK);
  d.setRotation(d.width() < d.height() ? 1 : d.getRotation());
  d.setTextColor(TFT_MAGENTA); d.setTextSize(2); d.setCursor(4, 4);  d.println("ViR ARCADE");
  d.setTextColor(TFT_CYAN);    d.setTextSize(1); d.setCursor(4, 26); d.printf("Wi-Fi: %s\n", NAME);
  d.setCursor(4, 38); d.printf("Pass:  %s\n", PASS);
  d.setTextColor(count >= 2 ? TFT_GREEN : TFT_YELLOW); d.setTextSize(2); d.setCursor(4, 54);
  d.printf("%d headset%s", count, count == 1 ? "" : "s");
}

void setup() {
  auto cfg = M5.config();
  M5.begin(cfg);                       // also keeps StickC Plus2 powered on
  Serial.begin(115200);
  WiFi.mode(WIFI_AP);
  WiFi.softAPConfig(IPAddress(192, 168, 4, 1), IPAddress(192, 168, 4, 1), IPAddress(255, 255, 255, 0));
  WiFi.softAP(NAME, PASS, 6 /*channel*/, 0 /*visible*/, 4 /*max clients*/);
  WiFi.setSleep(false);                // lowest latency for the game packets
  esp_wifi_set_ps(WIFI_PS_NONE);
  Serial.printf("[ArcadeWifi] up: %s at %s\n", NAME, WiFi.softAPIP().toString().c_str());
  draw(0);
}

void loop() {
  M5.update();
  int count = WiFi.softAPgetStationNum();
  if (count != lastCount) {
    lastCount = count;
    Serial.printf("[ArcadeWifi] %d headset(s) connected\n", count);
    draw(count);
  }
  delay(250);
}
