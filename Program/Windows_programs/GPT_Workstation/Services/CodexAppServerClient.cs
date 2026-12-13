using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;

namespace GPTWorkstation.Services;

public sealed class AppServerTextEventArgs(string text) : EventArgs
{
    public string Text { get; } = text;
}

public sealed class AppServerNotificationEventArgs(string method, JsonObject parameters) : EventArgs
{
    public string Method { get; } = method;
    public JsonObject Parameters { get; } = parameters;
}

public sealed class AppServerRequestEventArgs(JsonNode id, string method, JsonObject parameters) : EventArgs
{
    public JsonNode Id { get; } = id;
    public string Method { get; } = method;
    public JsonObject Parameters { get; } = parameters;
}

public sealed class CodexAppServerClient : IAsyncDisposable
{
    private readonly ConcurrentDictionary<string, TaskCompletionSource<JsonNode?>> _pending = new();
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly CancellationTokenSource _lifetime = new();
    private Process? _process;
    private long _nextId;

    public event EventHandler<AppServerNotificationEventArgs>? NotificationReceived;
    public event EventHandler<AppServerRequestEventArgs>? ServerRequestReceived;
    public event EventHandler<AppServerTextEventArgs>? StandardErrorReceived;
    public bool IsRunning => _process is { HasExited: false };

    public async Task StartAsync(string executable, string codexHome, string workingDirectory,
        CancellationToken cancellationToken = default)
    {
        if (IsRunning) return;

        var start = new ProcessStartInfo
        {
            FileName = executable,
            WorkingDirectory = Directory.Exists(workingDirectory) ? workingDirectory : AppContext.BaseDirectory,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        start.ArgumentList.Add("app-server");
        start.ArgumentList.Add("--listen");
        start.ArgumentList.Add("stdio://");
        start.Environment["CODEX_HOME"] = codexHome;

        _process = new Process { StartInfo = start, EnableRaisingEvents = true };
        _process.Exited += (_, _) => FailPending(
            new IOException($"Codex App Server завершился с кодом {_process?.ExitCode}."));

        if (!_process.Start())
            throw new InvalidOperationException("Не удалось запустить Codex App Server.");

        _ = ReadStandardOutputAsync(_lifetime.Token);
        _ = ReadStandardErrorAsync(_lifetime.Token);

        JsonNode? initialized = await RequestAsync("initialize", new JsonObject
        {
            ["clientInfo"] = new JsonObject
            {
                ["name"] = "gpt_workstation",
                ["title"] = "GPT Workstation",
                ["version"] = "0.1.0"
            },
            ["capabilities"] = new JsonObject
            {
                ["experimentalApi"] = true
            }
        }, cancellationToken);

        await SendNotificationAsync("initialized", new JsonObject(), cancellationToken);
        AppPaths.Log("Codex App Server подключён. " + (initialized?["platformOs"]?.ToString() ?? ""));
    }

    public async Task<JsonNode?> RequestAsync(string method, JsonObject? parameters = null,
        CancellationToken cancellationToken = default, TimeSpan? timeout = null)
    {
        if (!IsRunning)
            throw new InvalidOperationException("Codex App Server не запущен.");

        long id = Interlocked.Increment(ref _nextId);
        string key = id.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var completion = new TaskCompletionSource<JsonNode?>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        if (!_pending.TryAdd(key, completion))
            throw new InvalidOperationException("Не удалось зарегистрировать JSON-RPC запрос.");

        var message = new JsonObject
        {
            ["method"] = method,
            ["id"] = id,
            ["params"] = parameters?.DeepClone() ?? new JsonObject()
        };

        try
        {
            await WriteAsync(message, cancellationToken);
            using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutSource.CancelAfter(timeout ?? TimeSpan.FromMinutes(5));
            return await completion.Task.WaitAsync(timeoutSource.Token);
        }
        catch
        {
            _pending.TryRemove(key, out _);
            throw;
        }
    }


    public async Task<Task<JsonNode?>> BeginRequestAsync(string method, JsonObject? parameters = null,
        CancellationToken cancellationToken = default, TimeSpan? timeout = null)
    {
        if (!IsRunning)
            throw new InvalidOperationException("Codex App Server не запущен.");

        long id = Interlocked.Increment(ref _nextId);
        string key = id.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var completion = new TaskCompletionSource<JsonNode?>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        if (!_pending.TryAdd(key, completion))
            throw new InvalidOperationException("Не удалось зарегистрировать JSON-RPC запрос.");

        var message = new JsonObject
        {
            ["method"] = method,
            ["id"] = id,
            ["params"] = parameters?.DeepClone() ?? new JsonObject()
        };

        try
        {
            await WriteAsync(message, cancellationToken);
            Task<JsonNode?> responseTask = completion.Task.WaitAsync(
                timeout ?? TimeSpan.FromHours(12), cancellationToken);
            _ = responseTask.ContinueWith(task =>
            {
                if (task.IsCanceled || task.IsFaulted)
                    _pending.TryRemove(key, out _);
            }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
            return responseTask;
        }
        catch
        {
            _pending.TryRemove(key, out _);
            throw;
        }
    }

    public Task SendNotificationAsync(string method, JsonObject? parameters = null,
        CancellationToken cancellationToken = default)
    {
        return WriteAsync(new JsonObject
        {
            ["method"] = method,
            ["params"] = parameters?.DeepClone() ?? new JsonObject()
        }, cancellationToken);
    }

    public Task RespondToServerRequestAsync(JsonNode requestId, JsonObject result,
        CancellationToken cancellationToken = default)
    {
        return WriteAsync(new JsonObject
        {
            ["id"] = requestId.DeepClone(),
            ["result"] = result
        }, cancellationToken);
    }

    public Task RejectServerRequestAsync(JsonNode requestId, int code, string message,
        CancellationToken cancellationToken = default)
    {
        return WriteAsync(new JsonObject
        {
            ["id"] = requestId.DeepClone(),
            ["error"] = new JsonObject { ["code"] = code, ["message"] = message }
        }, cancellationToken);
    }

    private async Task WriteAsync(JsonObject message, CancellationToken cancellationToken)
    {
        if (_process is null || _process.HasExited)
            throw new IOException("Codex App Server не работает.");

        string json = message.ToJsonString();
        await _writeLock.WaitAsync(cancellationToken);
        try
        {
            await _process.StandardInput.WriteLineAsync(json.AsMemory(), cancellationToken);
            await _process.StandardInput.FlushAsync(cancellationToken);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    private async Task ReadStandardOutputAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (_process is not null &&
                   await _process.StandardOutput.ReadLineAsync(cancellationToken) is { } line)
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                JsonObject? message;
                try
                {
                    message = JsonNode.Parse(line) as JsonObject;
                }
                catch (Exception ex)
                {
                    AppPaths.Log("Не удалось разобрать сообщение Codex App Server: " + line, ex);
                    continue;
                }

                if (message is null) continue;
                if (message["id"] is JsonNode responseId &&
                    _pending.TryRemove(responseId.ToJsonString(), out var pending))
                {
                    if (message["error"] is JsonNode error)
                    {
                        string errorText = error["message"]?.ToString() ?? error.ToJsonString();
                        pending.TrySetException(new InvalidOperationException(errorText));
                    }
                    else
                    {
                        pending.TrySetResult(message["result"]?.DeepClone());
                    }
                    continue;
                }

                string? method = message["method"]?.ToString();
                if (string.IsNullOrWhiteSpace(method)) continue;

                JsonObject parameters = message["params"] as JsonObject ?? new JsonObject();
                if (message["id"] is JsonNode requestId && method.Contains("/request", StringComparison.Ordinal))
                {
                    ServerRequestReceived?.Invoke(this,
                        new AppServerRequestEventArgs(requestId.DeepClone(), method, (JsonObject)parameters.DeepClone()));
                }
                else
                {
                    NotificationReceived?.Invoke(this,
                        new AppServerNotificationEventArgs(method, (JsonObject)parameters.DeepClone()));
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            AppPaths.Log("Ошибка чтения stdout Codex App Server", ex);
            FailPending(ex);
        }
    }

    private async Task ReadStandardErrorAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (_process is not null &&
                   await _process.StandardError.ReadLineAsync(cancellationToken) is { } line)
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                AppPaths.Log("Codex: " + line);
                StandardErrorReceived?.Invoke(this, new AppServerTextEventArgs(line));
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            AppPaths.Log("Ошибка чтения stderr Codex App Server", ex);
        }
    }

    private void FailPending(Exception exception)
    {
        foreach (var pair in _pending.ToArray())
        {
            if (_pending.TryRemove(pair.Key, out var completion))
                completion.TrySetException(exception);
        }
    }

    public async ValueTask DisposeAsync()
    {
        _lifetime.Cancel();
        FailPending(new ObjectDisposedException(nameof(CodexAppServerClient)));

        if (_process is not null)
        {
            try
            {
                if (!_process.HasExited)
                {
                    _process.StandardInput.Close();
                    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(4));
                    await _process.WaitForExitAsync(timeout.Token);
                }
            }
            catch
            {
                try
                {
                    if (_process is { HasExited: false })
                        _process.Kill(entireProcessTree: true);
                }
                catch { }
            }

            _process.Dispose();
            _process = null;
        }

        _writeLock.Dispose();
        _lifetime.Dispose();
    }
}
