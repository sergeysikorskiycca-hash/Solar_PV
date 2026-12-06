# Firmware/ESP8266/Network/Discovery

UDP discovery на порту 8766. При получении `SPP_DISCOVER/1\n` отправляет компактное объявление сервиса с постоянным device_id, моделью, версией прошивки, режимом Wi-Fi и TCP-портом.