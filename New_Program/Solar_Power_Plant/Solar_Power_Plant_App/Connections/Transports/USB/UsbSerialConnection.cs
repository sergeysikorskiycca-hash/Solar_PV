using System.IO.Ports;
using System.Text.Json;
using SolarPowerPlant.Connections.Protocol;

namespace SolarPowerPlant.Connections.Transports.USB;

/// <summary>USB service channel. Only protocol-framed messages may be sent.</summary>
public sealed class UsbSerialConnection : IDisposable
{
    private readonly SerialPort _port;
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
    public bool IsOpen => _port.IsOpen;

    public void Open() => _port.Open();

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

    public void Dispose()
    {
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
}
