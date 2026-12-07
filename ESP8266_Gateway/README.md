# ESP8266 Gateway firmware

Companion sketch for `ESP32_Admin/ESP32_Admin.ino`.

## Место Gateway в общей архитектуре Solar_PV

Утверждённая цепочка передачи данных:

`Датчики солнечных строк`
→ **ESP-NOW**
→ **ESP8266 Gateway**
→ **UART**
→ **Коммутатор ESP8266 (PC_Communication)**
→ **USB (отладка) / Wi-Fi (AP или роутер)**
→ **Solar Power Plant**.

Обязанности узлов:

- **ESP8266 Gateway** принимает измерения датчиков по ESP-NOW, обрабатывает их и передаёт телеметрию коммутатору по UART.
- **Коммутатор PC_Communication** принимает телеметрию Gateway, использует установленную на нём DS3231 как источник системного времени, объединяет и подготавливает данные и сам передаёт их в Solar Power Plant.
- **Solar Power Plant** получает данные от коммутатора. Прямого канала Gateway → Solar Power Plant в архитектуре нет.

**DS3231 физически установлена на коммутаторе, не на Gateway.** Время коммутатора является авторитетным временем для данных, отправляемых в Solar Power Plant. Если в текущем/старом скетче Gateway остались обращения к DS3231, это устаревшая логика и её нельзя считать источником времени для приложения.

Не переносить передачу данных в приложение на Gateway и не обходить коммутатор. Между Gateway и коммутатором сохраняется отдельный UART-протокол. Основной поток телеметрии по UART направлен от Gateway к коммутатору; при необходимости команды управления могут идти в обратную сторону.

## I2C link to ESP32

I2C is a separate Gateway ↔ ESP32 connection and is not the route used to deliver telemetry to Solar Power Plant.

- ESP8266 NodeMCU: SDA = D2 / GPIO4, SCL = D1 / GPIO5.
- ESP32 Dev Module: SDA = GPIO21, SCL = GPIO22.
- ESP32 endpoint: I2C slave address `0x42`.
- Connect GND between both boards. Keep the bus at 3.3 V logic and ensure pull-ups do not pull SDA/SCL to 5 V.

The current/legacy gateway sketch contains RTC read/write code and includes time fields in its I2C packet. This does not change the approved hardware architecture: the physical DS3231 is on the commutator. Treat Gateway RTC polling and its timestamp as legacy behavior until the firmware is deliberately refactored. Do not reconnect or add a DS3231 to Gateway just to satisfy this old code.

## UART telemetry to PC_Communication commutator

The gateway sends Protocol v1 JSON Lines telemetry to the separate Wemos D1 mini running `PC_Communication`. This is the only route for Gateway telemetry to reach Solar Power Plant: the commutator receives the UART data, applies its DS3231 time, and forwards the prepared data to the application over USB during debugging or Wi-Fi in the AP/router modes. The gateway does not send telemetry directly to Solar Power Plant.

| PC_Communication commutator | ESP8266_Gateway |
|---|---|
| D5 / GPIO14 (RX) | D6 / GPIO12 (TX) |
| D6 / GPIO12 (TX) | D5 / GPIO14 (RX) |
| GND | GND |

- UART speed: 19200 baud; logic levels: 3.3 V.
- Frames: Protocol v1 `TELEMETRY`, CRC-32/IEEE, newline-delimited JSON.
- Fresh sensor samples (not older than 3 seconds) are sent for sensor IDs 1 and 2.
- Each sample currently contains `voltage` (V), `current` (A), `power` (W), and `shunt_voltage` (mV).
- The gateway uses the Protocol v1 invalid-time sentinel in the UART frame. The commutator replaces measurement timestamps with its own DS3231 time before forwarding to Solar Power Plant.
- No fresh sensor samples means no empty telemetry frame is sent.

## ESP-NOW sensors

- ESP-NOW channel: 1.
- The receive packet must match the existing sensor structure: `char name[20]; uint8_t sensorId; float voltage,current,power,shuntVoltage; uint32_t packetNumber;`
- Only sensor IDs 1 and 2 are accepted; the gateway is configured for exactly two PV strings / sensors. A sample is considered stale after 3 seconds and is no longer forwarded as valid.
- Sensor values are forwarded as floats.
- This gateway sketch does not configure INA226 itself; it receives measurements from the ESP-NOW sensor node(s).

## Status indicators

- TFT Wi-Fi icon: green when ESP32 is connected to Wi-Fi, red when disconnected; green bars reflect RSSI.
- TFT gateway icon: green only after a valid CRC-checked packet arrives from the ESP8266; red after 500 ms without a valid packet.
- The two indicators are independent and hidden while the IR remote text editor/menu is open.

## Flashing

1. Open `ESP8266_Gateway/ESP8266_Gateway.ino` in Arduino IDE and upload it to the ESP8266.
2. Open `ESP32_Admin/ESP32_Admin.ino` as the ESP32 sketch (keep the companion files in the same sketch folder) and upload it to the ESP32.
3. Open Serial Monitor at 115200 baud on the ESP8266 and ESP32 to verify sensor packets and I2C acknowledgements.
4. On the ESP32 TFT, check the top-right Wi-Fi and gateway indicators.

The source has not been compiled or hardware-tested here. Compile both sketches locally in Arduino IDE before uploading.
