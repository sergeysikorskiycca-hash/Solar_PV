#pragma once
#include <Arduino.h>
class RouterService {
public:
  bool begin(const char* ssid,const char* password);
  void poll();
  bool isConnected() const;
  String ipAddress() const;
private:
  uint32_t _lastReconnectAttempt=0;
};
