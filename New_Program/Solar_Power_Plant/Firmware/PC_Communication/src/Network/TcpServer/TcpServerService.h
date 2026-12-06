#pragma once
#include <Arduino.h>
#include <ESP8266WiFi.h>
#include <WiFiServer.h>
class TcpServerService {
public:
  typedef void (*LineHandler)(const String& line);
  explicit TcpServerService(uint16_t port):_server(port){}
  void begin();
  void poll(LineHandler handler);
  void send(const String& frame);
  bool hasClient() const;
private:
  WiFiServer _server;
  WiFiClient _client;
  String _line;
  bool _discarding=false;
};
