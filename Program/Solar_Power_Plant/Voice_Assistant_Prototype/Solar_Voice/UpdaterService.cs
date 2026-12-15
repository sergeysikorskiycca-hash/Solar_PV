using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace SolarVoice;

internal sealed record UpdateRelease(Version Version, string Tag, string DownloadUrl, string Sha256);

internal static class UpdaterService
{
    private const string ReleaseApi = "https://api.github.com/repos/sergeysikorskiycca-hash/Solar_PV/releases?per_page=100";
    private const string ReleasePrefix = "solar-voice-v";
    private const string ExecutableName = "Solar_Voice.exe";
    private const long MaximumArchiveSize = 500L * 1024 * 1024;

    public static string PackageName => Environment.Is64BitProcess ? "Solar-Voice-win-x64.zip" : "Solar-Voice-win-x86.zip";
    private static readonly HttpClient Http = CreateHttpClient();
    private static readonly object LogLock = new();
    private static readonly string InstallPath = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
    private static readonly string ResolvedDataRoot = ResolveDataRoot();
    private static string DataRoot => ResolvedDataRoot;
    private static string PortableDataRoot => Path.Combine(InstallPath, "Data");
    private static string LogPath => Path.Combine(DataRoot, "Logs", "updater.log");
    private static string BackupRoot => Path.Combine(DataRoot, "Backups");
    private static string UpdaterRoot => Path.Combine(DataRoot, "Updater");
    private static string DownloadRoot => Path.Combine(DataRoot, "Downloads");
    private static string? StartupConfirmPath;

    public static Version CurrentVersion => Assembly.GetExecutingAssembly().GetName().Version ?? new Version(1, 0, 0);
    public static string DataDirectory => DataRoot;
    public static string LogFilePath => LogPath;

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("SolarVoice-Updater/1.0");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }

    private static string ResolveDataRoot()
    {
        if (TryPrepareDataRoot(PortableDataRoot)) return PortableDataRoot;
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(local)) throw new IOException("Не удалось определить папку пользовательских данных.");
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(InstallPath)))[..16].ToLowerInvariant();
        var fallback = Path.Combine(local, "SolarVoice", "Instances", key, "Data");
        if (!TryPrepareDataRoot(fallback)) throw new IOException("Не удалось создать хранилище данных Solar Voice.");
        return fallback;
    }

    private static bool TryPrepareDataRoot(string root)
    {
        try
        {
            foreach (var name in new[] { "", "Logs", "Backups", "Downloads", "Updater", "Voice", Path.Combine("Voice", "Models") })
                Directory.CreateDirectory(name.Length == 0 ? root : Path.Combine(root, name));
            var probe = Path.Combine(root, ".write-test-" + Guid.NewGuid().ToString("N"));
            using (File.Create(probe)) { }
            File.Delete(probe);
            return true;
        }
        catch { return false; }
    }

    public static async Task<UpdateRelease?> CheckLatestReleaseAsync(CancellationToken cancellationToken = default)
    {
        Log($"Проверка обновлений. Версия {CurrentVersion}; пакет {PackageName}.");
        try
        {
            using var response = await Http.GetAsync(ReleaseApi, cancellationToken);
            response.EnsureSuccessStatusCode();
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            UpdateRelease? latest = null;
            foreach (var release in document.RootElement.EnumerateArray())
            {
                if ((release.TryGetProperty("draft", out var draft) && draft.GetBoolean()) ||
                    (release.TryGetProperty("prerelease", out var pre) && pre.GetBoolean())) continue;
                if (!release.TryGetProperty("tag_name", out var tagElement)) continue;
                var tag = tagElement.GetString() ?? "";
                if (!tag.StartsWith(ReleasePrefix, StringComparison.OrdinalIgnoreCase) ||
                    !Version.TryParse(tag[ReleasePrefix.Length..], out var version) ||
                    !release.TryGetProperty("assets", out var assets)) continue;

                foreach (var asset in assets.EnumerateArray())
                {
                    if (asset.GetProperty("name").GetString() != PackageName) continue;
                    var url = asset.GetProperty("browser_download_url").GetString() ?? "";
                    var digest = asset.TryGetProperty("digest", out var d) ? d.GetString() ?? "" : "";
                    if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != "https" ||
                        uri.Host != "github.com" || !digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) ||
                        digest.Length != 71)
                    {
                        Log($"Релиз {tag} пропущен: нет HTTPS-ссылки или SHA-256.");
                        continue;
                    }
                    var candidate = new UpdateRelease(version!, tag, url, digest[7..].ToLowerInvariant());
                    if (latest is null || candidate.Version > latest.Version) latest = candidate;
                }
            }
            Log(latest is null ? $"Совместимый релиз не найден ({PackageName})." : $"Найден релиз {latest.Tag}.");
            return latest;
        }
        catch (Exception ex) { LogException("Ошибка проверки обновлений", ex); throw; }
    }

    public static async Task<string> DownloadAndVerifyAsync(UpdateRelease release, IProgress<long>? progress = null, CancellationToken cancellationToken = default)
    {
        EnsureDataStorage();
        var temp = Path.Combine(DownloadRoot, release.Tag + "." + Guid.NewGuid().ToString("N") + ".download");
        try
        {
            using var response = await Http.GetAsync(release.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength is long length && length > MaximumArchiveSize)
                throw new InvalidDataException("Архив превышает 500 МБ.");
            await using var source = await response.Content.ReadAsStreamAsync(cancellationToken);
            await using var destination = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buffer = new byte[81920];
            long total = 0;
            while (true)
            {
                var read = await source.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken);
                if (read == 0) break;
                total += read;
                if (total > MaximumArchiveSize) throw new InvalidDataException("Архив превышает 500 МБ.");
                hash.AppendData(buffer, 0, read);
                await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                progress?.Report(total);
            }
            await destination.FlushAsync(cancellationToken);
            await destination.DisposeAsync();

            var actual = Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
            if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(actual), Encoding.ASCII.GetBytes(release.Sha256)))
                throw new InvalidDataException($"SHA-256 не совпадает. Ожидался {release.Sha256}, получен {actual}.");
            var archive = Path.Combine(DownloadRoot, release.Tag + ".zip");
            if (File.Exists(archive)) File.Delete(archive);
            File.Move(temp, archive);
            Log($"Архив {release.Tag} проверен по SHA-256; размер {total} байт.");
            return archive;
        }
        catch (Exception ex) { LogException("Ошибка загрузки/проверки архива", ex); throw; }
        finally { try { if (File.Exists(temp)) File.Delete(temp); } catch { } }
    }

    public static void StartUpdate(string archivePath, UpdateRelease release)
    {
        EnsureDataStorage();
        EnsureInstallDirectoryWritable();
        var backup = Path.Combine(BackupRoot, CurrentVersion + "_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
        StartHelper(new { Mode = "update", ProcessId = Environment.ProcessId, InstallPath, ArchivePath = archivePath,
            BackupPath = backup, BackupRoot, UpdaterRoot, ExecutableName,
            ConfirmPath = Path.Combine(DataRoot, "update-started.marker"), LogPath, TargetVersion = release.Version.ToString() });
        Log($"Передана установка версии {release.Version}.");
    }

    public static void StartRollback()
    {
        EnsureDataStorage();
        EnsureInstallDirectoryWritable();
        var backup = Directory.Exists(BackupRoot)
            ? Directory.GetDirectories(BackupRoot).Where(p => !Path.GetFileName(p).StartsWith("_pre-rollback_", StringComparison.Ordinal))
                .OrderByDescending(Directory.GetLastWriteTimeUtc).FirstOrDefault()
            : null;
        if (backup is null) throw new DirectoryNotFoundException("Резервные копии предыдущих версий не найдены.");
        StartHelper(new { Mode = "rollback", ProcessId = Environment.ProcessId, InstallPath, BackupPath = backup,
            BackupRoot, UpdaterRoot, ExecutableName, LogPath });
        Log($"Запрошен откат к версии из {backup}.");
    }

    private static void EnsureDataStorage()
    {
        if (!TryPrepareDataRoot(DataRoot)) throw new IOException("Не удалось записать пользовательские данные.");
    }

    private static void EnsureInstallDirectoryWritable()
    {
        var probe = Path.Combine(InstallPath, ".write-test-" + Guid.NewGuid().ToString("N"));
        try { using (File.Create(probe)) { } File.Delete(probe); }
        catch (Exception ex)
        {
            try { if (File.Exists(probe)) File.Delete(probe); } catch { }
            LogException("Нет прав на изменение папки программы", ex);
            throw new IOException("Windows не разрешает изменять файлы в этой папке. Переместите Solar Voice в доступную для записи папку.", ex);
        }
    }

    private static void StartHelper<T>(T configuration)
    {
        EnsureDataStorage();
        var helperPath = Path.Combine(UpdaterRoot, "apply-update.ps1");
        // Same embedded PowerShell helper architecture as Solar Power Plant.
        File.WriteAllText(helperPath, HelperScript, new UTF8Encoding(true));
        var encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(configuration)));
        var info = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            UseShellExecute = false,
            CreateNoWindow = false,
            WindowStyle = ProcessWindowStyle.Normal,
            WorkingDirectory = InstallPath
        };
        info.ArgumentList.Add("-NoProfile");
        info.ArgumentList.Add("-ExecutionPolicy");
        info.ArgumentList.Add("Bypass");
        info.ArgumentList.Add("-File");
        info.ArgumentList.Add(helperPath);
        info.ArgumentList.Add("-ConfigBase64");
        info.ArgumentList.Add(encoded);
        using var helperProcess = Process.Start(info);
        if (helperProcess is null)
            throw new InvalidOperationException("Windows не запустила вспомогательный процесс обновления.");
        Log($"Вспомогательный PowerShell-процесс запущен. PID: {helperProcess.Id}.");
    }

    public static void ConfigureStartupConfirmation(string[] args)
    {
        for (var i = 0; i < args.Length - 1; i++)
            if (string.Equals(args[i], "--update-confirm", StringComparison.OrdinalIgnoreCase))
            {
                StartupConfirmPath = args[i + 1].Trim('"');
                Log("Получен запрос подтверждения запуска после обновления.");
                break;
            }
    }

    public static void ConfirmSuccessfulStartup()
    {
        if (string.IsNullOrWhiteSpace(StartupConfirmPath)) return;
        try { Directory.CreateDirectory(Path.GetDirectoryName(StartupConfirmPath)!); File.WriteAllText(StartupConfirmPath, DateTimeOffset.Now.ToString("O")); Log("Запуск новой версии подтверждён."); }
        catch (Exception ex) { LogException("Не удалось подтвердить запуск", ex); }
    }

    public static string ReadLog()
    {
        try { return File.Exists(LogPath) ? File.ReadAllText(LogPath) : "Журнал пока пуст."; }
        catch (Exception ex) { return $"Не удалось прочитать журнал: {ex}"; }
    }

    public static void ClearLog()
    {
        lock (LogLock) { Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!); File.WriteAllText(LogPath, "", new UTF8Encoding(false)); }
    }

    public static void Log(string message)
    {
        try { lock (LogLock) { Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!); File.AppendAllText(LogPath, $"[{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff zzz}] {message}{Environment.NewLine}", new UTF8Encoding(false)); } }
        catch { }
    }

    public static void LogException(string context, Exception exception) => Log(context + ":" + Environment.NewLine + exception);
    private const string HelperScript = """

param([Parameter(Mandatory=$true)][string]$ConfigBase64)
$ErrorActionPreference = 'Stop'
$cfg = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($ConfigBase64)) | ConvertFrom-Json
$stage = Join-Path $cfg.UpdaterRoot 'Stage'
$backupReady = $false
$installModified = $false
$newProcess = $null
$safetyBackup = $null
$mainProcessAlive = $false
$script:UpdateSucceeded = $false
$step = 'Инициализация'

$Host.UI.RawUI.WindowTitle = 'Solar Voice — процесс обновления'
function Write-Log([string]$Message) {
    $line = "[{0}] [HELPER] {1}" -f (Get-Date -Format 'yyyy-MM-dd HH:mm:ss.fff zzz'), $Message
    Write-Host $line
    try {
        $parent = Split-Path -Parent $cfg.LogPath
        New-Item -ItemType Directory -Force -Path $parent | Out-Null
        Add-Content -LiteralPath $cfg.LogPath -Encoding UTF8 -Value $line
    } catch {
        Write-Host ("НЕ УДАЛОСЬ ЗАПИСАТЬ ЖУРНАЛ: " + ($_ | Out-String))
    }
}
function Set-Step([string]$Message, [int]$Percent) {
    $script:step = $Message
    Write-Log ("ЭТАП: " + $Message)
    Write-Progress -Activity 'Обновление Solar Voice' -Status $Message -PercentComplete $Percent
}
function Clear-Payload([string]$Destination) {
    Get-ChildItem -LiteralPath $Destination -Force |
        Where-Object { $_.Name -ne 'Data' } |
        Remove-Item -Recurse -Force
}
function Copy-Payload([string]$Source, [string]$Destination) {
    New-Item -ItemType Directory -Force -Path $Destination | Out-Null
    Get-ChildItem -LiteralPath $Source -Force |
        Where-Object { $_.Name -ne 'Data' } |
        ForEach-Object {
            Copy-Item -LiteralPath $_.FullName -Destination $Destination -Recurse -Force
        }
}
function Restore-Payload([string]$Backup) {
    if (!(Test-Path -LiteralPath $Backup -PathType Container)) {
        throw "Резервная копия не найдена: $Backup"
    }
    Clear-Payload $cfg.InstallPath
    Copy-Payload $Backup $cfg.InstallPath
    $exe = Join-Path $cfg.InstallPath $cfg.ExecutableName
    if (!(Test-Path -LiteralPath $exe -PathType Leaf)) {
        throw "В восстановленной копии отсутствует $($cfg.ExecutableName)"
    }
}
function Start-InstalledApp([string[]]$Arguments = @()) {
    $exe = Join-Path $cfg.InstallPath $cfg.ExecutableName
    if (!(Test-Path -LiteralPath $exe -PathType Leaf)) {
        throw "Не найден исполняемый файл: $exe"
    }
    if ($Arguments.Count -gt 0) {
        Start-Process -FilePath $exe -WorkingDirectory $cfg.InstallPath -ArgumentList $Arguments -PassThru
    } else {
        Start-Process -FilePath $exe -WorkingDirectory $cfg.InstallPath -PassThru
    }
}
function Stop-NewProcess {
    if ($null -ne $newProcess) {
        try {
            $newProcess.Refresh()
            if (!$newProcess.HasExited) {
                Write-Log "Новая версия всё ещё работает; завершаю её перед восстановлением файлов."
                Stop-Process -Id $newProcess.Id -Force -ErrorAction Stop
                $newProcess.WaitForExit(10000) | Out-Null
            }
        } catch {
            Write-Log ("Не удалось завершить процесс новой версии: " + ($_ | Out-String))
        }
    }
}

try {
    Write-Log "Помощник запущен. Режим: $($cfg.Mode). PID основного приложения: $($cfg.ProcessId)"
    Write-Log "Папка программы: $($cfg.InstallPath)"
    Write-Log "Журнал: $($cfg.LogPath)"
    Set-Step 'Ожидание завершения основной программы' 5
    if ($cfg.ProcessId -gt 0) {
        $waitDeadline = (Get-Date).AddSeconds(120)
        $nextWaitLog = (Get-Date).AddSeconds(5)
        while (Get-Process -Id ([int]$cfg.ProcessId) -ErrorAction SilentlyContinue) {
            if ((Get-Date) -ge $waitDeadline) {
                $mainProcessAlive = $true
                throw "Основной процесс не завершился за 120 секунд; файлы не изменялись."
            }
            if ((Get-Date) -ge $nextWaitLog) {
                Write-Log "Основная программа ещё закрывается; ожидание продолжается."
                $nextWaitLog = (Get-Date).AddSeconds(5)
            }
            Start-Sleep -Milliseconds 300
        }
    }
    Write-Log "Основная программа закрыта."

    if ($cfg.Mode -eq 'rollback') {
        Set-Step 'Подготовка безопасной копии перед ручным откатом' 10
        if (!(Test-Path -LiteralPath $cfg.BackupPath -PathType Container)) {
            throw "Резервная копия для отката не найдена: $($cfg.BackupPath)"
        }
        $safetyBackup = Join-Path $cfg.BackupRoot ("_pre-rollback_" + (Get-Date -Format 'yyyyMMdd_HHmmss_fff') + "_" + [Guid]::NewGuid().ToString('N'))
        Copy-Payload $cfg.InstallPath $safetyBackup
        Set-Step 'Восстановление выбранной версии' 55
        try {
            Restore-Payload $cfg.BackupPath
            Set-Step 'Запуск восстановленной версии' 90
            $rollbackProcess = Start-InstalledApp
            Start-Sleep -Seconds 3
            $rollbackProcess.Refresh()
            if ($rollbackProcess.HasExited) {
                throw "Восстановленная программа завершилась сразу после запуска (код $($rollbackProcess.ExitCode))."
            }
            Write-Log "Ручной откат завершён. PID запущенной программы: $($rollbackProcess.Id). Data сохранён."
            $script:UpdateSucceeded = $true
            exit 0
        } catch {
            Write-Log ("Ошибка ручного отката: " + ($_ | Out-String))
            Set-Step 'Восстановление состояния до ручного отката' 75
            Restore-Payload $safetyBackup
            $recoveryProcess = Start-InstalledApp
            Write-Log "Исходная версия восстановлена после неудачного ручного отката. PID: $($recoveryProcess.Id)."
            throw
        }
    }

    Set-Step 'Проверка архива обновления' 15
    if (!(Test-Path -LiteralPath $cfg.ArchivePath -PathType Leaf)) {
        throw "Архив обновления не найден: $($cfg.ArchivePath)"
    }
    if (Test-Path -LiteralPath $stage) {
        Remove-Item -LiteralPath $stage -Recurse -Force
    }
    New-Item -ItemType Directory -Force -Path $stage | Out-Null
    Set-Step 'Распаковка архива' 25
    Expand-Archive -LiteralPath $cfg.ArchivePath -DestinationPath $stage -Force

    $payload = $stage
    $exeInStage = Join-Path $payload $cfg.ExecutableName
    if (!(Test-Path -LiteralPath $exeInStage -PathType Leaf)) {
        $nested = @(Get-ChildItem -LiteralPath $stage -Directory)
        if ($nested.Count -eq 1 -and
            (Test-Path -LiteralPath (Join-Path $nested[0].FullName $cfg.ExecutableName) -PathType Leaf)) {
            $payload = $nested[0].FullName
            $exeInStage = Join-Path $payload $cfg.ExecutableName
        } else {
            throw "В архиве отсутствует $($cfg.ExecutableName) в корне или единственной вложенной папке."
        }
    }
    if ((Get-Item -LiteralPath $exeInStage).Length -le 0) {
        throw "Исполняемый файл в архиве пуст."
    }
    Write-Log "Архив распакован. Папка содержимого: $payload"

    Set-Step 'Создание резервной копии' 45
    New-Item -ItemType Directory -Force -Path $cfg.BackupRoot | Out-Null
    if (Test-Path -LiteralPath $cfg.BackupPath) {
        throw "Папка резервной копии уже существует: $($cfg.BackupPath)"
    }
    Copy-Payload $cfg.InstallPath $cfg.BackupPath
    if (!(Test-Path -LiteralPath (Join-Path $cfg.BackupPath $cfg.ExecutableName) -PathType Leaf)) {
        throw "Не удалось создать полную резервную копию программы."
    }
    $backupReady = $true
    Write-Log "Резервная копия создана: $($cfg.BackupPath)"

    Set-Step 'Замена файлов программы' 70
    $installModified = $true
    Clear-Payload $cfg.InstallPath
    Copy-Payload $payload $cfg.InstallPath

    $newExe = Join-Path $cfg.InstallPath $cfg.ExecutableName
    if (!(Test-Path -LiteralPath $newExe -PathType Leaf)) {
        throw "После копирования не найден $($cfg.ExecutableName)."
    }
    if ((Get-Item -LiteralPath $newExe).Length -ne (Get-Item -LiteralPath $exeInStage).Length) {
        throw "Размер установленного EXE не совпадает с файлом из архива."
    }
    Write-Log "Файлы новой версии скопированы и проверены."

    Set-Step 'Запуск и проверка новой версии' 90
    if (Test-Path -LiteralPath $cfg.ConfirmPath) {
        Remove-Item -LiteralPath $cfg.ConfirmPath -Force
    }
    $confirmArgument = '"' + $cfg.ConfirmPath + '"'
    $newProcess = Start-Process -FilePath $newExe -WorkingDirectory $cfg.InstallPath -ArgumentList @('--update-confirm', $confirmArgument) -PassThru
    Write-Log "Новая версия запущена. PID: $($newProcess.Id). Ожидается подтверждение запуска."

    $deadline = (Get-Date).AddSeconds(60)
    while ((Get-Date) -lt $deadline -and !(Test-Path -LiteralPath $cfg.ConfirmPath -PathType Leaf)) {
        $newProcess.Refresh()
        if ($newProcess.HasExited) {
            throw "Новая версия завершилась до подтверждения запуска. Код завершения: $($newProcess.ExitCode)."
        }
        Start-Sleep -Milliseconds 300
    }
    if (!(Test-Path -LiteralPath $cfg.ConfirmPath -PathType Leaf)) {
        throw "Новая версия не подтвердила успешный запуск за 60 секунд."
    }
    $newProcess.Refresh()
    if ($newProcess.HasExited) {
        throw "Новая версия завершилась сразу после отправки подтверждения. Код завершения: $($newProcess.ExitCode)."
    }
    Write-Log "Обновление до версии $($cfg.TargetVersion) завершено. Новая программа работает (PID $($newProcess.Id)). Data сохранён."
    $script:UpdateSucceeded = $true
    Write-Progress -Activity 'Обновление Solar Voice' -Completed
}
catch {
    Write-Log ("КРИТИЧЕСКАЯ ОШИБКА на этапе '$step': " + ($_ | Out-String))
    if ($cfg.Mode -eq 'update') {
        Stop-NewProcess
        $recoverySucceeded = $true
        if ($backupReady -and $installModified) {
            Set-Step 'Автоматическое восстановление предыдущей версии' 75
            try {
                Restore-Payload $cfg.BackupPath
                Write-Log "Предыдущая версия восстановлена из резервной копии."
            } catch {
                $recoverySucceeded = $false
                Write-Log ("ОШИБКА ВОССТАНОВЛЕНИЯ предыдущей версии: " + ($_ | Out-String))
            }
        }
        if ($recoverySucceeded) {
            $oldExe = Join-Path $cfg.InstallPath $cfg.ExecutableName
            $mainStillRunning = $false
            if ($cfg.ProcessId -gt 0 -and (Get-Process -Id ([int]$cfg.ProcessId) -ErrorAction SilentlyContinue)) {
                $mainStillRunning = $true
            }
            if (!$mainStillRunning -and (Test-Path -LiteralPath $oldExe -PathType Leaf)) {
                try {
                    Set-Step 'Повторный запуск предыдущей версии' 90
                    $oldProcess = Start-InstalledApp
                    Start-Sleep -Seconds 3
                    $oldProcess.Refresh()
                    if ($oldProcess.HasExited) {
                        throw "Предыдущая версия завершилась сразу после запуска (код $($oldProcess.ExitCode))."
                    }
                    Write-Log "Предыдущая версия успешно запущена после сбоя обновления. PID: $($oldProcess.Id)."
                } catch {
                    Write-Log ("Не удалось повторно запустить предыдущую версию: " + ($_ | Out-String))
                }
            } elseif ($mainStillRunning) {
                Write-Log "Основной процесс всё ещё работает; повторный запуск не требуется."
            }
        } else {
            Write-Log "Автоматическое восстановление не подтверждено. Не запускаю потенциально повреждённую установку."
        }
    }
}
finally {
    if (Test-Path -LiteralPath $stage) {
        try { Remove-Item -LiteralPath $stage -Recurse -Force } catch {
            Write-Log ("Не удалось удалить временную папку: " + ($_ | Out-String))
        }
    }
    Write-Log "Работа помощника завершена."
}

if ($script:UpdateSucceeded) {
    Write-Host ''
    Write-Host '============================================================' -ForegroundColor Green
    Write-Host '       ОПЕРАЦИЯ УСПЕШНО ЗАВЕРШЕНА' -ForegroundColor Green
    Write-Host '       Новая версия подтвердила запуск. Data сохранён.' -ForegroundColor Green
    Write-Host '============================================================' -ForegroundColor Green
    Write-Host 'Окно PowerShell закроется автоматически.'
    # Явно завершаем powershell.exe с кодом успеха: одного сообщения недостаточно.
    exit 0
} else {
    Write-Host ''
    Write-Host 'ОПЕРАЦИЯ НЕ ПОДТВЕРЖДЕНА. Окно оставлено открытым для диагностики.' -ForegroundColor Red
    if ($cfg -and $cfg.LogPath) { Write-Host "Журнал: $($cfg.LogPath)" }
    Write-Host 'Скопируйте ошибку из этого окна. Для закрытия нажмите Enter.'
    try { Read-Host | Out-Null } catch { }
}
""";
}
