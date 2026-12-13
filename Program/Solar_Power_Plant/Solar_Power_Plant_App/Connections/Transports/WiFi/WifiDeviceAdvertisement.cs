using System.Net;

namespace SolarPowerPlant.Connections.Transports.WiFi;

public sealed record WifiDeviceAdvertisement(
    string DeviceId,
    string Model,
    IPAddress Address,
    int TcpPort,
    string FirmwareVersion,
    int ProtocolVersion,
    string WifiMode)
{
    public string DisplayName => $"{Model} — {Address} ({WifiMode}), ID: {DeviceId}";
}
