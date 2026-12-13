/*
  SOLAR_STRING_1:
  INA226 -> ESP-NOW, OTA по команде от шлюза.
  Коэффициенты калибровки тока и напряжения хранятся в EEPROM.
*/

#include <Arduino.h>
#include <Wire.h>
#include <EEPROM.h>
#include <string.h>

#include "WiFiConfig.h"

extern "C" {
#include <espnow.h>
}

#define INA226_FIRST_ADDR  0x44
#define INA226_SECOND_ADDR 0x45
#define SENSOR_COUNT 2
#define SENSOR_INTERVAL_MS 250UL

#define SDA_PIN 14  // D5, GPIO14 — SDA
#define SCL_PIN 12  // D6, GPIO12 — SCL

// Базовое сопротивление шунта по измерению при 5 А
#define SHUNT_OHMS 0.0031734f

#define ESPNOW_CMD_OTA 0x01
#define ESPNOW_CMD_CALIBRATION 0x02
#define ESPNOW_CMD_LINK_CONTROL 0x03
#define ESPNOW_CMD_LINK_STATUS 0x84
#define ESPNOW_CMD_LINK_RESPONSE 0x83
#define EEPROM_MAGIC_V2 0x53484332UL
#define EEPROM_MAGIC_V3 0x53484333UL
#define EEPROM_MAGIC 0x53484334UL
#define COMPLETED_CALIBRATION_REQUESTS 8

struct CompletedCalibrationRequest {
    uint32_t requestToken;
    uint8_t sensorId;
    float currentFactor;
    float voltageFactor;
};

struct CalibrationRecord {
    uint32_t magic;
    float currentCalibration[SENSOR_COUNT];
    float voltageCalibration[SENSOR_COUNT];
    uint8_t nextCompletedRequest;
    CompletedCalibrationRequest completedRequests[COMPLETED_CALIBRATION_REQUESTS];
};
struct LegacyCalibrationRecordV3 {
    uint32_t magic;
    float currentCalibration[SENSOR_COUNT];
    float voltageCalibration[SENSOR_COUNT];
};
struct LegacyCalibrationRecordV2 { uint32_t magic; float currentCalibration; };
float currentCalibration[SENSOR_COUNT] = { 1.00f, 1.00f };
float voltageCalibration[SENSOR_COUNT] = { 1.00f, 1.00f };
static bool eepromReady = false;
static uint8_t nextCompletedRequest = 0;
static CompletedCalibrationRequest completedCalibrationRequests[COMPLETED_CALIBRATION_REQUESTS] = {};

uint8_t receiverMac[] = {
    0xBC, 0xFF, 0x4D, 0xF9, 0x96, 0x5D
};

struct SensorData
{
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

struct ESPNowCommand { uint8_t command; uint8_t sensorId; };
struct __attribute__((packed)) ESPNowCalibrationCommand { uint8_t command; uint8_t sensorId; uint32_t requestToken; float currentFactor; float voltageFactor; };
struct __attribute__((packed)) ESPNowCalibrationResponse { uint8_t command; uint8_t sensorId; uint32_t requestToken; uint8_t success; float currentFactor; float voltageFactor; };
struct __attribute__((packed)) ESPNowLinkControlCommand {
    uint8_t command; uint8_t sensorId; uint32_t requestToken; uint8_t enabled;
};
struct __attribute__((packed)) ESPNowLinkControlResponse {
    uint8_t command; uint8_t sensorId; uint32_t requestToken; uint8_t enabled; uint8_t success;
};
struct __attribute__((packed)) ESPNowSensorLinkStatus {
    uint8_t command; uint8_t sensorId; uint8_t enabled;
};

SensorData sensorData[SENSOR_COUNT];
uint32_t packetCounter[SENSOR_COUNT] = {0, 0};

uint32_t lastSensorSendMs = 0;
uint8_t nextSensorIndex = 0;
bool sensorTelemetryEnabled[SENSOR_COUNT] = {true, true};

volatile bool otaRequested = false;
bool otaMode = false;
static volatile bool calibrationCommandPending = false;
static ESPNowCalibrationCommand pendingCalibrationCommand = {};
static volatile bool linkControlCommandPending = false;
static ESPNowLinkControlCommand pendingLinkControlCommand = {};


// Сохраняет коэффициенты обоих каналов в EEPROM.
bool saveCalibration() {
    if (!eepromReady) { EEPROM.begin(sizeof(CalibrationRecord)); eepromReady = true; }
    CalibrationRecord record = {};
    record.magic = EEPROM_MAGIC;
    memcpy(record.currentCalibration, currentCalibration, sizeof(currentCalibration));
    memcpy(record.voltageCalibration, voltageCalibration, sizeof(voltageCalibration));
    record.nextCompletedRequest = nextCompletedRequest;
    memcpy(record.completedRequests, completedCalibrationRequests,
        sizeof(completedCalibrationRequests));
    EEPROM.put(0, record);
    if (!EEPROM.commit()) { Serial.println("EEPROM SAVE ERROR"); return false; }

    // Reopen the emulated EEPROM so verification reads the flash contents,
    // not only the RAM cache that was just written.
    if (!EEPROM.end()) { eepromReady = false; Serial.println("EEPROM REOPEN ERROR"); return false; }
    EEPROM.begin(sizeof(CalibrationRecord));
    eepromReady = true;
    CalibrationRecord verify = {};
    EEPROM.get(0, verify);
    if (memcmp(&verify, &record, sizeof(record)) != 0) {
        Serial.println("EEPROM VERIFY ERROR");
        return false;
    }
    Serial.println("Calibration factors saved and verified in EEPROM");
    return true;
}

// Загружает текущую запись или переносит предыдущие версии без потери коэффициентов.
void loadCurrentCalibration() {
    EEPROM.begin(sizeof(CalibrationRecord));
    eepromReady = true;
    uint32_t storedMagic = 0;
    EEPROM.get(0, storedMagic);

    if (storedMagic == EEPROM_MAGIC) {
        CalibrationRecord record = {};
        EEPROM.get(0, record);
        for (uint8_t i = 0; i < SENSOR_COUNT; ++i) {
            if (isfinite(record.currentCalibration[i]) && record.currentCalibration[i] >= 0.001f && record.currentCalibration[i] <= 99.999f) currentCalibration[i] = record.currentCalibration[i];
            if (isfinite(record.voltageCalibration[i]) && record.voltageCalibration[i] >= 0.001f && record.voltageCalibration[i] <= 99.999f) voltageCalibration[i] = record.voltageCalibration[i];
        }
        nextCompletedRequest = record.nextCompletedRequest % COMPLETED_CALIBRATION_REQUESTS;
        memcpy(completedCalibrationRequests, record.completedRequests,
            sizeof(completedCalibrationRequests));
        Serial.println("Calibration v4 loaded (with duplicate-request history)");
        return;
    }

    if (storedMagic == EEPROM_MAGIC_V3) {
        LegacyCalibrationRecordV3 legacy = {};
        EEPROM.get(0, legacy);
        for (uint8_t i = 0; i < SENSOR_COUNT; ++i) {
            if (isfinite(legacy.currentCalibration[i]) && legacy.currentCalibration[i] >= 0.001f && legacy.currentCalibration[i] <= 99.999f) currentCalibration[i] = legacy.currentCalibration[i];
            if (isfinite(legacy.voltageCalibration[i]) && legacy.voltageCalibration[i] >= 0.001f && legacy.voltageCalibration[i] <= 99.999f) voltageCalibration[i] = legacy.voltageCalibration[i];
        }
        Serial.println("Calibration v3 migrated to v4");
    } else if (storedMagic == EEPROM_MAGIC_V2) {
        LegacyCalibrationRecordV2 legacy = {};
        EEPROM.get(0, legacy);
        if (isfinite(legacy.currentCalibration) && legacy.currentCalibration >= 0.1f && legacy.currentCalibration <= 99.999f) currentCalibration[0] = legacy.currentCalibration;
        Serial.println("Legacy calibration v2 migrated to v4");
    } else {
        Serial.println("Calibration not found; using defaults");
    }

    nextCompletedRequest = 0;
    memset(completedCalibrationRequests, 0, sizeof(completedCalibrationRequests));
    saveCalibration();
}

static bool findCompletedCalibrationRequest(uint32_t requestToken, uint8_t sensorId,
    float currentFactor, float voltageFactor, bool& parametersMatch) {
    parametersMatch = false;
    if (requestToken == 0) return false;

    for (uint8_t i = 0; i < COMPLETED_CALIBRATION_REQUESTS; ++i) {
        const CompletedCalibrationRequest& item = completedCalibrationRequests[i];
        if (item.requestToken != requestToken) continue;
        parametersMatch = item.sensorId == sensorId
            && item.currentFactor == currentFactor
            && item.voltageFactor == voltageFactor;
        return true;
    }
    return false;
}

static bool setCalibration(uint8_t sensorId, uint32_t requestToken,
    float currentFactor, float voltageFactor) {
    if (sensorId < 1 || sensorId > SENSOR_COUNT || !isfinite(currentFactor) || !isfinite(voltageFactor) ||
        currentFactor < 0.001f || currentFactor > 99.999f || voltageFactor < 0.001f || voltageFactor > 99.999f) return false;
    uint8_t index = sensorId - 1;
    bool parametersMatch = false;
    if (findCompletedCalibrationRequest(requestToken, sensorId,
            currentFactor, voltageFactor, parametersMatch)) {
        if (!parametersMatch) {
            Serial.println("Calibration rejected: request token reused with different parameters");
            return false;
        }
        Serial.printf("Calibration request %lu already completed; EEPROM write skipped.\n",
            static_cast<unsigned long>(requestToken));
        return true;
    }

    const float oldCurrentFactor = currentCalibration[index];
    const float oldVoltageFactor = voltageCalibration[index];
    const uint8_t oldNextCompletedRequest = nextCompletedRequest;
    CompletedCalibrationRequest oldCompletedRequests[COMPLETED_CALIBRATION_REQUESTS];
    memcpy(oldCompletedRequests, completedCalibrationRequests,
        sizeof(completedCalibrationRequests));

    currentCalibration[index] = currentFactor;
    voltageCalibration[index] = voltageFactor;
    if (requestToken != 0) {
        CompletedCalibrationRequest& completed =
            completedCalibrationRequests[nextCompletedRequest];
        completed.requestToken = requestToken;
        completed.sensorId = sensorId;
        completed.currentFactor = currentFactor;
        completed.voltageFactor = voltageFactor;
        nextCompletedRequest = (nextCompletedRequest + 1) % COMPLETED_CALIBRATION_REQUESTS;
    }
    if (!saveCalibration()) {
        currentCalibration[index] = oldCurrentFactor;
        voltageCalibration[index] = oldVoltageFactor;
        nextCompletedRequest = oldNextCompletedRequest;
        memcpy(completedCalibrationRequests, oldCompletedRequests,
            sizeof(completedCalibrationRequests));
        Serial.println("Calibration not applied: EEPROM commit/verify failed; previous factors restored");
        return false;
    }
    Serial.printf("Calibration sensor %u: I=%.3f U=%.3f\n", (unsigned)sensorId, currentFactor, voltageFactor);
    return true;
}

// Читает 16-битный регистр выбранного INA226
bool ina226Read16(uint8_t address, uint8_t reg, uint16_t &value)
{
    value = 0;
    Wire.beginTransmission(address);
    Wire.write(reg);
    if (Wire.endTransmission(false) != 0) return false;
    if (Wire.requestFrom(address, (uint8_t)2) != 2 || Wire.available() < 2) {
        while (Wire.available()) Wire.read();
        return false;
    }
    value = (uint16_t)Wire.read() << 8;
    value |= Wire.read();
    return true;
}

// Инициализирует INA226 и подробно проверяет запись конфигурации
bool ina226Init(uint8_t address)
{
    const uint16_t config = 0x4127;

    for (uint8_t attempt = 0; attempt < 3; attempt++)
    {
        Wire.beginTransmission(address);
        Wire.write(0x00);
        Wire.write(config >> 8);
        Wire.write(config & 0xFF);
        uint8_t writeResult = Wire.endTransmission();

        if (writeResult != 0)
        {
            Serial.printf(
                "INA226 0x%02X write error=%u attempt=%u\n",
                address, writeResult, attempt + 1
            );
            continue;
        }

        Wire.beginTransmission(address);
        Wire.write(0x00);
        uint8_t selectResult = Wire.endTransmission(false);

        if (selectResult != 0)
        {
            Serial.printf(
                "INA226 0x%02X register select error=%u attempt=%u\n",
                address, selectResult, attempt + 1
            );
            continue;
        }

        uint8_t received = Wire.requestFrom(address, (uint8_t)2);

        if (received != 2)
        {
            while (Wire.available())
                Wire.read();

            Serial.printf(
                "INA226 0x%02X read bytes=%u attempt=%u\n",
                address, received, attempt + 1
            );
            continue;
        }

        uint16_t readBack = (uint16_t)Wire.read() << 8;
        readBack |= Wire.read();

        Serial.printf(
            "INA226 0x%02X config readback=0x%04X attempt=%u\n",
            address, readBack, attempt + 1
        );

        if (readBack == config)
            return true;
    }

    return false;
}

// Считывает измерения выбранного датчика и формирует его пакет
void readINA226(uint8_t index)
{
    const uint8_t address = (index == 0) ? INA226_FIRST_ADDR : INA226_SECOND_ADDR;
    const uint8_t sensorId = index + 1;
    SensorData &data = sensorData[index];

    uint16_t busRaw = 0;
    uint16_t shuntRawUnsigned = 0;
    const bool busReadOk = ina226Read16(address, 0x02, busRaw);
    const bool shuntReadOk = ina226Read16(address, 0x01, shuntRawUnsigned);
    const int16_t shuntRaw = static_cast<int16_t>(shuntRawUnsigned);
    const float voltage = busReadOk
        ? busRaw * 0.00125f * voltageCalibration[index] : 0.0f;
    const float shuntVoltage = shuntReadOk
        ? shuntRaw * 0.0000025f : 0.0f;
    const float current = shuntReadOk
        ? (shuntVoltage / SHUNT_OHMS) * currentCalibration[index] : 0.0f;
    const float power = (busReadOk && shuntReadOk) ? voltage * current : 0.0f;

    snprintf(data.name, sizeof(data.name), "SOLAR_STRING_%u", (unsigned)sensorId);
    data.sensorId = sensorId;
    data.voltage = voltage;
    data.current = current;
    data.power = power;
    data.shuntVoltage = shuntVoltage * 1000.0f;
    data.currentCalibrationX600 = (uint16_t)lroundf(currentCalibration[index] * 600.0f);
    data.voltageCalibrationX600 = (uint16_t)lroundf(voltageCalibration[index] * 600.0f);
    data.currentCalibration = currentCalibration[index];
    data.voltageCalibration = voltageCalibration[index];
    data.packetNumber = packetCounter[index]++;
    data.measurementFlags = (busReadOk ? 0x01 : 0x00) | (shuntReadOk ? 0x02 : 0x00);
    if (!busReadOk || !shuntReadOk)
        Serial.printf("INA226 0x%02X I2C read error: bus=%s shunt=%s\n",
            address, busReadOk ? "OK" : "ERROR", shuntReadOk ? "OK" : "ERROR");
}

// Печатает и отправляет пакет выбранного датчика
void sendSensorData(uint8_t index)
{
    SensorData &data = sensorData[index];
    Serial.print(data.name);
    Serial.print("  U="); Serial.print(data.voltage, 3); Serial.print(" V  ");
    Serial.print("I="); Serial.print(data.current, 3); Serial.print(" A  ");
    Serial.print("P="); Serial.print(data.power, 2); Serial.print(" W  ");
    Serial.print("Shunt="); Serial.print(data.shuntVoltage, 3); Serial.print(" mV  ");
    Serial.print("K="); Serial.print(currentCalibration[index], 3); Serial.print(" KU="); Serial.print(voltageCalibration[index], 3); Serial.print("  Packet=");
    Serial.println(data.packetNumber);

    if (!sensorTelemetryEnabled[index]) {
        ESPNowSensorLinkStatus status = {};
        status.command = ESPNOW_CMD_LINK_STATUS;
        status.sensorId = data.sensorId;
        status.enabled = 0;
        const uint8_t sendResult = esp_now_send(receiverMac,
            reinterpret_cast<uint8_t*>(&status), sizeof(status));
        Serial.printf("%s telemetry paused; link status sent, ESP-NOW result=%u\n",
            data.name, sendResult);
        return;
    }

    uint8_t sendResult = esp_now_send(receiverMac, (uint8_t *)&data, sizeof(data));
    Serial.printf("ESP-NOW SEND RESULT = %d\n", sendResult);
}


// Результат отправки ESP-NOW
void sendCallback(
    uint8_t *mac_addr,
    uint8_t sendStatus
)
{
    Serial.print("ESP-NOW: ");

    if (sendStatus == 0)
        Serial.println("OK");
    else
        Serial.println("ERROR");
}


// Принимает команду OTA от шлюза
void receiveCallback(
    uint8_t *mac,
    uint8_t *incomingData,
    uint8_t len
)
{
    if (len == sizeof(ESPNowLinkControlCommand)) {
        ESPNowLinkControlCommand linkCommand = {};
        memcpy(&linkCommand, incomingData, sizeof(linkCommand));
        if (linkCommand.command == ESPNOW_CMD_LINK_CONTROL
            && linkCommand.sensorId >= 1 && linkCommand.sensorId <= SENSOR_COUNT
            && linkCommand.requestToken != 0 && linkCommand.enabled <= 1) {
            pendingLinkControlCommand = linkCommand;
            linkControlCommandPending = true;
            return;
        }
    }
    if (len == sizeof(ESPNowCalibrationCommand)) {
        ESPNowCalibrationCommand calibration = {};
        memcpy(&calibration, incomingData, sizeof(calibration));
        if (calibration.command == ESPNOW_CMD_CALIBRATION) {
            pendingCalibrationCommand = calibration;
            calibrationCommandPending = true;
            return;
        }
    }
    if (len != sizeof(ESPNowCommand)) return;
    ESPNowCommand command;
    memcpy(&command, incomingData, sizeof(command));
    if (command.command != ESPNOW_CMD_OTA || command.sensorId < 1 || command.sensorId > SENSOR_COUNT) return;
    Serial.println();
    Serial.println("OTA COMMAND RECEIVED");
    otaRequested = true;
}


// Переходит в режим OTA
void startOTAMode()
{
    Serial.println();
    Serial.println("STOP ESP-NOW");

    esp_now_deinit();

    wifiStartOTA();

    otaMode = true;

    Serial.println("OTA READY");
    Serial.println("Connect laptop to:");
    Serial.println("SOLAR_STRING_1");
}


void setup()
{
    Serial.begin(115200);

    Serial.println();
    Serial.println("SOLAR_STRING_1");
    Serial.println("INA226 -> ESP-NOW");

    // Восстанавливаем калибровку из EEPROM
    loadCurrentCalibration();

    // Сначала настраиваем Wi-Fi и фиксируем канал ESP-NOW
    WiFi.mode(WIFI_STA);
    wifi_set_channel(WIFI_CHANNEL);

    Serial.print("MAC: ");
    Serial.println(WiFi.macAddress());

    Serial.print("WiFi channel: ");
    Serial.println(WiFi.channel());

    // После настройки Wi-Fi запускаем I2C
    Wire.begin(
        SDA_PIN,
        SCL_PIN
    );

    Wire.setClock(100000);

    Serial.printf("INA226 0x%02X: %s\n", INA226_FIRST_ADDR, ina226Init(INA226_FIRST_ADDR) ? "READY" : "NOT FOUND");
    Serial.printf("INA226 0x%02X: %s\n", INA226_SECOND_ADDR, ina226Init(INA226_SECOND_ADDR) ? "READY" : "NOT FOUND");

    if (esp_now_init() != 0)
    {
        Serial.println("ESP-NOW INIT ERROR");
        return;
    }

    esp_now_set_self_role(
        ESP_NOW_ROLE_COMBO
    );

    esp_now_register_send_cb(
        sendCallback
    );

    esp_now_register_recv_cb(
        receiveCallback
    );

    uint8_t peerResult = esp_now_add_peer(
        receiverMac,
        ESP_NOW_ROLE_COMBO,
        WIFI_CHANNEL,
        NULL,
        0
    );

    Serial.printf(
        "PEER ADD RESULT = %d\n",
        peerResult
    );

    if (peerResult != 0)
    {
        Serial.println("PEER ADD ERROR");
        return;
    }

    Serial.println("ESP-NOW READY");

    Serial.println(
        "Receiver: BC:FF:4D:F9:96:5D"
    );
}


void loop()
{
    if (linkControlCommandPending) {
        ESPNowLinkControlCommand command = {};
        noInterrupts();
        command = pendingLinkControlCommand;
        linkControlCommandPending = false;
        interrupts();

        const bool valid = command.sensorId >= 1 && command.sensorId <= SENSOR_COUNT
            && command.requestToken != 0 && command.enabled <= 1;
        if (valid) sensorTelemetryEnabled[command.sensorId - 1] = command.enabled != 0;

        ESPNowLinkControlResponse response = {};
        response.command = ESPNOW_CMD_LINK_RESPONSE;
        response.sensorId = command.sensorId;
        response.requestToken = command.requestToken;
        response.enabled = valid ? command.enabled : 0;
        response.success = valid ? 1 : 0;
        const uint8_t sendResult = esp_now_send(receiverMac,
            reinterpret_cast<uint8_t*>(&response), sizeof(response));
        Serial.printf("Sensor %u telemetry %s; link-control ack=%u, send=%u\n",
            command.sensorId, valid && command.enabled ? "enabled" :
            valid ? "disabled" : "rejected", response.success, sendResult);
    }

    if (calibrationCommandPending) {
        ESPNowCalibrationCommand command;
        noInterrupts();
        command = pendingCalibrationCommand;
        calibrationCommandPending = false;
        interrupts();
        const bool saved = setCalibration(command.sensorId, command.requestToken,
            command.currentFactor, command.voltageFactor);
        ESPNowCalibrationResponse response = {};
        response.command = 0x82;
        response.sensorId = command.sensorId;
        response.requestToken = command.requestToken;
        response.success = saved ? 1 : 0;
        if (command.sensorId >= 1 && command.sensorId <= SENSOR_COUNT) {
            const uint8_t index = command.sensorId - 1;
            response.currentFactor = currentCalibration[index];
            response.voltageFactor = voltageCalibration[index];
        }
        const uint8_t sendResult = esp_now_send(receiverMac,
            reinterpret_cast<uint8_t*>(&response), sizeof(response));
        Serial.printf("Calibration result response sent: save=%s, esp_now=%u\n",
            saved ? "verified" : "failed", sendResult);
    }

    if (otaRequested && !otaMode)
    {
        otaRequested = false;

        startOTAMode();
    }

    if (otaMode)
    {
        wifiHandle();
        return;
    }

    uint32_t now = millis();

    // Датчики отправляются по очереди; каждый передаёт данные раз в 500 мс.
    if (now - lastSensorSendMs >= SENSOR_INTERVAL_MS)
    {
        lastSensorSendMs = now;
        readINA226(nextSensorIndex);
        sendSensorData(nextSensorIndex);
        nextSensorIndex++;
        if (nextSensorIndex >= SENSOR_COUNT) nextSensorIndex = 0;
    }
}
