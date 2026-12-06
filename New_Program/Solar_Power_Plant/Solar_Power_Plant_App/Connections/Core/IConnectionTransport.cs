namespace SolarPowerPlant.Connections.Core;

/// <summary>Transport-independent byte channel. Protocol parsing stays above this interface.</summary>
public interface IConnectionTransport : IAsyncDisposable
{
    string TransportName { get; }
    bool IsConnected { get; }
    event EventHandler<byte[]>? DataReceived;
    Task ConnectAsync(CancellationToken cancellationToken = default);
    Task SendAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default);
    Task DisconnectAsync();
}
