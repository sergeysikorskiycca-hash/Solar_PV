/*
  Solar_PV ESP8266 Gateway
  Board: NodeMCU / ESP-12E class ESP8266

  Responsibilities:
  - Receive sensor measurements over ESP-NOW (channel 1).
  - Keep the latest samples for up to two sensors.
  - Answer Switchboard requests over bidirectional UART.
  - Forward OTA and calibration commands to the matching sensor over ESP-NOW.

  The Gateway has NO DS3231, NO I2C link and NO direct PC connection.
  The DS3231 is installed on Switchboard. Switchboard supplies authoritative
  timestamps and is the only board that communicates with Solar Power Plant.
*/

#include <Arduino.h>
#include <ESP8266WiFi.h>
#include <SoftwareSerial.h>
#include <ArduinoJson.h>
#include <math.h>
#include <stdlib.h>
#include <string.h>

extern "C" {
  #include <espnow.h>
  #include <user_interface.h>
}

static const uint8_t ESP_NOW_CHANNEL = 1;
static const uint8_t MAX_SENSORS = 2;
static const uint32_t SENSOR_TIMEOUT_MS = 3000UL;
static const uint32_t UART_BAUD = 19200UL;
static const uint8_t UART_RX_PIN = 14; // D5 / GPIO14
static const uint8_t UART_TX_PIN = 12; // D6 / GPIO12
static const size_t MAX_UART_FRAME_BYTES = 2048;
static const int UART_RX_BUFFER_BYTES = 256;
static const int UART_ISR_BUFFER_ENTRIES = 2560;
static const char* INVALID_TIMESTAMP = "1970-01-01T00:00:00.0000000Z";

static SoftwareSerial switchboardLink(UART_RX_PIN, UART_TX_PIN);
static char uartLine[MAX_UART_FRAME_BYTES];
static size_t uartLineLength = 0;
static bool uartDiscardingLine = false;

struct SensorPacket {
  char name[20];
  uint8_t sensorId;
  float voltage;
  float current;
  float power;
  float shuntVoltage;
  uint16_t currentCalibrationX600;
  uint16_t voltageCalibrationX600;
  float currentCalibration;
  float voltageCalibration;
  uint32_t packetNumber;
  uint8_t measurementFlags; // bit 0: bus voltage read, bit 1: shunt voltage read
};

// Previous sensor firmware packet (before full-precision factors were added).
// Keep this layout unchanged so existing sensor boards remain compatible.
struct LegacySensorPacket {
  char name[20];
  uint8_t sensorId;
  float voltage;
  float current;
  float power;
  float shuntVoltage;
  uint16_t currentCalibrationX600;
  uint16_t voltageCalibrationX600;
  uint32_t packetNumber;
};

static_assert(sizeof(LegacySensorPacket) == 48,
              "Legacy ESP-NOW sensor packet layout changed");
static_assert(sizeof(SensorPacket) == 60,
              "Current ESP-NOW sensor packet layout changed");

struct ESPNowOtaCommand {
  uint8_t command;
  uint8_t sensorId;
};

struct __attribute__((packed)) ESPNowCalibrationCommand {
  uint8_t command;
  uint8_t sensorId;
  uint32_t requestToken;
  float currentFactor;
  float voltageFactor;
};

struct __attribute__((packed)) ESPNowCalibrationResponse {
  uint8_t command;
  uint8_t sensorId;
  uint32_t requestToken;
  uint8_t success;
  float currentFactor;
  float voltageFactor;
};

struct __attribute__((packed)) ESPNowLinkControlCommand { uint8_t command; uint8_t sensorId; uint32_t requestToken; uint8_t enabled; };
struct __attribute__((packed)) ESPNowLinkControlResponse { uint8_t command; uint8_t sensorId; uint32_t requestToken; uint8_t enabled; uint8_t success; };
struct __attribute__((packed)) ESPNowSensorLinkStatus { uint8_t command; uint8_t sensorId; uint8_t enabled; };

struct SensorSlot {
  uint8_t mac[6];
  char name[20];
  uint8_t sensorId;
  float voltage;
  float current;
  float power;
  float shuntVoltage;
  uint16_t currentCalibrationX600;
  uint16_t voltageCalibrationX600;
  float currentCalibration;
  float voltageCalibration;
  uint32_t packetNumber;
  uint8_t measurementFlags;
  uint32_t lastSeenMs;
  uint32_t lastStatusMs;
  bool linkStatusKnown;
  bool telemetryEnabled;
  bool valid;
};

static SensorSlot sensors[MAX_SENSORS] = {};
static bool espNowReady = false;
static uint32_t gatewaySequence = 0;
static uint32_t lastLogMs = 0;
static uint32_t uartRequestsReceived = 0;
static uint32_t telemetryFramesSent = 0;
static uint32_t uartRxOverflowCount = 0;
static uint32_t uartRejectedFrameCount = 0;
static uint32_t uartTxFrameCount = 0;
static uint32_t uartTxByteCount = 0;
static uint32_t lastOtaDispatchMs = 0;

static bool otaDispatchPending = false;
static uint8_t otaTargetSensorId = 1;
static uint8_t lastOtaCommandSequence = 0xFF;

static bool calibrationDispatchPending = false;
static ESPNowCalibrationCommand calibrationDispatch = {};
static uint8_t lastCalibrationCommandSequence = 0xFF;
static bool calibrationAwaitingSensorAck = false;
static uint32_t calibrationRequestReceivedMs = 0;
static uint32_t calibrationAckDeadlineMs = 0;
static char calibrationRequestId[65] = {};
static uint32_t calibrationRequestToken = 0;
static volatile bool calibrationAckPending = false;
static ESPNowCalibrationResponse pendingCalibrationAck = {};

static bool sensorLinkControlPending = false;
static uint8_t sensorLinkControlSensorId = 0;
static bool sensorLinkControlEnabled = true;
static uint32_t sensorLinkControlToken = 0;
static uint32_t sensorLinkControlDeadlineMs = 0;
static char sensorLinkControlRequestId[65] = {};
static volatile bool sensorLinkControlAckPending = false;
static ESPNowLinkControlResponse pendingSensorLinkControlAck = {};

static uint32_t protocolCrc32(const uint8_t* bytes, size_t length) {
  uint32_t crc = 0xFFFFFFFFUL;
  for (size_t i = 0; i < length; ++i) {
    crc ^= bytes[i];
    for (uint8_t bit = 0; bit < 8; ++bit) {
      crc = (crc & 1UL) ? (crc >> 1) ^ 0xEDB88320UL : crc >> 1;
    }
  }
  return crc ^ 0xFFFFFFFFUL;
}

static bool decodeProtocolFrame(const char* line, DynamicJsonDocument& document) {
  if (!line || !line[0]) return false;

  const String frame(line);
  if (frame.length() + 1 > MAX_UART_FRAME_BYTES ||
      frame.indexOf('\r') >= 0 || frame.indexOf('\n') >= 0) return false;

  const String marker = ",\"crc32\":";
  const int markerPosition = frame.indexOf(marker);
  if (markerPosition <= 0 || markerPosition != frame.lastIndexOf(marker)) return false;

  String digits = frame.substring(markerPosition + marker.length());
  if (!digits.endsWith("}")) return false;
  digits.remove(digits.length() - 1);
  if (!digits.length()) return false;
  for (size_t i = 0; i < digits.length(); ++i) {
    if (digits[i] < '0' || digits[i] > '9') return false;
  }

  char* end = nullptr;
  const unsigned long suppliedCrc = strtoul(digits.c_str(), &end, 10);
  if (!end || *end != '\0' || suppliedCrc > 0xFFFFFFFFUL ||
      String(static_cast<uint32_t>(suppliedCrc)) != digits) return false;

  String canonical = frame.substring(0, markerPosition);
  canonical += '}';
  if (protocolCrc32(reinterpret_cast<const uint8_t*>(canonical.c_str()),
                    canonical.length()) != static_cast<uint32_t>(suppliedCrc)) return false;

  document.clear();
  if (deserializeJson(document, frame) || document.overflowed() ||
      !document.is<JsonObject>()) return false;

  if (!document["v"].is<int>() || document["v"].as<int>() != 1 ||
      !document["type"].is<const char*>() ||
      !document["id"].is<const char*>() ||
      !document["seq"].is<uint32_t>() ||
      !document["device"].is<const char*>() ||
      !document["timestamp"].is<const char*>() ||
      !document["payload"].is<JsonObject>()) return false;

  const char* messageId = document["id"] | "";
  const char* target = document["device"] | "";
  const char* timestamp = document["timestamp"] | "";
  const size_t timestampLength = strlen(timestamp);
  if (!messageId[0] || strlen(messageId) > 64 ||
      !target[0] || strlen(target) > 64 ||
      timestampLength < 20 || timestamp[timestampLength - 1] != 'Z') return false;

  return true;
}

static void sendProtocolFrame(const char* type, JsonVariantConst payload) {
  DynamicJsonDocument envelope(3072);
  const uint32_t sequence = gatewaySequence++;

  envelope["v"] = 1;
  envelope["type"] = type;
  envelope["id"] = String("g-") + String(sequence);
  envelope["seq"] = sequence;
  envelope["device"] = "esp8266-gateway";
  envelope["timestamp"] = INVALID_TIMESTAMP;
  envelope["payload"].set(payload);

  if (envelope.overflowed()) return;

  String output;
  serializeJson(envelope, output);
  if (!output.length() || output[output.length() - 1] != '}') return;

  const uint32_t checksum = protocolCrc32(
    reinterpret_cast<const uint8_t*>(output.c_str()), output.length());

  output.remove(output.length() - 1);
  output += F(",\"crc32\":");
  output += String(checksum);
  output += '}';

  if (output.length() + 1 > MAX_UART_FRAME_BYTES) {
    Serial.println(F("UART TX skipped: frame exceeds protocol limit."));
    return;
  }

  const size_t frameLength = output.length();
  const size_t written = switchboardLink.write(
    reinterpret_cast<const uint8_t*>(output.c_str()), frameLength);
  const size_t newlineWritten = switchboardLink.write(static_cast<uint8_t>('\n'));
  if (written != frameLength || newlineWritten != 1) {
    Serial.println(F("UART TX failed: SoftwareSerial accepted an incomplete frame."));
    return;
  }
  ++uartTxFrameCount;
  uartTxByteCount += frameLength + 1;
}

static void sendGatewayResponse(const char* requestId, const char* result,
                                const char* errorCode, const char* message) {
  StaticJsonDocument<384> payload;
  payload["request_id"] = requestId ? requestId : "";
  payload["result"] = result;
  payload["error_code"] = errorCode ? errorCode : "";
  payload["message"] = message;
  sendProtocolFrame("RESPONSE", payload.as<JsonVariantConst>());
}

static bool sensorIsFresh(const SensorSlot& sensor, uint32_t now) {
  return sensor.valid && (now - sensor.lastSeenMs <= SENSOR_TIMEOUT_MS);
}

static bool sensorLinkIsFresh(const SensorSlot& sensor, uint32_t now) {
  return (sensor.valid && (now - sensor.lastSeenMs <= SENSOR_TIMEOUT_MS)) ||
         (sensor.linkStatusKnown && (now - sensor.lastStatusMs <= SENSOR_TIMEOUT_MS));
}

static void addMeasurement(JsonArray measurements, uint8_t sensorId,
                           const char* kind, float value, const char* unit,
                           bool valid, const char* invalidStatus) {
  const bool accepted = valid && isfinite(value);
  JsonObject item = measurements.createNestedObject();
  item["sensor_id"] = sensorId;
  item["kind"] = kind;
  // Keep the sensor's internal measurements at full precision. Only compact
  // the values placed in the UART telemetry JSON frame.
  if (!accepted) {
    item["value"] = 0;
  } else if (strcmp(kind, "voltage") == 0 || strcmp(kind, "power") == 0) {
    item["value"] = static_cast<long>(lroundf(value));
  } else if (strcmp(kind, "current") == 0) {
    item["value"] = roundf(value * 100.0f) / 100.0f;
  } else {
    item["value"] = value;
  }
  item["unit"] = unit;
  item["quality"] = accepted ? "valid" : "invalid";
  item["status"] = accepted ? "ok" : invalidStatus;
}

static void sendTelemetry(const char* requestId) {
  DynamicJsonDocument payload(2048);
  JsonArray measurements = payload.createNestedArray("measurements");
  JsonArray calibrations = payload.createNestedArray("sensor_calibrations");
  JsonArray sensorStates = payload.createNestedArray("sensor_states");
  const uint32_t now = millis();

  for (uint8_t i = 0; i < MAX_SENSORS; ++i) {
    const SensorSlot& sensor = sensors[i];
    const bool freshData = sensorIsFresh(sensor, now);
    const bool freshLink = sensorLinkIsFresh(sensor, now);
    const bool enabled = !sensor.linkStatusKnown || sensor.telemetryEnabled;

    JsonObject state = sensorStates.createNestedObject();
    state["sensor_id"] = i + 1;
    state["state"] = !freshLink ? "disconnected" : (!enabled ? "disabled" : "connected");
    state["enabled"] = enabled;

    if (!freshData || !enabled) continue;
    const bool busValid = (sensor.measurementFlags & 0x01) != 0;
    const bool shuntValid = (sensor.measurementFlags & 0x02) != 0;
    const char* invalidStatus = sensor.measurementFlags == 0
        ? "sensor_status_unavailable" : "i2c_read_error";
    addMeasurement(measurements, sensor.sensorId, "voltage", sensor.voltage, "V",
                   busValid, invalidStatus);
    addMeasurement(measurements, sensor.sensorId, "current", sensor.current, "A",
                   shuntValid, invalidStatus);
    addMeasurement(measurements, sensor.sensorId, "power", sensor.power, "W",
                   busValid && shuntValid, invalidStatus);
    addMeasurement(measurements, sensor.sensorId, "shunt_voltage", sensor.shuntVoltage, "mV",
                   shuntValid, invalidStatus);

    JsonObject calibration = calibrations.createNestedObject();
    calibration["sensor_id"] = sensor.sensorId;
    calibration["current_factor"] = sensor.currentCalibration;
    calibration["voltage_factor"] = sensor.voltageCalibration;
  }

  // An empty measurements array is meaningful: Gateway is alive and reports sensor link states.
  payload["request_id"] = requestId ? requestId : "";
  sendProtocolFrame("TELEMETRY", payload.as<JsonVariantConst>());
  ++telemetryFramesSent;
}

static bool addSensorPeer(const SensorSlot& sensor) {
  // ESP8266 Core 3.1.1 exposes the legacy ESP-NOW API with mutable u8*.
  // Use a local MAC copy: the stored sensor address remains unchanged.
  uint8_t peerMac[6];
  memcpy(peerMac, sensor.mac, sizeof(peerMac));

  if (esp_now_is_peer_exist(peerMac)) return true;
  const int result = esp_now_add_peer(peerMac, ESP_NOW_ROLE_COMBO,
                                      ESP_NOW_CHANNEL, nullptr, 0);
  return result == 0 || esp_now_is_peer_exist(peerMac);
}

static void processOtaDispatch() {
  if (!otaDispatchPending || !espNowReady) return;

  const uint32_t now = millis();
  if (now - lastOtaDispatchMs < 250UL) return;
  lastOtaDispatchMs = now;

  if (otaTargetSensorId < 1 || otaTargetSensorId > MAX_SENSORS) {
    otaDispatchPending = false;
    return;
  }

  SensorSlot& sensor = sensors[otaTargetSensorId - 1];
  if (!sensorIsFresh(sensor, now)) return;
  if (!addSensorPeer(sensor)) return;

  ESPNowOtaCommand command = {0x01, otaTargetSensorId};
  const int result = esp_now_send(sensor.mac,
                                  reinterpret_cast<uint8_t*>(&command),
                                  sizeof(command));
  if (result == 0) {
    otaDispatchPending = false;
    Serial.printf("OTA command sent to sensor %u.\n", otaTargetSensorId);
  } else {
    Serial.printf("OTA send failed: %d; retry pending.\n", result);
  }
}

static void processCalibrationAck() {
  if (!calibrationAckPending) return;

  ESPNowCalibrationResponse response = {};
  noInterrupts();
  response = pendingCalibrationAck;
  calibrationAckPending = false;
  interrupts();

  if (!calibrationAwaitingSensorAck || response.command != 0x82 ||
      response.sensorId != calibrationDispatch.sensorId ||
      response.requestToken != calibrationRequestToken)
    return;

  calibrationAwaitingSensorAck = false;
  StaticJsonDocument<512> payload;
  payload["request_id"] = calibrationRequestId;
  payload["sensor_id"] = response.sensorId;
  payload["current_factor"] = response.currentFactor;
  payload["voltage_factor"] = response.voltageFactor;
  if (response.success && isfinite(response.currentFactor) &&
      isfinite(response.voltageFactor) &&
      response.currentFactor >= 0.001f && response.currentFactor <= 99.999f &&
      response.voltageFactor >= 0.001f && response.voltageFactor <= 99.999f) {
    payload["result"] = "success";
    payload["error_code"] = "";
    payload["message"] = "Sensor confirmed EEPROM save and read-back verification.";
  } else {
    payload["result"] = "error";
    payload["error_code"] = "EEPROM_SAVE_FAILED";
    payload["message"] = "Sensor failed to save or verify calibration in EEPROM.";
  }
  sendProtocolFrame("RESPONSE", payload.as<JsonVariantConst>());
  calibrationRequestId[0] = '\0';
}

static void processSensorLinkControlAck() {
  if (sensorLinkControlPending &&
      static_cast<int32_t>(millis() - sensorLinkControlDeadlineMs) >= 0) {
    sensorLinkControlPending = false;
    sendGatewayResponse(sensorLinkControlRequestId, "error", "SENSOR_LINK_CONTROL_TIMEOUT",
                        "The selected sensor did not acknowledge the link-control command.");
    sensorLinkControlRequestId[0] = '\0';
  }

  if (!sensorLinkControlAckPending) return;

  ESPNowLinkControlResponse response = {};
  noInterrupts();
  response = pendingSensorLinkControlAck;
  sensorLinkControlAckPending = false;
  interrupts();

  if (!sensorLinkControlPending || response.command != 0x83 ||
      response.sensorId != sensorLinkControlSensorId ||
      response.requestToken != sensorLinkControlToken)
    return;

  sensorLinkControlPending = false;
  const bool success = response.success == 1 &&
      response.enabled == (sensorLinkControlEnabled ? 1 : 0);
  if (success) {
    SensorSlot& sensor = sensors[response.sensorId - 1];
    sensor.linkStatusKnown = true;
    sensor.telemetryEnabled = response.enabled != 0;
    sensor.lastStatusMs = millis();
    sendGatewayResponse(sensorLinkControlRequestId, "success", "",
        response.enabled ? "Sensor telemetry link enabled and acknowledged by the sensor."
                         : "Sensor telemetry link disabled and acknowledged by the sensor.");
  } else {
    sendGatewayResponse(sensorLinkControlRequestId, "error", "SENSOR_LINK_CONTROL_REJECTED",
                        "The sensor rejected the link-control command.");
  }
  sensorLinkControlRequestId[0] = '\0';
}

static void processCalibrationDispatch() {
  if (!espNowReady) return;
  const uint32_t now = millis();

  if (calibrationAwaitingSensorAck && static_cast<int32_t>(now - calibrationAckDeadlineMs) >= 0) {
    calibrationAwaitingSensorAck = false;
    sendGatewayResponse(calibrationRequestId, "error", "SENSOR_CALIBRATION_TIMEOUT",
                        "The sensor did not confirm EEPROM save and verification.");
    calibrationRequestId[0] = '\0';
  }

  if (!calibrationDispatchPending) return;
  if (now - calibrationRequestReceivedMs > 10000UL) {
    calibrationDispatchPending = false;
    sendGatewayResponse(calibrationRequestId, "error", "SENSOR_NOT_AVAILABLE",
                        "The selected sensor did not send fresh telemetry.");
    calibrationRequestId[0] = '\0';
    return;
  }
  const uint8_t sensorId = calibrationDispatch.sensorId;
  if (sensorId < 1 || sensorId > MAX_SENSORS) {
    calibrationDispatchPending = false;
    return;
  }

  SensorSlot& sensor = sensors[sensorId - 1];
  if (!sensorIsFresh(sensor, now)) return;
  if ((sensor.measurementFlags & 0x03) != 0x03) {
    calibrationDispatchPending = false;
    sendGatewayResponse(calibrationRequestId, "error", "SENSOR_MEASUREMENTS_INVALID",
                        "Calibration is blocked because the sensor has an I2C read error or its measurement status is unavailable.");
    calibrationRequestId[0] = '\0';
    return;
  }
  if (!addSensorPeer(sensor)) return;

  const int result = esp_now_send(
    sensor.mac, reinterpret_cast<uint8_t*>(&calibrationDispatch),
    sizeof(calibrationDispatch));

  if (result == 0) {
    calibrationDispatchPending = false;
    calibrationAwaitingSensorAck = true;
    calibrationAckDeadlineMs = now + 10000UL;
    Serial.printf("Calibration command sent to sensor %u; waiting for EEPROM verification.\n",
                  sensorId);
  } else {
    calibrationDispatchPending = false;
    sendGatewayResponse(calibrationRequestId, "error", "ESPNOW_SEND_FAILED",
                        "Gateway could not submit the calibration command to ESP-NOW.");
    calibrationRequestId[0] = '\0';
    Serial.printf("Calibration ESP-NOW send failed once: %d.\n", result);
  }
}

static void handleUartCommand(const char* line) {
  DynamicJsonDocument document(2048);
  if (!decodeProtocolFrame(line, document)) {
    ++uartRejectedFrameCount;
    Serial.println(F("UART RX rejected: invalid JSON/protocol/CRC."));
    return;
  }

  const char* type = document["type"] | "";
  const char* target = document["device"] | "";
  const char* requestId = document["payload"]["request_id"] | (document["id"] | "");
  const char* command = document["payload"]["command"] | "";

  if (strcmp(target, "esp8266-gateway") != 0 &&
      strcmp(target, "broadcast") != 0) return;
  if (strcmp(type, "REQUEST") != 0 && strcmp(type, "COMMAND") != 0) return;
  if (!command[0]) return;

  ++uartRequestsReceived;

  if (strcmp(command, "GET_TELEMETRY") == 0) {
    sendTelemetry(requestId);
    return;
  }

  if (strcmp(command, "SENSOR_OTA") == 0) {
    const int sensorId = document["payload"]["sensor_id"] | 0;
    if (sensorId < 1 || sensorId > MAX_SENSORS) {
      sendGatewayResponse(requestId, "error", "INVALID_SENSOR_ID",
                          "Sensor ID must be 1 or 2.");
      return;
    }
    otaTargetSensorId = static_cast<uint8_t>(sensorId);
    otaDispatchPending = true;
    lastOtaDispatchMs = 0;
    sendGatewayResponse(requestId, "success", "",
                        "OTA command queued for the selected sensor.");
    return;
  }

  if (strcmp(command, "SENSOR_LINK_CONTROL") == 0) {
    const int sensorId = document["payload"]["sensor_id"] | 0;
    if (sensorId < 1 || sensorId > MAX_SENSORS ||
        !document["payload"]["enabled"].is<bool>()) {
      sendGatewayResponse(requestId, "error", "INVALID_SENSOR_LINK_CONTROL",
                          "Sensor ID 1 or 2 and a boolean enabled value are required.");
      return;
    }
    if (sensorLinkControlPending || calibrationDispatchPending || calibrationAwaitingSensorAck) {
      sendGatewayResponse(requestId, "error", "SENSOR_BUSY",
                          "Another sensor operation is still in progress.");
      return;
    }

    SensorSlot& sensor = sensors[sensorId - 1];
    if (!sensorLinkIsFresh(sensor, millis()) || !addSensorPeer(sensor)) {
      sendGatewayResponse(requestId, "error", "SENSOR_NOT_AVAILABLE",
                          "The selected sensor has not recently identified itself to the Gateway.");
      return;
    }

    ESPNowLinkControlCommand linkCommand = {};
    linkCommand.command = 0x03;
    linkCommand.sensorId = static_cast<uint8_t>(sensorId);
    linkCommand.requestToken = protocolCrc32(
        reinterpret_cast<const uint8_t*>(requestId), strlen(requestId));
    if (linkCommand.requestToken == 0) linkCommand.requestToken = 1;
    linkCommand.enabled = document["payload"]["enabled"].as<bool>() ? 1 : 0;

    const int sendResult = esp_now_send(sensor.mac,
        reinterpret_cast<uint8_t*>(&linkCommand), sizeof(linkCommand));
    if (sendResult != 0) {
      sendGatewayResponse(requestId, "error", "ESPNOW_SEND_FAILED",
                          "Gateway could not submit the sensor link-control command.");
      return;
    }

    sensorLinkControlPending = true;
    sensorLinkControlSensorId = static_cast<uint8_t>(sensorId);
    sensorLinkControlEnabled = linkCommand.enabled != 0;
    sensorLinkControlToken = linkCommand.requestToken;
    sensorLinkControlDeadlineMs = millis() + 5000UL;
    strncpy(sensorLinkControlRequestId, requestId, sizeof(sensorLinkControlRequestId) - 1);
    sensorLinkControlRequestId[sizeof(sensorLinkControlRequestId) - 1] = '\0';
    return;
  }

  if (strcmp(command, "SENSOR_CALIBRATION") == 0) {
    const int sensorId = document["payload"]["sensor_id"] | 0;
    const float currentFactor = document["payload"]["current_factor"] | NAN;
    const float voltageFactor = document["payload"]["voltage_factor"] | NAN;
    if (sensorId < 1 || sensorId > MAX_SENSORS ||
        !isfinite(currentFactor) || !isfinite(voltageFactor) ||
        currentFactor <= 0.0f || voltageFactor <= 0.0f) {
      sendGatewayResponse(requestId, "error", "INVALID_CALIBRATION",
                          "Sensor ID and positive finite calibration factors are required.");
      return;
    }

    if (calibrationDispatchPending || calibrationAwaitingSensorAck || sensorLinkControlPending) {
      sendGatewayResponse(requestId, "error", "CALIBRATION_BUSY",
                          "Another sensor calibration is still in progress.");
      return;
    }

    calibrationDispatch.command = 0x02;
    calibrationDispatch.sensorId = static_cast<uint8_t>(sensorId);
    calibrationRequestToken = protocolCrc32(
      reinterpret_cast<const uint8_t*>(requestId), strlen(requestId));
    if (calibrationRequestToken == 0) calibrationRequestToken = 1;
    calibrationDispatch.requestToken = calibrationRequestToken;
    calibrationDispatch.currentFactor = currentFactor;
    calibrationDispatch.voltageFactor = voltageFactor;
    strncpy(calibrationRequestId, requestId, sizeof(calibrationRequestId) - 1);
    calibrationRequestId[sizeof(calibrationRequestId) - 1] = '\0';
    calibrationRequestReceivedMs = millis();
    calibrationDispatchPending = true;
    return;
  }

  if (strcmp(command, "PING") == 0) {
    sendGatewayResponse(requestId, "success", "", "Gateway is online.");
    return;
  }

  sendGatewayResponse(requestId, "error", "UNSUPPORTED_COMMAND",
                      "Gateway does not support this command.");
}

static void pollUart() {
  while (switchboardLink.available() > 0) {
    const char c = static_cast<char>(switchboardLink.read());

    if (c == '\n') {
      if (!uartDiscardingLine && uartLineLength > 0) {
        uartLine[uartLineLength] = '\0';
        handleUartCommand(uartLine);
      }
      uartLineLength = 0;
      uartDiscardingLine = false;
      continue;
    }

    if (c == '\r') continue;

    if (!uartDiscardingLine) {
      if (uartLineLength < sizeof(uartLine) - 1) {
        uartLine[uartLineLength++] = c;
      } else {
        uartLineLength = 0;
        uartDiscardingLine = true;
        ++uartRejectedFrameCount;
        Serial.println(F("UART RX rejected: line exceeds protocol limit."));
      }
    }
  }

  if (switchboardLink.overflow()) {
    ++uartRxOverflowCount;
    Serial.println(F("UART RX overflow detected by SoftwareSerial."));
  }
}

static void onSensorData(uint8_t* mac, uint8_t* data, uint8_t length) {
  if (length == sizeof(ESPNowLinkControlResponse)) {
    ESPNowLinkControlResponse response = {};
    memcpy(&response, data, sizeof(response));
    if (response.command != 0x83) return;
    pendingSensorLinkControlAck = response;
    sensorLinkControlAckPending = true;
    return;
  }

  if (length == sizeof(ESPNowSensorLinkStatus)) {
    ESPNowSensorLinkStatus status = {};
    memcpy(&status, data, sizeof(status));
    if (status.command != 0x84 || status.sensorId < 1 ||
        status.sensorId > MAX_SENSORS || status.enabled > 1) return;
    SensorSlot& sensor = sensors[status.sensorId - 1];
    memcpy(sensor.mac, mac, sizeof(sensor.mac));
    sensor.sensorId = status.sensorId;
    sensor.linkStatusKnown = true;
    sensor.telemetryEnabled = status.enabled != 0;
    sensor.lastStatusMs = millis();
    return;
  }

  if (length == sizeof(ESPNowCalibrationResponse)) {
    ESPNowCalibrationResponse response = {};
    memcpy(&response, data, sizeof(response));
    if (response.command != 0x82) return;
    pendingCalibrationAck = response;
    calibrationAckPending = true;
    return;
  }

  SensorPacket incoming = {};
  if (length == sizeof(SensorPacket)) {
    // Current sensor firmware: full-precision factors and explicit I2C validity flags.
    memcpy(&incoming, data, sizeof(incoming));
  } else if (length == 56) {
    // Previous full-precision packet has no I2C validity flags; readings remain unverified.
    struct PreviousSensorPacket {
      char name[20]; uint8_t sensorId; float voltage; float current; float power;
      float shuntVoltage; uint16_t currentCalibrationX600; uint16_t voltageCalibrationX600;
      float currentCalibration; float voltageCalibration; uint32_t packetNumber;
    } previous = {};
    memcpy(&previous, data, sizeof(previous));
    memcpy(incoming.name, previous.name, sizeof(incoming.name));
    incoming.sensorId = previous.sensorId;
    incoming.voltage = previous.voltage;
    incoming.current = previous.current;
    incoming.power = previous.power;
    incoming.shuntVoltage = previous.shuntVoltage;
    incoming.currentCalibrationX600 = previous.currentCalibrationX600;
    incoming.voltageCalibrationX600 = previous.voltageCalibrationX600;
    incoming.currentCalibration = previous.currentCalibration;
    incoming.voltageCalibration = previous.voltageCalibration;
    incoming.packetNumber = previous.packetNumber;
    incoming.measurementFlags = 0;
  } else if (length == sizeof(LegacySensorPacket)) {
    // Older sensor firmware: calibration factors are stored as factor * 600.
    LegacySensorPacket legacy = {};
    memcpy(&legacy, data, sizeof(legacy));
    memcpy(incoming.name, legacy.name, sizeof(incoming.name));
    incoming.sensorId = legacy.sensorId;
    incoming.voltage = legacy.voltage;
    incoming.current = legacy.current;
    incoming.power = legacy.power;
    incoming.shuntVoltage = legacy.shuntVoltage;
    incoming.currentCalibrationX600 = legacy.currentCalibrationX600;
    incoming.voltageCalibrationX600 = legacy.voltageCalibrationX600;
    incoming.currentCalibration = legacy.currentCalibrationX600 / 600.0f;
    incoming.voltageCalibration = legacy.voltageCalibrationX600 / 600.0f;
    incoming.packetNumber = legacy.packetNumber;
    incoming.measurementFlags = 0;
  } else {
    return;
  }

  if ((incoming.measurementFlags & ~0x03) != 0 ||
      incoming.sensorId < 1 || incoming.sensorId > MAX_SENSORS ||
      !isfinite(incoming.voltage) || !isfinite(incoming.current) ||
      !isfinite(incoming.power) || !isfinite(incoming.shuntVoltage) ||
      !isfinite(incoming.currentCalibration) || !isfinite(incoming.voltageCalibration) ||
      incoming.currentCalibration < 0.001f || incoming.currentCalibration > 99.999f ||
      incoming.voltageCalibration < 0.001f || incoming.voltageCalibration > 99.999f) return;

  SensorSlot& sensor = sensors[incoming.sensorId - 1];
  memcpy(sensor.mac, mac, sizeof(sensor.mac));
  memcpy(sensor.name, incoming.name, sizeof(sensor.name));
  sensor.name[sizeof(sensor.name) - 1] = '\0';
  sensor.sensorId = incoming.sensorId;
  sensor.voltage = incoming.voltage;
  sensor.current = incoming.current;
  sensor.power = incoming.power;
  sensor.shuntVoltage = incoming.shuntVoltage;
  sensor.currentCalibrationX600 = incoming.currentCalibrationX600;
  sensor.voltageCalibrationX600 = incoming.voltageCalibrationX600;
  sensor.currentCalibration = incoming.currentCalibration;
  sensor.voltageCalibration = incoming.voltageCalibration;
  sensor.packetNumber = incoming.packetNumber;
  sensor.measurementFlags = incoming.measurementFlags;
  sensor.lastSeenMs = millis();
  sensor.lastStatusMs = sensor.lastSeenMs;
  sensor.linkStatusKnown = true;
  sensor.telemetryEnabled = true;
  sensor.valid = true;
}

void setup() {
  Serial.begin(115200);
  Serial.println();
  Serial.println(F("Solar_PV ESP8266 Gateway — ESP-NOW + UART"));

  switchboardLink.begin(UART_BAUD, SWSERIAL_8N1, UART_RX_PIN, UART_TX_PIN,
                         false, UART_RX_BUFFER_BYTES, UART_ISR_BUFFER_ENTRIES);
  if (!switchboardLink) {
    Serial.println(F("ERROR: Switchboard SoftwareSerial failed to initialize."));
  } else {
    Serial.printf("Switchboard UART ready: %lu baud, RX=D5, TX=D6, RX buffer=%d bytes.\n",
                  static_cast<unsigned long>(UART_BAUD), UART_RX_BUFFER_BYTES);
  }

  WiFi.mode(WIFI_STA);
  WiFi.disconnect();
  wifi_set_channel(ESP_NOW_CHANNEL);

  if (esp_now_init() == 0) {
    esp_now_set_self_role(ESP_NOW_ROLE_COMBO);
    esp_now_register_recv_cb(onSensorData);
    espNowReady = true;
    Serial.println(F("ESP-NOW ready on channel 1; waiting for sensor packets."));
  } else {
    Serial.println(F("ERROR: ESP-NOW init failed."));
  }
}

void loop() {
  pollUart();
  processOtaDispatch();
  processCalibrationAck();
  processSensorLinkControlAck();
  processCalibrationDispatch();

  const uint32_t now = millis();
  if (now - lastLogMs >= 1000UL) {
    lastLogMs = now;
    Serial.printf("ESP-NOW: %s | UART requests: %lu | telemetry frames: %lu\n",
                  espNowReady ? "READY" : "FAILED",
                  static_cast<unsigned long>(uartRequestsReceived),
                  static_cast<unsigned long>(telemetryFramesSent));
    Serial.printf("UART RX overflows: %lu | rejected: %lu | TX frames: %lu | TX bytes: %lu\n",
                  static_cast<unsigned long>(uartRxOverflowCount),
                  static_cast<unsigned long>(uartRejectedFrameCount),
                  static_cast<unsigned long>(uartTxFrameCount),
                  static_cast<unsigned long>(uartTxByteCount));

    bool foundFreshSensor = false;
    for (uint8_t i = 0; i < MAX_SENSORS; ++i) {
      const SensorSlot& sensor = sensors[i];
      if (!sensorIsFresh(sensor, now)) continue;
      foundFreshSensor = true;
      Serial.printf("Sensor %u (%s): %.2f V, %.3f A, %.1f W, K=%.3f KU=%.3f, packet %lu\n",
                    sensor.sensorId, sensor.name, sensor.voltage, sensor.current,
                    sensor.power, sensor.currentCalibrationX600 / 600.0f,
                    sensor.voltageCalibrationX600 / 600.0f,
                    static_cast<unsigned long>(sensor.packetNumber));
    }
    if (!foundFreshSensor) Serial.println(F("No fresh ESP-NOW sensor packets."));
  }

  yield();
}
