using System.Text.Json;

namespace SolarPowerPlant.Connections.Protocol;

/// <summary>
/// Versioned application message shared by USB serial and Wi-Fi transports.
/// Payload is cloned from its source JsonDocument and remains valid for the frame lifetime.
/// </summary>
public sealed record ProtocolFrame(
    int Version,
    string Type,
    string MessageId,
    long Sequence,
    string DeviceId,
    DateTimeOffset TimestampUtc,
    JsonElement Payload,
    uint Crc32)
{
    public const int CurrentVersion = 1;
    public const int MaximumFrameBytes = 2048;

    public static ProtocolFrame Create(string type, string deviceId, long sequence, JsonElement payload)
        => new(CurrentVersion, type, Guid.NewGuid().ToString("N"), sequence,
            deviceId, DateTimeOffset.UtcNow, payload.Clone(), 0);
}
