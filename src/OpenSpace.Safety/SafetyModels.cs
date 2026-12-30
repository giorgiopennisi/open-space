namespace OpenSpace.Safety;

/// <summary>
/// Execution safety modes for Open Space.
/// Standalone MCP defaults to Supervised. The desktop host selects its own policy.
/// </summary>
public enum SafetyMode
{
    /// <summary>
    /// Every mutating action and every native agent approval requires explicit user confirmation.
    /// </summary>
    Supervised = 0,

    /// <summary>
    /// High-risk actions, open_app, hotkeys, and text typing still require explicit confirmation;
    /// blocked apps, password fields, and elevated/UAC windows remain unconditionally blocked.
    /// </summary>
    Guided = 1,

    /// <summary>Automatic execution during an active desktop turn, under the Windows user's rights.</summary>
    FullAccess = 2
}

public enum ActionType
{
    ListTargets,
    ListWindows,
    CaptureScreen,
    CaptureWindow,
    GetUiTree,
    MoveMouse,
    Click,
    DoubleClick,
    RightClick,
    Drag,
    TypeText,
    PressHotkey,
    Scroll,
    OpenApp,
    AgentFileChange,
    AgentCommandExecution,
    AgentPermission
}

public enum RiskLevel
{
    Low,
    Medium,
    High,
    Critical
}

public enum DecisionOutcome
{
    Allow,
    RequireConfirmation,
    Deny,
    EmergencyStop
}

public sealed record ActionRequest
{
    public required ActionType Action { get; init; }
    public string TargetDescription { get; init; } = string.Empty;
    public string? ProcessName { get; init; }
    public string? ExecutablePath { get; init; }
    public string? WindowTitle { get; init; }
    public string? WindowClassName { get; init; }
    public string? TextPayload { get; init; }
    public string? Hotkey { get; init; }
    public string? CommandLine { get; init; }
    public int? X { get; init; }
    public int? Y { get; init; }
    public bool IsWindowElevated { get; init; }
    public bool IsPasswordField { get; init; }
    public bool IsScreenCaptureAllowed { get; init; }
    public bool ContainsSuspiciousScreenText { get; init; }

    public bool IsMutating => Action is
        ActionType.MoveMouse or
        ActionType.Click or
        ActionType.DoubleClick or
        ActionType.RightClick or
        ActionType.Drag or
        ActionType.TypeText or
        ActionType.PressHotkey or
        ActionType.Scroll or
        ActionType.OpenApp or
        ActionType.AgentFileChange or
        ActionType.AgentCommandExecution or
        ActionType.AgentPermission;

    public bool RequiresScreenPermission => Action is
        ActionType.CaptureScreen or
        ActionType.CaptureWindow or
        ActionType.GetUiTree;
}

public sealed record SafetyDecision(
    DecisionOutcome Outcome,
    RiskLevel Risk,
    string ReasonCode,
    string ReasonIt,
    string ReasonEn,
    string? MatchedRule = null)
{
    public string GetReason(string language) =>
        string.Equals(language, "en", StringComparison.OrdinalIgnoreCase) ? ReasonEn : ReasonIt;

    public static SafetyDecision Allow(string code, string it, string en, RiskLevel risk = RiskLevel.Low) =>
        new(DecisionOutcome.Allow, risk, code, it, en);

    public static SafetyDecision Confirm(string code, string it, string en, RiskLevel risk = RiskLevel.Medium, string? rule = null) =>
        new(DecisionOutcome.RequireConfirmation, risk, code, it, en, rule);

    public static SafetyDecision Deny(string code, string it, string en, RiskLevel risk = RiskLevel.High, string? rule = null) =>
        new(DecisionOutcome.Deny, risk, code, it, en, rule);

    public static SafetyDecision Stop(string code, string it, string en, string? rule = null) =>
        new(DecisionOutcome.EmergencyStop, RiskLevel.Critical, code, it, en, rule);
}
