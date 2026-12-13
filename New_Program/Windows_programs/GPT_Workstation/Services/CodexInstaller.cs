using System.IO;
using System.Diagnostics;
using System.Text;

namespace GPTWorkstation.Services;

public static class CodexInstaller
{
    public static string? FindExecutable()
    {
        string[] candidates =
        {
            Path.Combine(AppPaths.CodexHome, "packages", "app-server-daemon", "current", "bin", "codex.exe"),
            Path.Combine(AppPaths.CodexHome, "packages", "standalone", "current", "bin", "codex.exe"),
            Path.Combine(AppPaths.CodexHome, "packages", "standalone", "current", "codex.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                ".codex", "packages", "standalone", "current", "bin", "codex.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Programs", "OpenAI", "Codex", "bin", "codex.exe")
        };

        foreach (string candidate in candidates)
            if (File.Exists(candidate))
                return candidate;

        string? path = Environment.GetEnvironmentVariable("PATH");
        if (!string.IsNullOrWhiteSpace(path))
        {
            foreach (string directory in path.Split(Path.PathSeparator,
                         StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                string candidate = Path.Combine(directory, "codex.exe");
                if (File.Exists(candidate))
                    return candidate;
            }
        }

        return null;
    }

    public static void EnsureConfiguration()
    {
        Directory.CreateDirectory(AppPaths.CodexHome);
        string configPath = Path.Combine(AppPaths.CodexHome, "config.toml");
        if (File.Exists(configPath)) return;

        string defaults = """
            cli_auth_credentials_store = "auto"
            web_search = "live"
            mcp_oauth_credentials_store = "auto"

            [agents]
            max_concurrent_threads_per_session = 6

            [features]
            apps = true
            multi_agent = true

            [mcp_servers.openaiDeveloperDocs]
            url = "https://developers.openai.com/mcp"
            """ + Environment.NewLine;
        File.WriteAllText(configPath, defaults, new UTF8Encoding(false));
    }

    public static async Task InstallAsync(IProgress<string> progress, CancellationToken cancellationToken)
    {
        EnsureConfiguration();

        string home = AppPaths.CodexHome.Replace("'", "''");
        string script = "$ErrorActionPreference='Stop'; " +
                        $"$env:CODEX_HOME='{home}'; " +
                        "$env:CODEX_INSTALL_DAEMON_ONLY='1'; " +
                        "$env:CODEX_NON_INTERACTIVE='1'; " +
                        "irm 'https://chatgpt.com/codex/install.ps1' | iex";

        var start = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        start.ArgumentList.Add("-NoProfile");
        start.ArgumentList.Add("-NonInteractive");
        start.ArgumentList.Add("-ExecutionPolicy");
        start.ArgumentList.Add("Bypass");
        start.ArgumentList.Add("-Command");
        start.ArgumentList.Add(script);
        start.Environment["CODEX_HOME"] = AppPaths.CodexHome;
        start.Environment["CODEX_INSTALL_DAEMON_ONLY"] = "1";
        start.Environment["CODEX_NON_INTERACTIVE"] = "1";

        using Process process = new() { StartInfo = start };
        if (!process.Start())
            throw new InvalidOperationException("Не удалось запустить официальный установщик Codex.");

        Task stdout = PumpAsync(process.StandardOutput, progress, cancellationToken);
        Task stderr = PumpAsync(process.StandardError, progress, cancellationToken);
        await process.WaitForExitAsync(cancellationToken);
        await Task.WhenAll(stdout, stderr);

        if (process.ExitCode != 0)
            throw new InvalidOperationException(
                $"Установщик Codex завершился с кодом {process.ExitCode}. Проверьте журнал приложения.");

        string? executable = FindExecutable();
        if (executable is null)
            throw new FileNotFoundException(
                "Установщик завершился, но codex.exe не найден в ожидаемом каталоге.");

        AppPaths.Log($"Codex runtime установлен: {executable}");
    }

    private static async Task PumpAsync(
        StreamReader reader, IProgress<string> progress, CancellationToken cancellationToken)
    {
        while (!reader.EndOfStream)
        {
            string? line = await reader.ReadLineAsync(cancellationToken);
            if (!string.IsNullOrWhiteSpace(line))
                progress.Report(line);
        }
    }
}
