# Прошивка Solar Power Plant — ESP8266

Самостоятельная прошивка для Wemos D1 mini. Код прошивки не смешивается с Windows-приложением.

## Структура

- `ESP8266.ino` — точка входа Arduino IDE.
- `src/App.cpp` — главный цикл и связь модулей.
- `src/Core/` — общие параметры устройства.
- `src/Drivers/DS3231/` — драйвер RTC.
- `src/Communication/Protocol/` — Protocol v1, JSON и CRC-32/IEEE.
- `src/Communication/USB/` — сервисный Serial.
- `src/Network/AccessPoint/` — SoftAP.
- `src/Network/Router/` — STA.
- `src/Network/Discovery/` — UDP discovery.
- `src/Network/TcpServer/` — TCP сервер.
- `Configuration/config.example.h` — шаблон локальных настроек.

## Arduino IDE 1.8.19

1. Установить пакет плат ESP8266 версии 3.1.2 и ArduinoJson 6.21.x через Boards Manager / Library Manager.
2. Выбрать **LOLIN(WEMOS) D1 R2 & mini**, CPU 80 MHz, Flash 4 MB.
3. Скопировать `Configuration/config.example.h` в корень рядом с `ESP8266.ino` под именем `config.h`.
4. Задать собственный пароль AP длиной не менее 8 символов. Реальный `config.h` исключён из Git.

Serial протокол: 115200 бод, 8N1. Скорость загрузки скетча задаётся отдельно.

## Wi-Fi

Режим AP по умолчанию: SSID `SolarPowerPlant-<chip-id>`, стандартный адрес точки 192.168.4.1, индивидуальный пароль из config.h.

Для роутера задать `SPP_WIFI_MODE "STA"`, SSID и пароль роутера. При неверной/пустой конфигурации STA устройство не переключается неожиданно в AP; USB остаётся доступен.

- UDP 8766 — запрос `SPP_DISCOVER/1\n`, ответ JSON advertisement.
- TCP 8765 — постоянный Protocol v1.
- USB Serial — тот же Protocol v1.

## DS3231

SDA D2/GPIO4, SCL D1/GPIO5, I²C 50 kHz, адрес 0x68. DS3231 должен хранить UTC; Windows применяет местный часовой пояс при отображении. Драйвер проверяет BCD, 12/24-часовой формат, календарную дату и OSF. При недостоверном RTC поле TIME.quality равно invalid, rtc_utc не передаётся, timestamp кадра использует sentinel `1970-01-01T00:00:00.0000000Z`.

## Состояние этапа

Реализованы модульные USB/AP/STA/UDP/TCP/RTC/Protocol v1 сервисы, CRC проверяется на входе и добавляется на выходе. Принимается пустой IDENTIFY от текущего Windows-клиента. TIME передаётся раз в секунду, DEVICE_STATUS — раз в пять секунд. Удалённые команды изменения настроек/управления игнорируются до HMAC-сопряжения. Массив sensor_states пока пустой: измерительные датчики подключаются отдельным следующим этапом.

**Важно:** компиляция Arduino IDE, проверка обмена с Windows и испытание на Wemos ещё не выполнены. Не прошивать до этих проверок.
