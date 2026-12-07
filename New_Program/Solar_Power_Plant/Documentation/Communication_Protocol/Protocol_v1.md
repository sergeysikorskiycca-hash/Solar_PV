# Solar Power Plant — Protocol v1

Нормативный формат сообщений для Windows ↔ PC Communication и Gateway ↔ PC Communication. Все транспорты используют одинаковые кадры.

## Wire format
- UTF-8 compact JSON Lines: один объект на строку, окончание LF.
- Максимальный размер — 2048 байт вместе с LF.
- Порядок верхнеуровневых свойств: v,type,id,seq,device,timestamp,payload,crc32.
- timestamp — UTC ISO-8601 с суффиксом Z. Если достоверного времени нет, используется 1970-01-01T00:00:00.0000000Z; это sentinel, а не показание RTC.
- Неизвестные свойства внутри payload можно игнорировать.
- seq — неотрицательное целое число.

## CRC-32
CRC-32/IEEE: reflected polynomial 0xEDB88320, init 0xFFFFFFFF, xorout 0xFFFFFFFF. Контрольная сумма считается по точным UTF-8 байтам компактного JSON без свойства crc32, но с закрывающей фигурной скобкой. crc32 добавляется последним. Повторная сериализация JSON для проверки CRC запрещена.

## Message types
IDENTIFY, IDENTIFICATION_RESPONSE, TIME, DEVICE_STATUS, TELEMETRY, HEARTBEAT, EVENT, DIAGNOSTICS, COMMAND, RESPONSE, CONFIGURATION.

## Payload contracts
- IDENTIFY: payload может быть пустым.
- IDENTIFICATION_RESPONSE: model, firmware_version, protocol_version, capabilities[].
- TIME: source=DS3231, quality=valid|invalid. При доступном календарном показании передаётся rtc_reading_utc. Только при достоверном времени дополнительно передаётся rtc_utc. Период передачи — не реже раза в секунду. Windows считает показание устаревшим при отсутствии обновлений более 10 секунд.
- TELEMETRY: measurements[]; каждый элемент содержит sensor_id, kind, value, unit, timestamp_utc, quality, status. Будущие типы измерений не требуют нового типа кадра.
- DEVICE_STATUS: uptime_seconds, wifi_mode, wifi_state, rtc_state, gateway_uart_state, ip, sensor_states[].

## COMMAND: установка RTC
На этапе разработки разрешена команда установки времени без нового пароля или сопряжения.

```json
{
  "command": "RTC_SET",
  "utc": "2026-12-07T20:00:00.0000000Z"
}
```

utc обязательно и содержит полный календарный момент в UTC. Если пользователь корректирует только время, Windows сохраняет текущую дату RTC в отправляемом значении; если только дату — сохраняет текущее время RTC. Контроллер не подменяет время компьютера и не корректирует только отображение.

## RESPONSE
Поля: request_id, result=success|error, error_code, message. Для RTC_SET success отправляется только после записи и успешного повторного чтения DS3231. После успешного ответа контроллер сразу отправляет новый TIME.

## Правила обработки
1. До обработки проверить длину кадра, JSON, версию, типы полей и CRC.
2. Команды с повторным ID сообщения не выполняются повторно.
3. Ошибка DS3231 не останавливает сетевые и UART службы.
4. Ошибка Gateway не останавливает RTC и связь с Windows.
5. Sensor передаёт измерения Gateway через ESP-NOW; Gateway передаёт агрегированные кадры TELEMETRY PC Communication по UART.
6. USB и TCP используют одинаковый протокол.
7. Коррекция напряжения, тока, мощности и температуры добавляется отдельными командами калибровки после фиксации алгоритмов и источников измерений. Нельзя изображать успешную калибровку изменением только UI.
8. Аутентификация и сопряжение откладываются до завершения этапа разработки. Перед эксплуатацией в недоверенной сети удалённые команды должны быть защищены.
