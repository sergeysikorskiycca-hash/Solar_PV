# Сборка Visual App Builder

## Ручная сборка через GitHub Actions

Workflow: `.github/workflows/visual-app-builder-build.yml`.

Он имеет только триггер `workflow_dispatch`: автоматические сборки при push и pull request не включены.

Запускать вручную только по прямой команде пользователя:
1. Открыть GitHub → Actions.
2. Выбрать **Visual App Builder — manual build**.
3. Нажать **Run workflow** на ветке `main`.
4. После завершения скачать artifact `Visual-App-Builder-Windows`.

Workflow компилирует только WPF проект конструктора и загружает папку Release как artifact. Он не меняет версии, не создаёт GitHub Release и не затрагивает сборки соседних приложений.

## Текущая конфигурация

- Solution: `VisualAppBuilder.sln`.
- Project: `Designer/VisualAppBuilder.csproj`.
- Target framework: .NET Framework 4.8.
- UI: WPF.
- Platform: AnyCPU с отключённым Prefer32Bit; фактическая разрядность процесса определяется установленной средой Windows.

## Ограничения

- Workflow закреплён на `windows-2022` (Visual Studio 2022), поскольку `windows-latest` перешёл на образ VS 2026 без `Microsoft.WinFX.targets`.
- Перед компиляцией workflow отдельно проверяет наличие WPF build targets. Успешность исправленного запуска ещё не подтверждена.
- Artifact не является автономным SDK/toolchain комплектом.
- Для Windows 7/8.1 может потребоваться установка .NET Framework 4.8.
- Конструктор не предназначен для запуска на Windows XP.
- Перед выпуском ZIP нужно добавить runtime preflight/installer, документацию и проверку на чистой Windows.
