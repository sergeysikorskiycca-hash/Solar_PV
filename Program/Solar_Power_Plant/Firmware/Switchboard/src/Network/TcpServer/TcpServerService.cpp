#include "TcpServerService.h"
#include "../../Core/DeviceIdentity.h"

void TcpServerService::begin() {
  _server.begin();
  _server.setNoDelay(true);
}

void TcpServerService::poll(LineHandler handler) {
  // Accept pending connections until the five client slots are occupied.
  while (true) {
    WiFiClient incoming = _server.accept();
    if (!incoming) break;

    int8_t freeSlot = -1;
    for (uint8_t i = 0; i < SPP_WIFI_MAX_CLIENTS; ++i) {
      if (!_clients[i].client || !_clients[i].client.connected()) {
        _clients[i].client.stop();
        _clients[i].line = "";
        _clients[i].discarding = false;
        freeSlot = static_cast<int8_t>(i);
        break;
      }
    }

    if (freeSlot < 0) {
      // The configured limit is reached. Refuse the extra connection without
      // disturbing any of the five active clients.
      incoming.stop();
      continue;
    }

    ClientSlot& slot = _clients[static_cast<uint8_t>(freeSlot)];
    slot.client = incoming;
    slot.connectionToken = ++_nextConnectionToken;
    if (slot.connectionToken == 0) slot.connectionToken = ++_nextConnectionToken;
    slot.client.setNoDelay(true);
  }

  for (uint8_t i = 0; i < SPP_WIFI_MAX_CLIENTS; ++i) {
    ClientSlot& slot = _clients[i];
    if (!slot.client || !slot.client.connected()) {
      slot.client.stop();
      slot.line = "";
      slot.discarding = false;
      continue;
    }

    while (slot.client.available() > 0) {
      const char c = static_cast<char>(slot.client.read());
      if (c == '\n') {
        if (!slot.discarding && slot.line.length() && handler) {
          handler(slot.line, i);
        }
        slot.line = "";
        slot.discarding = false;
        continue;
      }
      if (c == '\r') continue;

      if (!slot.discarding) {
        if (slot.line.length() < SPP_MAX_FRAME_BYTES - 1) {
          slot.line += c;
        } else {
          slot.line = "";
          slot.discarding = true;
        }
      }
    }
  }
}

void TcpServerService::sendTo(const String& frame, uint8_t clientIndex, uint32_t expectedToken) {
  if (clientIndex >= SPP_WIFI_MAX_CLIENTS || !frame.length()) return;
  ClientSlot& slot = _clients[clientIndex];
  if (expectedToken != 0 && slot.connectionToken != expectedToken) return;
  if (slot.client && slot.client.connected()) {
    slot.client.print(frame);
  }
}

uint32_t TcpServerService::connectionToken(uint8_t clientIndex) const {
  if (clientIndex >= SPP_WIFI_MAX_CLIENTS) return 0;
  return _clients[clientIndex].connectionToken;
}

void TcpServerService::sendAll(const String& frame) {
  if (!frame.length()) return;
  for (uint8_t i = 0; i < SPP_WIFI_MAX_CLIENTS; ++i) {
    ClientSlot& slot = _clients[i];
    if (slot.client && slot.client.connected()) {
      slot.client.print(frame);
    }
  }
}

bool TcpServerService::hasClient() {
  for (uint8_t i = 0; i < SPP_WIFI_MAX_CLIENTS; ++i) {
    if (_clients[i].client && _clients[i].client.connected()) return true;
  }
  return false;
}
