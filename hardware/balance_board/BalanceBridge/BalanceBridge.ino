#include <Bluepad32.h>

ControllerPtr controllers[BP32_MAX_GAMEPADS] = {};

void onConnected(ControllerPtr ctl) {
  for (auto &slot : controllers) {
    if (!slot) { slot = ctl; break; }
  }
  Serial.println("{\"event\":\"connected\"}");
}

void onDisconnected(ControllerPtr ctl) {
  for (auto &slot : controllers) {
    if (slot == ctl) slot = nullptr;
  }
  Serial.println("{\"event\":\"disconnected\"}");
}

void setup() {
  Serial.begin(115200);
  BP32.setup(&onConnected, &onDisconnected);
  BP32.enableVirtualDevice(false);
  BP32.enableNewBluetoothConnections(true);
  Serial.println("{\"event\":\"ready\"}");
}

void loop() {
  if (Serial.available() && Serial.read() == 'r') {
    BP32.forgetBluetoothKeys();
    BP32.enableNewBluetoothConnections(true);
  }
  if (BP32.update()) {
    for (auto ctl : controllers) {
      if (!ctl || !ctl->isConnected() || !ctl->hasData() || !ctl->isBalanceBoard()) continue;
      Serial.printf("{\"type\":\"balance\",\"ms\":%lu,\"top_left\":%u,\"top_right\":%u,\"bottom_left\":%u,\"bottom_right\":%u}\n",
                    millis(), ctl->topLeft(), ctl->topRight(), ctl->bottomLeft(), ctl->bottomRight());
    }
  }
  delay(5);
}
