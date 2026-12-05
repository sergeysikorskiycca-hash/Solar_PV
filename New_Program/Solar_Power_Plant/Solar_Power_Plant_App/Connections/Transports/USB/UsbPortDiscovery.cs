using System.IO.Ports;
using System.Management;
using System.Text.RegularExpressions;

namespace SolarPowerPlant.Connections.Transports.USB;

/// <summary>
/// Read-only discovery of Windows serial ports. It never opens a port or sends data.
/// </summary>
public static partial class UsbPortDiscovery
{
    private static readonly string[] KnownUsbUartIds =
    [
        "VID_1A86&PID_7523", // CH340
        "VID_1A86&PID_55D4", // CH9102
        "VID_10C4&PID_EA60", // Silicon Labs CP210x
        "VID_0403&PID_6001"  // FTDI FT232
    ];

    [GeneratedRegex(@"\((COM\d+)\)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ComPortPattern();

    public static IReadOnlyList<UsbSerialPortInfo> GetAvailablePorts()
    {
        var ports = SerialPort.GetPortNames()
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                name => name,
                name => new UsbSerialPortInfo(name, name, string.Empty, false),
                StringComparer.OrdinalIgnoreCase);

        if (ports.Count == 0)
            return [];

        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT Name, PNPDeviceID FROM Win32_PnPEntity WHERE Name LIKE '%(COM%'");
            using var devices = searcher.Get();

            foreach (ManagementObject device in devices)
            {
                using (device)
                {
                    var name = device["Name"]?.ToString() ?? string.Empty;
                    var match = ComPortPattern().Match(name);
                    if (!match.Success)
                        continue;

                    var portName = match.Groups[1].Value.ToUpperInvariant();
                    if (!ports.ContainsKey(portName))
                        continue;

                    var deviceId = device["PNPDeviceID"]?.ToString() ?? string.Empty;
                    var knownAdapter = KnownUsbUartIds.Any(id =>
                        deviceId.Contains(id, StringComparison.OrdinalIgnoreCase));

                    ports[portName] = new UsbSerialPortInfo(
                        portName,
                        name,
                        deviceId,
                        knownAdapter);
                }
            }
        }
        catch
        {
            // WMI can be unavailable or restricted. Keep the COM list from SerialPort.
        }

        return ports.Values
            .OrderBy(port => ExtractPortNumber(port.PortName))
            .ToArray();
    }

    private static int ExtractPortNumber(string portName) =>
        int.TryParse(portName.AsSpan(3), out var number) ? number : int.MaxValue;
}
