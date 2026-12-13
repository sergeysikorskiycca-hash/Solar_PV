#include <Arduino.h>
#include <ESP8266WiFi.h>
#include <ArduinoJson.h>
#include <string.h>
#include <math.h>
#include "App.h"
#include "Core/DeviceIdentity.h"
#include "Drivers/DS3231/Ds3231Rtc.h"
#include "Communication/Protocol/ProtocolV1.h"
#include "Communication/USB/UsbSerialService.h"
#include "Communication/GatewayUart/GatewayUartService.h"
#include "Network/AccessPoint/AccessPointService.h"
#include "Network/Router/RouterService.h"
#include "Network/Discovery/DiscoveryService.h"
#include "Network/TcpServer/TcpServerService.h"

#if __has_include("../config.h")
#include "../config.h"
#else
#error "The config.h file is missing in the Switchboard sketch folder"
#endif
#ifndef SPP_AP_PASSWORD
#error "SPP_AP_PASSWORD is required in Switchboard/config.h"
#endif
#ifndef SPP_WIFI_MODE
#define SPP_WIFI_MODE "AP"
#endif
#ifndef SPP_WIFI_SSID
#define SPP_WIFI_SSID ""
#endif
#ifndef SPP_WIFI_PASSWORD
#define SPP_WIFI_PASSWORD ""
#endif

namespace {
enum class InputTransport : uint8_t { Usb, Tcp };
Ds3231Rtc rtc;
UsbSerialService usb;
GatewayUartService gatewayUart(SPP_GATEWAY_UART_RX_PIN, SPP_GATEWAY_UART_TX_PIN, SPP_GATEWAY_UART_BAUD);
AccessPointService accessPoint;
RouterService router;
DiscoveryService discovery;
TcpServerService tcp(SPP_TCP_PORT);

String deviceId;
uint32_t sequenceNumber = 0;
uint32_t gatewayRequestSequence = 0;
uint32_t lastTimeFrame = 0;
uint32_t lastStatusFrame = 0;
uint32_t lastGatewayRequest = 0;
bool networkStarted = false;
bool gatewayCommunicationEnabled = true;
char handledCommandIds[8][65] = {};
uint8_t handledCommandIndex = 0;

struct PendingGatewayRoute {
  char requestId[65] = {};
  InputTransport target = InputTransport::Usb;
  uint8_t clientIndex = 0;
  uint32_t clientToken = 0;
  bool active = false;
};
PendingGatewayRoute pendingGatewayRoutes[8];
uint8_t pendingGatewayRouteIndex = 0;

String wifiMode() { return String(SPP_WIFI_MODE); }

String currentIp() {
  return wifiMode() == "AP" ? accessPoint.ipAddress() : router.ipAddress();
}

String timestampUtc(bool& qualityValid) {
  String reading;
  qualityValid = false;
  if (!rtc.readUtc(reading, qualityValid) || !qualityValid) return SPP_RTC_INVALID_TIMESTAMP;
  return reading;
}

String createFrame(const char* type, JsonVariantConst payload, const String& timestamp) {
  return ProtocolV1::encode(type, deviceId.c_str(), sequenceNumber++, timestamp, payload);
}

void transmit(const String& frame, InputTransport target, bool broadcast,
              uint8_t clientIndex = 0, uint32_t clientToken = 0) {
  if (!frame.length()) return;
  if (broadcast || target == InputTransport::Usb) usb.send(frame);
  if (broadcast) tcp.sendAll(frame);
  else if (target == InputTransport::Tcp) tcp.sendTo(frame, clientIndex, clientToken);
}

void sendTime();

void sendIdentification(InputTransport target, uint8_t clientIndex) {
  StaticJsonDocument<512> payload;
  payload["protocol_version"] = SPP_PROTOCOL_VERSION;
  payload["model"] = SPP_DEVICE_MODEL;
  payload["firmware_version"] = SPP_FIRMWARE_VERSION;
  JsonArray capabilities = payload.createNestedArray("capabilities");
  capabilities.add("rtc_ds3231");
  capabilities.add("rtc_set_utc");
  capabilities.add("telemetry_relay");
  capabilities.add("gateway_uart");
  capabilities.add("gateway_requests");
  capabilities.add("usb_serial");
  capabilities.add("wifi_ap");
  capabilities.add("wifi_sta");
  capabilities.add("udp_discovery");
  capabilities.add("tcp");
  capabilities.add("multi_client_wifi");
  bool quality = false;
  const String stamp = timestampUtc(quality);
  transmit(createFrame("IDENTIFICATION_RESPONSE", payload.as<JsonVariantConst>(), stamp), target, false, clientIndex);
}

void sendResponse(const String& requestId, bool success, const char* errorCode,
                  const char* message, InputTransport target, uint8_t clientIndex) {
  StaticJsonDocument<384> payload;
  payload["request_id"] = requestId;
  payload["result"] = success ? "success" : "error";
  payload["error_code"] = success ? "" : errorCode;
  payload["message"] = message;
  bool quality = false;
  const String stamp = timestampUtc(quality);
  transmit(createFrame("RESPONSE", payload.as<JsonVariantConst>(), stamp), target, false, clientIndex);
}

bool wasCommandHandled(const char* id) {
  for (uint8_t i = 0; i < 8; ++i)
    if (handledCommandIds[i][0] && strcmp(handledCommandIds[i], id) == 0) return true;
  return false;
}

void rememberCommand(const char* id) {
  strncpy(handledCommandIds[handledCommandIndex], id, 64);
  handledCommandIds[handledCommandIndex][64] = '\0';
  handledCommandIndex = static_cast<uint8_t>((handledCommandIndex + 1) % 8);
}

void rememberGatewayRoute(const String& requestId, InputTransport target, uint8_t clientIndex, uint32_t clientToken) {
  for (uint8_t i = 0; i < 8; ++i) {
    if (pendingGatewayRoutes[i].active &&
        requestId == pendingGatewayRoutes[i].requestId) {
      pendingGatewayRoutes[i].target = target;
      pendingGatewayRoutes[i].clientIndex = clientIndex;
      pendingGatewayRoutes[i].clientToken = clientToken;
      return;
    }
  }

  PendingGatewayRoute& route = pendingGatewayRoutes[pendingGatewayRouteIndex];
  requestId.toCharArray(route.requestId, sizeof(route.requestId));
  route.target = target;
  route.clientIndex = clientIndex;
  route.clientToken = clientToken;
  route.active = true;
  pendingGatewayRouteIndex = static_cast<uint8_t>((pendingGatewayRouteIndex + 1) % 8);
}

bool takeGatewayRoute(const char* requestId, InputTransport& target, uint8_t& clientIndex, uint32_t& clientToken) {
  if (!requestId || !requestId[0]) return false;
  for (uint8_t i = 0; i < 8; ++i) {
    PendingGatewayRoute& route = pendingGatewayRoutes[i];
    if (route.active && strcmp(route.requestId, requestId) == 0) {
      target = route.target;
      clientIndex = route.clientIndex;
      clientToken = route.clientToken;
      route.active = false;
      route.requestId[0] = '\0';
      return true;
    }
  }
  return false;
}

bool sendGatewayCommand(const char* command, JsonVariantConst extraPayload,
                        const String& requestId, InputTransport source, uint8_t clientIndex) {
  if (!gatewayCommunicationEnabled) return false;
  StaticJsonDocument<256> payload;
  payload["command"] = command;
  payload["request_id"] = requestId;
  if (!extraPayload.isNull()) {
    for (JsonPairConst item : extraPayload.as<JsonObjectConst>()) {
      payload[item.key()] = item.value();
    }
  }

  bool quality = false;
  const String stamp = timestampUtc(quality);
  const String frame = ProtocolV1::encode(
    "COMMAND", "esp8266-gateway", gatewayRequestSequence++, stamp,
    payload.as<JsonVariantConst>());
  if (!gatewayUart.send(frame)) return false;
  rememberGatewayRoute(requestId, source, clientIndex,
      source == InputTransport::Tcp ? tcp.connectionToken(clientIndex) : 0);
  return true;
}

void handleCommand(DynamicJsonDocument& decoded, InputTransport source, uint8_t clientIndex) {
  const char* messageId = decoded["id"] | "";
  const char* command = decoded["payload"]["command"] | "";
  const String requestId(messageId);

  if (!messageId[0] || !command[0]) {
    sendResponse(requestId, false, "INVALID_COMMAND",
                 "Не указаны ID сообщения или команда.", source, clientIndex);
    return;
  }
  const bool repeatedRequest = wasCommandHandled(messageId);
  // SENSOR_CALIBRATION retries deliberately reuse the original request ID.
  // Forward them to Gateway so the sensor can return its persisted result
  // without applying the same calibration twice.
  if (repeatedRequest && strcmp(command, "SENSOR_CALIBRATION") != 0) {
    sendResponse(requestId, false, "DUPLICATE_REQUEST",
                 "Повторная команда не выполнялась.", source, clientIndex);
    return;
  }
  if (!repeatedRequest) rememberCommand(messageId);

  if (strcmp(command, "GATEWAY_LINK_CONTROL") == 0) {
    if (!decoded["payload"]["enabled"].is<bool>()) {
      sendResponse(requestId, false, "INVALID_GATEWAY_LINK_CONTROL",
                   "Для управления связью Gateway требуется логическое поле enabled.", source, clientIndex);
      return;
    }
    gatewayCommunicationEnabled = decoded["payload"]["enabled"].as<bool>();
    if (gatewayCommunicationEnabled) {
      lastGatewayRequest = millis() - 1000UL;
    }
    sendResponse(requestId, true, "",
        gatewayCommunicationEnabled
            ? "Обмен с Gateway разрешён. Ожидается подтверждённый ответ шлюза."
            : "Обмен Switchboard ↔ Gateway приостановлен по команде Windows.",
        source, clientIndex);
    return;
  }

  if (strcmp(command, "SENSOR_LINK_CONTROL") == 0) {
    const int sensorId = decoded["payload"]["sensor_id"] | 0;
    if (sensorId < 1 || sensorId > 2 ||
        !decoded["payload"]["enabled"].is<bool>()) {
      sendResponse(requestId, false, "INVALID_SENSOR_LINK_CONTROL",
                   "Укажите ID датчика 1 или 2 и логическое поле enabled.", source, clientIndex);
      return;
    }
    StaticJsonDocument<64> extra;
    extra["sensor_id"] = sensorId;
    extra["enabled"] = decoded["payload"]["enabled"].as<bool>();
    if (!sendGatewayCommand("SENSOR_LINK_CONTROL", extra.as<JsonVariantConst>(), requestId, source, clientIndex)) {
      sendResponse(requestId, false, "GATEWAY_UART_UNAVAILABLE",
                   "Не удалось передать команду управления датчиком шлюзу.", source, clientIndex);
      return;
    }
    sendResponse(requestId, true, "",
                 "Кадр отправлен UART-передатчиком коммутатора. Удалённое получение ещё не подтверждено; ожидается ответ датчика.",
                 source, clientIndex);
    return;
  }

  if (strcmp(command, "RTC_SET") == 0) {
    const char* utc = decoded["payload"]["utc"] | "";
    if (!utc[0]) {
      sendResponse(requestId, false, "INVALID_VALUE",
                   "Для RTC_SET требуется поле utc в формате ISO-8601 UTC.", source, clientIndex);
      return;
    }
    if (!rtc.writeUtc(String(utc))) {
      sendResponse(requestId, false, "RTC_WRITE_FAILED",
                   "DS3231 не принял время или проверка записи завершилась ошибкой.", source, clientIndex);
      return;
    }
    sendResponse(requestId, true, "", "Дата и время записаны в DS3231 и проверены повторным чтением.", source, clientIndex);
    sendTime();
    return;
  }

  if (strcmp(command, "SENSOR_OTA") == 0) {
    const int sensorId = decoded["payload"]["sensor_id"] | 0;
    if (sensorId < 1 || sensorId > 2) {
      sendResponse(requestId, false, "INVALID_SENSOR_ID", "Допустимы ID датчиков 1 и 2.", source, clientIndex);
      return;
    }
    StaticJsonDocument<64> extra;
    extra["sensor_id"] = sensorId;
    if (!sendGatewayCommand("SENSOR_OTA", extra.as<JsonVariantConst>(), requestId, source, clientIndex)) {
      sendResponse(requestId, false, "GATEWAY_UART_UNAVAILABLE", "Не удалось передать команду шлюзу по UART.", source, clientIndex);
      return;
    }
    sendResponse(requestId, true, "", "Команда OTA передана шлюзу. Результат отправки датчику придёт отдельно.", source, clientIndex);
    return;
  }

  if (strcmp(command, "SENSOR_CALIBRATION") == 0) {
    const int sensorId = decoded["payload"]["sensor_id"] | 0;
    const float currentFactor = decoded["payload"]["current_factor"] | NAN;
    const float voltageFactor = decoded["payload"]["voltage_factor"] | NAN;
    if (sensorId < 1 || sensorId > 2 || !isfinite(currentFactor) ||
        !isfinite(voltageFactor) || currentFactor <= 0.0f || voltageFactor <= 0.0f) {
      sendResponse(requestId, false, "INVALID_CALIBRATION",
                   "Укажите ID датчика 1 или 2 и положительные коэффициенты калибровки.", source, clientIndex);
      return;
    }
    StaticJsonDocument<128> extra;
    extra["sensor_id"] = sensorId;
    extra["current_factor"] = currentFactor;
    extra["voltage_factor"] = voltageFactor;
    if (!sendGatewayCommand("SENSOR_CALIBRATION", extra.as<JsonVariantConst>(), requestId, source, clientIndex)) {
      sendResponse(requestId, false, "GATEWAY_UART_UNAVAILABLE", "Не удалось передать команду шлюзу по UART.", source, clientIndex);
      return;
    }
    sendResponse(requestId, true, "", "Кадр отправлен UART-передатчиком коммутатора. Ожидается ответ Gateway и окончательное подтверждение записи EEPROM от датчика.", source, clientIndex);
    return;
  }

  if (strcmp(command, "PING") == 0) {
    StaticJsonDocument<16> extra;
    if (!sendGatewayCommand("PING", extra.as<JsonVariantConst>(), requestId, source, clientIndex)) {
      sendResponse(requestId, false, "GATEWAY_UART_UNAVAILABLE",
                   "Не удалось передать запрос PING шлюзу по UART.", source, clientIndex);
      return;
    }
    sendResponse(requestId, true, "", "Запрос PING передан шлюзу. Ожидается ответ Gateway.", source, clientIndex);
    return;
  }

  sendResponse(requestId, false, "UNSUPPORTED_COMMAND",
               "Эта команда пока не поддерживается прошивкой.", source, clientIndex);
}

void handleIncoming(const String& line, InputTransport source, uint8_t clientIndex = 0) {
  DynamicJsonDocument decoded(SPP_JSON_DOCUMENT_CAPACITY);
  String type;
  if (!ProtocolV1::decode(line, decoded, type)) return;
  const char* target = decoded["device"] | "";
  if (strcmp(target, "broadcast") != 0 && strcmp(target, deviceId.c_str()) != 0) return;
  if (type == "IDENTIFY") { sendIdentification(source, clientIndex); return; }
  if (type == "COMMAND") handleCommand(decoded, source, clientIndex);
}

void handleGatewayFrame(const String& line) {
  if (!gatewayCommunicationEnabled) return;
  DynamicJsonDocument decoded(SPP_JSON_DOCUMENT_CAPACITY);
  String type;
  if (!ProtocolV1::decode(line, decoded, type)) return;

  const char* sourceDevice = decoded["device"] | "";
  if (strcmp(sourceDevice, "esp8266-gateway") != 0) return;

  bool quality = false;
  const String stamp = timestampUtc(quality);

  if (type == "TELEMETRY") {
    if (!decoded["payload"]["measurements"].is<JsonArrayConst>()) return;
    gatewayUart.markValidFrame();

    DynamicJsonDocument payload(SPP_JSON_DOCUMENT_CAPACITY);
    payload.set(decoded["payload"]);

    // The frame timestamp is authoritative for every measurement.
    // Windows supports this compact representation and legacy per-item timestamps.
    transmit(createFrame("TELEMETRY", payload.as<JsonVariantConst>(), stamp),
             InputTransport::Usb, true);
    return;
  }

  if (type == "RESPONSE") {
    gatewayUart.markValidFrame();
    DynamicJsonDocument payload(512);
    payload.set(decoded["payload"]);
    InputTransport responseTarget = InputTransport::Usb;
    uint8_t responseClientIndex = 0;
    uint32_t responseClientToken = 0;
    const char* requestId = decoded["payload"]["request_id"] | "";
    if (takeGatewayRoute(requestId, responseTarget, responseClientIndex, responseClientToken)) {
      transmit(createFrame("GATEWAY_RESPONSE", payload.as<JsonVariantConst>(), stamp),
               responseTarget, false, responseClientIndex, responseClientToken);
    } else {
      // Preserve visibility of unsolicited Gateway responses without losing the frame.
      transmit(createFrame("GATEWAY_RESPONSE", payload.as<JsonVariantConst>(), stamp),
               InputTransport::Usb, true);
    }
  }
}

void sendGatewayTelemetryRequest() {
  if (!gatewayCommunicationEnabled) return;
  StaticJsonDocument<96> payload;
  payload["command"] = "GET_TELEMETRY";
  bool quality = false;
  const String stamp = timestampUtc(quality);
  const String frame = ProtocolV1::encode(
    "REQUEST", "esp8266-gateway", gatewayRequestSequence++, stamp,
    payload.as<JsonVariantConst>());
  gatewayUart.send(frame);
}

void sendTime() {
  String reading;
  bool quality = false;
  const bool readable = rtc.readUtc(reading, quality);
  const String stamp = readable && quality ? reading : SPP_RTC_INVALID_TIMESTAMP;
  StaticJsonDocument<256> payload;
  payload["source"] = "DS3231";
  payload["quality"] = readable && quality ? "valid" : "invalid";
  if (readable) {
    payload["rtc_reading_utc"] = reading;
    if (quality) payload["rtc_utc"] = reading;
  }
  transmit(createFrame("TIME", payload.as<JsonVariantConst>(), stamp),
           InputTransport::Usb, true);
}

void sendStatus() {
  bool quality = false;
  const String stamp = timestampUtc(quality);
  StaticJsonDocument<768> payload;
  payload["uptime_seconds"] = millis() / 1000;
  payload["wifi_mode"] = wifiMode();
  payload["wifi_state"] = wifiMode() == "AP" ? "connected" :
    (router.isConnected() ? "connected" : "disconnected");
  payload["rtc_state"] = rtc.isAvailable() ? (quality ? "valid" : "unverified") : "unavailable";
  payload["gateway_enabled"] = gatewayCommunicationEnabled;
  payload["gateway_uart_state"] = !gatewayCommunicationEnabled ? "disabled" :
    (!gatewayUart.isStarted() ? "unavailable" :
      (gatewayUart.hasRecentData(3000UL) ? "connected" :
        (gatewayUart.validFrameCount() > 0 ? "disconnected" : "waiting")));
  payload["gateway_received_frames"] = gatewayUart.receivedFrameCount();
  payload["gateway_uart_rx_overflows"] = gatewayUart.overflowCount();
  payload["gateway_uart_rejected_frames"] = gatewayUart.rejectedFrameCount();
  payload["gateway_uart_tx_frames"] = gatewayUart.sentFrameCount();
  payload["gateway_uart_tx_failures"] = gatewayUart.sendFailureCount();
  payload["ip"] = currentIp();
  transmit(createFrame("DEVICE_STATUS", payload.as<JsonVariantConst>(), stamp),
           InputTransport::Usb, true);
}

void pollNetwork() {
  if (wifiMode() == "STA") router.poll();
  discovery.poll(deviceId.c_str(), SPP_DEVICE_MODEL, SPP_FIRMWARE_VERSION,
                 SPP_TCP_PORT, SPP_WIFI_MODE);
  tcp.poll([](const String& line, uint8_t clientIndex) { handleIncoming(line, InputTransport::Tcp, clientIndex); });
}

void pollUsb() {
  usb.poll([](const String& line) { handleIncoming(line, InputTransport::Usb, 0); });
}

void pollGateway() {
  gatewayUart.poll([](const String& line) { handleGatewayFrame(line); });
}
}

void appSetup() {
  usb.begin(SPP_USB_BAUD_RATE);
  deviceId = String("spp-") + String(ESP.getChipId(), HEX);
  rtc.begin();
  gatewayUart.begin();

  WiFi.persistent(false);
  WiFi.setAutoReconnect(true);
  if (wifiMode() == "AP") {
    networkStarted = accessPoint.begin(SPP_AP_PASSWORD, String(ESP.getChipId(), HEX));
  } else if (wifiMode() == "STA") {
    networkStarted = router.begin(SPP_WIFI_SSID, SPP_WIFI_PASSWORD);
  }
  if (networkStarted) {
    discovery.begin(SPP_UDP_DISCOVERY_PORT);
    tcp.begin();
  }

  const uint32_t now = millis();
  lastTimeFrame = now - 1000UL;
  lastStatusFrame = now - 5000UL;
  lastGatewayRequest = now - 1000UL;
}

void appLoop() {
  pollUsb();
  pollGateway();
  if (networkStarted) pollNetwork();

  const uint32_t now = millis();
  if (now - lastGatewayRequest >= 1000UL) {
    lastGatewayRequest = now;
    sendGatewayTelemetryRequest();
  }
  if (now - lastTimeFrame >= 1000UL) {
    lastTimeFrame = now;
    sendTime();
  }
  if (now - lastStatusFrame >= 5000UL) {
    lastStatusFrame = now;
    sendStatus();
  }
  yield();
}
