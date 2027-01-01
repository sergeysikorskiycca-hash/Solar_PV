using System.Text.Json;

namespace OllamaControl;

internal sealed class AppSettings
{
    public string OllamaExecutable { get; set; } = "ollama.exe";
    public string ModelsDirectory { get; set; } = "";
    public string OpenCodeCommand { get; set; } = "opencode";
    public List<ServerProfile> Servers { get; set; } = CreateDefaults();

    private static string DirectoryPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "OllamaControl");
    private static string FilePath => Path.Combine(DirectoryPath, "settings.json");

    private static List<ServerProfile> CreateDefaults() => new()
    {
        new ServerProfile { Id = "amd-vulkan", Name = "AMD RX 580", Host = "127.0.0.1:11436", Backend = GpuBackend.Vulkan, DeviceId = "0", Model = "Qwen3-30B-A3B-IQ4_XS" },
        new ServerProfile { Id = "nvidia-cuda", Name = "NVIDIA P102-100", Host = "127.0.0.1:11435", Backend = GpuBackend.Cuda, DeviceId = "0", Model = "Qwen3-30B-A3B-IQ4_XS" }
    };

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var loaded = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath));
                if (loaded is not null)
                {
                    loaded.Servers ??= CreateDefaults();
                    if (loaded.Servers.Count == 0) loaded.Servers = CreateDefaults();
                    return loaded;
                }
            }
        }
        catch { }
        return new AppSettings();
    }

    public void Save()
    {
        Directory.CreateDirectory(DirectoryPath);
        var json = JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(FilePath, json);
    }
}

internal enum GpuBackend { Cpu, Cuda, Vulkan }

internal sealed class ServerProfile
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Новый сервер";
    public string Host { get; set; } = "127.0.0.1:11435";
    public GpuBackend Backend { get; set; } = GpuBackend.Vulkan;
    public string DeviceId { get; set; } = "0";
    public string Model { get; set; } = "";
    public string ContextLength { get; set; } = "8192";
    public string KeepAlive { get; set; } = "24h";
    public string ParallelRequests { get; set; } = "1";
    public bool FlashAttention { get; set; }
    public string KvCacheType { get; set; } = "f16";
    public bool AutoStart { get; set; }
}
