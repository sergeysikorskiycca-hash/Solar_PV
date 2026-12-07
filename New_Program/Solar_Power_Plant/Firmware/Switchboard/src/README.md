# Исходный код PC Communication

App.cpp координирует независимые службы:
- Drivers/DS3231 — календарные часы по I2C.
- Communication/Protocol — Protocol v1 и CRC-32.
- Communication/USB — USB Serial.
- Communication/GatewayUart — UART шлюза измерительных узлов.
- Network/AccessPoint — Wi-Fi SoftAP.
- Network/Router — Wi-Fi STA.
- Network/Discovery — UDP discovery.
- Network/TcpServer — TCP сервер для Windows.

Ошибка RTC не блокирует USB/Wi-Fi. Отсутствие Gateway не блокирует RTC и связь с Windows. USB и TCP используют одинаковые типы кадров и payload.
