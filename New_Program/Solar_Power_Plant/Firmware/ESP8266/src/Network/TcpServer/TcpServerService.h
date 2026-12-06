#pragma once
#include <Arduino.h>
#include <ESP8266WiFi.h>
#include <WiFiServer.h>
class TcpServerService {
public:
  typedef void (*LineHandler)(const String& line);
  TcpServerService():_server(8765){}
  void begin(uint16_t port);
  void poll(LineHandler handler);
  void send(const String& frame);
  bool hasClient() const;
private:
  WiFiServer _server;
  WiFiClient _client;
  String _line;
  bool _discarding=false;
};
