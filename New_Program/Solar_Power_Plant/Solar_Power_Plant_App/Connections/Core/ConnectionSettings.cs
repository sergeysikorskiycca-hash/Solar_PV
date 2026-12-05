namespace SolarPowerPlant.Connections.Core;

public enum PortSelectionMode
{
    Automatic,
    Manual
}

public sealed class ConnectionSettings
{
    public PortSelectionMode Mode { get; set; } = PortSelectionMode.Automatic;
    public string? SelectedPortName { get; set; }
}
