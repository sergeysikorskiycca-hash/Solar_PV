using System.Globalization;
using SolarPowerPlant;
using SolarPowerPlant.Connections.Core;

namespace SolarPowerPlant.Connections.Devices.ESP8266;

/// <summary>One selectable source for a user-created live measurement object.</summary>
internal sealed record MeasurementSourceOption(string Key, string DisplayName, bool IsManual);

internal static class MeasurementSourceCatalog
{
    public const string Manual = "manual";
    public const string RtcTime = "rtc.time";
    public const string RtcDate = "rtc.date";

    public const string Sensor1Voltage = "sensor.1.voltage";
    public const string Sensor1Current = "sensor.1.current";
    public const string Sensor1Power = "sensor.1.power";
    public const string Sensor2Voltage = "sensor.2.voltage";
    public const string Sensor2Current = "sensor.2.current";
    public const string Sensor2Power = "sensor.2.power";
    public const string TotalStringPower = "sensor.total.power";

    public static IReadOnlyList<MeasurementSourceOption> Sources { get; } =
    [
        new(Manual, "Ручное значение", true),
        new(RtcTime, "Время DS3231", false),
        new(RtcDate, "Дата DS3231", false),
        new(Sensor1Voltage, "Напряжение — датчик 1", false),
        new(Sensor1Current, "Ток — датчик 1", false),
        new(Sensor1Power, "Мощность — датчик 1", false),
        new(Sensor2Voltage, "Напряжение — датчик 2", false),
        new(Sensor2Current, "Ток — датчик 2", false),
        new(Sensor2Power, "Мощность — датчик 2", false),
        new(TotalStringPower, "Суммарная мощность стрингов", false)
    ];

    public static bool IsManual(string? sourceKey) =>
        Sources.FirstOrDefault(source => source.Key == sourceKey)?.IsManual ?? false;

    public static string? GetSourceKey(int sensorId, string kind) => (sensorId, kind) switch
    {
        (1, "voltage") => Sensor1Voltage,
        (1, "current") => Sensor1Current,
        (1, "power") => Sensor1Power,
        (2, "voltage") => Sensor2Voltage,
        (2, "current") => Sensor2Current,
        (2, "power") => Sensor2Power,
        _ => null
    };

    public static string GetDisplayUnit(string? sourceKey) => sourceKey switch
    {
        Sensor1Voltage or Sensor2Voltage => "В",
        Sensor1Current or Sensor2Current => "А",
        Sensor1Power or Sensor2Power or TotalStringPower => "Вт",
        _ => string.Empty
    };

    public static string ResolveDisplayValue(MeasurementDefinition measurement)
    {
        if (measurement.SourceKey == TotalStringPower)
        {
            // Add whichever string power readings are currently fresh and valid.
            // If one sensor is unavailable, show the available sensor's power.
            var hasSensor1 = ConnectionStatus.TryGetMeasurement(Sensor1Power, out var sensor1Power);
            var hasSensor2 = ConnectionStatus.TryGetMeasurement(Sensor2Power, out var sensor2Power);
            if (!hasSensor1 && !hasSensor2)
                return "—";

            var totalPower = (hasSensor1 ? sensor1Power : 0d)
                + (hasSensor2 ? sensor2Power : 0d);
            return totalPower.ToString("0.######", CultureInfo.CurrentCulture);
        }

        if (measurement.SourceKey == RtcTime || measurement.SourceKey == RtcDate)
        {
            if (!ConnectionStatus.TryGetDeviceTime(out var rtcTime, out var qualityValid))
                return "—";

            var value = measurement.SourceKey == RtcTime
                ? rtcTime.ToString("HH:mm:ss", CultureInfo.InvariantCulture)
                : rtcTime.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
            return value + (qualityValid ? string.Empty : "*");
        }

        if (!IsManual(measurement.SourceKey))
        {
            if (!ConnectionStatus.TryGetMeasurement(measurement.SourceKey, out var numericValue))
                return "—";
            return numericValue.ToString("0.######", CultureInfo.CurrentCulture);
        }

        return measurement.Value ?? string.Empty;
    }
}
