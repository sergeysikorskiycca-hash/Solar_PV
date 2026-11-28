# Windows programs

В этой папке размещаются программы и материалы, относящиеся к разработке приложений для Windows.

## Обязательное правило входа

При входе в папку `New_Program/Windows_programs` перед началом любой работы обязательно полностью прочитай оба файла:

1. [AGENTS.md](https://github.com/sergeysikorskiycca-hash/Solar_PV/blob/main/New_Program/Windows_programs/AGENTS.md "AGENTS.md")
2. [README.md](https://github.com/sergeysikorskiycca-hash/Solar_PV/blob/main/New_Program/Windows_programs/README.md "README.md")

Всё, что написано в этих файлах, является обязательным к исполнению. Не начинай анализ задачи, изучение или изменение файлов, пока оба документа не прочитаны и их инструкции не выполнены.

## Обязательная архитектура цветов

Для любых изменений интерфейса обязательно соблюдай [COLOR_ARCHITECTURE.md](COLOR_ARCHITECTURE.md). В программе разрешены только два централизованных источника цветовых значений:

- [SYSTEM_THEME](themes/system/README.md) — системный интерфейс.
- [WORKSPACE_THEME](themes/workspace/README.md) — рабочая среда.

Локальные цветовые определения запрещены. Соблюдение правила автоматически проверяется GitHub Actions при изменениях в этой папке и при pull request в `main`. Скрипт проверки: [tools/check_color_policy.py](tools/check_color_policy.py).
