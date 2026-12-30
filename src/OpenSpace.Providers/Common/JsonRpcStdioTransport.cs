using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace OpenSpace.Providers.Common;

/// <summary>
/// Bidirectional newline-delimited JSON-RPC 2.0 transport over stdio for official agent CLIs
/// (ACP for agy and app-server for Codex). Supports server-to-client approval callbacks.
/// </summary>
public sealed class JsonRpcStdioTransport : IAsyncDisposable
{
    private readonly Process _process;
    private readonly StreamWriter _stdin;
    private readonly ConcurrentDictionary<long, TaskCompletionSource<JsonObject>> _pending = new();
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly CancellationTokenSource _cts = new();
    private readonly CancellationToken _lifetime;
    private long _nextId;
    private int _disconnecting;
    private int _disposing;
    private Task? _stdoutLoop;
    private Task? _stderrLoop;

    public bool HasExited => Volatile.Read(ref _disconnecting) != 0 || Volatile.Read(ref _disposing) != 0 || _process.HasExited;
    public Func<string, JsonObject?, CancellationToken, Task>? NotificationHandler { get; set; }
    public Func<JsonNode, string, JsonObject?, CancellationToken, Task<JsonNode>>? ServerRequestHandler { get; set; }
    public Action<string>? StderrLineHandler { get; set; }
    public Action? Disconnected { get; set; }

    public JsonRpcStdioTransport(ProcessStartInfo startInfo)
    {
        _lifetime = _cts.Token;
        startInfo.UseShellExecute = false;
        startInfo.RedirectStandardInput = true;
        startInfo.RedirectStandardOutput = true;
        startInfo.RedirectStandardError = true;
        startInfo.StandardInputEncoding = new UTF8Encoding(false);
        startInfo.StandardOutputEncoding = Encoding.UTF8;
        startInfo.StandardErrorEncoding = Encoding.UTF8;
        startInfo.CreateNoWindow = true;

        _process = Process.Start(startInfo)
            ?? throw new InvalidOperationException($"Failed to start process '{startInfo.FileName}'.");
        _stdin = _process.StandardInput;
        _stdin.AutoFlush = true;
    }

    public void StartReading()
    {
        _stdoutLoop ??= Task.Run(() => ReadStdoutAsync(_lifetime));
        _stderrLoop ??= Task.Run(() => ReadStderrAsync(_lifetime));
    }

    public async Task<JsonObject> SendRequestAsync(string method, JsonObject? @params, TimeSpan? timeout = null, CancellationToken ct = default)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, _lifetime);
        if (timeout.HasValue)
            linked.CancelAfter(timeout.Value);

        var id = Interlocked.Increment(ref _nextId);
        var msg = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = id,
            ["method"] = method
        };
        if (@params is not null)
            msg["params"] = @params.DeepClone();

        var tcs = new TaskCompletionSource<JsonObject>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = tcs;
        try
        {
            await WriteRawLineAsync(msg.ToJsonString(), linked.Token).ConfigureAwait(false);
            return await tcs.Task.WaitAsync(linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested && !_lifetime.IsCancellationRequested)
        {
            throw new TimeoutException($"The provider did not respond to '{method}' in time.");
        }
        finally
        {
            _pending.TryRemove(id, out _);
        }
    }

    public async Task SendNotificationAsync(string method, JsonObject? @params = null, CancellationToken ct = default)
    {
        var msg = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["method"] = method
        };
        if (@params is not null)
            msg["params"] = @params.DeepClone();

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, _lifetime);
        linked.CancelAfter(TimeSpan.FromSeconds(5));
        await WriteRawLineAsync(msg.ToJsonString(), linked.Token).ConfigureAwait(false);
    }

    public async Task SendResponseAsync(JsonNode id, JsonNode result, CancellationToken ct = default)
    {
        var msg = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = id.DeepClone(),
            ["result"] = result
        };
        await WriteRawLineAsync(msg.ToJsonString(), ct).ConfigureAwait(false);
    }

    public async Task SendErrorResponseAsync(JsonNode id, int code, string message, CancellationToken ct = default)
    {
        var msg = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = id.DeepClone(),
            ["error"] = new JsonObject
            {
                ["code"] = code,
                ["message"] = message
            }
        };
        await WriteRawLineAsync(msg.ToJsonString(), ct).ConfigureAwait(false);
    }

    private async Task WriteRawLineAsync(string line, CancellationToken ct)
    {
        await _writeLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (HasExited)
                throw new IOException("The provider connection is closed.");
            await _stdin.WriteLineAsync(line.AsMemory(), ct).ConfigureAwait(false);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    private async Task ReadStdoutAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var line = await _process.StandardOutput.ReadLineAsync(ct).ConfigureAwait(false);
                if (line is null)
                    break;
                if (string.IsNullOrWhiteSpace(line))
                    continue;

                JsonObject? obj;
                try
                {
                    obj = JsonNode.Parse(line.TrimStart('\uFEFF')) as JsonObject;
                }
                catch (JsonException)
                {
                    continue;
                }

                if (obj is null)
                    continue;

                string? method = null;
                var hasMethod = obj["method"] is JsonValue methodNode && methodNode.TryGetValue<string>(out method);
                var hasId = obj.TryGetPropertyValue("id", out var idNode) && idNode is not null;

                if (hasMethod && hasId)
                {
                    // Server-to-client request (e.g. approval prompt)
                    var @params = obj["params"] as JsonObject;
                    var capturedId = idNode!.DeepClone();
                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            if (ServerRequestHandler is null)
                            {
                                await SendErrorResponseAsync(capturedId, -32601, "No client request handler configured.", ct).ConfigureAwait(false);
                                return;
                            }
                            var result = await ServerRequestHandler(capturedId, method!, @params, ct).ConfigureAwait(false);
                            await SendResponseAsync(capturedId, result, ct).ConfigureAwait(false);
                        }
                        catch
                        {
                            try { await SendErrorResponseAsync(capturedId, -32603, "Client could not handle the request.", ct).ConfigureAwait(false); } catch { }
                        }
                    }, ct);
                }
                else if (hasMethod)
                {
                    var @params = obj["params"] as JsonObject;
                    if (NotificationHandler is not null)
                    {
                        try { await NotificationHandler(method!, @params, ct).ConfigureAwait(false); }
                        catch (Exception ex) { StderrLineHandler?.Invoke($"[notification error] {ex.Message}"); }
                    }
                }
                else if (!obj.ContainsKey("method") && hasId && long.TryParse(idNode!.ToJsonString().Trim('"'), out var respId))
                {
                    if (_pending.TryRemove(respId, out var tcs))
                    {
                        if (obj.TryGetPropertyValue("error", out var errNode) && errNode is not null)
                            tcs.TrySetException(new InvalidOperationException($"JSON-RPC error: {errNode.ToJsonString()}"));
                        else
                            tcs.TrySetResult(obj["result"] as JsonObject ?? new JsonObject());
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            StderrLineHandler?.Invoke($"[stdout loop error] {ex.Message}");
        }
        finally
        {
            Interlocked.Exchange(ref _disconnecting, 1);
            foreach (var request in _pending)
            {
                if (_pending.TryRemove(request.Key, out var pending))
                    pending.TrySetException(new IOException("The provider closed its output before responding."));
            }
            if (!ct.IsCancellationRequested)
                Disconnected?.Invoke();
        }
    }

    private async Task ReadStderrAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var line = await _process.StandardError.ReadLineAsync(ct).ConfigureAwait(false);
                if (line is null)
                    break;
                if (!string.IsNullOrWhiteSpace(line))
                    StderrLineHandler?.Invoke(line);
            }
        }
        catch
        {
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposing, 1) != 0)
            return;

        await _cts.CancelAsync().ConfigureAwait(false);
        try
        {
            if (!_process.HasExited)
            {
                _process.Kill(entireProcessTree: true);
                await _process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
            }
        }
        catch
        {
        }
        try
        {
            await Task.WhenAll(_stdoutLoop ?? Task.CompletedTask, _stderrLoop ?? Task.CompletedTask).ConfigureAwait(false);
        }
        finally
        {
            _process.Dispose();
            _cts.Dispose();
        }
    }
}
