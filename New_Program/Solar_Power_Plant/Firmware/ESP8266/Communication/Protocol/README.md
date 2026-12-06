# Firmware/ESP8266/Communication/Protocol

Реализация общего Protocol v1 по `Documentation/Communication_Protocol/Protocol_v1.md`: UTF-8 JSON Lines, кадр до 2048 байт, sequence, UTC timestamp и CRC-32/IEEE. Этот код должен быть побайтно совместим с Windows-кодеком.