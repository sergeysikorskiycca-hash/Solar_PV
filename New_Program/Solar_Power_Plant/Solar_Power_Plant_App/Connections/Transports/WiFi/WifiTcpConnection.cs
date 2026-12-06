using System.Net;
using System.Net.Sockets;
using SolarPowerPlant.Connections.Core;

namespace SolarPowerPlant.Connections.Transports.WiFi;

/// <summary>Persistent TCP byte stream for the shared application protocol.</summary>
public sealed class WifiTcpConnection : IConnectionTransport
{
    private readonly IPAddress _address;
    private readonly int _port;
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private TcpClient? _client;
    private NetworkStream? _stream;
    private CancellationTokenSource? _readerCancellation;
    private Task? _readerTask;

    public WifiTcpConnection(IPAddress address, int port = 8765)
    {
        _address = address;
        _port = port is > 0 and <= 65535 ? port : throw new ArgumentOutOfRangeException(nameof(port));
    }

    public string TransportName => "Wi-Fi/TCP";
    public bool IsConnected => _client?.Connected == true && _stream is not null;
    public event EventHandler<byte[]>? DataReceived;
    public event EventHandler<Exception>? ConnectionFaulted;

    public async Task ConnectAsync(CancellationToken cancellationToken = default)
    {
        if (IsConnected)
            return;

        var client = new TcpClient { NoDelay = true };
        try
        {
            await client.ConnectAsync(_address, _port, cancellationToken);
            _client = client;
            _stream = client.GetStream();
            _readerCancellation = new CancellationTokenSource();
            _readerTask = ReadLoopAsync(_stream, _readerCancellation.Token);
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    public async Task SendAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default)
    {
        var stream = _stream ?? throw new InvalidOperationException("Wi-Fi соединение не открыто.");
        await _sendLock.WaitAsync(cancellationToken);
        try
        {
            await stream.WriteAsync(data, cancellationToken);
            await stream.FlushAsync(cancellationToken);
        }
        finally
        {
            _sendLock.Release();
        }
    }

    public async Task DisconnectAsync()
    {
        _readerCancellation?.Cancel();
        try
        {
            if (_readerTask is not null)
                await _readerTask;
        }
        catch (OperationCanceledException) { }
        _readerCancellation?.Dispose();
        _readerCancellation = null;
        _readerTask = null;
        _stream?.Dispose();
        _stream = null;
        _client?.Dispose();
        _client = null;
    }

    public async ValueTask DisposeAsync()
    {
        await DisconnectAsync();
        _sendLock.Dispose();
    }

    private async Task ReadLoopAsync(NetworkStream stream, CancellationToken cancellationToken)
    {
        var buffer = new byte[1024];
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var count = await stream.ReadAsync(buffer, cancellationToken);
                if (count == 0)
                    throw new IOException("Контроллер закрыл TCP-соединение.");
                DataReceived?.Invoke(this, buffer.AsSpan(0, count).ToArray());
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
        catch (Exception exception)
        {
            ConnectionFaulted?.Invoke(this, exception);
            _client?.Dispose();
            _client = null;
            _stream = null;
        }
    }
}
