# src

- App — запуск и координация служб, периодические запросы Gateway, приём телеметрии, RTC timestamping и маршрутизация в приложение.
- Core — общие параметры и идентификатор устройства.
- Drivers/DS3231 — календарные часы по I2C на плате Switchboard.
- Communication/Protocol — Protocol v1 и CRC-32.
- Communication/USB — USB Serial.
- Communication/GatewayUart — двусторонний UART: Switchboard отправляет запросы и команды, Gateway отвечает телеметрией/статусом.
- Network — SoftAP, STA, UDP discovery и TCP server.

Точка входа остаётся в `Switchboard.ino`; реализация модулей хранится в `src/`. Ошибка RTC не блокирует USB/Wi-Fi/UART. Отсутствие Gateway не блокирует RTC и связь с Windows. USB и TCP используют одинаковые типы кадров и payload.
