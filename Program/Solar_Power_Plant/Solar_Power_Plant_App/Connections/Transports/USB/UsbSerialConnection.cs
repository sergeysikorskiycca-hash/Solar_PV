using System.IO.Ports;
using SolarPowerPlant.Connections.Core;

namespace SolarPowerPlant.Connections.Transports.USB;

/// <summary>USB service channel. Only protocol-framed messages may be sent.</summary>
public sealed class UsbSerialConnection : IDisposable, IConnectionTransport
{
    private readonly SerialPort _port;
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private CancellationTokenSource? _readerCancellation;
    private Task? _readerTask;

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

    public async Task SendAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default)
    {
        await _sendLock.WaitAsync(cancellationToken);
        try
        {
            if (!_port.IsOpen)
                throw new InvalidOperationException("COM-порт не открыт.");
            var bytes = data.ToArray();
            _port.Write(bytes, 0, bytes.Length);
        }
        finally
        {
            _sendLock.Release();
        }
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
            _sendLock.Dispose();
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
