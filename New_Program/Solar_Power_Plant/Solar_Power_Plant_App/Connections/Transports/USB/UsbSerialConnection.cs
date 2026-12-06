using System.IO.Ports;
using System.Text.Json;
using SolarPowerPlant.Connections.Core;
using SolarPowerPlant.Connections.Protocol;

namespace SolarPowerPlant.Connections.Transports.USB;

/// <summary>USB service channel. Only protocol-framed messages may be sent.</summary>
public sealed class UsbSerialConnection : IDisposable, IConnectionTransport
{
    private readonly SerialPort _port;
    private CancellationTokenSource? _readerCancellation;
    private Task? _readerTask;
    private long _sequence;

    public UsbSerialConnection(string portName, int baudRate = 115200)
    {
        _port = new SerialPort(portName, baudRate, Parity.None, 8, StopBits.One)
        {
            Handshake = Handshake.None,
            DtrEnable = false,
            RtsEnable = false,
            ReadTimeout = 100,
            WriteTimeout = 100
        };
    }

    public string PortName => _port.PortName;
    public string TransportName => "USB";
    public bool IsOpen => _port.IsOpen;
    public bool IsConnected => IsOpen;
    public event Action<byte[]>? DataReceived;
    public event Action<Exception>? ConnectionFaulted;

    public void Open() => _port.Open();

    public Task ConnectAsync(CancellationToken cancellationToken = default)
    {
        if (!IsOpen)
            Open();
        _readerCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _readerTask = ReadLoopAsync(_readerCancellation.Token);
        return Task.CompletedTask;
    }

    public byte[] ReadAvailableBytes()
    {
        if (!_port.IsOpen)
            return [];

        var available = _port.BytesToRead;
        if (available <= 0)
            return [];

        var buffer = new byte[Math.Min(available, 4096)];
        var count = _port.Read(buffer, 0, buffer.Length);
        return buffer.AsSpan(0, count).ToArray();
    }

    /// <summary>Compatibility helper; new code should consume ReadAvailableBytes().</summary>
    public int ReadAvailable() => ReadAvailableBytes().Length;

    /// <summary>Requests identification only; it does not change controller configuration.</summary>
    public void SendIdentificationRequest()
    {
        if (!_port.IsOpen)
            throw new InvalidOperationException("COM-порт не открыт.");

        using var document = JsonDocument.Parse("{}");
        var frame = ProtocolFrame.Create("IDENTIFY", "broadcast", Interlocked.Increment(ref _sequence),
            document.RootElement);
        var bytes = ProtocolFrameCodec.Encode(frame);
        _port.Write(bytes, 0, bytes.Length);
    }

    public Task SendAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!_port.IsOpen)
            throw new InvalidOperationException("COM-порт не открыт.");
        var bytes = data.ToArray();
        _port.Write(bytes, 0, bytes.Length);
        return Task.CompletedTask;
    }

    public async Task DisconnectAsync()
    {
        _readerCancellation?.Cancel();
        if (_readerTask is not null)
        {
            try { await _readerTask; }
            catch (OperationCanceledException) { }
        }
        _readerCancellation?.Dispose();
        _readerCancellation = null;
        _readerTask = null;
        if (_port.IsOpen)
            _port.Close();
    }

    public async ValueTask DisposeAsync()
    {
        await DisconnectAsync();
        Dispose();
    }

    public void Dispose()
    {
        _readerCancellation?.Cancel();
        _readerCancellation?.Dispose();
        _readerCancellation = null;
        _readerTask = null;
        try
        {
            if (_port.IsOpen)
                _port.Close();
        }
        finally
        {
            _port.Dispose();
        }
    }

    private async Task ReadLoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested && _port.IsOpen)
            {
                var bytes = ReadAvailableBytes();
                if (bytes.Length > 0)
                    DataReceived?.Invoke(bytes);
                await Task.Delay(20, cancellationToken);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
        catch (Exception exception)
        {
            ConnectionFaulted?.Invoke(exception);
        }
    }
}
