# Сетевая архитектура Solar Power Plant

## Режимы PC Communication ESP8266

### SoftAP — прямая связь
ESP8266 создаёт WPA2-защищённую сеть с именем, содержащим короткий ID устройства. Windows подключается к ней напрямую. Контроллер обнаруживается через UDP discovery и проверяется по device_id.

### STA — домашний роутер
ESP8266 подключается к SSID и паролю домашнего роутера. Адрес получает по DHCP. Windows выполняет UDP discovery в локальной сети и открывает TCP канал. IP может меняться; постоянная идентичность — device_id.

### USB Service
USB Serial остаётся доступным в обоих Wi-Fi режимах и используется для настройки и диагностики.

## Порты и скорости
- USB Serial: 115200 бод.
- UDP discovery: 8766.
- TCP: 8765.
- Gateway UART: 19200 бод, D5/GPIO14 RX и D6/GPIO12 TX на Wemos D1 mini.

## Gateway
Sensor передаёт измерения шлюзу по ESP-NOW. Gateway агрегирует данные и отправляет кадры Protocol v1 типа TELEMETRY на PC Communication по UART. PC Communication проверяет CRC и перенаправляет телеметрию в Windows через USB и TCP. Отсутствие Gateway не блокирует RTC и сетевые службы.

## Подключение Windows
1. Windows обнаруживает ESP через UDP discovery либо выбирает COM-порт.
2. Открывает USB Serial или TCP.
3. Отправляет IDENTIFY.
4. ESP отвечает IDENTIFICATION_RESPONSE.
5. TIME, DEVICE_STATUS и TELEMETRY передаются одинаково по USB/TCP.

## Режим разработки и безопасность
На этапе разработки команды RTC разрешены без нового пароля или сопряжения по прямому решению владельца проекта. Существующий пароль Wi-Fi сохранён. Перед эксплуатацией в недоверенной сети удалённые команды должны получить аутентификацию. UDP discovery служит только для поиска устройства.
