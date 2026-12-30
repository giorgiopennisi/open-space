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
    private readonly SemaphoreSlim _promptGate = new(1, 1);
    private int _promptRevision;
    private readonly ConcurrentDictionary<string, TaskCompletionSource<AgentApprovalResponse>> _pendingApprovals = new();

    public ProviderKind Kind => ProviderKind.GoogleAntigravity;
    public string DisplayName => "Google (Antigravity / agy)";
    public bool IsSessionActive => _sessionId is not null && _transport is { HasExited: false };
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

        var (exitCode, stdout, stderr) = await OfficialCliLocator.RunShortCommandAsync(
            _executablePath, "models", TimeSpan.FromSeconds(10), ct).ConfigureAwait(false);

        var combined = $"{stdout}\n{stderr}";
        if (combined.Contains("Please sign in", StringComparison.OrdinalIgnoreCase) ||
            combined.Contains("not signed in", StringComparison.OrdinalIgnoreCase) ||
            combined.Contains("not logged in", StringComparison.OrdinalIgnoreCase) ||
            combined.Contains("authentication required", StringComparison.OrdinalIgnoreCase))
        {
            return new ProviderDetectionResult(
                Kind, true, _executablePath, "agy (Antigravity CLI)", ProviderStatus.NeedsSignIn,
                "agy trovato. Clicca 'Accedi con Google' per avviare agy acp --login.");
        }
        if (exitCode != 0)
            return new ProviderDetectionResult(Kind, true, _executablePath, null, ProviderStatus.Error,
                "agy trovato, ma non è riuscito a leggere i modelli. Verifica l'accesso e riprova.");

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

        var proc = Process.Start(psi)
            ?? throw new InvalidOperationException("Impossibile avviare agy acp --login.");
        _loginProcess = proc;

        Emit(new StatusEvent(ProviderStatus.WaitingForCode, "Accesso Google avviato: copia il codice dal browser e incollalo in Open Space."));

        var urlOpened = 0;
        void OpenLoginUrl(string url)
        {
            if (!ReferenceEquals(proc, _loginProcess) || Interlocked.Exchange(ref urlOpened, 1) != 0)
                return;
            Emit(new LoginUrlEvent(url, "Apri il link di Google, accedi e incolla qui il codice mostrato."));
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
        }

        _ = ObserveLoginAsync(proc, OpenLoginUrl, ct);
        return Task.CompletedTask;
    }

    public async Task SubmitLoginCodeAsync(string code, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(code))
            throw new ArgumentException("Il codice di accesso non può essere vuoto.");

        var proc = _loginProcess;
        if (proc is null || proc.HasExited)
            throw new InvalidOperationException("Nessuna procedura agy acp --login attiva.");

        // Write verification code directly to agy stdin; Open Space never persists the code or tokens.
        await proc.StandardInput.WriteLineAsync(code.Trim().AsMemory(), ct).ConfigureAwait(false);
        await proc.StandardInput.FlushAsync(ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<AgentModelInfo>> ListModelsAsync(CancellationToken ct = default)
    {
        _executablePath ??= OfficialCliLocator.FindExecutable(Kind);
        if (_executablePath is null)
            return ProtocolParsers.ParseAgyModelsOutput(null);

        var (exitCode, stdout, _) = await OfficialCliLocator.RunShortCommandAsync(
            _executablePath, "models", TimeSpan.FromSeconds(12), ct).ConfigureAwait(false);
        return ProtocolParsers.ParseAgyModelsOutput(exitCode == 0 ? stdout : null);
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
        var transport = new JsonRpcStdioTransport(psi)
        {
            NotificationHandler = HandleNotificationAsync,
            ServerRequestHandler = HandleServerRequestAsync,
            StderrLineHandler = line => Emit(new ProviderErrorEvent($"[agy] {line}"))
        };
        _transport = transport;
        transport.StartReading();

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

        try
        {
            await transport.SendRequestAsync("initialize", new JsonObject
            {
                ["protocolVersion"] = 1,
                ["clientInfo"] = new JsonObject
                {
                    ["name"] = "open-space",
                    ["version"] = typeof(GoogleAntigravityProvider).Assembly.GetName().Version!.ToString(3)
                },
                ["clientCapabilities"] = new JsonObject()
            }, TimeSpan.FromSeconds(25), ct).ConfigureAwait(false);
            var sessionResp = await transport.SendRequestAsync("session/new", sessionParams, TimeSpan.FromSeconds(25), ct).ConfigureAwait(false);
            _sessionId = sessionResp["sessionId"]?.GetValue<string>()
                ?? throw new InvalidOperationException("agy non ha restituito sessionId.");

            var model = sessionResp["models"]?["currentModelId"]?.GetValue<string>();
            if (!string.IsNullOrWhiteSpace(options.ModelId) && options.ModelId != model)
            {
                try
                {
                    var configId = (sessionResp["configOptions"] as JsonArray)?.OfType<JsonObject>()
                        .FirstOrDefault(option => option["category"]?.GetValue<string>() == "model")?["id"]?.GetValue<string>();
                    var modelParams = new JsonObject { ["sessionId"] = _sessionId };
                    if (configId is not null)
                    {
                        modelParams["configId"] = configId;
                        modelParams["value"] = options.ModelId;
                    }
                    else
                    {
                        modelParams["modelId"] = options.ModelId;
                    }

                    await transport.SendRequestAsync(configId is null ? "session/set_model" : "session/set_config_option",
                        modelParams, TimeSpan.FromSeconds(10), ct).ConfigureAwait(false);
                    model = options.ModelId;
                }
                catch when (!ct.IsCancellationRequested)
                {
                    Emit(new ProviderErrorEvent($"agy non ha accettato il modello {options.ModelId}. Verrà usato il modello della sessione."));
                }
            }
            Emit(new StatusEvent(ProviderStatus.Ready, $"Sessione Google (agy acp) pronta — modello: {model ?? "predefinito"}."));
        }
        catch
        {
            _transport = null;
            _sessionId = null;
            await transport.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    public Task SendPromptAsync(string prompt, CancellationToken ct = default) =>
        RunPromptAsync(prompt, Interlocked.Increment(ref _promptRevision), ct);

    private async Task RunPromptAsync(string prompt, int revision, CancellationToken ct)
    {
        await _promptGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (revision != Volatile.Read(ref _promptRevision))
                return;
            var transport = _transport;
            var sessionId = _sessionId;
            if (transport is null || sessionId is null)
                throw new InvalidOperationException("Sessione Google non avviata.");

            var resp = await transport.SendRequestAsync("session/prompt", new JsonObject
            {
                ["sessionId"] = sessionId,
                ["prompt"] = new JsonArray
                {
                    new JsonObject
                    {
                        ["type"] = "text",
                        ["text"] = prompt
                    }
                }
            }, TimeSpan.FromMinutes(10), ct).ConfigureAwait(false);

            if (revision == Volatile.Read(ref _promptRevision))
                Emit(new TurnCompletedEvent(resp["stopReason"]?.GetValue<string>()));
        }
        catch when (revision != Volatile.Read(ref _promptRevision) && !ct.IsCancellationRequested)
        {
            // A live correction replaced the previous turn.
        }
        finally
        {
            _promptGate.Release();
        }
    }

    public async Task SteerAsync(string correction, CancellationToken ct = default)
    {
        var revision = Interlocked.Increment(ref _promptRevision);
        // Wait for the previous session/prompt response before sending the correction.
        await InterruptAsync(ct).ConfigureAwait(false);
        await RunPromptAsync($"[Live correction from user]: {correction}", revision, ct).ConfigureAwait(false);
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
        Interlocked.Increment(ref _promptRevision);
        var transport = _transport;
        _transport = null;
        _sessionId = null;
        if (transport is not null)
            await transport.DisposeAsync().ConfigureAwait(false);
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

            var tcs = new TaskCompletionSource<AgentApprovalResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
            _pendingApprovals[reqId] = tcs;
            Emit(new ApprovalRequestedEvent(new AgentApprovalRequest(reqId, Kind, "acp_permission", title, details, [])));

            using var reg = ct.Register(() => tcs.TrySetResult(new AgentApprovalResponse(reqId, Approved: false, CancelTurn: true)));
            var decision = await tcs.Task.ConfigureAwait(false);
            _pendingApprovals.TryRemove(reqId, out _);

            return ProtocolParsers.BuildAcpPermissionResponse(@params?["options"] as JsonArray, decision);
        }

        return new JsonObject { ["approved"] = false };
    }

    private async Task ObserveLoginAsync(Process proc, Action<string> openUrl, CancellationToken ct)
    {
        try
        {
            await Task.WhenAll(
                MonitorLoginStreamAsync(proc.StandardOutput, openUrl, ct),
                MonitorLoginStreamAsync(proc.StandardError, openUrl, ct),
                proc.WaitForExitAsync(ct)).ConfigureAwait(false);

            if (ReferenceEquals(proc, _loginProcess))
            {
                Emit(proc.ExitCode == 0
                    ? new StatusEvent(ProviderStatus.Ready, "Accesso Google completato tramite agy.")
                    : new StatusEvent(ProviderStatus.NeedsSignIn, $"agy acp --login terminato (codice {proc.ExitCode})."));
            }
        }
        catch
        {
        }
        finally
        {
            if (Interlocked.CompareExchange(ref _loginProcess, null, proc) == proc)
                CloseLoginProcess(proc);
        }
    }

    private static async Task MonitorLoginStreamAsync(StreamReader reader, Action<string> openUrl, CancellationToken ct)
    {
        while (await reader.ReadLineAsync(ct).ConfigureAwait(false) is { } line)
        {
            if (ProtocolParsers.ExtractFirstHttpsUrl(line) is { } url)
                openUrl(url);
        }
    }

    private void CleanupLoginProcess()
    {
        var proc = Interlocked.Exchange(ref _loginProcess, null);
        if (proc is not null)
            CloseLoginProcess(proc);
    }

    private static void CloseLoginProcess(Process proc)
    {
        try
        {
            if (!proc.HasExited)
                proc.Kill(entireProcessTree: true);
        }
        catch { }
        proc.Dispose();
    }

    private void Emit(ProviderEvent evt) => EventReceived?.Invoke(this, evt);

    public async ValueTask DisposeAsync()
    {
        CleanupLoginProcess();
        await StopSessionAsync().ConfigureAwait(false);
    }
}
