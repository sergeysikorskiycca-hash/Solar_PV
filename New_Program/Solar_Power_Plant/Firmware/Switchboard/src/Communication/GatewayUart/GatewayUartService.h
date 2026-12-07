#pragma once
#include <Arduino.h>
#include <SoftwareSerial.h>

class GatewayUartService {
public:
  GatewayUartService(int8_t rxPin, int8_t txPin, uint32_t baudRate);
  void begin();
  void poll(void (*lineHandler)(const String& line));
  bool send(const String& frame);
  bool isStarted() const;
  bool hasRecentData(uint32_t timeoutMs) const;
  uint32_t receivedFrameCount() const;

private:
  SoftwareSerial _serial;
  uint32_t _baudRate;
  String _line;
  uint32_t _lastRxMs = 0;
  uint32_t _receivedFrames = 0;
  bool _discarding = false;
  bool _started = false;
};
