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
    private string? _executablePath;
    private string? _tempMcpConfigPath;
    private bool _complianceAcknowledged;
    private string? _activeModel;

    public ProviderKind Kind => ProviderKind.ClaudeCode;
    public string DisplayName => "Claude (Claude Code CLI)";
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
            _complianceAcknowledged ? ProviderStatus.Ready : ProviderStatus.ComplianceBlocked,
            _complianceAcknowledged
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

        _complianceAcknowledged = options.AnthropicComplianceAcknowledged;
        if (!_complianceAcknowledged)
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
        psi.ArgumentList.Add("manual");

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

        _process = Process.Start(psi)
            ?? throw new InvalidOperationException("Impossibile avviare Claude Code CLI.");
        _readCts = new CancellationTokenSource();

        _ = Task.Run(() => ReadLoopAsync(_process, _readCts.Token), _readCts.Token);
        _ = Task.Run(async () =>
        {
            try
            {
                while (!_readCts.Token.IsCancellationRequested)
                {
                    var err = await _process.StandardError.ReadLineAsync(_readCts.Token).ConfigureAwait(false);
                    if (err is null) break;
                    if (!string.IsNullOrWhiteSpace(err))
                        Emit(new ProviderErrorEvent($"[claude] {err}"));
                }
            }
            catch { }
        });

        Emit(new StatusEvent(ProviderStatus.Ready, "Sessione Claude Code ufficiale avviata (modalità permessi manuale)."));
    }

    public async Task SendPromptAsync(string prompt, CancellationToken ct = default)
    {
        if (_process is null || _process.HasExited)
            throw new InvalidOperationException("Sessione Claude Code non avviata.");

        var payload = new JsonObject
        {
            ["type"] = "user",
            ["message"] = new JsonObject
            {
                ["role"] = "user",
                ["content"] = prompt
            }
        };
        await _process.StandardInput.WriteLineAsync(payload.ToJsonString().AsMemory(), ct).ConfigureAwait(false);
        await _process.StandardInput.FlushAsync(ct).ConfigureAwait(false);
    }

    public Task SteerAsync(string correction, CancellationToken ct = default) =>
        SendPromptAsync($"[Live correction from user]: {correction}", ct);

    public Task InterruptAsync(CancellationToken ct = default) => StopSessionAsync(ct);

    public Task ResolveApprovalAsync(AgentApprovalResponse response, CancellationToken ct = default) =>
        Task.CompletedTask; // MCP-level confirmations are handled by OpenSpace.Safety ApprovalPipe.

    public async Task StopSessionAsync(CancellationToken ct = default)
    {
        if (_readCts is not null)
        {
            await _readCts.CancelAsync().ConfigureAwait(false);
            _readCts.Dispose();
            _readCts = null;
        }

        if (_process is not null)
        {
            try
            {
                if (!_process.HasExited)
                    _process.Kill(entireProcessTree: true);
            }
            catch { }
            _process.Dispose();
            _process = null;
        }

        if (_tempMcpConfigPath is not null && File.Exists(_tempMcpConfigPath))
        {
            try { File.Delete(_tempMcpConfigPath); } catch { }
            _tempMcpConfigPath = null;
        }
    }

    private async Task ReadLoopAsync(Process proc, CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var line = await proc.StandardOutput.ReadLineAsync(ct).ConfigureAwait(false);
                if (line is null)
                    break;
                if (string.IsNullOrWhiteSpace(line))
                    continue;

                var (delta, done, err, tokens) = ProtocolParsers.ParseClaudeStreamJsonLine(line);
                if (!string.IsNullOrEmpty(delta))
                    Emit(new TextDeltaEvent(delta));
                if (tokens > 0)
                    Emit(new UsageEvent(tokens));
                if (!string.IsNullOrEmpty(err))
                    Emit(new ProviderErrorEvent(err));
                if (done)
                    Emit(new TurnCompletedEvent(err is null ? "completed" : "error"));
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            Emit(new ProviderErrorEvent($"[claude] {ex.Message}"));
        }
    }

    private void Emit(ProviderEvent evt) => EventReceived?.Invoke(this, evt);

    public async ValueTask DisposeAsync() => await StopSessionAsync().ConfigureAwait(false);
}
