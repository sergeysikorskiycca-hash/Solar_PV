#pragma once
#include <Arduino.h>
#include <WiFiUdp.h>
class DiscoveryService {
public:
  bool begin(uint16_t port);
  void poll(const char* deviceId,const char* model,const char* firmware,uint16_t tcpPort,const char* wifiMode);
private:
  WiFiUDP _udp;
};
