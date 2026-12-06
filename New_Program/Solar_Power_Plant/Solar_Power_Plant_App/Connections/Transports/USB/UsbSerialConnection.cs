using System.IO.Ports;

namespace SolarPowerPlant.Connections.Transports.USB;

/// <summary>
/// Owns an explicitly opened USB serial connection. It does not send commands.
/// </summary>
public sealed class UsbSerialConnection : IDisposable
{
    private readonly SerialPort _port;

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

    /// <summary>Reads currently buffered bytes without waiting for future data.</summary>
    public int ReadAvailable()
    {
        if (!_port.IsOpen)
            return 0;

        var available = _port.BytesToRead;
        if (available <= 0)
            return 0;

        var buffer = new byte[Math.Min(available, 4096)];
        return _port.Read(buffer, 0, buffer.Length);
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
