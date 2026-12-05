namespace SolarPowerPlant.Connections.Transports.USB;

public sealed record UsbSerialPortInfo(
    string PortName,
    string Description,
    string DeviceId,
    bool IsKnownUsbUart)
{
    public string DisplayName => string.IsNullOrWhiteSpace(Description) || Description == PortName
        ? PortName
        : $"{PortName} — {Description}";
}
