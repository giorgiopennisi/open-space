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
    private string StepCounterName { get; }
    public ApprovalPipeServer ApprovalServer { get; }

    private readonly Dictionary<ProviderKind, IAgentProvider> _providers;
    private readonly SemaphoreSlim _sessionLock = new(1, 1);
    private ProviderKind _activeKind;
    private ProviderSessionOptions? _sessionOptions;

    public ProviderKind ActiveKind => _activeKind;
    public IAgentProvider ActiveProvider => _providers[_activeKind];
    public bool IsSessionStarted => ActiveProvider.IsSessionActive;

    public event EventHandler<ProviderEvent>? ProviderEventReceived;
    public event EventHandler<string>? EmergencyStopped;

    public OpenSpaceOrchestrator(
        AppSettings settings,
        Func<ApprovalRequestMessage, CancellationToken, Task<ApprovalResponseMessage>> mcpApprovalHandler)
    {
        var blocked = new BlockedAppsPolicy(settings.ExtraBlockedApps);
        var instanceId = Guid.NewGuid().ToString("N");
        ApprovalPipeName = $"OpenSpace.Approval.{instanceId}";
        StopEventName = $"Local\\OpenSpace.Stop.{instanceId}";
        StepCounterName = $"Local\\OpenSpace.Steps.{instanceId}";

        var stop = new EmergencyStopController(StopEventName);
        stop.Stopped += (_, reason) => EmergencyStopped?.Invoke(this, reason);

        Safety = new SafetyEngine(blocked, new WindowsElevationDetector(), new StepLimiter(settings.MaxSteps, StepCounterName), stop)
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
                if (p.Kind == _activeKind && evt is UsageEvent usage)
                    Safety.StepLimiter.AddEstimatedTokens(usage.EstimatedTokens);
                ProviderEventReceived?.Invoke(p, evt);
            };
        }

        _activeKind = settings.PreferredProvider;
    }

    public IAgentProvider GetProvider(ProviderKind kind) => _providers[kind];

    public async Task SwitchProviderAsync(ProviderKind kind)
    {
        await _sessionLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_activeKind == kind)
                return;
            await StopSessionCoreAsync().ConfigureAwait(false);
            _activeKind = kind;
        }
        finally
        {
            _sessionLock.Release();
        }
    }

    public string? FindMcpExecutablePath()
    {
        var baseDir = AppContext.BaseDirectory;
        var packagedPath = Path.Combine(baseDir, "mcp", "OpenSpace.Mcp.exe");
        if (File.Exists(packagedPath))
            return packagedPath;

        var adjacentPath = Path.Combine(baseDir, "OpenSpace.Mcp.exe");
        if (File.Exists(adjacentPath))
            return adjacentPath;

        for (var directory = new DirectoryInfo(baseDir); directory.Parent is not null; directory = directory.Parent)
        {
            if (!File.Exists(Path.Combine(directory.FullName, "OpenSpace.App.csproj")))
                continue;

            var mcpDir = Path.Combine(directory.Parent.FullName, "OpenSpace.Mcp");
            if (!File.Exists(Path.Combine(mcpDir, "OpenSpace.Mcp.csproj")))
                return null;

            foreach (var configuration in new[] { "Release", "Debug" })
            {
                var output = Path.Combine(mcpDir, "bin", configuration, "net10.0-windows10.0.19041.0");
                var ridPath = Path.Combine(output, "win-x64", "OpenSpace.Mcp.exe");
                if (File.Exists(ridPath))
                    return ridPath;
                var path = Path.Combine(output, "OpenSpace.Mcp.exe");
                if (File.Exists(path))
                    return path;
            }
            return null;
        }
        return null;
    }

    public McpServerLaunchConfig? BuildMcpConfig(AppSettings settings, bool captureEnabled, CaptureTargetChoice? selectedTarget)
    {
        var exe = FindMcpExecutablePath();
        if (exe is null)
            return null;

        var args = new List<string>
        {
            "--mode", settings.SafetyMode switch
            {
                SafetyMode.FullAccess => "full",
                SafetyMode.Guided => "guided",
                _ => "supervised"
            },
            "--approval-pipe", ApprovalPipeName,
            "--stop-event", StopEventName,
            "--step-counter", StepCounterName,
            "--max-steps", settings.MaxSteps.ToString(),
            "--capture-mode", captureEnabled ? "enabled" : OnDemand(settings, selectedTarget) ? "on-demand" : "disabled",
            "--language", settings.Language,
            "--provider", _activeKind.ToString(),
            "--log-file", ActionLog.FilePath
        };

        if ((captureEnabled || OnDemand(settings, selectedTarget)) && selectedTarget is not null)
        {
            if (selectedTarget.IsWindow && selectedTarget.WindowHwnd.HasValue)
            {
                args.Add("--capture-hwnd");
                args.Add(selectedTarget.WindowHwnd.Value.ToString());
                if (selectedTarget.WindowProcessId.HasValue)
                {
                    args.Add("--capture-window-process");
                    args.Add(selectedTarget.WindowProcessId.Value.ToString());
                }
            }
            else if (!string.IsNullOrWhiteSpace(selectedTarget.MonitorDeviceName))
            {
                args.Add("--capture-display");
                args.Add(selectedTarget.MonitorDeviceName);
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

    public static bool OnDemand(AppSettings settings, CaptureTargetChoice? target) =>
        settings.SafetyMode == SafetyMode.FullAccess && settings.ScreenOnDemand && target is { IsBlocked: false };

    public async Task EnsureSessionAsync(
        AppSettings settings,
        string? modelId,
        bool captureEnabled,
        CaptureTargetChoice? selectedTarget,
        CancellationToken ct = default)
    {
        if (Safety.ElevationDetector.IsCurrentProcessElevated())
            throw new InvalidOperationException(AppLocalizer.Get("lbl.admin_warning", settings.Language));

        var mcpConfig = BuildMcpConfig(settings, captureEnabled, selectedTarget);
        if (captureEnabled && (selectedTarget is null || selectedTarget.IsBlocked || mcpConfig is null))
            throw new InvalidOperationException("La cattura richiede un bersaglio disponibile e il server OpenSpace.Mcp.");
        var options = new ProviderSessionOptions
        {
            WorkingDirectory = settings.WorkingDirectory,
            ModelId = modelId,
            DisableTelemetry = settings.DisableAgyTelemetry,
            AccessMode = settings.SafetyMode,
            McpServer = mcpConfig
        };

        await _sessionLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (IsSessionStarted && !Safety.EmergencyStop.IsStopped && _sessionOptions is { } current &&
                (options with { McpServer = null }) == (current with { McpServer = null }) &&
                SameMcpConfiguration(options.McpServer, current.McpServer))
            {
                Safety.StepLimiter.ResetSteps();
                return;
            }

            await StopSessionCoreAsync().ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            Safety.Mode = settings.SafetyMode;
            Safety.StepLimiter.MaxSteps = settings.MaxSteps;
            Safety.StepLimiter.Reset();
            Safety.EmergencyStop.Reset();
            await ActiveProvider.StartSessionAsync(options, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            _sessionOptions = options;
        }
        catch
        {
            await StopSessionCoreAsync().ConfigureAwait(false);
            throw;
        }
        finally
        {
            _sessionLock.Release();
        }
    }

    private static bool SameMcpConfiguration(McpServerLaunchConfig? left, McpServerLaunchConfig? right) =>
        left is null || right is null ? left == right :
        left.Command == right.Command && left.Name == right.Name && left.Arguments.SequenceEqual(right.Arguments);

    public async Task EndSessionAsync()
    {
        await _sessionLock.WaitAsync().ConfigureAwait(false);
        try
        {
            await StopSessionCoreAsync().ConfigureAwait(false);
        }
        finally
        {
            _sessionLock.Release();
        }
    }

    private async Task StopSessionCoreAsync()
    {
        _sessionOptions = null;
        await ActiveProvider.StopSessionAsync().ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        await ApprovalServer.DisposeAsync().ConfigureAwait(false);
        await _sessionLock.WaitAsync().ConfigureAwait(false);
        try
        {
            foreach (var p in _providers.Values)
                await p.DisposeAsync().ConfigureAwait(false);
            Safety.StepLimiter.Dispose();
            Safety.EmergencyStop.Dispose();
        }
        finally
        {
            _sessionLock.Release();
        }
    }
}
