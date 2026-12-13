using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using ExplorerTemplate.HomeEnergy.Contracts;
using ExplorerTemplate.HomeEnergy.Models;

namespace ExplorerTemplate.HomeEnergy.Networking;

public sealed class HttpJsonTelemetryTransport : IHomeTelemetryTransport
{
    public async Task<IReadOnlyList<TelemetrySample>> ReadAsync(HomeEnergyDevice device, CancellationToken cancellationToken)
    {
        using var client = CreateClient(device);
        var uri = BuildUri(device);
        using var response = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        var root = document.RootElement;
        var hasSourceTimestamp = TryReadTimestamp(root, device.TimestampJsonPath, out var sourceTime);
        var timestamp = hasSourceTimestamp ? sourceTime : DateTime.UtcNow;
        var timeQuality = hasSourceTimestamp ? MeasurementQuality.Valid : MeasurementQuality.Estimated;

        var result = new List<TelemetrySample>();
        foreach (var binding in device.Sensors)
        {
            if (string.IsNullOrWhiteSpace(binding.JsonPath) ||
                !TryResolve(root, binding.JsonPath, out var valueElement) ||
                !TryNumber(valueElement, out var raw))
                continue;

            var value = raw * binding.Multiplier + binding.Offset;
            if (!double.IsFinite(value)) continue;
            result.Add(new TelemetrySample(device.DeviceId, device.Name, binding.SensorId,
                binding.MetricId, value, binding.Unit, timestamp, timeQuality));
        }
        return result;
    }

    public async Task<bool> TestConnectionAsync(HomeEnergyDevice device, CancellationToken cancellationToken)
    {
        using var client = CreateClient(device);
        using var response = await client.GetAsync(BuildUri(device), HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        return response.IsSuccessStatusCode;
    }

    private static HttpClient CreateClient(HomeEnergyDevice device) =>
        new() { Timeout = TimeSpan.FromSeconds(Math.Clamp(device.TimeoutSeconds, 1, 60)) };

    private static Uri BuildUri(HomeEnergyDevice device)
    {
        var scheme = device.UseHttps ? "https" : "http";
        var host = device.Host.Trim();
        if (host.Contains("://", StringComparison.Ordinal)) host = new Uri(host).Host;
        var path = string.IsNullOrWhiteSpace(device.TelemetryPath) ? "/" : device.TelemetryPath;
        return new UriBuilder(scheme, host, device.Port, path).Uri;
    }

    private static bool TryResolve(JsonElement root, string path, out JsonElement value)
    {
        value = root;
        foreach (var part in path.Split('.', StringSplitOptions.RemoveEmptyEntries))
        {
            if (value.ValueKind != JsonValueKind.Object || !value.TryGetProperty(part, out value))
                return false;
        }
        return true;
    }

    private static bool TryNumber(JsonElement element, out double value)
    {
        if (element.ValueKind == JsonValueKind.Number) return element.TryGetDouble(out value);
        return double.TryParse(element.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }

    private static bool TryReadTimestamp(JsonElement root, string path, out DateTime timestamp)
    {
        timestamp = DateTime.MinValue;
        if (!TryResolve(root, path, out var element)) return false;
        if (element.ValueKind == JsonValueKind.Number && element.TryGetInt64(out var unix))
        {
            timestamp = (unix > 10_000_000_000L
                ? DateTimeOffset.FromUnixTimeMilliseconds(unix)
                : DateTimeOffset.FromUnixTimeSeconds(unix)).UtcDateTime;
            return true;
        }
        if (DateTimeOffset.TryParse(element.ToString(), CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed))
        {
            timestamp = parsed.UtcDateTime;
            return true;
        }
        return false;
    }
}
