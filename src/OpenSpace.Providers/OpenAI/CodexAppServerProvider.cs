using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json.Nodes;
using OpenSpace.Providers.Common;
using OpenSpace.Providers.Discovery;
using OpenSpace.Providers.Models;

namespace OpenSpace.Providers.OpenAI;

/// <summary>
/// ChatGPT provider speaking the official `codex app-server --stdio` JSON-RPC protocol
/// verified against codex-cli 0.180.0 generated JSON schemas.
/// Approval and sandbox policies are scoped to this thread and its turns.
/// </summary>
public sealed class CodexAppServerProvider : IAgentProvider
{
    private JsonRpcStdioTransport? _transport;
    private string? _executablePath;
    private string? _threadId;
    private string? _activeTurnId;
    private string? _lastCompletedTurnId;
    private string? _selectedModel;
    private ProviderAccess _access;
    private long _reportedTokens;
    private readonly object _turnLock = new();
    private readonly ConcurrentDictionary<string, TaskCompletionSource<AgentApprovalResponse>> _pendingApprovals = new();

    public ProviderKind Kind => ProviderKind.CodexAppServer;
    public string DisplayName => "ChatGPT (Codex app-server)";
    public bool IsSessionActive => _threadId is not null && _transport is { HasExited: false };
    public event EventHandler<ProviderEvent>? EventReceived;

    public async Task<ProviderDetectionResult> DetectAsync(CancellationToken ct = default)
    {
        _executablePath = OfficialCliLocator.FindExecutable(Kind);
        if (_executablePath is null)
        {
            return new ProviderDetectionResult(
                Kind, false, null, null, ProviderStatus.NotInstalled,
                "codex non trovato. Installa Codex CLI ufficiale per collegare ChatGPT.");
        }

        var (versionExit, verOut, _) = await OfficialCliLocator.RunShortCommandAsync(
            _executablePath, "--version", TimeSpan.FromSeconds(8), ct).ConfigureAwait(false);
        if (versionExit != 0)
            return new ProviderDetectionResult(Kind, true, _executablePath, null, ProviderStatus.Error, "Impossibile leggere la versione di Codex.");
        var (loginExit, loginOut, loginErr) = await OfficialCliLocator.RunShortCommandAsync(
            _executablePath, "login status", TimeSpan.FromSeconds(8), ct).ConfigureAwait(false);

        var statusText = $"{loginOut}\n{loginErr}".Trim();
        var signedIn = loginExit == 0 && statusText.Contains("Logged in", StringComparison.OrdinalIgnoreCase);

        return new ProviderDetectionResult(
            Kind, true, _executablePath, verOut.Trim(),
            signedIn ? ProviderStatus.Ready : ProviderStatus.NeedsSignIn,
            signedIn ? $"Pronto ({statusText})" : "Codex trovato. Accedi con ChatGPT per iniziare.");
    }

    public string GetInstallInstructions(string language) =>
        string.Equals(language, "en", StringComparison.OrdinalIgnoreCase)
            ? "Install the official OpenAI Codex CLI (`codex.exe`) so it is available in PATH or %LOCALAPPDATA%\\Programs\\OpenAI\\Codex\\bin\\codex.exe."
            : "Installa la CLI ufficiale OpenAI Codex (`codex.exe`) in modo che sia in PATH o in %LOCALAPPDATA%\\Programs\\OpenAI\\Codex\\bin\\codex.exe.";

    public async Task StartLoginAsync(CancellationToken ct = default)
    {
        _executablePath ??= OfficialCliLocator.FindExecutable(Kind)
            ?? throw new FileNotFoundException("Eseguibile ufficiale 'codex' non trovato.");

        // Start temporary app-server to invoke official account/login/start (type=chatgpt).
        if (_transport is null || _transport.HasExited)
        {
            var oldTransport = _transport;
            _transport = null;
            if (oldTransport is not null)
                await oldTransport.DisposeAsync().ConfigureAwait(false);
            var loginTransport = new JsonRpcStdioTransport(CreateStartInfo(_executablePath))
            {
                NotificationHandler = HandleNotificationAsync,
                ServerRequestHandler = HandleServerRequestAsync
            };
            try
            {
                loginTransport.StartReading();
                await InitializeAsync(loginTransport, ct).ConfigureAwait(false);
                _transport = loginTransport;
            }
            catch
            {
                await loginTransport.DisposeAsync().ConfigureAwait(false);
                throw;
            }
        }

        var resp = await _transport.SendRequestAsync("account/login/start", new JsonObject
        {
            ["type"] = "chatgpt"
        }, TimeSpan.FromSeconds(20), ct).ConfigureAwait(false);

        var authUrl = resp["authUrl"]?.GetValue<string>();
        if (!Uri.TryCreate(authUrl, UriKind.Absolute, out var loginUri) || loginUri.Scheme != Uri.UriSchemeHttps)
            throw new InvalidOperationException("Codex non ha restituito un URL HTTPS per il login.");
        Emit(new LoginUrlEvent(loginUri.AbsoluteUri, "Completa l'accesso ChatGPT nel browser."));
        try { Process.Start(new ProcessStartInfo(loginUri.AbsoluteUri) { UseShellExecute = true }); } catch { }
        Emit(new StatusEvent(ProviderStatus.WaitingForCode, "Accesso ChatGPT in corso nel browser..."));
    }

    public Task SubmitLoginCodeAsync(string code, CancellationToken ct = default) =>
        Task.CompletedTask; // ChatGPT Codex app-server handles OAuth callback automatically in browser.

    public async Task<IReadOnlyList<AgentModelInfo>> ListModelsAsync(CancellationToken ct = default)
    {
        var transport = _transport;
        if (transport is { HasExited: false })
            return await QueryModelsAsync(transport, ct).ConfigureAwait(false);

        _executablePath ??= OfficialCliLocator.FindExecutable(Kind);
        if (_executablePath is null)
            return DefaultModels();

        try
        {
            await using var modelTransport = new JsonRpcStdioTransport(CreateStartInfo(_executablePath));
            modelTransport.StartReading();
            await InitializeAsync(modelTransport, ct).ConfigureAwait(false);
            return await QueryModelsAsync(modelTransport, ct).ConfigureAwait(false);
        }
        catch when (!ct.IsCancellationRequested)
        {
            return DefaultModels();
        }
    }

    private static async Task<IReadOnlyList<AgentModelInfo>> QueryModelsAsync(JsonRpcStdioTransport transport, CancellationToken ct)
    {
        try
        {
            var resp = await transport.SendRequestAsync("model/list", new JsonObject(), TimeSpan.FromSeconds(15), ct).ConfigureAwait(false);
            var list = new List<AgentModelInfo>();
            if (resp["data"] is JsonArray arr)
            {
                foreach (var item in arr.OfType<JsonObject>())
                {
                    var id = item["id"]?.GetValue<string>() ?? item["model"]?.GetValue<string>();
                    if (string.IsNullOrWhiteSpace(id))
                        continue;
                    var display = item["displayName"]?.GetValue<string>() ?? id;
                    var isDef = item["isDefault"]?.GetValue<bool>() == true;
                    list.Add(new AgentModelInfo(id, display, isDef, item["description"]?.GetValue<string>()));
                }
            }
            if (list.Count > 0)
                return list;
        }
        catch when (!ct.IsCancellationRequested)
        {
        }

        return DefaultModels();
    }

    private static IReadOnlyList<AgentModelInfo> DefaultModels() =>
        [new AgentModelInfo("default", "Modello predefinito account ChatGPT", IsDefault: true)];

    private static ProcessStartInfo CreateStartInfo(string executable)
    {
        var psi = new ProcessStartInfo { FileName = executable };
        psi.ArgumentList.Add("app-server");
        psi.ArgumentList.Add("--stdio");
        return psi;
    }

    public async Task StartSessionAsync(ProviderSessionOptions options, CancellationToken ct = default)
    {
        await StopSessionAsync(ct).ConfigureAwait(false);

        _executablePath ??= OfficialCliLocator.FindExecutable(Kind)
            ?? throw new FileNotFoundException("Eseguibile ufficiale 'codex' non trovato.");
        _selectedModel = options.ModelId == "default" ? null : options.ModelId;
        _access = new ProviderAccess(options.AccessMode);

        var cwd = Directory.Exists(options.WorkingDirectory)
            ? options.WorkingDirectory
            : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        var psi = CreateStartInfo(_executablePath);
        psi.WorkingDirectory = cwd;

        if (options.McpServer is not null)
        {
            var escapedCmd = EscapeTomlString(options.McpServer.Command);
            var argsToml = string.Join(", ", options.McpServer.Arguments.Select(a => $"\"{EscapeTomlString(a)}\""));
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add($"mcp_servers.open_space.command=\"{escapedCmd}\"");
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add($"mcp_servers.open_space.args=[{argsToml}]");
        }

        var transport = new JsonRpcStdioTransport(psi)
        {
            NotificationHandler = HandleNotificationAsync,
            ServerRequestHandler = HandleServerRequestAsync,
            StderrLineHandler = line => Emit(new ProviderErrorEvent($"[codex] {line}")),
            Disconnected = () =>
            {
                Emit(new ProviderErrorEvent("La connessione a Codex è terminata."));
                Emit(new TurnCompletedEvent("disconnected"));
            }
        };
        _transport = transport;
        transport.StartReading();

        var startParams = new JsonObject
        {
            ["cwd"] = cwd,
            ["approvalPolicy"] = _access.CodexApproval,
            ["sandbox"] = _access.CodexSandbox
        };
        if (!string.IsNullOrWhiteSpace(_selectedModel))
            startParams["model"] = _selectedModel;

        try
        {
            await InitializeAsync(transport, ct).ConfigureAwait(false);
            var threadResp = await transport.SendRequestAsync("thread/start", startParams, TimeSpan.FromSeconds(25), ct).ConfigureAwait(false);
            _threadId = threadResp["thread"]?["id"]?.GetValue<string>()
                ?? throw new InvalidOperationException("Codex app-server non ha restituito thread.id.");
            Emit(new StatusEvent(ProviderStatus.Ready, $"Sessione ChatGPT (codex app-server) pronta — modello: {threadResp["model"]?.GetValue<string>() ?? "default"}."));
        }
        catch
        {
            _transport = null;
            await transport.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    public async Task SendPromptAsync(string prompt, CancellationToken ct = default)
    {
        if (_transport is null || _threadId is null)
            throw new InvalidOperationException("Sessione Codex non avviata.");

        var turnParams = new JsonObject
        {
            ["threadId"] = _threadId,
            ["approvalPolicy"] = _access.CodexApproval,
            ["input"] = new JsonArray
            {
                new JsonObject
                {
                    ["type"] = "text",
                    ["text"] = prompt
                }
            }
        };
        if (!string.IsNullOrWhiteSpace(_selectedModel))
            turnParams["model"] = _selectedModel;

        var resp = await _transport.SendRequestAsync("turn/start", turnParams, TimeSpan.FromSeconds(30), ct).ConfigureAwait(false);
        var id = resp["turn"]?["id"]?.GetValue<string>()
            ?? throw new InvalidOperationException("Codex app-server non ha restituito turn.id.");
        var status = resp["turn"]?["status"]?.GetValue<string>();
        if (status is "completed" or "interrupted" or "failed")
            CompleteTurn(id, status);
        else
            SetActiveTurn(id);
    }

    public async Task SteerAsync(string correction, CancellationToken ct = default)
    {
        if (_transport is null || _threadId is null)
            return;

        var turnId = _activeTurnId;
        if (!string.IsNullOrEmpty(turnId))
        {
            await _transport.SendRequestAsync("turn/steer", new JsonObject
            {
                ["threadId"] = _threadId,
                ["expectedTurnId"] = turnId,
                ["input"] = new JsonArray
                {
                    new JsonObject { ["type"] = "text", ["text"] = correction }
                }
            }, TimeSpan.FromSeconds(15), ct).ConfigureAwait(false);
        }
        else
        {
            throw new InvalidOperationException("Non c'è un turno Codex attivo da correggere.");
        }
    }

    public async Task InterruptAsync(CancellationToken ct = default)
    {
        foreach (var kv in _pendingApprovals)
            kv.Value.TrySetResult(new AgentApprovalResponse(kv.Key, Approved: false, CancelTurn: true));

        var transport = _transport;
        var threadId = _threadId;
        var turnId = _activeTurnId;
        if (transport is { HasExited: false } && threadId is not null && turnId is not null)
        {
            try
            {
                await transport.SendRequestAsync("turn/interrupt", new JsonObject
                {
                    ["threadId"] = threadId,
                    ["turnId"] = turnId
                }, TimeSpan.FromSeconds(5), ct).ConfigureAwait(false);
            }
            catch
            {
            }
        }
    }

    public Task ResolveApprovalAsync(AgentApprovalResponse response, CancellationToken ct = default)
    {
        if (_pendingApprovals.TryRemove(response.RequestId, out var tcs))
            tcs.TrySetResult(response);
        return Task.CompletedTask;
    }

    public async Task StopSessionAsync(CancellationToken ct = default)
    {
        var transport = _transport;
        _transport = null;
        _threadId = null;
        if (transport is not null)
            await transport.DisposeAsync().ConfigureAwait(false);
        lock (_turnLock)
        {
            _activeTurnId = null;
            _lastCompletedTurnId = null;
        }
        _reportedTokens = 0;
    }

    private static async Task InitializeAsync(JsonRpcStdioTransport transport, CancellationToken ct)
    {
        await transport.SendRequestAsync("initialize", new JsonObject
        {
            ["clientInfo"] = new JsonObject
            {
                ["name"] = "open-space",
                ["title"] = "Open Space",
                ["version"] = typeof(CodexAppServerProvider).Assembly.GetName().Version!.ToString(3)
            },
            ["capabilities"] = new JsonObject
            {
                ["experimentalApi"] = true
            }
        }, TimeSpan.FromSeconds(20), ct).ConfigureAwait(false);

        await transport.SendNotificationAsync("initialized", new JsonObject(), ct).ConfigureAwait(false);
    }

    private Task HandleNotificationAsync(string method, JsonObject? @params, CancellationToken ct)
    {
        switch (method)
        {
            case "item/agentMessage/delta":
                var delta = @params?["delta"]?.GetValue<string>();
                if (!string.IsNullOrEmpty(delta))
                    Emit(new TextDeltaEvent(delta));
                break;

            case "turn/started":
                if (@params?["turn"]?["id"]?.GetValue<string>() is { } startedId)
                    SetActiveTurn(startedId);
                break;

            case "turn/completed":
                if (@params?["turn"]?["id"]?.GetValue<string>() is { } completedId)
                    CompleteTurn(completedId, @params["turn"]?["status"]?.GetValue<string>());
                break;

            case "thread/tokenUsage/updated":
                var total = @params?["tokenUsage"]?["total"]?["totalTokens"]?.GetValue<long>() ?? 0;
                if (total > _reportedTokens)
                {
                    var deltaTokens = total - _reportedTokens;
                    _reportedTokens = total;
                    Emit(new UsageEvent(deltaTokens));
                }
                break;

            case "account/login/completed":
                var success = @params?["success"]?.GetValue<bool>() == true;
                Emit(new StatusEvent(
                    success ? ProviderStatus.Ready : ProviderStatus.NeedsSignIn,
                    success ? "Accesso ChatGPT completato." : $"Accesso ChatGPT non riuscito: {@params?["error"]?.GetValue<string>()}"));
                break;

            case "error":
                var errMsg = @params?["error"]?["message"]?.GetValue<string>() ?? @params?.ToJsonString() ?? "Errore Codex";
                Emit(new ProviderErrorEvent(errMsg));
                break;
        }
        return Task.CompletedTask;
    }

    private void SetActiveTurn(string id)
    {
        lock (_turnLock)
        {
            if (_lastCompletedTurnId != id)
                _activeTurnId = id;
        }
    }

    private void CompleteTurn(string id, string? status)
    {
        lock (_turnLock)
        {
            if (_lastCompletedTurnId == id)
                return;
            _lastCompletedTurnId = id;
            if (_activeTurnId == id)
                _activeTurnId = null;
        }
        Emit(new TurnCompletedEvent(status));
    }

    private async Task<JsonNode> HandleServerRequestAsync(JsonNode id, string method, JsonObject? @params, CancellationToken ct)
    {
        if (method is "item/commandExecution/requestApproval" or "item/fileChange/requestApproval")
        {
            var reqId = Guid.NewGuid().ToString("N");
            var isCmd = method == "item/commandExecution/requestApproval";
            var title = isCmd ? "Codex: richiesta esecuzione comando" : "Codex: richiesta modifica file";
            var details = isCmd
                ? $"Command: {@params?["command"]?.GetValue<string>()}\nReason: {@params?["reason"]?.GetValue<string>()}"
                : $"Item: {@params?["itemId"]?.GetValue<string>()}\nReason: {@params?["reason"]?.GetValue<string>()}";

            var tcs = new TaskCompletionSource<AgentApprovalResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
            _pendingApprovals[reqId] = tcs;
            Emit(new ApprovalRequestedEvent(new AgentApprovalRequest(
                reqId, Kind, isCmd ? "command_execution" : "file_change", title, details, ["accept", "decline", "cancel"])));

            using var reg = ct.Register(() => tcs.TrySetResult(new AgentApprovalResponse(reqId, Approved: false, CancelTurn: true)));
            var decision = await tcs.Task.ConfigureAwait(false);
            _pendingApprovals.TryRemove(reqId, out _);

            var mapped = decision.CancelTurn ? "cancel" : (decision.Approved ? "accept" : "decline");
            return new JsonObject { ["decision"] = mapped };
        }

        return new JsonObject { ["decision"] = "decline" };
    }

    private static string EscapeTomlString(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal);

    private void Emit(ProviderEvent evt) => EventReceived?.Invoke(this, evt);

    public async ValueTask DisposeAsync() => await StopSessionAsync().ConfigureAwait(false);
}
