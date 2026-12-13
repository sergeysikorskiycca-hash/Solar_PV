#pragma once
#include <Arduino.h>
#include <ESP8266WiFi.h>
#include <WiFiServer.h>
#include "../../Core/DeviceIdentity.h"

class TcpServerService {
public:
  typedef void (*LineHandler)(const String& line, uint8_t clientIndex);

  explicit TcpServerService(uint16_t port) : _server(port) {}

  void begin();
  void poll(LineHandler handler);
  void sendTo(const String& frame, uint8_t clientIndex, uint32_t expectedToken = 0);
  uint32_t connectionToken(uint8_t clientIndex) const;
  void sendAll(const String& frame);
  bool hasClient();

private:
  struct ClientSlot {
    WiFiClient client;
    String line;
    bool discarding = false;
    uint32_t connectionToken = 0;
  };

  WiFiServer _server;
  ClientSlot _clients[SPP_WIFI_MAX_CLIENTS];
  uint32_t _nextConnectionToken = 0;
};
