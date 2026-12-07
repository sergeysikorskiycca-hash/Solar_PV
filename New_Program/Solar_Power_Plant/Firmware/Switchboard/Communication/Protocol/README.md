# Protocol v1

Реализация: `src/Communication/Protocol/ProtocolV1.h/.cpp`. UTF-8 compact JSON Lines, фиксированный порядок envelope, timestamp UTC с Z, CRC-32/IEEE по исходным байтам без crc32. Проверяются размер, CRC, версия, обязательные поля и payload. Контракт: `Documentation/Communication_Protocol/Protocol_v1.md`.
