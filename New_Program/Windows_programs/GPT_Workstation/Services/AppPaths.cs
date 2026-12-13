using System.Security.Cryptography;
using System.Text;

namespace GPTWorkstation.Services;

public static class AppPaths
{
    private static readonly object LogLock = new();
    public static string DataRoot { get; private set; } = "";
    public static string CodexHome => Path.Combine(DataRoot, "Codex");
    public static string LogsDirectory => Path.Combine(DataRoot, "logs");
    public static string SettingsFile => Path.Combine(DataRoot, "settings.json");
    public static bool IsFallbackStorage { get; private set; }

    public static void Initialize()
    {
        string preferred = Path.Combine(AppContext.BaseDirectory, "Data");
        try
        {
            Directory.CreateDirectory(preferred);
            string probe = Path.Combine(preferred, ".write-test");
            File.WriteAllText(probe, "ok");
            File.Delete(probe);
            DataRoot = preferred;
        }
        catch
        {
            string identity = Convert.ToHexString(SHA256.HashData(
                Encoding.UTF8.GetBytes(AppContext.BaseDirectory))).Substring(0, 16);
            DataRoot = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "GPTWorkstation", identity);
            Directory.CreateDirectory(DataRoot);
            IsFallbackStorage = true;
        }

        Directory.CreateDirectory(CodexHome);
        Directory.CreateDirectory(LogsDirectory);
    }

    public static void Log(string message, Exception? exception = null)
    {
        try
        {
            lock (LogLock)
            {
                string line = $"[{DateTimeOffset.Now:O}] {message}";
                if (exception is not null)
                    line += Environment.NewLine + exception;
                File.AppendAllText(Path.Combine(LogsDirectory, "application.log"),
                    line + Environment.NewLine, Encoding.UTF8);
            }
        }
        catch
        {
            // Logging must never prevent the application from closing or recovering.
        }
    }
}
