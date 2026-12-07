# Switchboard firmware

Самостоятельная прошивка Wemos D1 mini (ESP8266), выполняющая роль коммутатора: принимает телеметрию Gateway по UART, использует DS3231 и передаёт объединённые данные в Windows-приложение.

## Ответственность платы
- DS3231: чтение UTC, установка даты/времени и проверка результата записи.
- Windows: единый протокол через USB/COM или Wi-Fi.
- Wi-Fi: SoftAP для прямого подключения и STA для домашнего роутера.
- Gateway: приём кадров телеметрии по отдельному UART.
- Диагностика: периодические сообщения TIME и DEVICE_STATUS.

Плата не опрашивает INA226 и не выполняет ESP-NOW. Это задачи прошивок Sensor и Gateway.

## Каналы связи

| Канал | Назначение | Параметры |
|---|---|---|
| USB Serial | настройка и диагностика | 115200 бод |
| Wi-Fi SoftAP | прямое подключение Windows | UDP 8766, TCP 8765 |
| Wi-Fi STA | работа через домашний роутер | UDP 8766, TCP 8765 |
| Gateway UART | входящая телеметрия | 19200 бод, кадры Protocol v1 |

SSID и пароль точки доступа задаются существующими настройками config.h. Их текущие значения не изменялись. Для домашнего роутера используются SPP_WIFI_MODE "STA", SPP_WIFI_SSID и SPP_WIFI_PASSWORD.

## UART Gateway ↔ PC Communication

| Wemos D1 mini | Подключение Gateway |
|---|---|
| D5 / GPIO14 (RX) | TX Gateway |
| D6 / GPIO12 (TX) | RX Gateway |
| GND | GND |

Уровни UART — 3,3 В. TX и RX соединяются крест-накрест, земля общая. Скорость — 19200 бод. Gateway отправляет кадры Protocol v1 типа TELEMETRY. PC Communication проверяет длину, JSON, версию и CRC-32, после чего пересылает payload в Windows по USB и TCP. Отсутствие Gateway не блокирует RTC и Windows-связь.

## Коррекция RTC

Windows отправляет Protocol v1 COMMAND с payload:

```json
{
  "command": "RTC_SET",
  "utc": "2026-12-07T20:00:00.0000000Z"
}
```

ESP8266 проверяет дату и время, записывает регистры DS3231, сбрасывает флаг OSF только после успешной записи и повторно читает RTC. Затем возвращает RESPONSE и новый TIME. Время в команде всегда UTC; локальный часовой пояс применяется Windows при вводе и отображении.

На этапе разработки команды не требуют нового пароля или сопряжения. Существующий пароль Wi-Fi не менялся. Защиту удалённых команд следует добавить отдельным этапом перед эксплуатацией в недоверенной сети.

## Файлы
- Switchboard.ino — точка входа Arduino IDE.
- src/App.cpp — координация служб.
- src/Drivers/DS3231/ — драйвер RTC.
- src/Communication/Protocol/ — JSON Lines и CRC-32.
- src/Communication/USB/ — USB Serial.
- src/Communication/GatewayUart/ — UART шлюза.
- src/Network/ — SoftAP, STA, UDP discovery и TCP server.
- config.h — локальные параметры Wi-Fi, существующие значения сохранены.

Сборка и прошивка платы автоматически не запускаются.
