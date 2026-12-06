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

public enum WifiOperatingMode
{
    AccessPoint,
    HomeRouter
}

/// <summary>Portable connection preferences. Wi-Fi passwords are deliberately not stored here.</summary>
public sealed class ConnectionSettings
{
    public PortSelectionMode Mode { get; set; } = PortSelectionMode.Automatic;
    public string? SelectedPortName { get; set; }
    public PreferredTransport Transport { get; set; } = PreferredTransport.Automatic;
    public WifiOperatingMode WifiMode { get; set; } = WifiOperatingMode.HomeRouter;
    public string? PreferredDeviceId { get; set; }
    public string? LastKnownDeviceAddress { get; set; }
    public int WifiTcpPort { get; set; } = 8765;
    public int WifiDiscoveryPort { get; set; } = 8766;
    public bool AutoReconnect { get; set; } = true;
}
