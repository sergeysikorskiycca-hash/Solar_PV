using System.IO;
using System.Text.Json;
using ExplorerTemplate.HomeEnergy.Contracts;
using ExplorerTemplate.HomeEnergy.Models;

namespace ExplorerTemplate.HomeEnergy.Storage;

public sealed class HomeEnergyDataStore : IHomeEnergyStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private string Root => Path.Combine(UpdaterService.DataDirectory, "HomeEnergy");
    private string SettingsPath => Path.Combine(Root, "Settings", "settings.json");
    private string HistoryPath => Path.Combine(Root, "History", "telemetry.jsonl");

    public async Task<HomeEnergySettings> LoadSettingsAsync(CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
        if (!File.Exists(SettingsPath)) return new HomeEnergySettings();
        await using var stream = File.OpenRead(SettingsPath);
        return await JsonSerializer.DeserializeAsync<HomeEnergySettings>(stream, JsonOptions, cancellationToken)
            ?? new HomeEnergySettings();
    }

    public async Task SaveSettingsAsync(HomeEnergySettings settings, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
        var temp = SettingsPath + ".tmp";
        await using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            await JsonSerializer.SerializeAsync(stream, settings, JsonOptions, cancellationToken);
        File.Move(temp, SettingsPath, true);
    }

    public async Task AppendSamplesAsync(IEnumerable<TelemetrySample> samples, CancellationToken cancellationToken = default)
    {
        var batch = samples.ToArray();
        if (batch.Length == 0) return;
        Directory.CreateDirectory(Path.GetDirectoryName(HistoryPath)!);
        await using var stream = new FileStream(HistoryPath, FileMode.Append, FileAccess.Write, FileShare.Read);
        await using var writer = new StreamWriter(stream);
        foreach (var sample in batch)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await writer.WriteLineAsync(JsonSerializer.Serialize(sample));
        }
    }

    public async Task<IReadOnlyList<TelemetrySample>> ReadSamplesAsync(DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(HistoryPath)) return [];
        var result = new List<TelemetrySample>();
        using var reader = new StreamReader(new FileStream(HistoryPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
        while (await reader.ReadLineAsync(cancellationToken) is { } line)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var item = JsonSerializer.Deserialize<TelemetrySample>(line);
                if (item is not null && item.TimestampUtc >= fromUtc && item.TimestampUtc <= toUtc)
                    result.Add(item);
            }
            catch (JsonException) { /* Повреждённая строка не должна прерывать чтение всей истории. */ }
        }
        return result;
    }
}
