# Сетевая и аппаратная архитектура Solar Power Plant

## Роли плат

### ESP8266_Gateway
- Принимает измерения Sensor по ESP-NOW, канал 1.
- Хранит последние значения до двух датчиков.
- Отвечает на запросы Switchboard по UART.
- Не имеет DS3231, не использует I2C/EEPROM и не подключается напрямую к Windows.

### Switchboard — центральный коммутатор ESP8266
- Содержит DS3231, которая является единственным источником календарного времени системы.
- Запрашивает телеметрию Gateway по UART и принимает ответы.
- Проверяет кадры Protocol v1, добавляет временные метки DS3231.
- Передаёт итоговую телеметрию и служебные сообщения в Windows по USB или Wi-Fi.

## Утверждённая схема

`Sensor (INA226) → ESP-NOW → ESP8266_Gateway ↔ UART ↔ Switchboard (DS3231) → USB/Wi-Fi → Solar Power Plant`

Gateway не отправляет данные в Windows напрямую. Обмен Gateway ↔ Switchboard двусторонний: Switchboard посылает запросы/команды, Gateway отвечает телеметрией или статусом.

## UART Gateway ↔ Switchboard

- Скорость: 19200 бод.
- Формат: Protocol v1, JSON Lines, CRC-32/IEEE.
- Switchboard: D5/GPIO14 RX, D6/GPIO12 TX.
- Gateway: D5/GPIO14 RX, D6/GPIO12 TX.
- Подключение перекрёстное: Switchboard TX (D6) → Gateway RX (D5); Gateway TX (D6) → Switchboard RX (D5).
- GND обеих плат соединяется. Уровни сигналов — 3,3 В.

Switchboard отправляет `REQUEST / GET_TELEMETRY` примерно раз в секунду. Текущая прошивка Gateway отвечает TELEMETRY с measurements[] и sensor_states[], даже если измерений нет. Gateway подтверждается только после корректного кадра Protocol v1 с CRC-32. Команды PING, SENSOR_OTA, SENSOR_CALIBRATION и SENSOR_LINK_CONTROL проходят через UART. Команда GATEWAY_LINK_CONTROL на Switchboard приостанавливает или возобновляет запросы и передачу команд; UART остаётся запущенным для восстановления обмена.

## Режимы связи Switchboard с Windows

### SoftAP — прямая связь
Switchboard создаёт WPA2-защищённую сеть с именем, содержащим короткий ID устройства. Windows подключается к ней напрямую. Контроллер обнаруживается через UDP discovery и проверяется по device_id.

### STA — домашний роутер
Switchboard подключается к SSID и паролю домашнего роутера. Адрес получает по DHCP. Windows выполняет UDP discovery в локальной сети и открывает TCP канал. IP может меняться; постоянная идентичность — device_id.

### USB Service
USB Serial остаётся доступным в обоих Wi-Fi режимах и используется для настройки и диагностики.

## Порты и скорости

- USB Serial Switchboard: 115200 бод.
- UDP discovery Switchboard: 8766.
- TCP Switchboard: 8765.
- UART Gateway ↔ Switchboard: 19200 бод.

## Подключение Windows

1. Windows обнаруживает Switchboard через UDP discovery либо выбирает COM-порт.
2. Открывает USB Serial или TCP.
3. Отправляет IDENTIFY.
4. Switchboard отвечает IDENTIFICATION_RESPONSE.
5. Switchboard передаёт TIME, DEVICE_STATUS и TELEMETRY одинаково по USB/TCP.

## Время и устойчивость

DS3231 подключена только к Switchboard по I2C. Все временные метки, которые уходят в Solar Power Plant, формируются коммутатором. Если DS3231 недоступна или её качество не подтверждено, передаётся sentinel и invalid quality; USB, Wi-Fi и UART продолжают работать.

Ошибка или отсутствие Gateway не блокирует RTC и сетевые службы Switchboard. Отсутствие свежих данных датчиков не создаёт фиктивные измерения. SENSOR_LINK_CONTROL позволяет приостанавливать/возобновлять передачу измерений выбранного канала; при паузе датчик продолжает отправлять статусные ESP-NOW кадры для подтверждения доступности и восстановления.

## Режим разработки и безопасность

На этапе разработки команды RTC и передачи команд датчикам разрешены без нового пароля или сопряжения по прямому решению владельца проекта. Существующий пароль Wi-Fi сохранён. Перед эксплуатацией в недоверенной сети удалённые команды должны получить аутентификацию. UDP discovery служит только для поиска устройства.
