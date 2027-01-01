using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json;

namespace OllamaControl;

internal sealed class OllamaServerManager : IDisposable
{
    private readonly Dictionary<string, Process> processes = new();

    public bool IsManagedRunning(ServerProfile profile) =>
        processes.TryGetValue(profile.Id, out var process) && !process.HasExited;

    public async Task StartAsync(ServerProfile profile, AppSettings settings)
    {
        if (processes.TryGetValue(profile.Id, out var previous))
        {
            if (!previous.HasExited) return;
            processes.Remove(profile.Id);
            previous.Dispose();
        }

        var normalizedHost = NormalizeHost(profile.Host);
        if (!Uri.TryCreate("http://" + normalizedHost, UriKind.Absolute, out var endpoint) ||
            endpoint.Port < 1 || endpoint.Port > 65535)
            throw new InvalidOperationException("Укажите корректный адрес сервера с портом, например 127.0.0.1:11436.");

        if (profile.Backend != GpuBackend.Cpu && string.IsNullOrWhiteSpace(profile.DeviceId))
            throw new InvalidOperationException("Для GPU-профиля необходимо выбрать ID устройства.");

        foreach (var other in settings.Servers.Where(x => x.Id != profile.Id))
        {
            try
            {
                if (string.Equals(NormalizeHost(other.Host), normalizedHost, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Этот адрес уже назначен профилю «" + other.Name + "». У каждого сервера должен быть свой порт.");
            }
            catch (UriFormatException) { }
        }

        var executable = ResolveExecutable(settings.OllamaExecutable);
        var start = new ProcessStartInfo(executable, "serve")
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
            WorkingDirectory = Path.GetDirectoryName(executable) ?? AppContext.BaseDirectory
        };
        start.Environment["OLLAMA_HOST"] = normalizedHost;
        start.Environment["OLLAMA_NUM_PARALLEL"] = Positive(profile.ParallelRequests, "1");
        start.Environment["OLLAMA_MAX_LOADED_MODELS"] = "1";
        start.Environment["OLLAMA_CONTEXT_LENGTH"] = Positive(profile.ContextLength, "8192");
        if (!string.IsNullOrWhiteSpace(settings.ModelsDirectory)) start.Environment["OLLAMA_MODELS"] = settings.ModelsDirectory;
        // Isolate each Ollama process to exactly one compute backend.
        // Removing a variable is not sufficient: ProcessStartInfo inherits the
        // parent environment, so explicitly hide every non-selected GPU API.
        start.Environment["OLLAMA_SCHED_SPREAD"] = "0";
        start.Environment["OLLAMA_NO_CLOUD"] = "1";
        if (profile.Backend == GpuBackend.Cuda)
        {
            start.Environment["CUDA_VISIBLE_DEVICES"] = profile.DeviceId.Trim();
            start.Environment["GGML_VK_VISIBLE_DEVICES"] = "-1";
            start.Environment["OLLAMA_VULKAN"] = "0";
        }
        else if (profile.Backend == GpuBackend.Vulkan)
        {
            start.Environment["CUDA_VISIBLE_DEVICES"] = "-1";
            start.Environment["GGML_VK_VISIBLE_DEVICES"] = profile.DeviceId.Trim();
            start.Environment["OLLAMA_VULKAN"] = "1";
        }
        else
        {
            start.Environment["CUDA_VISIBLE_DEVICES"] = "-1";
            start.Environment["GGML_VK_VISIBLE_DEVICES"] = "-1";
            start.Environment["OLLAMA_VULKAN"] = "0";
        }
        start.Environment["OLLAMA_FLASH_ATTENTION"] = profile.FlashAttention ? "1" : "0";
        start.Environment["OLLAMA_KV_CACHE_TYPE"] = profile.KvCacheType;
        var process = new Process { StartInfo = start, EnableRaisingEvents = true };
        process.OutputDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) Log?.Invoke(profile.Name + ": " + e.Data); };
        process.ErrorDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) Log?.Invoke(profile.Name + " [stderr]: " + e.Data); };
        if (!process.Start())
        {
            process.Dispose();
            throw new InvalidOperationException("Не удалось запустить процесс Ollama.");
        }
        process.BeginOutputReadLine(); process.BeginErrorReadLine(); processes[profile.Id] = process;
        using var client = Client(profile);
        for (var i = 0; i < 30; i++)
        {
            if (process.HasExited)
            {
                var exitCode = process.ExitCode;
                processes.Remove(profile.Id);
                process.Dispose();
                throw new InvalidOperationException("Ollama завершилась с кодом " + exitCode +
                    ". Проверьте журнал: возможно, порт уже занят другим сервером.");
            }
            try { using var response = await client.GetAsync("/api/version"); if (response.IsSuccessStatusCode) { Log?.Invoke(profile.Name + ": сервер запущен на " + profile.Host); return; } }
            catch { }
            await Task.Delay(500);
        }
        try { if (!process.HasExited) { process.Kill(true); await process.WaitForExitAsync(); } } catch { }
        processes.Remove(profile.Id);
        process.Dispose();
        throw new TimeoutException("Ollama не ответила на " + profile.Host + " за 15 секунд.");
    }

    public async Task StopAsync(ServerProfile profile)
    {
        if (!processes.TryGetValue(profile.Id, out var process)) return;
        try
        {
            if (!process.HasExited)
            {
                process.Kill(true);
                await process.WaitForExitAsync();
            }
        }
        finally
        {
            if (process.HasExited)
            {
                processes.Remove(profile.Id);
                process.Dispose();
                Log?.Invoke(profile.Name + ": сервер остановлен");
            }
        }
    }

    public async Task<List<string>> GetModelsAsync(ServerProfile profile)
    {
        using var client = Client(profile);
        using var response = await client.GetAsync("/api/tags"); response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.GetProperty("models").EnumerateArray().Select(x => x.GetProperty("name").GetString() ?? "").Where(x => x.Length > 0).ToList();
    }

    public async Task LoadModelAsync(ServerProfile profile)
    {
        if (string.IsNullOrWhiteSpace(profile.Model)) throw new InvalidOperationException("Сначала выберите модель.");
        using var client = Client(profile);
        using var response = await client.PostAsJsonAsync("/api/generate", new { model = profile.Model, prompt = "", keep_alive = profile.KeepAlive });
        response.EnsureSuccessStatusCode();
    }

    public async Task UnloadModelAsync(ServerProfile profile)
    {
        if (string.IsNullOrWhiteSpace(profile.Model)) return;
        using var client = Client(profile);
        using var response = await client.PostAsJsonAsync("/api/generate", new { model = profile.Model, prompt = "", keep_alive = 0 });
        response.EnsureSuccessStatusCode();
    }

    public async Task PullModelAsync(ServerProfile profile, string model, Action<string> progress)
    {
        if (string.IsNullOrWhiteSpace(model))
            throw new InvalidOperationException("Укажите имя модели для загрузки.");

        using var client = Client(profile);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/pull")
        {
            Content = JsonContent.Create(new { model = model.Trim(), stream = true })
        };
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync();
        using var reader = new StreamReader(stream);
        while (await reader.ReadLineAsync() is { } line)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            try
            {
                using var json = JsonDocument.Parse(line);
                var root = json.RootElement;
                var status = root.TryGetProperty("status", out var s) ? s.GetString() : null;
                if (root.TryGetProperty("completed", out var completed) &&
                    root.TryGetProperty("total", out var total) &&
                    completed.TryGetInt64(out var done) && total.TryGetInt64(out var all) && all > 0)
                {
                    progress(profile.Name + ": " + status + " — " + (done * 100 / all) + "%");
                }
                else if (!string.IsNullOrWhiteSpace(status))
                {
                    progress(profile.Name + ": " + status);
                }
                if (root.TryGetProperty("error", out var error))
                    throw new InvalidOperationException(error.GetString() ?? error.ToString());
            }
            catch (JsonException)
            {
                progress(profile.Name + ": " + line);
            }
        }
    }

    public async Task DeleteModelAsync(ServerProfile profile, string model)
    {
        if (string.IsNullOrWhiteSpace(model))
            throw new InvalidOperationException("Сначала выберите модель.");

        using var client = Client(profile);
        using var request = new HttpRequestMessage(HttpMethod.Delete, "/api/delete")
        {
            Content = JsonContent.Create(new { model = model.Trim() })
        };
        using var response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();
    }

    public async Task<string> ChatAsync(ServerProfile profile, IReadOnlyList<(string Role, string Content)> messages)
    {
        if (string.IsNullOrWhiteSpace(profile.Model))
            throw new InvalidOperationException("Сначала назначьте модель серверу.");

        using var client = Client(profile);
        var payload = new
        {
            model = profile.Model,
            messages = messages.Select(x => new { role = x.Role, content = x.Content }).ToArray(),
            keep_alive = profile.KeepAlive,
            stream = false
        };
        using var response = await client.PostAsJsonAsync("/api/chat", payload);
        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.GetProperty("message").GetProperty("content").GetString() ?? "";
    }

    public event Action<string>? Log;
    private static HttpClient Client(ServerProfile p) => new() { BaseAddress = new Uri("http://" + NormalizeHost(p.Host)), Timeout = TimeSpan.FromMinutes(10) };
    private static string NormalizeHost(string host) => host.Contains("://", StringComparison.Ordinal) ? new Uri(host).Authority : host.Trim().TrimEnd('/');
    private static string Positive(string value, string fallback) => int.TryParse(value, out var n) && n > 0 ? n.ToString() : fallback;

    private static string ResolveExecutable(string configured)
    {
        if (Path.IsPathRooted(configured) && File.Exists(configured)) return configured;
        foreach (var folder in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        { var candidate = Path.Combine(folder.Trim(), configured); if (File.Exists(candidate)) return candidate; }
        throw new FileNotFoundException("Не найден ollama.exe. Укажите полный путь в настройках программы.", configured);
    }

    public void Dispose()
    {
        foreach (var process in processes.Values)
        {
            try
            {
                if (!process.HasExited) process.Kill(true);
            }
            catch { }
            finally
            {
                process.Dispose();
            }
        }
        processes.Clear();
    }
}