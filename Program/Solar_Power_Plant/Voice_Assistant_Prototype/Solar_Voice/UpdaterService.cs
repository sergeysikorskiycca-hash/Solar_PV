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
        var sourceScript = Path.Combine(InstallPath, "SolarVoiceUpdater.ps1");
        if (!File.Exists(sourceScript)) throw new FileNotFoundException("Не найден файл помощника SolarVoiceUpdater.ps1.", sourceScript);
        var helperPath = Path.Combine(UpdaterRoot, "apply-update.ps1");
        // Windows PowerShell 5.1 interprets UTF-8 scripts without a BOM using the active ANSI code page.
        // Read the repository script explicitly as UTF-8 and write the generated helper with a UTF-8 BOM.
        var scriptText = File.ReadAllText(sourceScript, new UTF8Encoding(false, true));
        File.WriteAllText(helperPath, scriptText, new UTF8Encoding(true));
        var encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(configuration)));
        // WPF-приложение не имеет консоли. UseShellExecute=true заставляет Windows
        // открыть отдельное видимое окно PowerShell, а -NoExit не даст ему исчезнуть
        // при ранней ошибке разбора конфигурации или сбое самого скрипта.
        var quotedHelperPath = "\"" + helperPath.Replace("\"", "\\\"") + "\"";
        var info = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            Arguments = $"-NoProfile -ExecutionPolicy Bypass -NoExit -File {quotedHelperPath} -ConfigBase64 {encoded}",
            UseShellExecute = true,
            CreateNoWindow = false,
            WindowStyle = ProcessWindowStyle.Normal,
            WorkingDirectory = InstallPath
        };
        using var helper = Process.Start(info) ?? throw new InvalidOperationException("Не удалось запустить помощник обновления.");
        Log($"Помощник обновления запущен. PID {helper.Id}.");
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
}
