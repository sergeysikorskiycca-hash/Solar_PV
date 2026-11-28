using System.Net.Http.Json;
using System.Text.Json;

namespace OllamaControl;

internal sealed class OllamaClient
{
    private readonly HttpClient http = new();

    public string BaseUrl { get; set; } = "http://localhost:11434";

    public async Task<string> VersionAsync()
    {
        using var r = await http.GetAsync(BaseUrl.TrimEnd('/') + "/api/version");
        r.EnsureSuccessStatusCode();
        using var j = JsonDocument.Parse(await r.Content.ReadAsStringAsync());
        return j.RootElement.GetProperty("version").GetString() ?? "?";
    }

    public async Task<List<string>> ModelsAsync(string endpoint)
    {
        using var r = await http.GetAsync(BaseUrl.TrimEnd('/') + endpoint);
        r.EnsureSuccessStatusCode();
        using var j = JsonDocument.Parse(await r.Content.ReadAsStringAsync());
        return j.RootElement.GetProperty("models")
            .EnumerateArray()
            .Select(x => x.GetProperty("name").GetString() ?? "")
            .Where(x => x.Length > 0)
            .ToList();
    }

    public async Task<string> QuantizationAsync(string model)
    {
        using var r = await http.PostAsJsonAsync(
            BaseUrl.TrimEnd('/') + "/api/show",
            new { model });

        r.EnsureSuccessStatusCode();

        using var j = JsonDocument.Parse(await r.Content.ReadAsStringAsync());
        if (j.RootElement.TryGetProperty("details", out var details) &&
            details.TryGetProperty("quantization_level", out var quantization))
        {
            return quantization.GetString() ?? "неизвестно";
        }

        return "неизвестно";
    }

    public async Task<string> ModelDetailsAsync(string model)
    {
        using var r = await http.PostAsJsonAsync(
            BaseUrl.TrimEnd('/') + "/api/show",
            new { model });

        r.EnsureSuccessStatusCode();

        using var j = JsonDocument.Parse(await r.Content.ReadAsStringAsync());
        return JsonSerializer.Serialize(j.RootElement, new JsonSerializerOptions
        {
            WriteIndented = true
        });
    }

    public async Task<string> RunningModelDetailsAsync(string model)
    {
        using var r = await http.GetAsync(BaseUrl.TrimEnd('/') + "/api/ps");
        r.EnsureSuccessStatusCode();

        using var j = JsonDocument.Parse(await r.Content.ReadAsStringAsync());
        var models = j.RootElement.GetProperty("models");

        foreach (var item in models.EnumerateArray())
        {
            var name = item.TryGetProperty("name", out var n) ? n.GetString() : null;
            var modelName = item.TryGetProperty("model", out var m) ? m.GetString() : null;
            if (string.Equals(name, model, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(modelName, model, StringComparison.OrdinalIgnoreCase))
            {
                return JsonSerializer.Serialize(item, new JsonSerializerOptions
                {
                    WriteIndented = true
                });
            }
        }

        return "Модель сейчас не загружена.";
    }

    public async Task<string> ChatAsync(string model, IReadOnlyList<(string Role, string Content)> messages)
    {
        var payload = new
        {
            model,
            messages = messages.Select(x => new { role = x.Role, content = x.Content }).ToArray(),
            stream = false
        };

        using var r = await http.PostAsJsonAsync(
            BaseUrl.TrimEnd('/') + "/api/chat",
            payload);

        r.EnsureSuccessStatusCode();

        using var j = JsonDocument.Parse(await r.Content.ReadAsStringAsync());
        return j.RootElement.GetProperty("message").GetProperty("content").GetString() ?? "";
    }

    public async Task LoadAsync(string model, string keepAlive)
    {
        using var r = await http.PostAsJsonAsync(
            BaseUrl.TrimEnd('/') + "/api/generate",
            new { model, prompt = "", keep_alive = keepAlive });

        r.EnsureSuccessStatusCode();
    }

    public async Task StopAsync(string model)
    {
        using var r = await http.PostAsJsonAsync(
            BaseUrl.TrimEnd('/') + "/api/generate",
            new { model, prompt = "", keep_alive = 0 });

        r.EnsureSuccessStatusCode();
    }
}
