using OpenSpace.App.Models;
using OpenSpace.Providers.Anthropic;
using OpenSpace.Providers.Google;
using OpenSpace.Providers.Models;
using OpenSpace.Providers.OpenAI;
using OpenSpace.Safety;

namespace OpenSpace.App.Services;

/// <summary>
/// Coordinates the active official provider, OpenSpace.Safety policies,
/// the Named Pipe approval server for OpenSpace.Mcp, and emergency stop signaling.
/// </summary>
public sealed class OpenSpaceOrchestrator : IAsyncDisposable
{
    public SafetyEngine Safety { get; }
    public JsonlActionLog ActionLog { get; }
    public string ApprovalPipeName { get; }
    public string StopEventName { get; }
    public ApprovalPipeServer ApprovalServer { get; }

    private readonly Dictionary<ProviderKind, IAgentProvider> _providers;
    private ProviderKind _activeKind;
    private bool _sessionStarted;

    public ProviderKind ActiveKind => _activeKind;
    public IAgentProvider ActiveProvider => _providers[_activeKind];
    public bool IsSessionStarted => _sessionStarted;

    public event EventHandler<ProviderEvent>? ProviderEventReceived;
    public event EventHandler<string>? EmergencyStopped;

    public OpenSpaceOrchestrator(
        AppSettings settings,
        Func<ApprovalRequestMessage, CancellationToken, Task<ApprovalResponseMessage>> mcpApprovalHandler)
    {
        var blocked = new BlockedAppsPolicy(settings.ExtraBlockedApps);
        var pid = Environment.ProcessId;
        ApprovalPipeName = $"OpenSpace.Approval.{pid}";
        StopEventName = $"Local\\OpenSpace.Stop.{pid}";

        var stop = new EmergencyStopController(StopEventName);
        stop.Stopped += (_, reason) => EmergencyStopped?.Invoke(this, reason);

        Safety = new SafetyEngine(blocked, new WindowsElevationDetector(), new StepLimiter(settings.MaxSteps), stop)
        {
            Mode = settings.SafetyMode
        };

        ActionLog = new JsonlActionLog();
        ApprovalServer = new ApprovalPipeServer(ApprovalPipeName, mcpApprovalHandler);
        ApprovalServer.Start();

        _providers = new Dictionary<ProviderKind, IAgentProvider>
        {
            [ProviderKind.GoogleAntigravity] = new GoogleAntigravityProvider(),
            [ProviderKind.CodexAppServer] = new CodexAppServerProvider(),
            [ProviderKind.ClaudeCode] = new ClaudeCodeProvider()
        };

        foreach (var p in _providers.Values)
        {
            p.EventReceived += (_, evt) =>
            {
                if (evt is UsageEvent usage)
                    Safety.StepLimiter.AddEstimatedTokens(usage.EstimatedTokens);
                ProviderEventReceived?.Invoke(this, evt);
            };
        }

        _activeKind = settings.PreferredProvider;
    }

    public IAgentProvider GetProvider(ProviderKind kind) => _providers[kind];

    public async Task SwitchProviderAsync(ProviderKind kind)
    {
        if (_activeKind == kind)
            return;

        if (_sessionStarted)
        {
            await ActiveProvider.StopSessionAsync().ConfigureAwait(false);
            _sessionStarted = false;
        }
        _activeKind = kind;
    }

    public string? FindMcpExecutablePath()
    {
        var baseDir = AppContext.BaseDirectory;
        string[] candidates =
        [
            Path.Combine(baseDir, "mcp", "OpenSpace.Mcp.exe"),
            Path.Combine(baseDir, "OpenSpace.Mcp.exe"),
            Path.GetFullPath(Path.Combine(baseDir, "..", "..", "..", "..", "OpenSpace.Mcp", "bin", "Release", "net10.0-windows10.0.19041.0", "win-x64", "OpenSpace.Mcp.exe")),
            Path.GetFullPath(Path.Combine(baseDir, "..", "..", "..", "..", "OpenSpace.Mcp", "bin", "Release", "net10.0-windows10.0.19041.0", "OpenSpace.Mcp.exe")),
            Path.GetFullPath(Path.Combine(baseDir, "..", "..", "..", "..", "OpenSpace.Mcp", "bin", "Debug", "net10.0-windows10.0.19041.0", "win-x64", "OpenSpace.Mcp.exe")),
            Path.GetFullPath(Path.Combine(baseDir, "..", "..", "..", "..", "OpenSpace.Mcp", "bin", "Debug", "net10.0-windows10.0.19041.0", "OpenSpace.Mcp.exe"))
        ];

        return candidates.FirstOrDefault(File.Exists);
    }

    public McpServerLaunchConfig? BuildMcpConfig(AppSettings settings, bool captureEnabled, CaptureTargetChoice? selectedTarget)
    {
        var exe = FindMcpExecutablePath();
        if (exe is null)
            return null;

        var args = new List<string>
        {
            "--mode", settings.SafetyMode == SafetyMode.Guided ? "guided" : "supervised",
            "--approval-pipe", ApprovalPipeName,
            "--stop-event", StopEventName,
            "--max-steps", settings.MaxSteps.ToString(),
            "--capture-mode", captureEnabled ? "enabled" : "disabled",
            "--language", settings.Language,
            "--provider", _activeKind.ToString(),
            "--log-file", ActionLog.FilePath
        };

        if (captureEnabled && selectedTarget is not null)
        {
            if (selectedTarget.IsWindow && selectedTarget.WindowHwnd.HasValue)
            {
                args.Add("--capture-hwnd");
                args.Add(selectedTarget.WindowHwnd.Value.ToString());
            }
            else if (selectedTarget.MonitorIndex.HasValue)
            {
                args.Add("--capture-monitor");
                args.Add(selectedTarget.MonitorIndex.Value.ToString());
            }
        }

        if (settings.ExtraBlockedApps.Count > 0)
        {
            args.Add("--extra-blocked-apps");
            args.Add(string.Join(",", settings.ExtraBlockedApps));
        }

        return new McpServerLaunchConfig("open-space", exe, args);
    }

    public async Task EnsureSessionAsync(
        AppSettings settings,
        string? modelId,
        bool captureEnabled,
        CaptureTargetChoice? selectedTarget,
        CancellationToken ct = default)
    {
        if (Safety.ElevationDetector.IsCurrentProcessElevated())
            throw new InvalidOperationException(AppLocalizer.Get("lbl.admin_warning", settings.Language));

        Safety.Mode = settings.SafetyMode;
        Safety.StepLimiter.MaxSteps = settings.MaxSteps;
        Safety.EmergencyStop.Reset();

        var mcpConfig = BuildMcpConfig(settings, captureEnabled, selectedTarget);
        var options = new ProviderSessionOptions
        {
            WorkingDirectory = settings.WorkingDirectory,
            ModelId = modelId,
            DisableTelemetry = settings.DisableAgyTelemetry,
            AnthropicComplianceAcknowledged = settings.AnthropicComplianceAcknowledged,
            McpServer = mcpConfig
        };

        await ActiveProvider.StartSessionAsync(options, ct).ConfigureAwait(false);
        _sessionStarted = true;
    }

    public async Task RestartSessionIfActiveAsync(
        AppSettings settings,
        string? modelId,
        bool captureEnabled,
        CaptureTargetChoice? selectedTarget)
    {
        if (!_sessionStarted)
            return;
        await ActiveProvider.StopSessionAsync().ConfigureAwait(false);
        _sessionStarted = false;
        await EnsureSessionAsync(settings, modelId, captureEnabled, selectedTarget).ConfigureAwait(false);
    }

    public async Task EmergencyStopAllAsync(string reason)
    {
        Safety.EmergencyStop.Trigger(reason);
        try { await ActiveProvider.InterruptAsync().ConfigureAwait(false); } catch { }
        ActionLog.Record(new ActionLogEntry(
            DateTimeOffset.UtcNow, "emergency_stop", "global", "stop", "Critical", "stopped", _activeKind.ToString(), reason));
    }

    public async ValueTask DisposeAsync()
    {
        await ApprovalServer.DisposeAsync().ConfigureAwait(false);
        foreach (var p in _providers.Values)
            await p.DisposeAsync().ConfigureAwait(false);
        Safety.EmergencyStop.Dispose();
    }
}
