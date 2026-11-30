using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ExplorerTemplate;

internal sealed record UpdateRelease(Version Version, string Tag, string DownloadUrl, string Sha256);

internal static class UpdaterService
{
    private const string ReleaseApi =
        "https://api.github.com/repos/sergeysikorskiycca-hash/Solar_PV/releases?per_page=100";
    private const string ReleasePrefix = "explorertemplate-v";
    private const string AssetName = "ExplorerTemplate-win-x64.zip";
    private const string ExecutableName = "ExplorerTemplate.exe";
    private const long MaximumArchiveSize = 500L * 1024 * 1024;

    private static readonly HttpClient Http = CreateHttpClient();
    private static readonly object LogLock = new();

    private static string CurrentInstallPath =>
        Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
    private static readonly string ResolvedDataRoot = ResolveDataRoot();
    private static string DataRoot => ResolvedDataRoot;
    private static string PortableDataRoot => Path.Combine(CurrentInstallPath, "Data");
    private static string LogPath => Path.Combine(DataRoot, "Logs", "updater.log");
    private static string BackupRoot => Path.Combine(DataRoot, "Backups");
    private static string UpdaterRoot => Path.Combine(DataRoot, "Updater");
    private static string DownloadRoot => Path.Combine(DataRoot, "Downloads");
    private static string SettingsRoot => Path.Combine(DataRoot, "Settings");

    public static Version CurrentVersion =>
        Assembly.GetExecutingAssembly().GetName().Version ?? new Version(1, 0, 0);

    public static string LogFilePath => LogPath;

    public static string DataDirectory => DataRoot;

    public static string StorageModeMessage
    {
        get
        {
            if (!TryPrepareDataRoot(DataRoot))
                return "ОШИБКА: не удалось подготовить хранилище данных. Проверьте права доступа и свободное место.";

            return UsesFallbackStorage
                ? "ВНИМАНИЕ: данные хранятся в AppData этого компьютера и не переносятся автоматически вместе с программой."
                : "Данные хранятся рядом с программой.";
        }
    }

    private static bool UsesFallbackStorage =>
        !string.Equals(DataRoot, PortableDataRoot, StringComparison.OrdinalIgnoreCase);

    private static string ResolveDataRoot()
    {
        if (TryPrepareDataRoot(PortableDataRoot))
            return PortableDataRoot;

        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(localAppData))
            return PortableDataRoot;

        string installKey = Convert.ToHexString(
            SHA256.HashData(Encoding.UTF8.GetBytes(CurrentInstallPath)))[..16].ToLowerInvariant();
        string fallbackRoot = Path.Combine(
            localAppData, "ExplorerTemplate", "Instances", installKey, "Data");

        TryPrepareDataRoot(fallbackRoot);
        return fallbackRoot;
    }

    private static bool TryPrepareDataRoot(string root)
    {
        try
        {
            Directory.CreateDirectory(root);
            Directory.CreateDirectory(Path.Combine(root, "Logs"));
            Directory.CreateDirectory(Path.Combine(root, "Backups"));
            Directory.CreateDirectory(Path.Combine(root, "Downloads"));
            Directory.CreateDirectory(Path.Combine(root, "Settings"));
            Directory.CreateDirectory(Path.Combine(root, "Updater"));

            string probe = Path.Combine(root, $".write-test-{Guid.NewGuid():N}");
            using (File.Create(probe)) { }
            File.Delete(probe);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("ExplorerTemplate-Updater/1.0");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }

    public static async Task<UpdateRelease?> CheckLatestReleaseAsync(CancellationToken cancellationToken = default)
    {
        Log("Проверка обновлений: запрос списка GitHub Releases.");
        try
        {
            using HttpResponseMessage response = await Http.GetAsync(ReleaseApi, cancellationToken);
            response.EnsureSuccessStatusCode();
            using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));

            UpdateRelease? latest = null;
            foreach (JsonElement release in document.RootElement.EnumerateArray())
            {
                if (release.TryGetProperty("draft", out JsonElement draft) && draft.GetBoolean())
                    continue;
                if (release.TryGetProperty("prerelease", out JsonElement prerelease) && prerelease.GetBoolean())
                    continue;
                if (!release.TryGetProperty("tag_name", out JsonElement tagElement))
                    continue;

                string tag = tagElement.GetString() ?? string.Empty;
                if (!tag.StartsWith(ReleasePrefix, StringComparison.OrdinalIgnoreCase) ||
                    !Version.TryParse(tag[ReleasePrefix.Length..], out Version? version))
                    continue;
                if (!release.TryGetProperty("assets", out JsonElement assets))
                    continue;

                foreach (JsonElement asset in assets.EnumerateArray())
                {
                    if (!string.Equals(asset.GetProperty("name").GetString(), AssetName, StringComparison.Ordinal))
                        continue;

                    string url = asset.GetProperty("browser_download_url").GetString() ?? string.Empty;
                    string digest = asset.TryGetProperty("digest", out JsonElement digestElement)
                        ? digestElement.GetString() ?? string.Empty
                        : string.Empty;

                    if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? assetUri) ||
                        assetUri.Scheme != Uri.UriSchemeHttps ||
                        assetUri.Host != "github.com" ||
                        !digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) ||
                        digest.Length != 71)
                    {
                        Log($"Релиз {tag} пропущен: отсутствует корректная HTTPS-ссылка или SHA-256.");
                        continue;
                    }

                    var candidate = new UpdateRelease(version, tag, url, digest[7..].ToLowerInvariant());
                    if (latest is null || candidate.Version > latest.Version)
                        latest = candidate;
                }
            }

            Log(latest is null
                ? "Совместимый релиз ExplorerTemplate не найден."
                : $"Найден релиз {latest.Tag}; текущая версия {CurrentVersion}.");
            return latest;
        }
        catch (Exception ex)
        {
            LogException("Ошибка проверки обновлений", ex);
            throw;
        }
    }

    public static async Task<string> DownloadAndVerifyAsync(
        UpdateRelease release, CancellationToken cancellationToken = default)
    {
        try
        {
            EnsureDataStorage();
            Log($"Загрузка {release.Tag}: {release.DownloadUrl}");
            using HttpResponseMessage response = await Http.GetAsync(
                release.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            response.EnsureSuccessStatusCode();

            if (response.Content.Headers.ContentLength is long length && length > MaximumArchiveSize)
                throw new InvalidDataException("Архив превышает допустимый размер 500 МБ.");

            byte[] data = await response.Content.ReadAsByteArrayAsync(cancellationToken);
            if (data.LongLength > MaximumArchiveSize)
                throw new InvalidDataException("Архив превышает допустимый размер 500 МБ.");

            string actualHash = Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();
            if (!CryptographicOperations.FixedTimeEquals(
                    Encoding.ASCII.GetBytes(actualHash), Encoding.ASCII.GetBytes(release.Sha256)))
                throw new InvalidDataException(
                    $"SHA-256 не совпадает. Ожидался {release.Sha256}, получен {actualHash}.");

            Directory.CreateDirectory(DownloadRoot);
            string archivePath = Path.Combine(DownloadRoot, $"{release.Tag}.zip");
            await File.WriteAllBytesAsync(archivePath, data, cancellationToken);
            Log($"Архив загружен и проверен. SHA-256: {actualHash}");
            return archivePath;
        }
        catch (Exception ex)
        {
            LogException("Ошибка загрузки или проверки архива", ex);
            throw;
        }
    }

    public static void StartUpdate(string archivePath, UpdateRelease release)
    {
        EnsureDataStorage();
        EnsureInstallDirectoryWritable();
        string backupPath = Path.Combine(BackupRoot,
            $"{CurrentVersion}_{DateTime.Now:yyyyMMdd_HHmmss}");
        StartHelper(new
        {
            Mode = "update",
            ProcessId = Environment.ProcessId,
            InstallPath = CurrentInstallPath,
            DataPath = DataRoot,
            ArchivePath = archivePath,
            BackupPath = backupPath,
            BackupRoot,
            UpdaterRoot,
            ExecutableName,
            ConfirmPath = Path.Combine(DataRoot, "update-started.marker"),
            LogPath,
            TargetVersion = release.Version.ToString()
        });
        Log($"Передана установка обновления {release.Version} вспомогательному процессу.");
    }

    public static void StartRollback()
    {
        EnsureDataStorage();
        EnsureInstallDirectoryWritable();
        if (!Directory.Exists(BackupRoot))
            throw new DirectoryNotFoundException("Резервные копии предыдущих версий не найдены.");

        string? backup = Directory.GetDirectories(BackupRoot)
            .Where(path => !Path.GetFileName(path).StartsWith("_pre-rollback_", StringComparison.Ordinal))
            .OrderByDescending(Directory.GetLastWriteTimeUtc)
            .FirstOrDefault();

        if (backup is null)
            throw new DirectoryNotFoundException("Нет доступной резервной копии для отката.");

        StartHelper(new
        {
            Mode = "rollback",
            ProcessId = Environment.ProcessId,
            InstallPath = CurrentInstallPath,
            DataPath = DataRoot,
            BackupPath = backup,
            BackupRoot,
            UpdaterRoot,
            ExecutableName,
            LogPath
        });
        Log($"Запрошен ручной откат к резервной копии: {backup}");
    }

    private static void EnsureDataStorage()
    {
        if (!TryPrepareDataRoot(DataRoot))
            throw new IOException(
                "Не удалось записать данные ни рядом с программой, ни в резервное хранилище AppData. " +
                "Проверьте права доступа и свободное место.");
    }

    private static void EnsureInstallDirectoryWritable()
    {
        string probe = Path.Combine(CurrentInstallPath, $".write-test-{Guid.NewGuid():N}");
        try
        {
            using (File.Create(probe)) { }
            File.Delete(probe);
        }
        catch (Exception ex)
        {
            try
            {
                if (File.Exists(probe))
                    File.Delete(probe);
            }
            catch { }

            LogException("Папка программы недоступна для записи", ex);
            throw new IOException(
                "Данные программы сохранены, но обновление или откат невозможны: " +
                "Windows не разрешает изменять файлы в папке программы. " +
                "Переместите программу в доступный для записи каталог или измените права доступа.", ex);
        }
    }

    private static void StartHelper<T>(T configuration)
    {
        EnsureDataStorage();
        string helperPath = Path.Combine(UpdaterRoot, "apply-update.ps1");
        File.WriteAllText(helperPath, HelperScript, new UTF8Encoding(true));

        string json = JsonSerializer.Serialize(configuration);
        string encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(json));
        var startInfo = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            UseShellExecute = false,
            CreateNoWindow = false,
            WindowStyle = ProcessWindowStyle.Normal,
            WorkingDirectory = CurrentInstallPath
        };
        startInfo.ArgumentList.Add("-NoProfile");
        startInfo.ArgumentList.Add("-ExecutionPolicy");
        startInfo.ArgumentList.Add("Bypass");
        startInfo.ArgumentList.Add("-NoExit");
        startInfo.ArgumentList.Add("-File");
        startInfo.ArgumentList.Add(helperPath);
        startInfo.ArgumentList.Add("-ConfigBase64");
        startInfo.ArgumentList.Add(encoded);

        using var helperProcess = Process.Start(startInfo);
        if (helperProcess is null)
            throw new InvalidOperationException("Windows не запустила вспомогательный процесс обновления.");

        Log($"Вспомогательный PowerShell-процесс запущен. PID: {helperProcess.Id}.");
    }

    public static void ConfirmSuccessfulStartup(string markerPath)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(markerPath)!);
            File.WriteAllText(markerPath, DateTimeOffset.Now.ToString("O"));
            Log("Новая версия запустилась: подтверждение передано обновлятору.");
        }
        catch (Exception ex)
        {
            LogException("Не удалось подтвердить запуск новой версии", ex);
        }
    }

    public static string ReadLog()
    {
        try
        {
            return File.Exists(LogPath) ? File.ReadAllText(LogPath) : "Журнал пока пуст.";
        }
        catch (Exception ex)
        {
            return $"Не удалось прочитать журнал: {ex}";
        }
    }

    public static void Log(string message)
    {
        try
        {
            lock (LogLock)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
                File.AppendAllText(LogPath,
                    $"[{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff zzz}] {message}{Environment.NewLine}",
                    new UTF8Encoding(false));
            }
        }
        catch
        {
            // Отказ журнала не должен аварийно завершать основную программу.
        }
    }

    public static void LogException(string context, Exception exception) =>
        Log($"{context}:{Environment.NewLine}{exception}");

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
$step = 'Инициализация'

$Host.UI.RawUI.WindowTitle = 'ExplorerTemplate — процесс обновления'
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
    Write-Progress -Activity 'Обновление ExplorerTemplate' -Status $Message -PercentComplete $Percent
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
$script:PaletteValues = @{}
function Capture-PaletteValues {
    foreach ($relativePath in @('themes/system/colors.json', 'themes/workspace/colors.json')) {
        $fullPath = Join-Path $cfg.InstallPath $relativePath
        if (Test-Path -LiteralPath $fullPath -PathType Leaf) {
            $script:PaletteValues[$relativePath] = [System.IO.File]::ReadAllText($fullPath)
        }
    }
}
function Merge-PaletteValues {
    foreach ($relativePath in @('themes/system/colors.json', 'themes/workspace/colors.json')) {
        if (!$script:PaletteValues.ContainsKey($relativePath)) { continue }
        $targetPath = Join-Path $cfg.InstallPath $relativePath
        if (!(Test-Path -LiteralPath $targetPath -PathType Leaf)) { continue }
        $previous = $script:PaletteValues[$relativePath] | ConvertFrom-Json
        $current = [System.IO.File]::ReadAllText($targetPath) | ConvertFrom-Json
        if ($null -eq $previous.colors -or $null -eq $current.colors) {
            throw "Неверная структура центральной палитры: $relativePath"
        }
        foreach ($property in $current.colors.PSObject.Properties) {
            $oldProperty = $previous.colors.PSObject.Properties[$property.Name]
            if ($null -eq $oldProperty) {
                $legacyKey = $property.Name
                if ($legacyKey -match '^trees\.tree[123]\.(.+)
        $json = $current | ConvertTo-Json -Depth 100
        [System.IO.File]::WriteAllText($targetPath, $json, [System.Text.UTF8Encoding]::new($false))

        if ($relativePath -eq 'themes/workspace/colors.json') {
            $readmePath = Join-Path $cfg.InstallPath 'themes/workspace/README.md'
            if (Test-Path -LiteralPath $readmePath -PathType Leaf) {
                $lines = [System.IO.File]::ReadAllLines($readmePath)
                foreach ($paletteEntry in $current.colors.PSObject.Properties) {
                    for ($lineIndex = 0; $lineIndex -lt $lines.Length; $lineIndex++) {
                        if (!$lines[$lineIndex].StartsWith('|')) { continue }
                        $columns = $lines[$lineIndex].Split('|')
                        if ($columns.Length -ge 7 -and
                            $columns[1].Trim() -eq ('`' + $paletteEntry.Name + '`')) {
                            $columns[2] = ' `' + [string]$paletteEntry.Value + '` '
                            $lines[$lineIndex] = [string]::Join('|', $columns)
                            break
                        }
                    }
                }
                [System.IO.File]::WriteAllLines(
                    $readmePath, $lines, [System.Text.UTF8Encoding]::new($false))
            }
        }
    }
}
function Restore-Payload([string]$Backup) {
    if (!(Test-Path -LiteralPath $Backup -PathType Container)) {
        throw "Резервная копия не найдена: $Backup"
    }
    if ($script:PaletteValues.Count -eq 0) {
        Capture-PaletteValues
    }
    Clear-Payload $cfg.InstallPath
    Copy-Payload $Backup $cfg.InstallPath
    Merge-PaletteValues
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
    Capture-PaletteValues
    Clear-Payload $cfg.InstallPath
    Copy-Payload $payload $cfg.InstallPath
    Merge-PaletteValues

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
    Write-Progress -Activity 'Обновление ExplorerTemplate' -Completed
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
    Write-Host ''
    Write-Host 'Работа помощника завершена. Журнал:'
    Write-Host $cfg.LogPath
    Read-Host 'Нажмите Enter, чтобы закрыть это окно'
}
""";
}
) {
                    $legacyKey = 'trees.' + $Matches[1]
                } elseif ($legacyKey -match '^solarPanels\.panel[12]\.(.+)
        $json = $current | ConvertTo-Json -Depth 100
        [System.IO.File]::WriteAllText($targetPath, $json, [System.Text.UTF8Encoding]::new($false))

        if ($relativePath -eq 'themes/workspace/colors.json') {
            $readmePath = Join-Path $cfg.InstallPath 'themes/workspace/README.md'
            if (Test-Path -LiteralPath $readmePath -PathType Leaf) {
                $lines = [System.IO.File]::ReadAllLines($readmePath)
                foreach ($paletteEntry in $current.colors.PSObject.Properties) {
                    for ($lineIndex = 0; $lineIndex -lt $lines.Length; $lineIndex++) {
                        if (!$lines[$lineIndex].StartsWith('|')) { continue }
                        $columns = $lines[$lineIndex].Split('|')
                        if ($columns.Length -ge 7 -and
                            $columns[1].Trim() -eq ('`' + $paletteEntry.Name + '`')) {
                            $columns[2] = ' `' + [string]$paletteEntry.Value + '` '
                            $lines[$lineIndex] = [string]::Join('|', $columns)
                            break
                        }
                    }
                }
                [System.IO.File]::WriteAllLines(
                    $readmePath, $lines, [System.Text.UTF8Encoding]::new($false))
            }
        }
    }
}
function Restore-Payload([string]$Backup) {
    if (!(Test-Path -LiteralPath $Backup -PathType Container)) {
        throw "Резервная копия не найдена: $Backup"
    }
    if ($script:PaletteValues.Count -eq 0) {
        Capture-PaletteValues
    }
    Clear-Payload $cfg.InstallPath
    Copy-Payload $Backup $cfg.InstallPath
    Merge-PaletteValues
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
    Capture-PaletteValues
    Clear-Payload $cfg.InstallPath
    Copy-Payload $payload $cfg.InstallPath
    Merge-PaletteValues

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
    Write-Progress -Activity 'Обновление ExplorerTemplate' -Completed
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
    Write-Host ''
    Write-Host 'Работа помощника завершена. Журнал:'
    Write-Host $cfg.LogPath
    Read-Host 'Нажмите Enter, чтобы закрыть это окно'
}
""";
}
) {
                    $legacyKey = 'solarPanels.' + $Matches[1]
                }
                $oldProperty = $previous.colors.PSObject.Properties[$legacyKey]
            }
            if ($null -ne $oldProperty) {
                $property.Value = $oldProperty.Value
            }
        }
        $json = $current | ConvertTo-Json -Depth 100
        [System.IO.File]::WriteAllText($targetPath, $json, [System.Text.UTF8Encoding]::new($false))

        if ($relativePath -eq 'themes/workspace/colors.json') {
            $readmePath = Join-Path $cfg.InstallPath 'themes/workspace/README.md'
            if (Test-Path -LiteralPath $readmePath -PathType Leaf) {
                $lines = [System.IO.File]::ReadAllLines($readmePath)
                foreach ($paletteEntry in $current.colors.PSObject.Properties) {
                    for ($lineIndex = 0; $lineIndex -lt $lines.Length; $lineIndex++) {
                        if (!$lines[$lineIndex].StartsWith('|')) { continue }
                        $columns = $lines[$lineIndex].Split('|')
                        if ($columns.Length -ge 7 -and
                            $columns[1].Trim() -eq ('`' + $paletteEntry.Name + '`')) {
                            $columns[2] = ' `' + [string]$paletteEntry.Value + '` '
                            $lines[$lineIndex] = [string]::Join('|', $columns)
                            break
                        }
                    }
                }
                [System.IO.File]::WriteAllLines(
                    $readmePath, $lines, [System.Text.UTF8Encoding]::new($false))
            }
        }
    }
}
function Restore-Payload([string]$Backup) {
    if (!(Test-Path -LiteralPath $Backup -PathType Container)) {
        throw "Резервная копия не найдена: $Backup"
    }
    if ($script:PaletteValues.Count -eq 0) {
        Capture-PaletteValues
    }
    Clear-Payload $cfg.InstallPath
    Copy-Payload $Backup $cfg.InstallPath
    Merge-PaletteValues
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
    Capture-PaletteValues
    Clear-Payload $cfg.InstallPath
    Copy-Payload $payload $cfg.InstallPath
    Merge-PaletteValues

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
    Write-Progress -Activity 'Обновление ExplorerTemplate' -Completed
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
    Write-Host ''
    Write-Host 'Работа помощника завершена. Журнал:'
    Write-Host $cfg.LogPath
    Read-Host 'Нажмите Enter, чтобы закрыть это окно'
}
""";
}
