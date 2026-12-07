#pragma once
#include <Arduino.h>
#include <SoftwareSerial.h>
class GatewayUartService {
public:
  GatewayUartService(int8_t rxPin,int8_t txPin,uint32_t baudRate);
  void begin();
  void poll(void (*lineHandler)(const String& line));
  bool isStarted()const;
private:
  SoftwareSerial _serial;
  uint32_t _baudRate;
  String _line;
  bool _discarding=false;
  bool _started=false;
};
