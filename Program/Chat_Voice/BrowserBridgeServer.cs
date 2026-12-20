using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

namespace ChatVoice;

internal sealed class BrowserBridgeServer : IAsyncDisposable
{
    private readonly HttpListener _listener = new();
    private readonly List<WebSocket> _clients = [];
    private readonly SemaphoreSlim _clientsLock = new(1, 1);
    private CancellationTokenSource? _stop;

    public event Action<string>? AssistantMessageReceived;
    public event Action<bool>? ConnectionChanged;

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        if (_listener.IsListening) return;
        _stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _listener.Prefixes.Add("http://127.0.0.1:17891/");
        _listener.Start();
        _ = AcceptLoopAsync(_stop.Token);
        await Task.CompletedTask;
    }

    private async Task AcceptLoopAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            HttpListenerContext context;
            try { context = await _listener.GetContextAsync().WaitAsync(token); }
            catch (OperationCanceledException) { break; }
            catch (HttpListenerException) { break; }
            catch (ObjectDisposedException) { break; }

            if (!context.Request.IsWebSocketRequest)
            {
                context.Response.StatusCode = 400;
                context.Response.Close();
                continue;
            }

            try
            {
                var accepted = await context.AcceptWebSocketAsync(null);
                _ = HandleClientAsync(accepted.WebSocket, token);
            }
            catch
            {
                try { context.Response.Abort(); } catch { }
            }
        }
    }

    private async Task HandleClientAsync(WebSocket socket, CancellationToken token)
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
                if (root.TryGetProperty("type", out var type) &&
                    type.GetString() == "assistant_message" &&
                    root.TryGetProperty("text", out var text))
                {
                    var value = text.GetString();
                    if (!string.IsNullOrWhiteSpace(value))
                        AssistantMessageReceived?.Invoke(value);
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
        }
    }

    public async Task InsertTextAsync(string text, CancellationToken cancellationToken = default)
    {
        var payload = JsonSerializer.SerializeToUtf8Bytes(new { type = "fill_composer", text });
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
        _listener.Close();
        _stop?.Dispose();
        _clientsLock.Dispose();
    }
}