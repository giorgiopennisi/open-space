using System.Text;
using OpenSpace.Mcp.Automation;
using OpenSpace.Mcp.Capture;
using OpenSpace.Mcp.Input;
using OpenSpace.Mcp.Models;
using OpenSpace.Mcp.Server;
using OpenSpace.Safety;

namespace OpenSpace.Mcp;

public static class Program
{
    [STAThread]
    public static async Task<int> Main(string[] args)
    {
        Console.InputEncoding = Encoding.UTF8;
        Console.OutputEncoding = new UTF8Encoding(false);

        McpServerOptions options;
        try
        {
            options = ParseArgs(args);
        }
        catch (ArgumentException ex)
        {
            Console.Error.WriteLine($"[OpenSpace.Mcp] {ex.Message}");
            return 2;
        }

        var blocked = new BlockedAppsPolicy(options.ExtraBlockedApps);
        var elevation = new WindowsElevationDetector();
        var stop = new EmergencyStopController(options.StopEventName);
        using var limiter = new StepLimiter(options.MaxSteps, options.StepCounterName);
        var safety = new SafetyEngine(blocked, elevation, limiter, stop)
        {
            Mode = options.Mode
        };

        if (elevation.IsCurrentProcessElevated())
        {
            Console.Error.WriteLine("[OpenSpace.Mcp] WARNING: Running as Administrator. Mutating automation is blocked by safety policy.");
        }

        IApprovalRequester approver = ResolveApprover(options);
        IActionLog log = new JsonlActionLog(options.LogFilePath);

        var capture = new WindowsScreenCaptureService(blocked, elevation);
        var input = new Win32InputService();
        var uia = new WindowsUiAutomationService();
        var dispatcher = new McpToolDispatcher(capture, input, uia, safety, approver, log, options);
        var server = new McpStdioServer(dispatcher);

        Console.Error.WriteLine(
            $"[OpenSpace.Mcp] Started mode={options.Mode} capture={(options.ScreenCaptureEnabled ? "enabled" : "disabled")} maxSteps={options.MaxSteps}");

        try
        {
            await server.RunAsync(Console.In, Console.Out, CancellationToken.None).ConfigureAwait(false);
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[OpenSpace.Mcp] Fatal error: {ex.Message}");
            return 1;
        }
        finally
        {
            stop.Dispose();
        }
    }

    private static IApprovalRequester ResolveApprover(McpServerOptions options)
    {
        if (!string.IsNullOrWhiteSpace(options.ApprovalPipeName))
            return new ApprovalPipeClient(options.ApprovalPipeName);

        if (options.InteractiveConsoleApproval)
            return new ConsoleStderrApprovalRequester();

        // Fail-closed: without an explicit approval channel, deny all confirmations.
        return new FailClosedApprovalRequester();
    }

    private static McpServerOptions ParseArgs(string[] args)
    {
        var mode = SafetyMode.Supervised;
        string? pipeName = null;
        string? stopEvent = null;
        string? stepCounter = null;
        var maxSteps = 20;
        var captureEnabled = false;
        var captureOnDemand = false;
        int? monitorIndex = null;
        string? displayName = null;
        long? windowHwnd = null;
        uint? windowProcessId = null;
        var language = "it";
        var provider = "standalone";
        string? logFile = null;
        var interactiveConsole = false;
        var extraBlocked = new List<string>();

        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--mode" when i + 1 < args.Length:
                    mode = args[++i].ToLowerInvariant() switch
                    {
                        "guided" => SafetyMode.Guided,
                        "full" => SafetyMode.FullAccess,
                        _ => SafetyMode.Supervised
                    };
                    break;
                case "--approval-pipe" when i + 1 < args.Length:
                    pipeName = args[++i];
                    break;
                case "--stop-event" when i + 1 < args.Length:
                    stopEvent = args[++i];
                    break;
                case "--step-counter" when i + 1 < args.Length:
                    stepCounter = args[++i];
                    break;
                case "--max-steps" when i + 1 < args.Length && int.TryParse(args[++i], out var n):
                    maxSteps = Math.Clamp(n, 1, 500);
                    break;
                case "--capture-mode" when i + 1 < args.Length:
                    var captureMode = args[++i].ToLowerInvariant();
                    captureOnDemand = captureMode == "on-demand";
                    captureEnabled = captureMode == "enabled" || captureOnDemand;
                    break;
                case "--capture-monitor":
                    if (i + 1 >= args.Length || !int.TryParse(args[++i], out var m) || m < 0)
                        throw new ArgumentException("--capture-monitor requires a non-negative monitor index.");
                    monitorIndex = m;
                    break;
                case "--capture-display":
                    if (i + 1 >= args.Length || string.IsNullOrWhiteSpace(args[i + 1]) || args[i + 1].StartsWith("--", StringComparison.Ordinal))
                        throw new ArgumentException("--capture-display requires a display device name.");
                    displayName = args[++i];
                    break;
                case "--capture-hwnd":
                    if (i + 1 >= args.Length || !long.TryParse(args[++i], out var h) || h <= 0)
                        throw new ArgumentException("--capture-hwnd requires a window handle.");
                    windowHwnd = h;
                    break;
                case "--capture-window-process":
                    if (i + 1 >= args.Length || !uint.TryParse(args[++i], out var p) || p == 0)
                        throw new ArgumentException("--capture-window-process requires a process ID.");
                    windowProcessId = p;
                    break;
                case "--language" when i + 1 < args.Length:
                    language = string.Equals(args[++i], "en", StringComparison.OrdinalIgnoreCase) ? "en" : "it";
                    break;
                case "--provider" when i + 1 < args.Length:
                    provider = args[++i];
                    break;
                case "--log-file" when i + 1 < args.Length:
                    logFile = args[++i];
                    break;
                case "--interactive-console-approval":
                    interactiveConsole = true;
                    break;
                case "--extra-blocked-apps" when i + 1 < args.Length:
                    extraBlocked.AddRange(args[++i].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
                    break;
            }
        }

        if (mode == SafetyMode.FullAccess && (string.IsNullOrWhiteSpace(pipeName) || string.IsNullOrWhiteSpace(stopEvent)))
            throw new ArgumentException("Full access requires an active Open Space desktop session.");
        if (captureOnDemand && mode != SafetyMode.FullAccess)
            throw new ArgumentException("On-demand capture requires a full access desktop session.");
        if ((windowHwnd.HasValue && (monitorIndex.HasValue || displayName is not null)) ||
            (monitorIndex.HasValue && displayName is not null) || (windowProcessId.HasValue && !windowHwnd.HasValue))
            throw new ArgumentException("Select one capture target and pair --capture-window-process with --capture-hwnd.");

        return new McpServerOptions
        {
            Mode = mode,
            ApprovalPipeName = pipeName,
            StopEventName = stopEvent,
            StepCounterName = stepCounter,
            MaxSteps = maxSteps,
            ScreenCaptureEnabled = captureEnabled,
            CaptureOnDemand = captureOnDemand,
            AllowedMonitorIndex = monitorIndex,
            AllowedDisplayName = displayName,
            AllowedWindowHwnd = windowHwnd,
            AllowedWindowProcessId = windowProcessId,
            Language = language,
            ProviderName = provider,
            LogFilePath = logFile,
            InteractiveConsoleApproval = interactiveConsole,
            ExtraBlockedApps = extraBlocked
        };
    }

    private sealed class FailClosedApprovalRequester : IApprovalRequester
    {
        public Task<ApprovalResponseMessage> RequestApprovalAsync(ApprovalRequestMessage request, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ApprovalResponseMessage(request.RequestId, Approved: false, Note: "no_approval_channel_configured"));
    }

    private sealed class ConsoleStderrApprovalRequester : IApprovalRequester
    {
        public Task<ApprovalResponseMessage> RequestApprovalAsync(ApprovalRequestMessage request, CancellationToken cancellationToken = default)
        {
            // Never read from Console.In because stdio is reserved for MCP JSON-RPC.
            // Open a dedicated console input handle (CONIN$) for Phase 0 VM manual verification only.
            Console.Error.WriteLine($"\n[APPROVAL REQUIRED] {request.Action} | {request.TargetDescription} | Risk={request.RiskLevel}");
            if (request.SuspiciousScreenText)
                Console.Error.WriteLine("[WARNING] Suspicious screen text detected (possible prompt injection).");
            Console.Error.Write("Approve? [y/N]: ");
            try
            {
                using var fs = new FileStream("CONIN$", FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var reader = new StreamReader(fs, Encoding.UTF8);
                var answer = reader.ReadLine()?.Trim();
                var approved = string.Equals(answer, "y", StringComparison.OrdinalIgnoreCase) ||
                               string.Equals(answer, "yes", StringComparison.OrdinalIgnoreCase);
                return Task.FromResult(new ApprovalResponseMessage(request.RequestId, approved, Note: "console_prompt"));
            }
            catch
            {
                return Task.FromResult(new ApprovalResponseMessage(request.RequestId, Approved: false, Note: "console_input_unavailable"));
            }
        }
    }
}
