SOLAR_PV — РЕПОЗИТОРИЙ ПРОЕКТОВ
================================

Назначение
----------
Репозиторий содержит три активных проекта:

1. Solar Power Plant — система мониторинга солнечной электростанции: Windows-приложение и прошивки контроллеров.
2. Ollama Control — Windows-программа для управления локальной Ollama.
3. Chat Voice — отдельное Windows-приложение для локального голосового общения с ChatGPT через Firefox.

СТРУКТУРА
---------

/Program/
    /Solar_Power_Plant/   — приложение, прошивки, документация и инструменты Solar Power Plant.
    /Ollama_Control/      — исходный код и документация Ollama Control.
    /Chat_Voice/          — локальный голосовой интерфейс ChatGPT и Firefox Bridge.
    AI_ENTRY_GATE.md      — обязательный входной контроль для ИИ-разработчиков.
    README.md             — описание каталога проектов.

/.github/workflows/
    ollama-control-release.yml
    solar-power-plant-build.yml

Оба workflow предназначены для ручного запуска из ветки main. Изменение файлов не запускает сборку автоматически.

/IMG/                    — графические материалы репозитория.
/Шпаргалка/              — справочные заметки, характеристики, скриншоты и факты; это не список задач.
/AGENTS.md               — общие инструкции для разработчиков и ИИ-агентов.

SOLAR POWER PLANT
-----------------
Основной каталог: Program/Solar_Power_Plant/

Внутри находятся:
- Solar_Power_Plant_App/ — настольное Windows-приложение.
- Firmware/Sensor/ — измерительные узлы ESP8266.
- Firmware/ESP8266_Gateway/ — шлюз ESP-NOW ↔ UART.
- Firmware/Switchboard/ — коммутатор с DS3231, USB и Wi-Fi.
- Documentation/ — архитектура, протоколы и аппаратные подключения.
- Objects/, Styles/, themes/ — ресурсы энергетической схемы и палитры.
- tools/ — проверки целостности и цветовой архитектуры.

Маршрут данных: Sensor → ESP-NOW → Gateway → UART → Switchboard → USB/Wi-Fi → Windows-приложение.
Gateway не подключается к приложению напрямую. DS3231 находится на Switchboard.

OLLAMA CONTROL
--------------
Основной каталог: Program/Ollama_Control/

Русскоязычная Windows-программа для управления локальной Ollama и мониторинга процессов Ollama/OpenCode. Подробности и команда сборки приведены в Program/Ollama_Control/README.md.

ПРАВИЛА РАБОТЫ
--------------
- Рабочая ветка — main. Не создавать дополнительные ветки без согласования.
- Перед работой читать AGENTS.md и Program/AI_ENTRY_GATE.md, затем документацию конкретного проекта.
- Не создавать новые рабочие копии проектов вне каталогов Program/.
- Не удалять и не перемещать файлы без проверки и согласования.
- Сборки, тесты, запуск программ и прошивка оборудования выполняются только по прямому разрешению пользователя.
- GitHub Actions релизов запускаются вручную; автоматические сборки при push/pull request не включать без согласования.

Ссылки
------
Репозиторий: https://github.com/sergeysikorskiycca-hash/Solar_PV
Solar Power Plant: https://github.com/sergeysikorskiycca-hash/Solar_PV/tree/main/Program/Solar_Power_Plant
Ollama Control: https://github.com/sergeysikorskiycca-hash/Solar_PV/tree/main/Program/Ollama_Control
Chat Voice: https://github.com/sergeysikorskiycca-hash/Solar_PV/tree/main/Program/Chat_Voice
