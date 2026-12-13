namespace SolarPowerPlant.Connections.Core;

public enum PortSelectionMode
{
    Automatic,
    Manual
}

public enum PreferredTransport
{
    Automatic,
    UsbService,
    WiFi
}

/// <summary>Portable connection preferences. Wi-Fi passwords are deliberately not stored here.</summary>
public sealed class ConnectionSettings
{
    public PortSelectionMode Mode { get; set; } = PortSelectionMode.Automatic;
    public string? SelectedPortName { get; set; }
    public PreferredTransport Transport { get; set; } = PreferredTransport.Automatic;
    public string? PreferredDeviceId { get; set; }
    public string? LastKnownDeviceAddress { get; set; }
    public int WifiTcpPort { get; set; } = 8765;
}
