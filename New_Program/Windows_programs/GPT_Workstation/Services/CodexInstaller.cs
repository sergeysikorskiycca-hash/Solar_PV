using System.IO;
using System.Text;

namespace GPTWorkstation.Services;

public static class CodexInstaller
{
    private static string BundledExecutable =>
        Path.Combine(AppContext.BaseDirectory, "Runtime", "Codex", "bin", "codex.exe");

    public static string? FindExecutable()
    {
        // The installer ships the complete, version-pinned official package.
        // Keep it beside the application; CODEX_HOME remains user data.
        if (File.Exists(BundledExecutable))
            return BundledExecutable;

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

    public static bool IsBundledRuntime =>
        File.Exists(BundledExecutable);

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
}
