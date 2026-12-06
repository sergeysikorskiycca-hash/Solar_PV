using System.Globalization;
using SolarPowerPlant;
using SolarPowerPlant.Connections.Core;

namespace SolarPowerPlant.Connections.Devices.ESP8266;

/// <summary>
/// Registry of measurement sources currently provided by the ESP8266 protocol adapter.
/// Add new controller telemetry sources here so the editor can offer them automatically.
/// </summary>
internal sealed record MeasurementSourceOption(string Key, string DisplayName, bool IsManual);

internal static class MeasurementSourceCatalog
{
    public const string Manual = "manual";
    public const string RtcTime = "rtc.time";
    public const string RtcDate = "rtc.date";

    public static IReadOnlyList<MeasurementSourceOption> Sources { get; } =
    [
        new(Manual, "Ручное значение", true),
        new(RtcTime, "Время DS3231", false),
        new(RtcDate, "Дата DS3231", false)
    ];

    public static bool IsManual(string? sourceKey) =>
        Sources.FirstOrDefault(source => source.Key == sourceKey)?.IsManual ?? false;

    public static string ResolveDisplayValue(MeasurementDefinition measurement)
    {
        if (measurement.SourceKey == RtcTime || measurement.SourceKey == RtcDate)
        {
            if (!ConnectionStatus.TryGetDeviceTime(out var rtcTime, out var qualityValid))
                return "—";

            var value = measurement.SourceKey == RtcTime
                ? rtcTime.ToString("HH:mm:ss", CultureInfo.InvariantCulture)
                : rtcTime.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
            return value + (qualityValid ? string.Empty : "*");
        }

        return measurement.Value ?? string.Empty;
    }
}
