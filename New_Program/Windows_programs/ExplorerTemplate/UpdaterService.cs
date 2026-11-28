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
        File.WriteAllText(helperPath, HelperScript, new UTF8Encoding(false));

        string json = JsonSerializer.Serialize(configuration);
        string encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(json));
        var startInfo = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        startInfo.ArgumentList.Add("-NoProfile");
        startInfo.ArgumentList.Add("-NonInteractive");
        startInfo.ArgumentList.Add("-ExecutionPolicy");
        startInfo.ArgumentList.Add("Bypass");
        startInfo.ArgumentList.Add("-File");
        startInfo.ArgumentList.Add(helperPath);
        startInfo.ArgumentList.Add("-ConfigBase64");
        startInfo.ArgumentList.Add(encoded);

        var helperProcess = new Process
        {
            StartInfo = startInfo,
            EnableRaisingEvents = true
        };
        helperProcess.OutputDataReceived += (_, args) =>
        {
            if (!string.IsNullOrWhiteSpace(args.Data))
                Log($"[HELPER OUT] {args.Data}");
        };
        helperProcess.ErrorDataReceived += (_, args) =>
        {
            if (!string.IsNullOrWhiteSpace(args.Data))
                Log($"[HELPER ERROR] {args.Data}");
        };
        helperProcess.Exited += (_, _) =>
            Log($"Вспомогательный процесс завершился с кодом {helperProcess.ExitCode}.");

        if (!helperProcess.Start())
            throw new InvalidOperationException("Не удалось запустить вспомогательный процесс обновления.");

        helperProcess.BeginOutputReadLine();
        helperProcess.BeginErrorReadLine();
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

function Write-Log([string]$Message) {
    try {
        $parent = Split-Path -Parent $cfg.LogPath
        New-Item -ItemType Directory -Force -Path $parent | Out-Null
        Add-Content -LiteralPath $cfg.LogPath -Encoding UTF8 -Value ("[{0}] [HELPER] {1}" -f (Get-Date -Format 'yyyy-MM-dd HH:mm:ss.fff zzz'), $Message)
    } catch {}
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
    Clear-Payload $cfg.InstallPath
    Copy-Payload $Backup $cfg.InstallPath
    $exe = Join-Path $cfg.InstallPath $cfg.ExecutableName
    if (!(Test-Path -LiteralPath $exe)) {
        throw "В резервной копии отсутствует $($cfg.ExecutableName)"
    }
}

try {
    Write-Log "Помощник запущен. Режим: $($cfg.Mode)"
    if ($cfg.ProcessId -gt 0) {
        try { Wait-Process -Id ([int]$cfg.ProcessId) -Timeout 120 -ErrorAction SilentlyContinue } catch {}
        if (Get-Process -Id ([int]$cfg.ProcessId) -ErrorAction SilentlyContinue) {
            throw "Основной процесс не завершился за 120 секунд; операция отменена."
        }
    }

    if ($cfg.Mode -eq 'rollback') {
        if (!(Test-Path -LiteralPath $cfg.BackupPath)) {
            throw "Резервная копия не найдена: $($cfg.BackupPath)"
        }
        $safetyBackup = Join-Path $cfg.BackupRoot ("_pre-rollback_" + (Get-Date -Format 'yyyyMMdd_HHmmss_fff') + "_" + [Guid]::NewGuid().ToString('N'))
        try {
            Copy-Payload $cfg.InstallPath $safetyBackup
        } catch {
            if (Test-Path -LiteralPath $safetyBackup) { Remove-Item -LiteralPath $safetyBackup -Recurse -Force }
            throw
        }
        try {
            Restore-Payload $cfg.BackupPath
            Start-Process -FilePath (Join-Path $cfg.InstallPath $cfg.ExecutableName)
            Write-Log "Ручной откат завершён. Папка Data сохранена без изменений."
        } catch {
            Write-Log ("Ошибка ручного отката: " + ($_ | Out-String))
            Restore-Payload $safetyBackup
            throw
        }
        exit 0
    }

    if (!(Test-Path -LiteralPath $cfg.ArchivePath)) {
        throw "Архив обновления не найден."
    }
    if (Test-Path -LiteralPath $stage) {
        Remove-Item -LiteralPath $stage -Recurse -Force
    }
    New-Item -ItemType Directory -Force -Path $stage | Out-Null
    Expand-Archive -LiteralPath $cfg.ArchivePath -DestinationPath $stage -Force

    $payload = $stage
    $exeInStage = Join-Path $payload $cfg.ExecutableName
    if (!(Test-Path -LiteralPath $exeInStage)) {
        $nested = @(Get-ChildItem -LiteralPath $stage -Directory)
        if ($nested.Count -eq 1 -and
            (Test-Path -LiteralPath (Join-Path $nested[0].FullName $cfg.ExecutableName))) {
            $payload = $nested[0].FullName
        } else {
            throw "В архиве отсутствует $($cfg.ExecutableName) в корне или единственной вложенной папке."
        }
    }

    New-Item -ItemType Directory -Force -Path $cfg.BackupRoot | Out-Null
    if (Test-Path -LiteralPath $cfg.BackupPath) {
        throw "Папка резервной копии уже существует: $($cfg.BackupPath)"
    }
    try {
        Copy-Payload $cfg.InstallPath $cfg.BackupPath
    } catch {
        if (Test-Path -LiteralPath $cfg.BackupPath) { Remove-Item -LiteralPath $cfg.BackupPath -Recurse -Force }
        throw
    }

    try {
        Clear-Payload $cfg.InstallPath
        Copy-Payload $payload $cfg.InstallPath

        $newExe = Join-Path $cfg.InstallPath $cfg.ExecutableName
        if (!(Test-Path -LiteralPath $newExe)) {
            throw "После распаковки не найден исполняемый файл."
        }
        if (Test-Path -LiteralPath $cfg.ConfirmPath) {
            Remove-Item -LiteralPath $cfg.ConfirmPath -Force
        }
        Start-Process -FilePath $newExe -ArgumentList @('--update-confirm', ('"{0}"' -f $cfg.ConfirmPath))

        $deadline = (Get-Date).AddSeconds(60)
        while ((Get-Date) -lt $deadline -and !(Test-Path -LiteralPath $cfg.ConfirmPath)) {
            Start-Sleep -Milliseconds 500
        }
        if (!(Test-Path -LiteralPath $cfg.ConfirmPath)) {
            throw "Новая версия не подтвердила успешный запуск за 60 секунд."
        }
        Write-Log "Обновление до версии $($cfg.TargetVersion) завершено. Data сохранён."
    } catch {
        Write-Log ("ОШИБКА ОБНОВЛЕНИЯ: " + ($_ | Out-String))
        Restore-Payload $cfg.BackupPath
        $oldExe = Join-Path $cfg.InstallPath $cfg.ExecutableName
        if (Test-Path -LiteralPath $oldExe) {
            Start-Process -FilePath $oldExe
        }
        Write-Log "Предыдущая версия восстановлена; Data сохранён."
        throw
    }
} catch {
    Write-Log ("КРИТИЧЕСКАЯ ОШИБКА: " + ($_ | Out-String))
} finally {
    if (Test-Path -LiteralPath $stage) {
        try { Remove-Item -LiteralPath $stage -Recurse -Force } catch {}
    }
}
""";
}
