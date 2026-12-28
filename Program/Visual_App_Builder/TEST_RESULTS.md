# Результаты проверок

## Аудит репозитория — 2026-12-28
- Репозиторий и ветка main проверены.
- Прочитаны AGENTS.md, Program/AI_ENTRY_GATE.md, README и документы updater template.
- Изучены существующие workflow; соседние workflow не изменялись.
- Исходные SHA updater template сверены перед копированием.

## Статическая проверка исходников — 2026-12-28
| Проверка | Результат | Примечание |
|---|---|---|
| App.xaml XML tag balance | Успех | Все теги закрыты |
| MainWindow.xaml XML tag balance | Успех | Все теги закрыты |
| VisualAppBuilder.csproj XML tag balance | Успех | Все теги закрыты |
| MainWindow.xaml.cs braces | Успех | Количество открывающих/закрывающих скобок совпадает |
| ProjectCommands.cs braces | Успех | Количество открывающих/закрывающих скобок совпадает |
| ProjectCommandManager.cs braces | Успех | Количество открывающих/закрывающих скобок совпадает |
| RecoveryService.cs braces | Успех | Количество открывающих/закрывающих скобок совпадает |
| Updater template source SHA | Успех | Все три SHA совпали с исходными файлами |

Это статическая проверка структуры файлов, не компиляция и не runtime тест.

## Не выполнялось
| Проверка | Статус |
|---|---|
| MSBuild / компиляция WPF | Не запускалась |
| Запуск приложения | Не запускался |
| JSON round-trip test | Не запускался |
| Drag-and-drop UI test | Не запускался |
| Undo/Redo UI test | Не запускался |
| Crash recovery test | Не запускался |
| Unit/integration tests | Не запускались |
| GitHub Actions | Не запускались |

## Будущие обязательные тесты
- Сериализация/десериализация проекта и миграция схемы.
- Сохранение ID после переименования и перемещения компонентов.
- Undo/redo, включая ветвление истории.
- Восстановление после аварийного закрытия.
- Контраст и полнота тем для всех состояний компонентов.
- Валидация отсутствующих обработчиков и несовместимых свойств.
- Защита пользовательского кода при регенерации.
- Offline build при отключённой сети.
- XP/Win7/8.1/Win10 x86/x64 smoke tests согласно заявленной матрице.
- Обновление, rollback, повреждённый архив, неверный SHA-256, нехватка диска, заблокированные файлы, отсутствие marker и PreservePaths.

## Workflow сборки
- Добавлен manual-only workflow `.github/workflows/visual-app-builder-build.yml`.
- Проверено содержимое workflow: единственный trigger — `workflow_dispatch`; push/pull_request triggers отсутствуют.
- Сам workflow не запускался.


## Статическая проверка ветки feature/visual-app-builder-menu-editor — 2026-12-28
| Проверка | Результат | Примечание |
|---|---|---|
| MainWindow.xaml tag balance | Успех | Теги сбалансированы |
| VisualAppBuilder.csproj tag balance | Успех | Теги сбалансированы |
| Menu/workspace event handlers | Успех | Обработчики объявлены и подключены в XAML |
| Menu editor partial compile entry | Успех | MainWindow.MenuEditor.cs включён в csproj |
| Dynamic canvas drag bounds | Успех | Перемещение учитывает текущие Width/Height Canvas |

Проверка выше выполнена статическим анализом текста файлов. Это не компиляция. Меню и изменение размеров не проверялись в запущенном приложении.
