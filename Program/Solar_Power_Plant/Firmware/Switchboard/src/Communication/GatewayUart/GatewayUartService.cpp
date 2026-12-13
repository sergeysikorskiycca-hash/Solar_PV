#include "GatewayUartService.h"
#include "../../Core/DeviceIdentity.h"

GatewayUartService::GatewayUartService(int8_t rxPin, int8_t txPin, uint32_t baudRate)
  : _serial(rxPin, txPin), _baudRate(baudRate), _rxPin(rxPin), _txPin(txPin) {
  _line.reserve(SPP_MAX_FRAME_BYTES);
}

void GatewayUartService::begin() {
  _serial.begin(_baudRate, SWSERIAL_8N1, _rxPin, _txPin, false,
                SPP_GATEWAY_UART_RX_BUFFER_BYTES,
                SPP_GATEWAY_UART_ISR_BUFFER_ENTRIES);
  _started = static_cast<bool>(_serial);
}

void GatewayUartService::poll(void (*lineHandler)(const String& line)) {
  if (!_started) return;

  while (_serial.available() > 0) {
    const char c = static_cast<char>(_serial.read());

    if (c == '\n') {
      if (!_discarding && _line.length()) {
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
        ++_rejectedFrames;
      }
    }
  }

  if (_serial.overflow()) ++_overflowCount;
}

bool GatewayUartService::send(const String& frame) {
  if (!_started || !frame.length() || frame.length() > SPP_MAX_FRAME_BYTES) {
    ++_sendFailures;
    return false;
  }
  const size_t expected = frame.length();
  const size_t written = _serial.write(
    reinterpret_cast<const uint8_t*>(frame.c_str()), expected);
  if (written != expected) {
    ++_sendFailures;
    return false;
  }
  ++_sentFrames;
  return true;
}

bool GatewayUartService::isStarted() const {
  return _started;
}

bool GatewayUartService::hasRecentData(uint32_t timeoutMs) const {
  return _validFrames > 0 && (millis() - _lastValidFrameMs <= timeoutMs);
}

void GatewayUartService::markValidFrame() {
  _lastValidFrameMs = millis();
  ++_validFrames;
}

uint32_t GatewayUartService::validFrameCount() const {
  return _validFrames;
}

uint32_t GatewayUartService::receivedFrameCount() const {
  return _receivedFrames;
}

uint32_t GatewayUartService::overflowCount() const { return _overflowCount; }
uint32_t GatewayUartService::rejectedFrameCount() const { return _rejectedFrames; }
uint32_t GatewayUartService::sentFrameCount() const { return _sentFrames; }
uint32_t GatewayUartService::sendFailureCount() const { return _sendFailures; }
