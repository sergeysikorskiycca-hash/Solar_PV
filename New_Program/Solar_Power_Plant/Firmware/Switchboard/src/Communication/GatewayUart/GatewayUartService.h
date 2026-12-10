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
  void markValidFrame();
  uint32_t validFrameCount() const;
  uint32_t receivedFrameCount() const;
  uint32_t overflowCount() const;
  uint32_t rejectedFrameCount() const;
  uint32_t sentFrameCount() const;
  uint32_t sendFailureCount() const;

private:
  SoftwareSerial _serial;
  uint32_t _baudRate;
  int8_t _rxPin;
  int8_t _txPin;
  String _line;
  uint32_t _lastValidFrameMs = 0;
  uint32_t _validFrames = 0;
  uint32_t _receivedFrames = 0;
  uint32_t _overflowCount = 0;
  uint32_t _rejectedFrames = 0;
  uint32_t _sentFrames = 0;
  uint32_t _sendFailures = 0;
  bool _discarding = false;
  bool _started = false;
};
