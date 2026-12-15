param([Parameter(Mandatory=$true)][string]$ConfigBase64)
$ErrorActionPreference = 'Stop'
$cfg = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($ConfigBase64)) | ConvertFrom-Json
if ([string]::IsNullOrWhiteSpace($cfg.AppName)) { $cfg.AppName = 'Приложение' }
if ($null -eq $cfg.PreservePaths) { $cfg | Add-Member -NotePropertyName PreservePaths -NotePropertyValue @() -Force }
try { $Host.UI.RawUI.WindowTitle = ($cfg.AppName + ' — обновление') } catch { }
$script:UpdateSucceeded = $false
$stage = Join-Path $cfg.UpdaterRoot 'Stage'
$backupReady = $false
$installModified = $false
$newProcess = $null
$step = 'Инициализация'

function Write-Log([string]$Message) {
    $line = "[{0}] [UPDATER] {1}" -f (Get-Date -Format 'yyyy-MM-dd HH:mm:ss.fff zzz'), $Message
    Write-Host $line
    try {
        New-Item -ItemType Directory -Force -Path (Split-Path -Parent $cfg.LogPath) | Out-Null
        Add-Content -LiteralPath $cfg.LogPath -Encoding UTF8 -Value $line
    } catch { Write-Host ("Не удалось записать журнал: " + $_) }
}
function Set-Step([string]$Message, [int]$Percent) {
    $script:step = $Message
    Write-Log $Message
    Write-Progress -Activity ($cfg.AppName + ' — обновление') -Status $Message -PercentComplete $Percent
}
function Test-PreservedName([string]$Name) {
    foreach ($item in @($cfg.PreservePaths)) {
        if ([string]::IsNullOrWhiteSpace([string]$item)) { continue }
        $normalized = ([string]$item).Trim().Replace('/', '\').TrimStart('\')
        if ($normalized -notmatch '^[^\\]+$') {
            throw "PreservePaths должен содержать только имена файлов или папок в корне установки. Недопустимое значение: $item"
        }
        if ([string]::Equals($normalized, $Name, [StringComparison]::OrdinalIgnoreCase)) { return $true }
    }
    return $false
}
function Copy-Payload([string]$Source, [string]$Destination) {
    New-Item -ItemType Directory -Force -Path $Destination | Out-Null
    Get-ChildItem -LiteralPath $Source -Force |
        Where-Object { !(Test-PreservedName $_.Name) } |
        ForEach-Object { Copy-Item -LiteralPath $_.FullName -Destination $Destination -Recurse -Force }
}
function Clear-Payload([string]$Destination) {
    Get-ChildItem -LiteralPath $Destination -Force |
        Where-Object { !(Test-PreservedName $_.Name) } |
        Remove-Item -Recurse -Force
}
function Restore-Payload([string]$Backup) {
    if (!(Test-Path -LiteralPath $Backup -PathType Container)) { throw "Резервная копия не найдена: $Backup" }
    Clear-Payload $cfg.InstallPath
    Copy-Payload $Backup $cfg.InstallPath
    if (!(Test-Path -LiteralPath (Join-Path $cfg.InstallPath $cfg.ExecutableName) -PathType Leaf)) {
        throw "В восстановленной копии отсутствует $($cfg.ExecutableName)."
    }
}
function Start-InstalledApp {
    $exe = Join-Path $cfg.InstallPath $cfg.ExecutableName
    if (!(Test-Path -LiteralPath $exe -PathType Leaf)) { throw "Не найден исполняемый файл: $exe" }
    $arguments = @()
    if ($cfg.StartArguments) { $arguments = @($cfg.StartArguments) }
    Start-Process -FilePath $exe -WorkingDirectory $cfg.InstallPath -ArgumentList $arguments -PassThru
}
function Stop-NewProcess {
    if ($null -ne $newProcess) {
        try {
            $newProcess.Refresh()
            if (!$newProcess.HasExited) {
                Stop-Process -Id $newProcess.Id -Force
                $newProcess.WaitForExit(10000) | Out-Null
            }
        } catch { Write-Log ("Не удалось завершить новую версию: " + ($_ | Out-String)) }
    }
}

try {
    foreach ($required in @('AppName','Mode','InstallPath','ExecutableName','BackupRoot','BackupPath','UpdaterRoot','LogPath')) {
        if ([string]::IsNullOrWhiteSpace([string]$cfg.$required)) { throw "В конфигурации не заполнено обязательное поле: $required" }
    }
    if ($cfg.Mode -notin @('update','rollback')) { throw "Неизвестный режим: $($cfg.Mode)" }
    Write-Log "Помощник запущен. Приложение: $($cfg.AppName). Режим: $($cfg.Mode). Каталог: $($cfg.InstallPath)"
    Write-Log ("Сохраняемые элементы верхнего уровня: " + (@($cfg.PreservePaths) -join ', '))
    Set-Step 'Ожидание закрытия программы' 5
    if ($cfg.ProcessId -gt 0) {
        $deadline = (Get-Date).AddSeconds(120)
        while (Get-Process -Id ([int]$cfg.ProcessId) -ErrorAction SilentlyContinue) {
            if ((Get-Date) -ge $deadline) { throw 'Программа не закрылась за 120 секунд; файлы не изменялись.' }
            Start-Sleep -Milliseconds 300
        }
    }

    if ($cfg.Mode -eq 'rollback') {
        Set-Step 'Создание страховочной копии текущей версии' 20
        New-Item -ItemType Directory -Force -Path $cfg.BackupRoot | Out-Null
        $safetyBackup = Join-Path $cfg.BackupRoot ("_pre-rollback_" + (Get-Date -Format 'yyyyMMdd_HHmmss_fff'))
        Copy-Payload $cfg.InstallPath $safetyBackup
        Set-Step 'Восстановление выбранной версии' 65
        try {
            Restore-Payload $cfg.BackupPath
            $rollbackProcess = Start-InstalledApp
            Start-Sleep -Seconds 3
            $rollbackProcess.Refresh()
            if ($rollbackProcess.HasExited) { throw "Восстановленная версия завершилась сразу после запуска (код $($rollbackProcess.ExitCode))." }
            Write-Log "Откат приложения $($cfg.AppName) выполнен. Сохраняемые данные оставлены на месте."
            $script:UpdateSucceeded = $true
        } catch {
            Write-Log ("Откат не удался: " + ($_ | Out-String))
            Restore-Payload $safetyBackup
            Start-InstalledApp | Out-Null
            throw
        }
    } else {
        foreach ($required in @('ArchivePath','ConfirmPath','TargetVersion')) {
            if ([string]::IsNullOrWhiteSpace([string]$cfg.$required)) { throw "Для обновления не заполнено поле: $required" }
        }
        Set-Step 'Проверка и распаковка архива' 20
        if (!(Test-Path -LiteralPath $cfg.ArchivePath -PathType Leaf)) { throw "Архив не найден: $($cfg.ArchivePath)" }
        if (Test-Path -LiteralPath $stage) { Remove-Item -LiteralPath $stage -Recurse -Force }
        New-Item -ItemType Directory -Force -Path $stage | Out-Null
        Expand-Archive -LiteralPath $cfg.ArchivePath -DestinationPath $stage -Force

        $payload = $stage
        $stagedExe = Join-Path $payload $cfg.ExecutableName
        if (!(Test-Path -LiteralPath $stagedExe -PathType Leaf)) {
            $nested = @(Get-ChildItem -LiteralPath $stage -Directory)
            if ($nested.Count -ne 1 -or !(Test-Path -LiteralPath (Join-Path $nested[0].FullName $cfg.ExecutableName) -PathType Leaf)) {
                throw "В архиве отсутствует $($cfg.ExecutableName)."
            }
            $payload = $nested[0].FullName
            $stagedExe = Join-Path $payload $cfg.ExecutableName
        }
        if ((Get-Item -LiteralPath $stagedExe).Length -le 0) { throw 'Исполняемый файл из архива пуст.' }

        Set-Step 'Создание резервной копии' 40
        New-Item -ItemType Directory -Force -Path $cfg.BackupRoot | Out-Null
        if (Test-Path -LiteralPath $cfg.BackupPath) { throw "Папка резервной копии уже существует: $($cfg.BackupPath)" }
        Copy-Payload $cfg.InstallPath $cfg.BackupPath
        if (!(Test-Path -LiteralPath (Join-Path $cfg.BackupPath $cfg.ExecutableName) -PathType Leaf)) {
            throw 'Резервная копия не прошла проверку.'
        }
        $backupReady = $true

        Set-Step 'Замена файлов приложения (сохраняемые пути исключены)' 65
        $installModified = $true
        Clear-Payload $cfg.InstallPath
        Copy-Payload $payload $cfg.InstallPath
        $installedExe = Join-Path $cfg.InstallPath $cfg.ExecutableName
        if (!(Test-Path -LiteralPath $installedExe -PathType Leaf) -or
            (Get-Item -LiteralPath $installedExe).Length -ne (Get-Item -LiteralPath $stagedExe).Length) {
            throw 'Проверка установленного исполняемого файла не пройдена.'
        }

        Set-Step 'Запуск и проверка новой версии' 90
        if (Test-Path -LiteralPath $cfg.ConfirmPath) { Remove-Item -LiteralPath $cfg.ConfirmPath -Force }
        $confirmArgument = '--update-confirm "' + $cfg.ConfirmPath + '"'
        $newProcess = Start-Process -FilePath $installedExe -WorkingDirectory $cfg.InstallPath -ArgumentList $confirmArgument -PassThru
        $confirmDeadline = (Get-Date).AddSeconds(60)
        while ((Get-Date) -lt $confirmDeadline -and !(Test-Path -LiteralPath $cfg.ConfirmPath -PathType Leaf)) {
            $newProcess.Refresh()
            if ($newProcess.HasExited) { throw "Новая версия завершилась до подтверждения запуска (код $($newProcess.ExitCode))." }
            Start-Sleep -Milliseconds 300
        }
        if (!(Test-Path -LiteralPath $cfg.ConfirmPath -PathType Leaf)) { throw 'Новая версия не подтвердила запуск за 60 секунд.' }
        $newProcess.Refresh()
        if ($newProcess.HasExited) { throw 'Новая версия завершилась сразу после подтверждения.' }
        Write-Log "Приложение $($cfg.AppName) версии $($cfg.TargetVersion) успешно обновлено. Сохраняемые данные оставлены на месте."
        $script:UpdateSucceeded = $true
        Write-Progress -Activity ($cfg.AppName + ' — обновление') -Completed
    }
}
catch {
    Write-Log ("ОШИБКА на этапе '$step': " + ($_ | Out-String))
    if ($cfg.Mode -eq 'update') {
        Stop-NewProcess
        if ($backupReady -and $installModified) {
            try {
                Set-Step 'Автоматическое восстановление предыдущей версии' 80
                Restore-Payload $cfg.BackupPath
                Write-Log 'Предыдущая версия восстановлена.'
            } catch {
                Write-Log ("КРИТИЧЕСКАЯ ОШИБКА восстановления: " + ($_ | Out-String))
            }
        }
        $oldExe = Join-Path $cfg.InstallPath $cfg.ExecutableName
        if (Test-Path -LiteralPath $oldExe) {
            try { Start-InstalledApp | Out-Null; Write-Log 'Предыдущая версия повторно запущена.' }
            catch { Write-Log ("Не удалось запустить предыдущую версию: " + ($_ | Out-String)) }
        }
    }
}
finally {
    if (Test-Path -LiteralPath $stage) {
        try { Remove-Item -LiteralPath $stage -Recurse -Force } catch { Write-Log $_ }
    }
    Write-Log 'Работа помощника завершена.'
}

if ($script:UpdateSucceeded) {
    Write-Host ''
    Write-Host '============================================================' -ForegroundColor Green
    Write-Host '       ОПЕРАЦИЯ УСПЕШНО ЗАВЕРШЕНА' -ForegroundColor Green
    Write-Host "       $($cfg.AppName): версия $($cfg.TargetVersion)"
    Write-Host '       Сохраняемые пользовательские данные оставлены на месте.'
    Write-Host '============================================================' -ForegroundColor Green
    Write-Host 'Окно PowerShell закроется автоматически.'
} else {
    Write-Host ''
    Write-Host 'ОПЕРАЦИЯ НЕ ПОДТВЕРЖДЕНА. Окно оставлено открытым для диагностики.' -ForegroundColor Red
    if ($cfg -and $cfg.LogPath) { Write-Host "Журнал: $($cfg.LogPath)" }
    Write-Host 'Скопируйте ошибку из этого окна. Для закрытия нажмите Enter.'
    try { Read-Host | Out-Null } catch { }
}
