# DS3231 RTC driver

Реализация: `src/Drivers/DS3231/Ds3231Rtc.h/.cpp`. SDA D2/GPIO4, SCL D1/GPIO5, I²C 50 kHz, адрес 0x68. Проверяются BCD, 12/24 часа, календарная дата и OSF. RTC хранит UTC.
