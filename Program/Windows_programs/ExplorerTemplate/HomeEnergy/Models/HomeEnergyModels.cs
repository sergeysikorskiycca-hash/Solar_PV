using System.Text.Json.Serialization;

namespace ExplorerTemplate.HomeEnergy.Models;

public enum DeviceConnectionMode { AccessPoint, HomeRouter }
public enum EnergyCalculationMode { CumulativeCounter, IntegratePower, IntervalEnergy }
public enum MeasurementQuality { Valid, Stale, Missing, Invalid, Estimated }
public enum MeasurementOrigin { Real, Demo, Test }

public sealed class HomeEnergySettings
{
    public int SchemaVersion { get; set; } = 1;
    public string TimeZoneId { get; set; } = TimeZoneInfo.Local.Id;
    public List<HomeEnergyDevice> Devices { get; set; } = [];
}

public sealed class HomeEnergyDevice
{
    public string DeviceId { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "ESP";
    public string DeviceType { get; set; } = "ESP32";
    public DeviceConnectionMode ConnectionMode { get; set; } = DeviceConnectionMode.HomeRouter;
    public string Host { get; set; } = "";
    public int Port { get; set; } = 80;
    public bool UseHttps { get; set; }
    public string TelemetryPath { get; set; } = "/api/telemetry";
    public string TimestampJsonPath { get; set; } = "timestamp";
    public int PollIntervalSeconds { get; set; } = 5;
    public int TimeoutSeconds { get; set; } = 4;
    public bool IsEnabled { get; set; } = true;
    public EnergyCalculationMode EnergyMode { get; set; } = EnergyCalculationMode.IntegratePower;
    public List<HomeEnergySensorBinding> Sensors { get; set; } = [];
}

public sealed class HomeEnergySensorBinding
{
    public string SensorId { get; set; } = Guid.NewGuid().ToString("N");
    public string DisplayName { get; set; } = "Датчик";
    public string MetricId { get; set; } = "voltage";
    public string JsonPath { get; set; } = "";
    public string Unit { get; set; } = "V";
    public double Multiplier { get; set; } = 1;
    public double Offset { get; set; }
    public EnergyCalculationMode? EnergyMode { get; set; }
}

public sealed record TelemetrySample(
    string DeviceId, string DeviceName, string SensorId, string MetricId,
    double Value, string Unit, DateTime TimestampUtc,
    MeasurementQuality Quality = MeasurementQuality.Valid,
    MeasurementOrigin Origin = MeasurementOrigin.Real);

public sealed record DeviceConnectionState(
    string DeviceId, bool IsOnline, DateTime? LastSuccessUtc, string Message);

public sealed record VoltageExtremes(
    double? Minimum, DateTime? MinimumAtUtc,
    double? Maximum, DateTime? MaximumAtUtc, string Unit = "V");
