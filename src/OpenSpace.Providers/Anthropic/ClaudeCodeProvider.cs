using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;
using OpenSpace.Providers.Common;
using OpenSpace.Providers.Discovery;
using OpenSpace.Providers.Models;

namespace OpenSpace.Providers.Anthropic;

/// <summary>
/// Claude provider using the unmodified official Claude Code CLI (`claude`).
/// IMPORTANT: Does NOT provide any custom Claude.ai login UI.
/// Gated behind explicit Anthropic compliance acknowledgement per project specification.
/// </summary>
public sealed class ClaudeCodeProvider : IAgentProvider
{
    private Process? _process;
    private CancellationTokenSource? _readCts;
    private Task? _stdoutLoop;
    private Task? _stderrLoop;
    private string? _executablePath;
    private string? _tempMcpConfigPath;
    private string? _activeModel;
    private readonly object _turnLock = new();
    private bool _turnRunning;
    private string? _queuedCorrection;

    public ProviderKind Kind => ProviderKind.ClaudeCode;
    public string DisplayName => "Claude (Claude Code CLI)";
    public bool IsSessionActive => _process is { HasExited: false };
    public bool ComplianceAcknowledged { get; set; }
    public event EventHandler<ProviderEvent>? EventReceived;

    public async Task<ProviderDetectionResult> DetectAsync(CancellationToken ct = default)
    {
        _executablePath = OfficialCliLocator.FindExecutable(Kind);
        if (_executablePath is null)
        {
            return new ProviderDetectionResult(
                Kind, false, null, null, ProviderStatus.NotInstalled,
                "claude non trovato. Installa Claude Code ufficiale (richiede almeno Claude Pro).");
        }

        var (_, verOut, _) = await OfficialCliLocator.RunShortCommandAsync(
            _executablePath, "--version", TimeSpan.FromSeconds(8), ct).ConfigureAwait(false);

        return new ProviderDetectionResult(
            Kind, true, _executablePath, verOut.Trim(),
            ComplianceAcknowledged ? ProviderStatus.Ready : ProviderStatus.ComplianceBlocked,
            ComplianceAcknowledged
                ? "Claude Code trovato. Accedi direttamente nel programma ufficiale `claude`."
                : "Disabilitato finché non confermi il gate di conformità Anthropic nelle impostazioni.");
    }

    public string GetInstallInstructions(string language) =>
        string.Equals(language, "en", StringComparison.OrdinalIgnoreCase)
            ? "Install unmodified official Claude Code (`claude.exe`) and sign in directly inside `claude`. Open Space does not provide a custom Claude.ai login. Requires at least Claude Pro. Confirm Anthropic terms before enabling publicly."
            : "Installa Claude Code ufficiale non modificato (`claude.exe`) e accedi direttamente dentro `claude`. Open Space non offre un proprio login Claude.ai. Richiede almeno Claude Pro. Chiedi conferma ad Anthropic prima di pubblicare questa integrazione.";

    public Task StartLoginAsync(CancellationToken ct = default)
    {
        // Deliberately NEVER implements a custom Claude.ai OAuth flow.
        Emit(new StatusEvent(
            ProviderStatus.NeedsSignIn,
            "Open Space non offre un login Claude.ai proprio. Apri tu il programma ufficiale `claude` ed esegui il login lì."));
        return Task.CompletedTask;
    }

    public Task SubmitLoginCodeAsync(string code, CancellationToken ct = default) => Task.CompletedTask;

    public Task<IReadOnlyList<AgentModelInfo>> ListModelsAsync(CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<AgentModelInfo>>(
        [
            new AgentModelInfo("sonnet", "Claude Sonnet (alias ufficiale)", IsDefault: true),
            new AgentModelInfo("opus", "Claude Opus (alias ufficiale)", IsDefault: false)
        ]);

    public async Task StartSessionAsync(ProviderSessionOptions options, CancellationToken ct = default)
    {
        await StopSessionAsync(ct).ConfigureAwait(false);

        ComplianceAcknowledged = options.AnthropicComplianceAcknowledged;
        if (!ComplianceAcknowledged)
        {
            Emit(new StatusEvent(
                ProviderStatus.ComplianceBlocked,
                "Integrazione Claude Code bloccata: attiva prima il consenso di conformità Anthropic."));
            throw new InvalidOperationException("Anthropic compliance gate not acknowledged.");
        }

        _executablePath ??= OfficialCliLocator.FindExecutable(Kind)
            ?? throw new FileNotFoundException("Eseguibile ufficiale 'claude' non trovato.");
        _activeModel = options.ModelId;

        var psi = new ProcessStartInfo
        {
            FileName = _executablePath,
            WorkingDirectory = Directory.Exists(options.WorkingDirectory)
                ? options.WorkingDirectory
                : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            CreateNoWindow = true
        };

        // Official non-interactive streaming flags with explicit manual permission mode.
        // NEVER passes --dangerously-skip-permissions!
        psi.ArgumentList.Add("--print");
        psi.ArgumentList.Add("--input-format");
        psi.ArgumentList.Add("stream-json");
        psi.ArgumentList.Add("--output-format");
        psi.ArgumentList.Add("stream-json");
        psi.ArgumentList.Add("--verbose");
        psi.ArgumentList.Add("--include-partial-messages");
        psi.ArgumentList.Add("--permission-mode");
        psi.ArgumentList.Add("default");

        if (!string.IsNullOrWhiteSpace(_activeModel))
        {
            psi.ArgumentList.Add("--model");
            psi.ArgumentList.Add(_activeModel);
        }

        if (options.McpServer is not null)
        {
            var mcpArgs = new JsonArray();
            foreach (var a in options.McpServer.Arguments)
                mcpArgs.Add(a);

            var cfg = new JsonObject
            {
                ["mcpServers"] = new JsonObject
                {
                    [options.McpServer.Name] = new JsonObject
                    {
                        ["command"] = options.McpServer.Command,
                        ["args"] = mcpArgs
                    }
                }
            };

            _tempMcpConfigPath = Path.Combine(Path.GetTempPath(), $"openspace-claude-mcp-{Guid.NewGuid():N}.json");
            await File.WriteAllTextAsync(_tempMcpConfigPath, cfg.ToJsonString(), new UTF8Encoding(false), ct).ConfigureAwait(false);
            psi.ArgumentList.Add("--mcp-config");
            psi.ArgumentList.Add(_tempMcpConfigPath);
        }

        var process = Process.Start(psi)
            ?? throw new InvalidOperationException("Impossibile avviare Claude Code CLI.");
        _process = process;
        _readCts = new CancellationTokenSource();
        var readToken = _readCts.Token;
        _stdoutLoop = ReadLoopAsync(process, readToken);
        _stderrLoop = ReadErrorsAsync(process, readToken);
        Emit(new StatusEvent(ProviderStatus.Ready, "Sessione Claude Code ufficiale avviata (modalità permessi manuale)."));
    }

    private async Task ReadErrorsAsync(Process process, CancellationToken ct)
    {
        try
        {
            while (await process.StandardError.ReadLineAsync(ct).ConfigureAwait(false) is { } err)
            {
                if (!string.IsNullOrWhiteSpace(err))
                    Emit(new ProviderErrorEvent($"[claude] {err}"));
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
    }

    public async Task SendPromptAsync(string prompt, CancellationToken ct = default)
    {
        var process = _process;
        if (process is null || process.HasExited)
            throw new InvalidOperationException("Sessione Claude Code non avviata.");
        lock (_turnLock)
            _turnRunning = true;
        try
        {
            await WritePromptAsync(process, prompt, ct).ConfigureAwait(false);
        }
        catch
        {
            lock (_turnLock)
                _turnRunning = false;
            throw;
        }
    }

    private static async Task WritePromptAsync(Process process, string prompt, CancellationToken ct)
    {
        var payload = new JsonObject
        {
            ["type"] = "user",
            ["message"] = new JsonObject
            {
                ["role"] = "user",
                ["content"] = prompt
            }
        };
        await process.StandardInput.WriteLineAsync(payload.ToJsonString().AsMemory(), ct).ConfigureAwait(false);
        await process.StandardInput.FlushAsync(ct).ConfigureAwait(false);
    }

    public Task SteerAsync(string correction, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        lock (_turnLock)
        {
            if (!_turnRunning)
                throw new InvalidOperationException("Non c'è un turno Claude Code attivo da correggere.");
            _queuedCorrection = _queuedCorrection is null ? correction : $"{_queuedCorrection}\n{correction}";
        }
        return Task.CompletedTask;
    }

    public Task InterruptAsync(CancellationToken ct = default) => StopSessionAsync(ct);

    public Task ResolveApprovalAsync(AgentApprovalResponse response, CancellationToken ct = default) =>
        Task.CompletedTask; // MCP-level confirmations are handled by OpenSpace.Safety ApprovalPipe.

    public async Task StopSessionAsync(CancellationToken ct = default)
    {
        var readCts = _readCts;
        var process = _process;
        _readCts = null;
        _process = null;
        if (readCts is not null)
            await readCts.CancelAsync().ConfigureAwait(false);

        if (process is not null)
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                    await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
                }
                await Task.WhenAll(_stdoutLoop ?? Task.CompletedTask, _stderrLoop ?? Task.CompletedTask).ConfigureAwait(false);
            }
            catch { }
            process.Dispose();
        }
        readCts?.Dispose();
        _stdoutLoop = null;
        _stderrLoop = null;
        lock (_turnLock)
        {
            _turnRunning = false;
            _queuedCorrection = null;
        }

        if (_tempMcpConfigPath is not null && File.Exists(_tempMcpConfigPath))
        {
            try { File.Delete(_tempMcpConfigPath); } catch { }
            _tempMcpConfigPath = null;
        }
    }

    private async Task ReadLoopAsync(Process proc, CancellationToken ct)
    {
        var streamedText = false;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var line = await proc.StandardOutput.ReadLineAsync(ct).ConfigureAwait(false);
                if (line is null)
                    break;
                if (string.IsNullOrWhiteSpace(line))
                    continue;

                var (delta, done, err, tokens) = ProtocolParsers.ParseClaudeStreamJsonLine(line, ref streamedText);
                if (!string.IsNullOrEmpty(delta))
                    Emit(new TextDeltaEvent(delta));
                if (tokens > 0)
                    Emit(new UsageEvent(tokens));
                if (!string.IsNullOrEmpty(err))
                    Emit(new ProviderErrorEvent(err));
                if (!done)
                    continue;

                string? correction;
                lock (_turnLock)
                {
                    correction = err is null ? _queuedCorrection : null;
                    _queuedCorrection = null;
                    _turnRunning = correction is not null;
                }
                if (correction is not null)
                    await WritePromptAsync(proc, $"[Live correction from user]: {correction}", ct).ConfigureAwait(false);
                else
                    Emit(new TurnCompletedEvent(err is null ? "completed" : "error"));
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            Emit(new ProviderErrorEvent($"[claude] {ex.Message}"));
        }
        finally
        {
            if (!ct.IsCancellationRequested)
            {
                lock (_turnLock)
                {
                    _turnRunning = false;
                    _queuedCorrection = null;
                }
                Emit(new ProviderErrorEvent("La connessione a Claude Code è terminata."));
                Emit(new TurnCompletedEvent("disconnected"));
            }
        }
    }

    private void Emit(ProviderEvent evt) => EventReceived?.Invoke(this, evt);

    public async ValueTask DisposeAsync() => await StopSessionAsync().ConfigureAwait(false);
}
