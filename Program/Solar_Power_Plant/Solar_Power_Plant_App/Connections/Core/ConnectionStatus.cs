using System.Diagnostics;

namespace SolarPowerPlant.Connections.Core;

public enum ConnectionIndicatorState
{
    Disconnected,
    Connected,
    Failed
}

public enum DeviceLinkState
{
    Unknown,
    Connected,
    Waiting,
    Disconnected,
    Disabled,
    Failed
}

/// <summary>
/// Shared transport and device state. A live USB/TCP channel does not by itself mean
/// that a compatible Solar Power Plant controller has been identified.
/// </summary>
public static class ConnectionStatus
{
    private sealed record MeasurementSnapshot(
        double Value, string Unit, string Quality, string Status,
        DateTimeOffset TimestampUtc, long ReceivedTimestamp);
    private sealed record SensorCalibrationSnapshot(
        double CurrentFactor, double VoltageFactor, long ReceivedTimestamp);
    private static string? _selectedPortName;
    private static string? _transportName;
    private static string? _endpoint;
    private static string? _deviceId;
    private static string? _deviceModel;
    private static string? _firmwareVersion;
    private static DateTimeOffset? _deviceTimeUtc;
    private static long? _deviceTimeReceivedTimestamp;
    private static bool _deviceTimeQualityValid;
    private static readonly Dictionary<string, MeasurementSnapshot> _measurements = new(StringComparer.Ordinal);
    private static readonly Dictionary<int, SensorCalibrationSnapshot> _sensorCalibrations = [];
    private static ConnectionIndicatorState _state = ConnectionIndicatorState.Disconnected;
    private static DeviceLinkState _gatewayLinkState = DeviceLinkState.Unknown;
    private static bool? _gatewayCommunicationEnabled;
    private static long? _gatewayLastSeenTimestamp;
    private static readonly DeviceLinkState[] _sensorLinkStates =
        [DeviceLinkState.Unknown, DeviceLinkState.Unknown];
    private static readonly long?[] _sensorLinkReceivedTimestamps = [null, null];

    public static event EventHandler? Changed;
    public static string? SelectedPortName => _selectedPortName;
    public static string? TransportName => _transportName;
    public static string? Endpoint => _endpoint;
    public static string? DeviceId => _deviceId;
    public static string? DeviceModel => _deviceModel;
    public static string? FirmwareVersion => _firmwareVersion;
    public static DateTimeOffset? DeviceTimeUtc => _deviceTimeUtc;
    public static long? DeviceTimeReceivedTimestamp => _deviceTimeReceivedTimestamp;
    public static bool DeviceTimeQualityValid => _deviceTimeQualityValid;
    public static bool DeviceIdentified => !string.IsNullOrWhiteSpace(_deviceId);
    public static ConnectionIndicatorState State => _state;
    public static DeviceLinkState GatewayLinkState
    {
        get
        {
            if (_gatewayLinkState == DeviceLinkState.Connected
                && _gatewayLastSeenTimestamp is long receivedAt
                && Stopwatch.GetElapsedTime(receivedAt) > TimeSpan.FromSeconds(3))
                return DeviceLinkState.Disconnected;
            return _gatewayLinkState;
        }
    }
    public static bool? GatewayCommunicationEnabled => _gatewayCommunicationEnabled;

    public static void SetGatewayCommunicationEnabled(bool enabled)
    {
        if (_gatewayCommunicationEnabled == enabled)
            return;
        _gatewayCommunicationEnabled = enabled;
        if (!enabled)
        {
            _gatewayLinkState = DeviceLinkState.Disabled;
            _gatewayLastSeenTimestamp = null;
            _sensorLinkStates[0] = DeviceLinkState.Unknown;
            _sensorLinkStates[1] = DeviceLinkState.Unknown;
            _sensorLinkReceivedTimestamps[0] = null;
            _sensorLinkReceivedTimestamps[1] = null;
            _measurements.Clear();
            _sensorCalibrations.Clear();
        }
        else if (_gatewayLinkState == DeviceLinkState.Disabled)
        {
            _gatewayLinkState = DeviceLinkState.Waiting;
            _gatewayLastSeenTimestamp = null;
        }
        Changed?.Invoke(null, EventArgs.Empty);
    }

    public static DeviceLinkState GetSensorLinkState(int sensorId)
    {
        if (sensorId is < 1 or > 2 || _gatewayCommunicationEnabled != true
            || GatewayLinkState != DeviceLinkState.Connected)
            return DeviceLinkState.Unknown;

        var index = sensorId - 1;
        var state = _sensorLinkStates[index];
        if ((state is DeviceLinkState.Connected or DeviceLinkState.Disabled)
            && _sensorLinkReceivedTimestamps[index] is long receivedAt
            && Stopwatch.GetElapsedTime(receivedAt) > TimeSpan.FromSeconds(3))
            return DeviceLinkState.Disconnected;
        return state;
    }

    public static void SetGatewayLinkState(DeviceLinkState state)
    {
        var previousEffectiveState = GatewayLinkState;
        var changed = _gatewayLinkState != state || previousEffectiveState != state;
        _gatewayLinkState = state;
        _gatewayLastSeenTimestamp = state == DeviceLinkState.Connected
            ? Stopwatch.GetTimestamp()
            : null;

        if (state != DeviceLinkState.Connected
            || previousEffectiveState != DeviceLinkState.Connected)
        {
            _sensorLinkStates[0] = DeviceLinkState.Unknown;
            _sensorLinkStates[1] = DeviceLinkState.Unknown;
            _sensorLinkReceivedTimestamps[0] = null;
            _sensorLinkReceivedTimestamps[1] = null;
            _measurements.Clear();
            _sensorCalibrations.Clear();
        }
        if (changed)
            Changed?.Invoke(null, EventArgs.Empty);
    }

    public static void SetSensorLinkState(int sensorId, DeviceLinkState state)
    {
        if (sensorId is < 1 or > 2)
            return;
        var index = sensorId - 1;
        _sensorLinkReceivedTimestamps[index] = Stopwatch.GetTimestamp();
        if (_sensorLinkStates[index] == state)
            return;
        _sensorLinkStates[index] = state;
        if (state != DeviceLinkState.Connected)
        {
            var prefix = $"sensor.{sensorId}.";
            foreach (var key in _measurements.Keys
                         .Where(key => key.StartsWith(prefix, StringComparison.Ordinal))
                         .ToArray())
                _measurements.Remove(key);
            _sensorCalibrations.Remove(sensorId);
        }
        Changed?.Invoke(null, EventArgs.Empty);
    }

    public static void SetSelectedPort(string? portName)
    {
        var normalized = string.IsNullOrWhiteSpace(portName) ? null : portName.Trim();
        if (string.Equals(_selectedPortName, normalized, StringComparison.OrdinalIgnoreCase))
            return;

        _selectedPortName = normalized;
        Changed?.Invoke(null, EventArgs.Empty);
    }

    public static void SetConnected(string portName)
        => SetTransportConnected("USB", portName);

    public static void SetTransportConnected(string transportName, string endpoint)
    {
        _transportName = transportName;
        _endpoint = endpoint;
        _selectedPortName = transportName == "USB" ? endpoint : null;
        _deviceId = null;
        _deviceModel = null;
        _firmwareVersion = null;
        _deviceTimeUtc = null;
        _deviceTimeReceivedTimestamp = null;
        _deviceTimeQualityValid = false;
        _measurements.Clear();
        _sensorCalibrations.Clear();
        _gatewayLinkState = DeviceLinkState.Unknown;
        _gatewayCommunicationEnabled = null;
        _gatewayLastSeenTimestamp = null;
        _sensorLinkStates[0] = DeviceLinkState.Unknown;
        _sensorLinkStates[1] = DeviceLinkState.Unknown;
        _sensorLinkReceivedTimestamps[0] = null;
        _sensorLinkReceivedTimestamps[1] = null;
        _state = ConnectionIndicatorState.Connected;
        Changed?.Invoke(null, EventArgs.Empty);
    }

    public static void SetDeviceIdentity(string deviceId, string model, string firmwareVersion)
    {
        if (_state != ConnectionIndicatorState.Connected
            || string.IsNullOrWhiteSpace(deviceId)
            || string.Equals(deviceId, "broadcast", StringComparison.OrdinalIgnoreCase)
            || string.IsNullOrWhiteSpace(model)
            || string.IsNullOrWhiteSpace(firmwareVersion))
            return;
        _deviceId = deviceId;
        _deviceModel = model;
        _firmwareVersion = firmwareVersion;
        Changed?.Invoke(null, EventArgs.Empty);
    }

    public static void SetDeviceTime(DateTimeOffset utcTime, bool qualityValid)
    {
        if (_state != ConnectionIndicatorState.Connected || !DeviceIdentified)
            return;
        _deviceTimeUtc = utcTime.ToUniversalTime();
        _deviceTimeReceivedTimestamp = Stopwatch.GetTimestamp();
        _deviceTimeQualityValid = qualityValid;
        Changed?.Invoke(null, EventArgs.Empty);
    }

    /// <summary>
    /// Returns the most recently received DS3231 reading, advanced only by a monotonic
    /// elapsed-time counter. The PC clock is never used as the measurement source.
    /// </summary>
    public static bool TryGetDeviceTime(out DateTimeOffset localTime, out bool qualityValid)
    {
        localTime = default;
        qualityValid = false;
        if (_state != ConnectionIndicatorState.Connected || !DeviceIdentified
            || _deviceTimeUtc is not DateTimeOffset utcTime
            || _deviceTimeReceivedTimestamp is not long receivedAt)
            return false;

        var elapsed = Stopwatch.GetElapsedTime(receivedAt);
        if (elapsed < TimeSpan.Zero || elapsed > TimeSpan.FromSeconds(10))
            return false;

        localTime = (utcTime + elapsed).ToLocalTime();
        qualityValid = _deviceTimeQualityValid;
        return true;
    }

    public static void SetMeasurement(
        string sourceKey, double value, string unit, string quality, string status, DateTimeOffset timestampUtc)
    {
        if (_state != ConnectionIndicatorState.Connected || !DeviceIdentified
            || string.IsNullOrWhiteSpace(sourceKey) || !double.IsFinite(value))
            return;

        _measurements[sourceKey] = new MeasurementSnapshot(
            value, unit ?? string.Empty, quality ?? string.Empty, status ?? string.Empty,
            timestampUtc.ToUniversalTime(), Stopwatch.GetTimestamp());
    }

    /// <summary>
    /// Returns only fresh, valid measurements received from the identified Switchboard.
    /// Missing, invalid, disconnected or stale values are never replaced with zero.
    /// </summary>
    public static bool TryGetMeasurement(string sourceKey, out double value)
    {
        value = default;
        if (_state != ConnectionIndicatorState.Connected || !DeviceIdentified
            || GatewayLinkState != DeviceLinkState.Connected
            || (sourceKey.StartsWith("sensor.1.", StringComparison.Ordinal)
                && GetSensorLinkState(1) != DeviceLinkState.Connected)
            || (sourceKey.StartsWith("sensor.2.", StringComparison.Ordinal)
                && GetSensorLinkState(2) != DeviceLinkState.Connected)
            || !_measurements.TryGetValue(sourceKey, out var reading))
            return false;

        var elapsed = Stopwatch.GetElapsedTime(reading.ReceivedTimestamp);
        if (elapsed < TimeSpan.Zero || elapsed > TimeSpan.FromSeconds(10)
            || reading.Quality != "valid" || reading.Status != "ok")
            return false;

        value = reading.Value;
        return true;
    }

    public static bool TryGetMeasurementStatus(string sourceKey, out string quality, out string status)
    {
        quality = string.Empty;
        status = string.Empty;
        if (_state != ConnectionIndicatorState.Connected || !DeviceIdentified
            || !_measurements.TryGetValue(sourceKey, out var reading))
            return false;

        var elapsed = Stopwatch.GetElapsedTime(reading.ReceivedTimestamp);
        if (elapsed < TimeSpan.Zero || elapsed > TimeSpan.FromSeconds(10))
            return false;

        quality = reading.Quality;
        status = reading.Status;
        return true;
    }

    public static void SetSensorCalibration(int sensorId, double currentFactor, double voltageFactor)
    {
        if (_state != ConnectionIndicatorState.Connected || !DeviceIdentified
            || sensorId is < 1 or > 2
            || !double.IsFinite(currentFactor) || !double.IsFinite(voltageFactor)
            || currentFactor is < 0.001 or > 99.999
            || voltageFactor is < 0.001 or > 99.999)
            return;

        _sensorCalibrations[sensorId] = new SensorCalibrationSnapshot(
            currentFactor, voltageFactor, Stopwatch.GetTimestamp());
    }

    public static bool TryGetSensorCalibration(
        int sensorId, out double currentFactor, out double voltageFactor)
    {
        currentFactor = default;
        voltageFactor = default;
        if (_state != ConnectionIndicatorState.Connected || !DeviceIdentified
            || GatewayLinkState != DeviceLinkState.Connected
            || GetSensorLinkState(sensorId) != DeviceLinkState.Connected
            || !_sensorCalibrations.TryGetValue(sensorId, out var calibration))
            return false;

        var elapsed = Stopwatch.GetElapsedTime(calibration.ReceivedTimestamp);
        if (elapsed < TimeSpan.Zero || elapsed > TimeSpan.FromSeconds(10))
            return false;

        currentFactor = calibration.CurrentFactor;
        voltageFactor = calibration.VoltageFactor;
        return true;
    }

    public static void SetFailed(string endpoint)
    {
        _endpoint = endpoint;
        _state = ConnectionIndicatorState.Failed;
        _deviceId = null;
        _deviceTimeUtc = null;
        _deviceTimeReceivedTimestamp = null;
        _deviceTimeQualityValid = false;
        _measurements.Clear();
        _sensorCalibrations.Clear();
        _gatewayLinkState = DeviceLinkState.Unknown;
        _gatewayCommunicationEnabled = null;
        _gatewayLastSeenTimestamp = null;
        _sensorLinkStates[0] = DeviceLinkState.Unknown;
        _sensorLinkStates[1] = DeviceLinkState.Unknown;
        _sensorLinkReceivedTimestamps[0] = null;
        _sensorLinkReceivedTimestamps[1] = null;
        Changed?.Invoke(null, EventArgs.Empty);
    }

    public static void SetDisconnected(string? endpoint = null)
    {
        if (!string.IsNullOrWhiteSpace(endpoint))
            _endpoint = endpoint.Trim();
        _state = ConnectionIndicatorState.Disconnected;
        _transportName = null;
        _deviceId = null;
        _deviceModel = null;
        _firmwareVersion = null;
        _deviceTimeUtc = null;
        _deviceTimeReceivedTimestamp = null;
        _deviceTimeQualityValid = false;
        _measurements.Clear();
        _sensorCalibrations.Clear();
        _gatewayLinkState = DeviceLinkState.Unknown;
        _gatewayCommunicationEnabled = null;
        _gatewayLastSeenTimestamp = null;
        _sensorLinkStates[0] = DeviceLinkState.Unknown;
        _sensorLinkStates[1] = DeviceLinkState.Unknown;
        _sensorLinkReceivedTimestamps[0] = null;
        _sensorLinkReceivedTimestamps[1] = null;
        Changed?.Invoke(null, EventArgs.Empty);
    }
}