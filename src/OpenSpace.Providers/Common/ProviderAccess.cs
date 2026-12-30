using OpenSpace.Safety;

namespace OpenSpace.Providers.Common;

/// <summary>Session-only CLI policy. No changes to the provider's account or global configuration.</summary>
public readonly record struct ProviderAccess(SafetyMode Mode)
{
    public bool Full => Mode == SafetyMode.FullAccess;
    public string CodexApproval => Full ? "never" : "on-request";
    public string CodexSandbox => Full ? "danger-full-access" : "workspace-write";
    public string ClaudePermission => Full ? "bypassPermissions" : "default";

    public IEnumerable<string> GoogleArguments(bool disableTelemetry)
    {
        yield return "acp";
        yield return "--stdio";
        if (disableTelemetry)
            yield return "--disable-telemetry";
        if (Full)
            yield return "--dangerously-skip-permissions";
    }
}
