# ESP8266 Gateway firmware

Companion sketch for `ESP32_Admin/ESP32_Admin.ino` on branch `esp32-admin-refactor`.

## I2C wiring

- ESP8266 NodeMCU: SDA = D2 / GPIO4, SCL = D1 / GPIO5.
- ESP32 Dev Module: SDA = GPIO21, SCL = GPIO22.
- DS3231: address `0x68`, connected to the same SDA/SCL bus.
- ESP32 endpoint: I2C slave address `0x42`.
- The browser admin and IR remote can set the DS3231 date/time through the ESP32; the gateway writes the command to RTC.
- Connect GND between both boards. Keep the bus at 3.3 V logic and ensure pull-ups do not pull SDA/SCL to 5 V.

The ESP8266 is the I2C master. It reads the DS3231 once per second and sends a CRC-checked packet to the ESP32 10 times per second. Each packet contains the time and the latest valid ESP-NOW sensor sample (sensor ID, voltage, current, power, shunt voltage, and truncated 16-bit sensor packet number). The data frame is 31 bytes. The ESP32 reply is 12 bytes: the 3-byte ACK plus an optional one-shot RTC date/time write command.

## UART telemetry to PC Communication

The gateway additionally sends Protocol v1 JSON Lines telemetry to the separate Wemos D1 mini running `PC_Communication`. This does not replace the existing I2C link to ESP32.

| ESP8266_Gateway | PC_Communication commutator |
|---|---|
| D5 / GPIO14 (TX) | D5 / GPIO14 (RX) |
| D6 / GPIO12 (RX) | D6 / GPIO12 (TX) |
| GND | GND |

- UART speed: 19200 baud; logic levels: 3.3 V.
- Frames: Protocol v1 `TELEMETRY`, CRC-32/IEEE, newline-delimited JSON.
- Fresh sensor samples (not older than 3 seconds) are sent for sensor IDs 1 and 2.
- Each sample currently contains `voltage` (V), `current` (A), `power` (W), and `shunt_voltage` (mV).
- The gateway uses the Protocol v1 invalid-time sentinel in the UART frame. The commutator replaces measurement timestamps with its own DS3231 time before forwarding to Windows.
- No fresh sensor samples means no empty telemetry frame is sent.

## ESP-NOW sensors

- ESP-NOW channel: 1.
- The receive packet must match the existing sensor structure: `char name[20]; uint8_t sensorId; float voltage,current,power,shuntVoltage; uint32_t packetNumber;`
- Only sensor IDs 1 and 2 are accepted; the gateway is configured for exactly two PV strings / sensors. A sample is considered stale after 3 seconds and is no longer forwarded as valid.
- Sensor values are forwarded as floats. The ESP32 prints received time and sensor values to Serial at 115200 baud.
- This gateway sketch does not configure INA226 itself; it receives measurements from the ESP-NOW sensor node(s).

## Status indicators

- TFT Wi-Fi icon: green when ESP32 is connected to Wi-Fi, red when disconnected; green bars reflect RSSI.
- TFT gateway icon: green only after a valid CRC-checked packet arrives from the ESP8266; red after 500 ms without a valid packet.
- The two indicators are independent and hidden while the IR remote text editor/menu is open.

## Flashing

1. Open `ESP8266_Gateway/ESP8266_Gateway.ino` in Arduino IDE and upload it to the ESP8266.
2. Open `ESP32_Admin/ESP32_Admin.ino` as the ESP32 sketch (keep the companion files in the same sketch folder) and upload it to the ESP32.
3. Open Serial Monitor at 115200 baud on the ESP8266 and ESP32 to verify DS3231 time, sensor packets, and I2C acknowledgements.
4. On the ESP32 TFT, check the top-right Wi-Fi and gateway indicators.

The source has not been compiled or hardware-tested here. Compile both sketches locally in Arduino IDE before uploading.
