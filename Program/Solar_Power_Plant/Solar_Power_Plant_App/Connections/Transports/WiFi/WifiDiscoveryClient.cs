using System.Net;
using System.Net.Sockets;
using System.Net.NetworkInformation;
using System.Text;
using System.Text.Json;

namespace SolarPowerPlant.Connections.Transports.WiFi;

/// <summary>
/// Finds Solar Power Plant controllers on the current LAN or ESP8266 SoftAP subnet.
/// Discovery uses UDP only; telemetry and commands use the reliable TCP channel.
/// </summary>
public sealed class WifiDiscoveryClient
{
    public const int DiscoveryPort = 8766;
    private static readonly byte[] Request = Encoding.ASCII.GetBytes("SPP_DISCOVER/1\n");

    public async Task<IReadOnlyList<WifiDeviceAdvertisement>> DiscoverAsync(
        TimeSpan? timeout = null, CancellationToken cancellationToken = default)
    {
        using var udp = new UdpClient(new IPEndPoint(IPAddress.Any, 0));
        udp.EnableBroadcast = true;
        foreach (var broadcast in GetBroadcastAddresses())
            await udp.SendAsync(Request, new IPEndPoint(broadcast, DiscoveryPort), cancellationToken);

        var results = new Dictionary<string, WifiDeviceAdvertisement>(StringComparer.Ordinal);
        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(timeout ?? TimeSpan.FromSeconds(3));

        while (!timeoutSource.IsCancellationRequested)
        {
            try
            {
                var packet = await udp.ReceiveAsync(timeoutSource.Token);
                var advertisement = Parse(packet.Buffer, packet.RemoteEndPoint.Address);
                if (advertisement is not null)
                    results[advertisement.DeviceId] = advertisement;
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception) when (exception is JsonException
                or InvalidOperationException or KeyNotFoundException or FormatException
                or ArgumentException or OverflowException)
            {
                // Ignore unrelated or malformed broadcast packets.
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        return results.Values.ToArray();
    }

    private static IReadOnlyCollection<IPAddress> GetBroadcastAddresses()
    {
        var addresses = new HashSet<IPAddress> { IPAddress.Broadcast };
        foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces()
            .Where(item => item.OperationalStatus == OperationalStatus.Up))
        {
            IPInterfaceProperties properties;
            try { properties = adapter.GetIPProperties(); }
            catch (NetworkInformationException) { continue; }

            foreach (var unicast in properties.UnicastAddresses)
            {
                if (unicast.Address.AddressFamily != AddressFamily.InterNetwork
                    || unicast.IPv4Mask is null)
                    continue;

                var address = unicast.Address.GetAddressBytes();
                var mask = unicast.IPv4Mask.GetAddressBytes();
                var broadcast = new byte[4];
                for (var index = 0; index < broadcast.Length; index++)
                    broadcast[index] = (byte)(address[index] | (mask[index] ^ 0xFF));
                addresses.Add(new IPAddress(broadcast));
            }
        }
        return addresses;
    }

    private static WifiDeviceAdvertisement? Parse(byte[] bytes, IPAddress address)
    {
        if (bytes.Length is 0 or > 512)
            return null;

        using var document = JsonDocument.Parse(bytes);
        var root = document.RootElement;
        if (root.GetProperty("service").GetString() != "solar-power-plant")
            return null;

        var id = root.GetProperty("device_id").GetString();
        var model = root.GetProperty("model").GetString();
        var tcpPort = root.GetProperty("tcp_port").GetInt32();
        if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(model)
            || tcpPort is < 1 or > 65535)
            return null;

        return new WifiDeviceAdvertisement(
            id, model, address,
            tcpPort,
            root.GetProperty("firmware").GetString() ?? "unknown",
            root.GetProperty("protocol").GetInt32(),
            root.TryGetProperty("wifi_mode", out var mode) ? mode.GetString() ?? "unknown" : "unknown");
    }
}
