# Solar Power Plant — Protocol v1

Этот документ является нормативным дополнением к `Solar_Power_Plant_App/Connections/Protocol/README.md`. Любая реализация Windows и ESP8266 должна совпадать по байтам.

## Wire format
- UTF-8 compact JSON Lines, один объект на кадр, завершается LF.
- Максимум 2048 байт включая LF.
- Фиксированный порядок верхнеуровневых свойств: `v,type,id,seq,device,timestamp,payload,crc32`.
- `timestamp` всегда UTC в формате ISO-8601 round-trip с `Z`.
- Неизвестные свойства допустимы только внутри payload и не должны менять смысл известных полей.
- `seq` — неотрицательный возрастающий счётчик отправителя в диапазоне Int64, в JSON передаётся целым числом.

## CRC
CRC-32/IEEE: reflected polynomial 0xEDB88320; init 0xFFFFFFFF; xorout 0xFFFFFFFF. CRC считается по точным UTF-8 байтам компактного JSON с теми же полями, но без свойства `crc32`; закрывающая скобка присутствует. Полученное число добавляется последним полем `crc32`. Получатель вычисляет CRC по исходным байтам до этого последнего свойства, добавив закрывающую скобку; повторно сериализовывать разобранный JSON нельзя. Пробелы и форматирование запрещены.

## Обязательные типы
- IDENTIFY
- IDENTIFICATION_RESPONSE
- AUTH_CHALLENGE
- AUTH_RESPONSE
- DEVICE_STATUS
- TIME
- TELEMETRY
- HEARTBEAT
- EVENT
- DIAGNOSTICS
- COMMAND
- RESPONSE
- CONFIGURATION

## Payload contracts
- IDENTIFY: `client`, `supported_protocols`.
- IDENTIFICATION_RESPONSE: `model`, `firmware_version`, `protocol_version`, `capabilities`.
- TIME: `rtc_utc`, `source` (DS3231), `quality`. Контроллер передаёт актуальное RTC-время не реже одного раза в секунду; Windows считает его устаревшим, если обновления нет более 10 секунд.
- TELEMETRY: `measurements[]`, каждый элемент: `sensor_id`, `kind`, `value`, `unit`, `timestamp_utc`, `quality`, `status`.
- DEVICE_STATUS: `uptime_seconds`, `wifi_mode`, `wifi_state`, `rtc_state`, `sensor_states`.
- AUTH_CHALLENGE / AUTH_RESPONSE: случайный nonce и HMAC-SHA256 proof, детали сопряжения должны быть завершены до включения удалённых команд.
- RESPONSE: `request_id`, `result`, `error_code`, `message`.

## Правила обработки
- Сначала проверить длину, JSON, версию, CRC и device_id, только потом обрабатывать payload.
- Идентификация транспорта не означает идентификацию устройства.
- Идентификация устройства не означает успешную аутентификацию.
- Дубликаты ID/sequence не должны повторно выполнять команды.
- Устаревшие timestamp/sequence маркируются диагностикой.
- При отсутствии RTC время не заменять системным временем ПК.
- Любая команда изменения конфигурации требует явного подтверждения и RESPONSE.
- Команды обновления прошивки — отдельный будущий этап, не часть базового протокола.

## Совместимость
Версия протокола увеличивается при несовместимом изменении структуры/семантики. Контроллер сообщает поддерживаемые версии и capabilities. Клиент не отправляет команды, не поддерживаемые устройством.
