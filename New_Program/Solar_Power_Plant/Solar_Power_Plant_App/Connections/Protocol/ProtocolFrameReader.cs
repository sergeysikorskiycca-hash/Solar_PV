using System.IO;
using System.Runtime.InteropServices;

namespace SolarPowerPlant.Connections.Protocol;

/// <summary>Incremental line reader for fragmented serial and TCP byte streams.</summary>
public sealed class ProtocolFrameReader
{
    private readonly List<byte> _buffer = [];
    public event Action<ProtocolFrame>? FrameReceived;
    public event Action<string>? FrameRejected;

    public void Append(ReadOnlySpan<byte> bytes)
    {
        foreach (var value in bytes)
        {
            if (value == (byte)'\n')
            {
                ProcessLine();
                continue;
            }

            if (_buffer.Count >= ProtocolFrame.MaximumFrameBytes - 1)
            {
                _buffer.Clear();
                FrameRejected?.Invoke("Кадр отброшен: превышена максимальная длина.");
                continue;
            }
            if (value != (byte)'\r')
                _buffer.Add(value);
        }
    }

    public void Reset() => _buffer.Clear();

    private void ProcessLine()
    {
        if (_buffer.Count == 0)
            return;

        try
        {
            var frame = ProtocolFrameCodec.Decode(CollectionsMarshal.AsSpan(_buffer));
            FrameReceived?.Invoke(frame);
        }
        catch (Exception exception) when (exception is System.Text.Json.JsonException
            or InvalidDataException or FormatException or KeyNotFoundException
            or InvalidOperationException or ArgumentException or OverflowException)
        {
            FrameRejected?.Invoke(exception.Message);
        }
        finally
        {
            _buffer.Clear();
        }
    }
}
