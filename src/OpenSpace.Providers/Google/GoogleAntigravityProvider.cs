using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;
using OpenSpace.Providers.Common;
using OpenSpace.Providers.Discovery;
using OpenSpace.Providers.Models;

namespace OpenSpace.Providers.Google;

/// <summary>
/// Google Antigravity provider launching the unmodified official `agy acp` binary.
/// Login runs `agy acp --login` and pipes the browser verification code to stdin.
/// Never reads, copies, or stores Antigravity tokens.
/// </summary>
public sealed class GoogleAntigravityProvider : IAgentProvider
{
    private JsonRpcStdioTransport? _transport;
    private Process? _loginProcess;
    private string? _sessionId;
    private string? _executablePath;
    private readonly ConcurrentDictionary<string, TaskCompletionSource<AgentApprovalResponse>> _pendingApprovals = new();

    public ProviderKind Kind => ProviderKind.GoogleAntigravity;
    public string DisplayName => "Google (Antigravity / agy)";
    public event EventHandler<ProviderEvent>? EventReceived;

    public async Task<ProviderDetectionResult> DetectAsync(CancellationToken ct = default)
    {
        _executablePath = OfficialCliLocator.FindExecutable(Kind);
        if (_executablePath is null)
        {
            return new ProviderDetectionResult(
                Kind, false, null, null, ProviderStatus.NotInstalled,
                "agy non trovato. Installa Antigravity CLI ufficiale per accedere con Google.");
        }

        var (_, stdout, stderr) = await OfficialCliLocator.RunShortCommandAsync(
            _executablePath, "models", TimeSpan.FromSeconds(10), ct).ConfigureAwait(false);

        var combined = $"{stdout}\n{stderr}";
        if (combined.Contains("Please sign in", StringComparison.OrdinalIgnoreCase) ||
            combined.Contains("not signed in", StringComparison.OrdinalIgnoreCase))
        {
            return new ProviderDetectionResult(
                Kind, true, _executablePath, "agy (Antigravity CLI)", ProviderStatus.NeedsSignIn,
                "agy trovato. Clicca 'Accedi con Google' per avviare agy acp --login.");
        }

        return new ProviderDetectionResult(
            Kind, true, _executablePath, "agy (Antigravity CLI)", ProviderStatus.Ready,
            "agy trovato e pronto.");
    }

    public string GetInstallInstructions(string language) =>
        string.Equals(language, "en", StringComparison.OrdinalIgnoreCase)
            ? "Install the official Google Antigravity CLI (`agy`) from Google's official Antigravity distribution so that `agy.exe` is available in PATH or %LOCALAPPDATA%\\agy\\bin\\agy.exe."
            : "Installa la CLI ufficiale Google Antigravity (`agy`) dalla distribuzione ufficiale Google in modo che `agy.exe` sia in PATH o in %LOCALAPPDATA%\\agy\\bin\\agy.exe.";

    public Task StartLoginAsync(CancellationToken ct = default)
    {
        _executablePath ??= OfficialCliLocator.FindExecutable(Kind)
            ?? throw new FileNotFoundException("Eseguibile ufficiale 'agy' non trovato.");

        CleanupLoginProcess();

        var psi = new ProcessStartInfo
        {
            FileName = _executablePath,
            Arguments = "acp --login",
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            CreateNoWindow = true
        };

        _loginProcess = Process.Start(psi)
            ?? throw new InvalidOperationException("Impossibile avviare agy acp --login.");

        Emit(new StatusEvent(ProviderStatus.WaitingForCode, "Accesso Google avviato: copia il codice dal browser e incollalo in Open Space."));

        var proc = _loginProcess;
        _ = Task.Run(() => MonitorLoginStreamAsync(proc.StandardOutput, ct), ct);
        _ = Task.Run(() => MonitorLoginStreamAsync(proc.StandardError, ct), ct);
        _ = Task.Run(async () =>
        {
            try
            {
                await proc.WaitForExitAsync(ct).ConfigureAwait(false);
                if (proc.ExitCode == 0)
                    Emit(new StatusEvent(ProviderStatus.Ready, "Accesso Google completato tramite agy."));
                else
                    Emit(new StatusEvent(ProviderStatus.NeedsSignIn, $"agy acp --login terminato (codice {proc.ExitCode})."));
            }
            catch
            {
            }
        }, ct);

        return Task.CompletedTask;
    }

    public async Task SubmitLoginCodeAsync(string code, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(code))
            throw new ArgumentException("Il codice di accesso non può essere vuoto.");

        if (_loginProcess is null || _loginProcess.HasExited)
            throw new InvalidOperationException("Nessuna procedura agy acp --login attiva.");

        // Write verification code directly to agy stdin; Open Space never persists the code or tokens.
        await _loginProcess.StandardInput.WriteLineAsync(code.Trim().AsMemory(), ct).ConfigureAwait(false);
        await _loginProcess.StandardInput.FlushAsync(ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<AgentModelInfo>> ListModelsAsync(CancellationToken ct = default)
    {
        _executablePath ??= OfficialCliLocator.FindExecutable(Kind);
        if (_executablePath is null)
            return ProtocolParsers.ParseAgyModelsOutput(null);

        var (_, stdout, stderr) = await OfficialCliLocator.RunShortCommandAsync(
            _executablePath, "models", TimeSpan.FromSeconds(12), ct).ConfigureAwait(false);
        return ProtocolParsers.ParseAgyModelsOutput(stdout + "\n" + stderr);
    }

    public async Task StartSessionAsync(ProviderSessionOptions options, CancellationToken ct = default)
    {
        await StopSessionAsync(ct).ConfigureAwait(false);

        _executablePath ??= OfficialCliLocator.FindExecutable(Kind)
            ?? throw new FileNotFoundException("Eseguibile ufficiale 'agy' non trovato.");

        var args = new List<string> { "acp", "--stdio" };
        if (options.DisableTelemetry)
            args.Add("--disable-telemetry");

        var psi = new ProcessStartInfo
        {
            FileName = _executablePath,
            WorkingDirectory = Directory.Exists(options.WorkingDirectory)
                ? options.WorkingDirectory
                : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
        };
        foreach (var a in args)
            psi.ArgumentList.Add(a);

        // NEVER pass --dangerously-skip-permissions!
        _transport = new JsonRpcStdioTransport(psi)
        {
            NotificationHandler = HandleNotificationAsync,
            ServerRequestHandler = HandleServerRequestAsync,
            StderrLineHandler = line => Emit(new ProviderErrorEvent($"[agy] {line}"))
        };
        _transport.StartReading();

        await _transport.SendRequestAsync("initialize", new JsonObject
        {
            ["protocolVersion"] = 1,
            ["clientInfo"] = new JsonObject
            {
                ["name"] = "open-space",
                ["version"] = "1.0.0"
            },
            ["clientCapabilities"] = new JsonObject()
        }, TimeSpan.FromSeconds(25), ct).ConfigureAwait(false);

        var mcpArray = new JsonArray();
        if (options.McpServer is not null)
        {
            var mcpArgs = new JsonArray();
            foreach (var arg in options.McpServer.Arguments)
                mcpArgs.Add(arg);

            mcpArray.Add(new JsonObject
            {
                ["name"] = options.McpServer.Name,
                ["command"] = options.McpServer.Command,
                ["args"] = mcpArgs,
                ["env"] = new JsonArray()
            });
        }

        var sessionParams = new JsonObject
        {
            ["cwd"] = psi.WorkingDirectory,
            ["mcpServers"] = mcpArray
        };

        var sessionResp = await _transport.SendRequestAsync("session/new", sessionParams, TimeSpan.FromSeconds(25), ct).ConfigureAwait(false);
        _sessionId = sessionResp["sessionId"]?.GetValue<string>() ?? "default";

        if (!string.IsNullOrWhiteSpace(options.ModelId))
        {
            try
            {
                await _transport.SendRequestAsync("session/set_model", new JsonObject
                {
                    ["sessionId"] = _sessionId,
                    ["modelId"] = options.ModelId
                }, TimeSpan.FromSeconds(10), ct).ConfigureAwait(false);
            }
            catch
            {
                // Older ACP builds may not expose session/set_model; continue with default.
            }
        }

        Emit(new StatusEvent(ProviderStatus.Ready, $"Sessione Google (agy acp) pronta — modello: {options.ModelId ?? "helium"}."));
    }

    public async Task SendPromptAsync(string prompt, CancellationToken ct = default)
    {
        if (_transport is null || _sessionId is null)
            throw new InvalidOperationException("Sessione Google non avviata.");

        try
        {
            var resp = await _transport.SendRequestAsync("session/prompt", new JsonObject
            {
                ["sessionId"] = _sessionId,
                ["prompt"] = new JsonArray
                {
                    new JsonObject
                    {
                        ["type"] = "text",
                        ["text"] = prompt
                    }
                }
            }, TimeSpan.FromMinutes(10), ct).ConfigureAwait(false);

            var stopReason = resp["stopReason"]?.GetValue<string>();
            Emit(new TurnCompletedEvent(stopReason));
        }
        catch (OperationCanceledException)
        {
            Emit(new TurnCompletedEvent("cancelled"));
        }
    }

    public async Task SteerAsync(string correction, CancellationToken ct = default)
    {
        if (_transport is null || _sessionId is null)
            return;

        // ACP cancels the active turn and starts a corrected follow-up prompt.
        await InterruptAsync(ct).ConfigureAwait(false);
        await SendPromptAsync($"[Live correction from user]: {correction}", ct).ConfigureAwait(false);
    }

    public async Task InterruptAsync(CancellationToken ct = default)
    {
        foreach (var kv in _pendingApprovals)
        {
            kv.Value.TrySetResult(new AgentApprovalResponse(kv.Key, Approved: false, CancelTurn: true));
        }

        if (_transport is not null && _sessionId is not null)
        {
            try
            {
                await _transport.SendNotificationAsync("session/cancel", new JsonObject
                {
                    ["sessionId"] = _sessionId
                }, ct).ConfigureAwait(false);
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
        await InterruptAsync(ct).ConfigureAwait(false);
        if (_transport is not null)
        {
            await _transport.DisposeAsync().ConfigureAwait(false);
            _transport = null;
        }
        _sessionId = null;
    }

    private Task HandleNotificationAsync(string method, JsonObject? @params, CancellationToken ct)
    {
        if (method == "session/update")
        {
            var (text, isThought, toolName, toolStatus) = ProtocolParsers.ParseAcpSessionUpdate(@params);
            if (!string.IsNullOrEmpty(text))
                Emit(new TextDeltaEvent(text, isThought));
            if (!string.IsNullOrEmpty(toolName))
                Emit(new ToolCallEvent(toolName, toolStatus ?? "running"));
        }
        return Task.CompletedTask;
    }

    private async Task<JsonNode> HandleServerRequestAsync(JsonNode id, string method, JsonObject? @params, CancellationToken ct)
    {
        if (method == "session/request_permission")
        {
            var reqId = Guid.NewGuid().ToString("N");
            var title = @params?["title"]?.GetValue<string>()
                ?? @params?["toolCall"]?["title"]?.GetValue<string>()
                ?? "Permission request";
            var details = @params?["description"]?.GetValue<string>()
                ?? @params?["toolCall"]?.ToJsonString()
                ?? @params?.ToJsonString()
                ?? string.Empty;

            var options = new List<string>();
            var optionIds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (@params?["options"] is JsonArray optArr)
            {
                foreach (var o in optArr.OfType<JsonObject>())
                {
                    var optId = o["optionId"]?.GetValue<string>() ?? "allow_once";
                    var name = o["name"]?.GetValue<string>() ?? optId;
                    options.Add(name);
                    optionIds[name] = optId;
                }
            }
            if (options.Count == 0)
                options.AddRange(["Approve", "Deny"]);

            var tcs = new TaskCompletionSource<AgentApprovalResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
            _pendingApprovals[reqId] = tcs;
            Emit(new ApprovalRequestedEvent(new AgentApprovalRequest(reqId, Kind, "acp_permission", title, details, options)));

            using var reg = ct.Register(() => tcs.TrySetResult(new AgentApprovalResponse(reqId, Approved: false, CancelTurn: true)));
            var decision = await tcs.Task.ConfigureAwait(false);
            _pendingApprovals.TryRemove(reqId, out _);

            if (decision.CancelTurn)
                return new JsonObject { ["outcome"] = new JsonObject { ["outcome"] = "cancelled" } };

            if (decision.Approved)
            {
                var chosenId = decision.SelectedOption is not null && optionIds.TryGetValue(decision.SelectedOption, out var mapped)
                    ? mapped
                    : optionIds.Values.FirstOrDefault() ?? "allow_once";
                return new JsonObject
                {
                    ["outcome"] = new JsonObject
                    {
                        ["outcome"] = "selected",
                        ["optionId"] = chosenId
                    }
                };
            }

            var rejectId = optionIds.FirstOrDefault(kv => kv.Key.Contains("reject", StringComparison.OrdinalIgnoreCase) || kv.Key.Contains("deny", StringComparison.OrdinalIgnoreCase)).Value;
            return rejectId is not null
                ? new JsonObject { ["outcome"] = new JsonObject { ["outcome"] = "selected", ["optionId"] = rejectId } }
                : new JsonObject { ["outcome"] = new JsonObject { ["outcome"] = "cancelled" } };
        }

        return new JsonObject { ["approved"] = false };
    }

    private async Task MonitorLoginStreamAsync(StreamReader reader, CancellationToken ct)
    {
        var urlOpened = false;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
                if (line is null)
                    break;

                var url = ProtocolParsers.ExtractFirstHttpsUrl(line);
                if (!string.IsNullOrEmpty(url) && !urlOpened)
                {
                    urlOpened = true;
                    Emit(new LoginUrlEvent(url, "Apri il link di Google, accedi e incolla qui il codice mostrato."));
                    try
                    {
                        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
                    }
                    catch
                    {
                    }
                }
            }
        }
        catch
        {
        }
    }

    private void CleanupLoginProcess()
    {
        if (_loginProcess is null)
            return;
        try
        {
            if (!_loginProcess.HasExited)
                _loginProcess.Kill(entireProcessTree: true);
        }
        catch { }
        _loginProcess.Dispose();
        _loginProcess = null;
    }

    private void Emit(ProviderEvent evt) => EventReceived?.Invoke(this, evt);

    public async ValueTask DisposeAsync()
    {
        CleanupLoginProcess();
        await StopSessionAsync().ConfigureAwait(false);
    }
}
