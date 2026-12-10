# Solar Power Plant — Protocol v1

Нормативный формат сообщений для Windows ↔ Switchboard и Switchboard ↔ ESP8266_Gateway. USB, TCP и UART используют один формат кадров.

## Wire format

- UTF-8 compact JSON Lines: один объект на строку, окончание LF.
- Максимальный размер — 2048 байт вместе с LF.
- Порядок верхнеуровневых свойств: v,type,id,seq,device,timestamp,payload,crc32.
- timestamp — UTC ISO-8601 с суффиксом Z. Если достоверного времени нет, используется `1970-01-01T00:00:00.0000000Z`; это sentinel, а не показание RTC.
- Неизвестные свойства внутри payload можно игнорировать.
- seq — неотрицательное целое число.
- Кадры передаются без форматирования и пробелов.

## CRC-32

CRC-32/IEEE: reflected polynomial 0xEDB88320, init 0xFFFFFFFF, xorout 0xFFFFFFFF. Контрольная сумма считается по точным UTF-8 байтам компактного JSON без свойства crc32, но с закрывающей фигурной скобкой. crc32 добавляется последним. Повторная сериализация JSON для проверки CRC запрещена.

## Message types

IDENTIFY, IDENTIFICATION_RESPONSE, TIME, DEVICE_STATUS, TELEMETRY, HEARTBEAT, EVENT, DIAGNOSTICS, COMMAND, REQUEST, RESPONSE, GATEWAY_RESPONSE, CONFIGURATION.

## Payload contracts

- IDENTIFY: payload может быть пустым.
- IDENTIFICATION_RESPONSE: model, firmware_version, protocol_version, capabilities[].
- TIME: source=DS3231, quality=valid|invalid. При доступном календарном показании передаётся rtc_reading_utc. Только при достоверном времени дополнительно передаётся rtc_utc. Switchboard отправляет TIME не реже раза в секунду. Windows считает показание устаревшим при отсутствии обновлений более 10 секунд.
- TELEMETRY: measurements[]; каждый элемент содержит sensor_id, kind, value, unit, quality и status. Для измерений INA226 quality=valid и status=ok допускаются только после успешного чтения нужных I²C-регистров. При ошибке чтения передаётся quality=invalid, status=i2c_read_error; значение 0 в таком элементе — только технический placeholder и не является измерением. Для старых пакетов датчика без флагов качества передаётся quality=invalid, status=sensor_status_unavailable. Windows не показывает такие значения как достоверные и не допускает их использование для коррекции. Временная метка общая для всех измерений и берётся из timestamp внешнего кадра (DS3231 на Switchboard); для обратной совместимости Windows также принимает старое поле timestamp_utc внутри отдельного измерения, если оно присутствует. Для текущих двух датчиков Windows использует kind=voltage (В), current (А) и power (Вт); shunt_voltage (mV) остаётся диагностическим измерением. Дополнительно sensor_calibrations[] содержит sensor_id, current_factor и voltage_factor — действующие коэффициенты из EEPROM соответствующего датчика; поле сохраняется в каждом TELEMETRY, чтобы Windows обновляла кэш актуальности коэффициентов. sensor_states[] содержит подтверждённое состояние каждого канала: connected, disconnected или disabled. Gateway отправляет TELEMETRY и при пустом measurements[], чтобы Windows могла отличить работающий Gateway от недоступных датчиков. Новое значение рассчитывается относительно действующего: `новый коэффициент = действующий коэффициент × эталон / текущее показание`. Напряжение и ток калибруются независимо; мощность отдельно не калибруется и вычисляется датчиком как `P = U × I` после применения коэффициентов. Будущие типы измерений не требуют нового типа кадра.
- DEVICE_STATUS: uptime_seconds, wifi_mode, wifi_state, rtc_state, gateway_enabled, gateway_uart_state, gateway_received_frames, ip. gateway_uart_state принимает connected, waiting, disabled или unavailable. Состояние датчиков берётся только из текущего TELEMETRY кадра Gateway, а не из кэшированного DEVICE_STATUS.
- RESPONSE: request_id, result=success|error|no_data, error_code, message. Для SENSOR_CALIBRATION и SENSOR_LINK_CONTROL успешный RESPONSE от Switchboard является только промежуточным подтверждением принятия/передачи команды.
- GATEWAY_RESPONSE: ответ Gateway, переданный Switchboard в Windows; содержит request_id, result, error_code и message. Для SENSOR_CALIBRATION успех GATEWAY_RESPONSE формируется только после ответа датчика о записи EEPROM и проверочного чтения. Для SENSOR_LINK_CONTROL — только после подтверждения выбранного датчика.

## REQUEST: Switchboard → Gateway

Switchboard отправляет Gateway запрос примерно раз в секунду:

```json
{
  "v": 1,
  "type": "REQUEST",
  "id": "m-1",
  "seq": 1,
  "device": "esp8266-gateway",
  "timestamp": "1970-01-01T00:00:00.0000000Z",
  "payload": {
    "command": "GET_TELEMETRY"
  }
}
```

Gateway проверяет размер, JSON, версию, адрес назначения и CRC-32. В текущей прошивке он всегда отвечает TELEMETRY: measurements[] может быть пустым, а sensor_states[] сообщает состояние каждого канала. RESPONSE с result=no_data остаётся допустимым для совместимости со старой прошивкой Gateway, но текущая версия его не использует.

Дополнительные команды через тот же UART:

- `PING` — проверка доступности Gateway. Windows может отправить `COMMAND/PING` коммутатору; коммутатор передаёт запрос Gateway по UART и возвращает в Windows промежуточный `RESPONSE` о передаче, затем итоговый `GATEWAY_RESPONSE` с ответом шлюза.
- `GATEWAY_LINK_CONTROL` — payload: enabled (boolean). Switchboard приостанавливает или возобновляет запросы GET_TELEMETRY и передачу команд в Gateway. UART остаётся физически подключённым, чтобы Windows могла включить обмен обратно. DEVICE_STATUS сообщает gateway_enabled и gateway_uart_state. Состояние разрешения обмена хранится в RAM Switchboard и после его перезапуска по умолчанию включено.
- `SENSOR_LINK_CONTROL` — payload: sensor_id (1 или 2), enabled (boolean). Gateway передаёт команду выбранному каналу ESP-NOW. Датчик прекращает или возобновляет передачу измерений и подтверждает изменение; в отключённом состоянии отправляет короткий статусный кадр, чтобы Gateway мог подтвердить доступность и принять команду восстановления. Радиоприём ESP-NOW остаётся активным. Состояние не сохраняется в EEPROM и после перезапуска датчика передача измерений включается по умолчанию.
- Подтверждение связи Gateway не требует периодического PING: используется штатный обмен GET_TELEMETRY/TELEMETRY. Switchboard считает Gateway доступным только после корректного Protocol v1 кадра с проверенным CRC-32. Связь с каждым датчиком подтверждается его свежим измерительным или статусным ESP-NOW кадром.
- `SENSOR_OTA` — payload: sensor_id (1 или 2); Gateway передаёт OTA-команду выбранному датчику по ESP-NOW.
- `SENSOR_CALIBRATION` — payload: sensor_id, current_factor, voltage_factor; Gateway передаёт коэффициенты выбранному датчику по ESP-NOW. Команда содержит внутренний request token, вычисленный из исходного request_id. Gateway не повторяет ESP-NOW отправку автоматически: при отказе первой постановки в очередь возвращает ошибку, а при отсутствии ответа датчика завершает ожидание тайм-аутом. При отсутствии итогового подтверждения Windows показывает ручную кнопку повторной отправки; повтор использует тот же request_id и те же параметры. Switchboard пропускает такой повтор, Gateway передаёт его датчику, а датчик сверяет token с сохранённой историей выполненных операций в EEPROM. Совпавший запрос подтверждается без повторной записи/применения коэффициентов; повторное использование token с другими параметрами отклоняется. После новой коррекции датчик хранит последние 8 завершённых запросов. Gateway возвращает итоговый RESPONSE с исходным request_id и фактическими коэффициентами. До этого подтверждение Switchboard означает только передачу команды шлюзу.

Ответ Gateway содержит исходный request_id. Switchboard передаёт его в Windows как GATEWAY_RESPONSE.

## TELEMETRY и время

Gateway не имеет DS3231 и не является источником календарного времени. Его кадры содержат sentinel timestamp. Switchboard принимает измерения, проверяет CRC-32, читает собственную DS3231 и заменяет timestamp каждого измерения и общего кадра на время коммутатора. Если время RTC не подтверждено, timestamp остаётся sentinel, а качество времени помечается как invalid.

Только Switchboard передаёт итоговую телеметрию в Windows через USB и TCP. Прямой канал Gateway → Windows/Solar Power Plant запрещён архитектурой.

## COMMAND: установка RTC

Windows отправляет Switchboard Protocol v1 COMMAND с payload:

```json
{
  "command": "RTC_SET",
  "utc": "2026-12-07T20:00:00.0000000Z"
}
```

utc обязательно и содержит полный календарный момент в UTC. Если пользователь корректирует только время, Windows сохраняет текущую дату RTC в отправляемом значении; если только дату — сохраняет текущее время RTC. Контроллер не подменяет время компьютера и не корректирует только отображение.

## RESPONSE

Поля: request_id, result=success|error, error_code, message. Для RTC_SET success отправляется только после записи и успешного повторного чтения DS3231. После успешного ответа Switchboard сразу отправляет новый TIME.

## Правила обработки

1. До обработки проверить длину кадра, JSON, версию, типы полей и CRC.
2. Повторный ID команды обычно отклоняется Switchboard. Единственное исключение — SENSOR_CALIBRATION: явный повтор из окна коррекции проходит по прежнему request_id, а датчик защищает операцию от повторного применения по истории token в EEPROM.
3. Ошибка DS3231 не останавливает USB, Wi-Fi или UART.
4. Ошибка Gateway не останавливает RTC и связь Switchboard с Windows.
5. Sensor передаёт измерения Gateway через ESP-NOW; Switchboard запрашивает Gateway по UART и получает TELEMETRY/RESPONSE.
6. Switchboard добавляет время DS3231 и является единственным узлом передачи данных в Solar Power Plant.
7. USB и TCP используют одинаковый протокол.
8. Калибровка и OTA передаются Windows → Switchboard → UART → Gateway → ESP-NOW → Sensor. Для калибровки итоговый GATEWAY_RESPONSE приходит только после ответа датчика о сохранении и проверке EEPROM; действующие коэффициенты передаются Windows в sensor_calibrations[] телеметрии.
9. Аутентификация и сопряжение откладываются до завершения этапа разработки. Перед эксплуатацией в недоверенной сети удалённые команды должны быть защищены.
