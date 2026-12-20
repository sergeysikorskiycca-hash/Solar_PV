using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ChatVoice;

internal sealed class BrowserBridgeServer : IAsyncDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 17891);
    private readonly List<WebSocket> _clients = [];
    private readonly SemaphoreSlim _clientsLock = new(1, 1);
    private CancellationTokenSource? _stop;

    public event Action<string>? AssistantMessageReceived;
    public event Action<string>? BridgeErrorReceived;
    public event Action<bool>? ConnectionChanged;

    public Task StartAsync(CancellationToken cancellationToken = default)
    {
        if (_stop is not null) return Task.CompletedTask;
        _stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _listener.Start();
        _ = AcceptLoopAsync(_stop.Token);
        return Task.CompletedTask;
    }

    private async Task AcceptLoopAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await _listener.AcceptTcpClientAsync(token); }
            catch (OperationCanceledException) { break; }
            catch (SocketException) { break; }

            _ = HandleHandshakeAsync(client, token);
        }
    }

    private async Task HandleHandshakeAsync(TcpClient client, CancellationToken token)
    {
        NetworkStream? stream = null;
        try
        {
            stream = client.GetStream();
            var header = new List<byte>(1024);
            var one = new byte[1];
            while (header.Count < 16 * 1024)
            {
                var read = await stream.ReadAsync(one, token);
                if (read == 0) throw new IOException("Firefox закрыла соединение до WebSocket handshake.");
                header.Add(one[0]);
                var n = header.Count;
                if (n >= 4 && header[n - 4] == 13 && header[n - 3] == 10 &&
                    header[n - 2] == 13 && header[n - 1] == 10) break;
            }

            var request = Encoding.ASCII.GetString(header.ToArray());
            var keyLine = request.Split("\r\n", StringSplitOptions.RemoveEmptyEntries)
                .FirstOrDefault(line => line.StartsWith("Sec-WebSocket-Key:", StringComparison.OrdinalIgnoreCase));
            if (keyLine is null) throw new InvalidDataException("В запросе Firefox отсутствует WebSocket key.");
            var key = keyLine[(keyLine.IndexOf(':') + 1)..].Trim();
            var accept = Convert.ToBase64String(SHA1.HashData(Encoding.ASCII.GetBytes(
                key + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11")));
            var response = "HTTP/1.1 101 Switching Protocols\r\n" +
                           "Upgrade: websocket\r\nConnection: Upgrade\r\n" +
                           "Sec-WebSocket-Accept: " + accept + "\r\n\r\n";
            await stream.WriteAsync(Encoding.ASCII.GetBytes(response), token);

            var socket = WebSocket.CreateFromStream(stream, true, null, TimeSpan.FromSeconds(30));
            stream = null;
            _ = HandleClientAsync(socket, client, token);
        }
        catch
        {
            stream?.Dispose();
            client.Dispose();
        }
    }

    private async Task HandleClientAsync(WebSocket socket, TcpClient client, CancellationToken token)
    {
        await _clientsLock.WaitAsync(token);
        try { _clients.Add(socket); }
        finally { _clientsLock.Release(); }
        ConnectionChanged?.Invoke(true);

        var buffer = new byte[16 * 1024];
        try
        {
            while (socket.State == WebSocketState.Open && !token.IsCancellationRequested)
            {
                using var message = new MemoryStream();
                WebSocketReceiveResult result;
                do
                {
                    result = await socket.ReceiveAsync(buffer, token);
                    if (result.MessageType == WebSocketMessageType.Close) return;
                    message.Write(buffer, 0, result.Count);
                } while (!result.EndOfMessage);

                using var document = JsonDocument.Parse(message.ToArray());
                var root = document.RootElement;
                if (!root.TryGetProperty("type", out var type)) continue;

                if (type.GetString() == "assistant_message" &&
                    root.TryGetProperty("text", out var assistantText))
                {
                    var value = assistantText.GetString();
                    if (!string.IsNullOrWhiteSpace(value))
                        AssistantMessageReceived?.Invoke(value);
                }
                else if (type.GetString() == "bridge_error" &&
                         root.TryGetProperty("message", out var errorText))
                {
                    var value = errorText.GetString();
                    if (!string.IsNullOrWhiteSpace(value))
                        BridgeErrorReceived?.Invoke(value);
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (WebSocketException) { }
        catch (JsonException) { }
        finally
        {
            await _clientsLock.WaitAsync();
            try { _clients.Remove(socket); }
            finally { _clientsLock.Release(); }
            ConnectionChanged?.Invoke(_clients.Count > 0);
            try { socket.Dispose(); } catch { }
            client.Dispose();
        }
    }

    public async Task InsertTextAsync(string text, string target, CancellationToken cancellationToken = default)
    {
        var payload = JsonSerializer.SerializeToUtf8Bytes(new { type = "fill_composer", text, target });
        await _clientsLock.WaitAsync(cancellationToken);
        try
        {
            foreach (var socket in _clients.ToArray())
            {
                if (socket.State != WebSocketState.Open) continue;
                await socket.SendAsync(payload, WebSocketMessageType.Text, true, cancellationToken);
            }
        }
        finally { _clientsLock.Release(); }
    }

    public async ValueTask DisposeAsync()
    {
        _stop?.Cancel();
        try { _listener.Stop(); } catch { }
        await _clientsLock.WaitAsync();
        try
        {
            foreach (var socket in _clients.ToArray())
            {
                try { await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "Application closing", CancellationToken.None); }
                catch { }
                socket.Dispose();
            }
            _clients.Clear();
        }
        finally { _clientsLock.Release(); }
        _stop?.Dispose();
        _clientsLock.Dispose();
    }
}