using System.Text.Json;
using SolarPowerPlant.Connections.Protocol;

namespace SolarPowerPlant.Connections.Core;

/// <summary>
/// Owns one selected transport and applies the same framing, identification and validation
/// regardless of whether bytes arrive from USB Serial or Wi-Fi TCP.
/// </summary>
public sealed class ConnectionManager : IAsyncDisposable
{
    private readonly IConnectionTransport _transport;
    private readonly ProtocolFrameReader _reader = new();
    private long _sequence;
    private bool _started;

    public ConnectionManager(IConnectionTransport transport)
    {
        _transport = transport ?? throw new ArgumentNullException(nameof(transport));
        _transport.DataReceived += OnDataReceived;
        _transport.ConnectionFaulted += OnConnectionFaulted;
        _reader.FrameReceived += OnFrameReceived;
        _reader.FrameRejected += message => Diagnostic?.Invoke(message);
    }

    public string TransportName => _transport.TransportName;
    public bool IsConnected => _transport.IsConnected;
    public bool DeviceIdentified { get; private set; }
    public string? DeviceId { get; private set; }

    public event Action<ProtocolFrame>? FrameReceived;
    public event Action<ProtocolFrame>? FrameSent;
    public event Action<string>? Diagnostic;
    public event Action<Exception>? ConnectionFaulted;

    public async Task ConnectAsync(CancellationToken cancellationToken = default)
    {
        if (_started)
            return;

        await _transport.ConnectAsync(cancellationToken);
        _started = true;
        try
        {
            using var payload = JsonDocument.Parse("{}");
            var request = ProtocolFrame.Create("IDENTIFY", "broadcast",
                Interlocked.Increment(ref _sequence), payload.RootElement);
            await SendFrameAsync(request, cancellationToken);
        }
        catch
        {
            await DisconnectAsync();
            throw;
        }
    }

    public async Task SendFrameAsync(ProtocolFrame frame, CancellationToken cancellationToken = default)
    {
        await _transport.SendAsync(ProtocolFrameCodec.Encode(frame), cancellationToken);
        FrameSent?.Invoke(frame);
    }

    public ProtocolFrame CreateCommandFrame(JsonElement payload)
    {
        if (!_started || !_transport.IsConnected || !DeviceIdentified || string.IsNullOrWhiteSpace(DeviceId))
            throw new InvalidOperationException("Сначала подключитесь и дождитесь идентификации контроллера.");
        return ProtocolFrame.Create("COMMAND", DeviceId,
            Interlocked.Increment(ref _sequence), payload);
    }

    public async Task DisconnectAsync()
    {
        _reader.Reset();
        DeviceIdentified = false;
        DeviceId = null;
        _started = false;
        await _transport.DisconnectAsync();
    }

    public async ValueTask DisposeAsync()
    {
        _transport.DataReceived -= OnDataReceived;
        _transport.ConnectionFaulted -= OnConnectionFaulted;
        await _transport.DisposeAsync();
    }

    private void OnDataReceived(byte[] bytes) => _reader.Append(bytes);

    private void OnConnectionFaulted(Exception exception)
    {
        DeviceIdentified = false;
        DeviceId = null;
        ConnectionFaulted?.Invoke(exception);
    }

    private void OnFrameReceived(ProtocolFrame frame)
    {
        if (frame.Type == "IDENTIFICATION_RESPONSE")
        {
            var validIdentity = frame.Payload.TryGetProperty("protocol_version", out var protocolValue)
                && protocolValue.TryGetInt32(out var protocolVersion)
                && protocolVersion == frame.Version
                && frame.Payload.TryGetProperty("model", out var modelValue)
                && modelValue.ValueKind == JsonValueKind.String
                && !string.IsNullOrWhiteSpace(modelValue.GetString())
                && frame.Payload.TryGetProperty("firmware_version", out var firmwareValue)
                && firmwareValue.ValueKind == JsonValueKind.String
                && !string.IsNullOrWhiteSpace(firmwareValue.GetString())
                && !string.Equals(frame.DeviceId, "broadcast", StringComparison.OrdinalIgnoreCase);

            DeviceIdentified = validIdentity;
            DeviceId = validIdentity ? frame.DeviceId : null;
            if (!validIdentity)
                Diagnostic?.Invoke("Ответ идентификации контроллера не прошёл проверку обязательных полей.");
        }
        FrameReceived?.Invoke(frame);
    }
}
