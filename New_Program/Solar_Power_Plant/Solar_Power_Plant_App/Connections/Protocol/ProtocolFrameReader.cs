namespace SolarPowerPlant.Connections.Protocol;

/// <summary>Incremental line reader for fragmented serial and TCP byte streams.</summary>
public sealed class ProtocolFrameReader
{
    private readonly List<byte> _buffer = [];
    public event EventHandler<ProtocolFrame>? FrameReceived;
    public event EventHandler<string>? FrameRejected;

    public void Append(ReadOnlySpan<byte> bytes)
    {
        foreach (var value in bytes)
        {
            if (value == (byte)'\n')
            {
                ProcessLine();
                continue;
            }

            if (_buffer.Count >= ProtocolFrame.MaximumFrameBytes)
            {
                _buffer.Clear();
                FrameRejected?.Invoke(this, "Кадр отброшен: превышена максимальная длина.");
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
            FrameReceived?.Invoke(this, frame);
        }
        catch (Exception exception) when (exception is System.Text.Json.JsonException
            or InvalidDataException or FormatException or KeyNotFoundException)
        {
            FrameRejected?.Invoke(this, exception.Message);
        }
        finally
        {
            _buffer.Clear();
        }
    }
}
