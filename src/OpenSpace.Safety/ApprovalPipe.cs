using System.IO.Pipes;
using System.Text;
using System.Text.Json;

namespace OpenSpace.Safety;

public sealed record ApprovalRequestMessage(
    string RequestId,
    string Action,
    string TargetDescription,
    string RiskLevel,
    string ReasonIt,
    string ReasonEn,
    string? DetailPreview = null,
    bool SuspiciousScreenText = false);

public sealed record ApprovalResponseMessage(
    string RequestId,
    bool Approved,
    bool EmergencyStop = false,
    string? Note = null);

public interface IApprovalRequester
{
    Task<ApprovalResponseMessage> RequestApprovalAsync(
        ApprovalRequestMessage request,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Fail-closed Named Pipe approval client used by OpenSpace.Mcp to ask OpenSpace.App
/// for explicit user confirmation. Any connection failure or timeout denies the action.
/// </summary>
public sealed class ApprovalPipeClient : IApprovalRequester
{
    private readonly string _pipeName;
    private readonly TimeSpan _connectTimeout;
    private readonly TimeSpan _responseTimeout;
    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public ApprovalPipeClient(string pipeName, TimeSpan? connectTimeout = null, TimeSpan? responseTimeout = null)
    {
        _pipeName = pipeName;
        _connectTimeout = connectTimeout ?? TimeSpan.FromSeconds(5);
        _responseTimeout = responseTimeout ?? TimeSpan.FromMinutes(2);
    }

    public async Task<ApprovalResponseMessage> RequestApprovalAsync(
        ApprovalRequestMessage request,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await using var pipe = new NamedPipeClientStream(
                ".",
                _pipeName,
                PipeDirection.InOut,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

            using var connectCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            connectCts.CancelAfter(_connectTimeout);
            await pipe.ConnectAsync(connectCts.Token).ConfigureAwait(false);

            using var responseCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            responseCts.CancelAfter(_responseTimeout);
            using var writer = new StreamWriter(pipe, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };
            using var reader = new StreamReader(pipe, Encoding.UTF8, leaveOpen: true);

            var payload = JsonSerializer.Serialize(request, JsonOpts);
            await writer.WriteLineAsync(payload.AsMemory(), responseCts.Token).ConfigureAwait(false);

            var responseLine = await reader.ReadLineAsync(responseCts.Token).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(responseLine))
                return new ApprovalResponseMessage(request.RequestId, Approved: false, Note: "empty_response");

            var parsed = JsonSerializer.Deserialize<ApprovalResponseMessage>(responseLine, JsonOpts);
            if (parsed is null || !string.Equals(parsed.RequestId, request.RequestId, StringComparison.Ordinal))
                return new ApprovalResponseMessage(request.RequestId, Approved: false, Note: "invalid_response");

            return parsed;
        }
        catch (OperationCanceledException)
        {
            return new ApprovalResponseMessage(request.RequestId, Approved: false,
                EmergencyStop: cancellationToken.IsCancellationRequested,
                Note: cancellationToken.IsCancellationRequested ? "cancelled" : "approval_timeout");
        }
        catch (Exception ex)
        {
            // Fail-closed: if the UI approval host is unavailable, deny execution.
            return new ApprovalResponseMessage(request.RequestId, Approved: false, Note: $"pipe_error:{ex.GetType().Name}");
        }
    }
}

/// <summary>
/// Named Pipe approval server hosted inside OpenSpace.App so MCP confirmations
/// display natively in the UI and respect CurrentUserOnly isolation.
/// </summary>
public sealed class ApprovalPipeServer : IAsyncDisposable
{
    private readonly string _pipeName;
    private readonly Func<ApprovalRequestMessage, CancellationToken, Task<ApprovalResponseMessage>> _handler;
    private readonly CancellationTokenSource _cts = new();
    private Task? _loopTask;
    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public string PipeName => _pipeName;

    public ApprovalPipeServer(
        string pipeName,
        Func<ApprovalRequestMessage, CancellationToken, Task<ApprovalResponseMessage>> handler)
    {
        _pipeName = pipeName;
        _handler = handler;
    }

    public void Start()
    {
        if (_loopTask is not null)
            return;
        _loopTask = Task.Run(() => RunLoopAsync(_cts.Token));
    }

    private async Task RunLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            NamedPipeServerStream? server = null;
            try
            {
                server = new NamedPipeServerStream(
                    _pipeName,
                    PipeDirection.InOut,
                    NamedPipeServerStream.MaxAllowedServerInstances,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

                await server.WaitForConnectionAsync(ct).ConfigureAwait(false);
                _ = HandleConnectionAsync(server, ct);
                server = null; // Ownership transferred to handler task
            }
            catch (OperationCanceledException)
            {
                server?.Dispose();
                break;
            }
            catch
            {
                server?.Dispose();
                await Task.Delay(100, ct).ConfigureAwait(false);
            }
        }
    }

    private async Task HandleConnectionAsync(NamedPipeServerStream server, CancellationToken ct)
    {
        await using (server)
        {
            try
            {
                using var reader = new StreamReader(server, Encoding.UTF8, leaveOpen: true);
                using var writer = new StreamWriter(server, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };

                var line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
                if (string.IsNullOrWhiteSpace(line))
                    return;

                var request = JsonSerializer.Deserialize<ApprovalRequestMessage>(line, JsonOpts);
                if (request is null)
                    return;

                var response = await _handler(request, ct).ConfigureAwait(false);
                var json = JsonSerializer.Serialize(response, JsonOpts);
                await writer.WriteLineAsync(json.AsMemory(), ct).ConfigureAwait(false);
            }
            catch
            {
                // Fail-closed on client side if connection drops.
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _cts.CancelAsync().ConfigureAwait(false);
        if (_loopTask is not null)
        {
            try { await _loopTask.ConfigureAwait(false); } catch { }
        }
        _cts.Dispose();
    }
}
