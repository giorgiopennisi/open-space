namespace OpenSpace.Providers.Models;

public enum ProviderKind
{
    GoogleAntigravity,
    CodexAppServer,
    ClaudeCode
}

public enum ProviderStatus
{
    NotInstalled,
    NeedsSignIn,
    WaitingForCode,
    Ready,
    ComplianceBlocked,
    Error
}

public sealed record AgentModelInfo(
    string Id,
    string DisplayName,
    bool IsDefault = false,
    string? Description = null);

public sealed record ProviderDetectionResult(
    ProviderKind Kind,
    bool IsInstalled,
    string? ExecutablePath,
    string? VersionText,
    ProviderStatus Status,
    string StatusMessage);

public sealed record McpServerLaunchConfig(
    string Name,
    string Command,
    IReadOnlyList<string> Arguments);

public sealed record ProviderSessionOptions
{
    public required string WorkingDirectory { get; init; }
    public string? ModelId { get; init; }
    public bool DisableTelemetry { get; init; } = true;
    public bool AnthropicComplianceAcknowledged { get; init; } = false;
    public McpServerLaunchConfig? McpServer { get; init; }
}

public sealed record AgentApprovalRequest(
    string RequestId,
    ProviderKind Provider,
    string Kind,
    string Title,
    string Details,
    IReadOnlyList<string> Options);

public sealed record AgentApprovalResponse(
    string RequestId,
    bool Approved,
    string? SelectedOption = null,
    bool CancelTurn = false);

public abstract record ProviderEvent(DateTimeOffset TimestampUtc);
public sealed record TextDeltaEvent(string Text, bool IsThought = false) : ProviderEvent(DateTimeOffset.UtcNow);
public sealed record StatusEvent(ProviderStatus Status, string Message) : ProviderEvent(DateTimeOffset.UtcNow);
public sealed record LoginUrlEvent(string Url, string Instructions) : ProviderEvent(DateTimeOffset.UtcNow);
public sealed record ApprovalRequestedEvent(AgentApprovalRequest Request) : ProviderEvent(DateTimeOffset.UtcNow);
public sealed record ToolCallEvent(string ToolName, string Status, string? Summary = null) : ProviderEvent(DateTimeOffset.UtcNow);
public sealed record UsageEvent(long EstimatedTokens, string? QuotaNote = null) : ProviderEvent(DateTimeOffset.UtcNow);
public sealed record TurnCompletedEvent(string? FinalText = null) : ProviderEvent(DateTimeOffset.UtcNow);
public sealed record ProviderErrorEvent(string Message) : ProviderEvent(DateTimeOffset.UtcNow);

public interface IAgentProvider : IAsyncDisposable
{
    ProviderKind Kind { get; }
    string DisplayName { get; }
    bool IsSessionActive { get; }
    event EventHandler<ProviderEvent>? EventReceived;

    Task<ProviderDetectionResult> DetectAsync(CancellationToken ct = default);
    string GetInstallInstructions(string language);
    Task StartLoginAsync(CancellationToken ct = default);
    Task SubmitLoginCodeAsync(string code, CancellationToken ct = default);
    Task<IReadOnlyList<AgentModelInfo>> ListModelsAsync(CancellationToken ct = default);
    Task StartSessionAsync(ProviderSessionOptions options, CancellationToken ct = default);
    Task SendPromptAsync(string prompt, CancellationToken ct = default);
    Task SteerAsync(string correction, CancellationToken ct = default);
    Task InterruptAsync(CancellationToken ct = default);
    Task ResolveApprovalAsync(AgentApprovalResponse response, CancellationToken ct = default);
    Task StopSessionAsync(CancellationToken ct = default);
}
