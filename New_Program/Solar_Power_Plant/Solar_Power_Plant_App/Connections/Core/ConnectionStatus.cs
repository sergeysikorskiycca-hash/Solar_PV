namespace SolarPowerPlant.Connections.Core;

public enum ConnectionIndicatorState
{
    Disconnected,
    Connected,
    Failed
}

/// <summary>Shared live connection state for the main window and connection dialog.</summary>
public static class ConnectionStatus
{
    private static string? _selectedPortName;
    private static ConnectionIndicatorState _state = ConnectionIndicatorState.Disconnected;

    public static event EventHandler? Changed;
    public static string? SelectedPortName => _selectedPortName;
    public static ConnectionIndicatorState State => _state;

    public static void SetSelectedPort(string? portName)
    {
        var normalized = string.IsNullOrWhiteSpace(portName) ? null : portName.Trim();
        if (string.Equals(_selectedPortName, normalized, StringComparison.OrdinalIgnoreCase))
            return;

        _selectedPortName = normalized;
        if (_state == ConnectionIndicatorState.Connected)
            _state = ConnectionIndicatorState.Disconnected;
        Changed?.Invoke(null, EventArgs.Empty);
    }

    public static void SetConnected(string portName)
    {
        _selectedPortName = portName;
        _state = ConnectionIndicatorState.Connected;
        Changed?.Invoke(null, EventArgs.Empty);
    }

    public static void SetFailed(string portName)
    {
        _selectedPortName = portName;
        _state = ConnectionIndicatorState.Failed;
        Changed?.Invoke(null, EventArgs.Empty);
    }

    public static void SetDisconnected(string? portName = null)
    {
        if (!string.IsNullOrWhiteSpace(portName))
            _selectedPortName = portName.Trim();
        _state = ConnectionIndicatorState.Disconnected;
        Changed?.Invoke(null, EventArgs.Empty);
    }
}
