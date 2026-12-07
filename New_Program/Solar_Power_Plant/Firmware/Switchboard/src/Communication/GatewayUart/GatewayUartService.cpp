#include "GatewayUartService.h"
#include "../../Core/DeviceIdentity.h"

GatewayUartService::GatewayUartService(int8_t rxPin, int8_t txPin, uint32_t baudRate)
  : _serial(rxPin, txPin), _baudRate(baudRate) {
  _line.reserve(SPP_MAX_FRAME_BYTES);
}

void GatewayUartService::begin() {
  _serial.begin(_baudRate);
  _started = true;
}

void GatewayUartService::poll(void (*lineHandler)(const String& line)) {
  if (!_started) return;

  while (_serial.available() > 0) {
    const char c = static_cast<char>(_serial.read());

    if (c == '\n') {
      if (!_discarding && _line.length()) {
        _lastRxMs = millis();
        ++_receivedFrames;
        if (lineHandler) lineHandler(_line);
      }
      _line = "";
      _discarding = false;
      continue;
    }

    if (c == '\r') continue;

    if (!_discarding) {
      if (_line.length() < SPP_MAX_FRAME_BYTES - 1) {
        _line += c;
      } else {
        _line = "";
        _discarding = true;
      }
    }
  }
}

bool GatewayUartService::send(const String& frame) {
  if (!_started || !frame.length()) return false;
  _serial.print(frame);
  return true;
}

bool GatewayUartService::isStarted() const {
  return _started;
}

bool GatewayUartService::hasRecentData(uint32_t timeoutMs) const {
  return _receivedFrames > 0 && (millis() - _lastRxMs <= timeoutMs);
}

uint32_t GatewayUartService::receivedFrameCount() const {
  return _receivedFrames;
}
