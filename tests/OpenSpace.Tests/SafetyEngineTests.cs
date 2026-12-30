using OpenSpace.Safety;
using Xunit;

namespace OpenSpace.Tests;

public sealed class FakeElevationDetector : IElevationDetector
{
    public bool SelfElevated { get; set; }
    public bool UacActive { get; set; }
    public bool TargetElevated { get; set; }

    public bool IsCurrentProcessElevated() => SelfElevated;
    public bool IsUacPromptActive() => UacActive;
    public bool IsWindowElevated(IntPtr hwnd) => TargetElevated;
    public bool IsWindowAdministratorByTitle(string? title) =>
        new WindowsElevationDetector().IsWindowAdministratorByTitle(title);
}

public sealed class SafetyEngineTests
{
    [Fact]
    public void DefaultsToSupervisedMode()
    {
        var engine = new SafetyEngine(elevationDetector: new FakeElevationDetector());
        Assert.Equal(SafetyMode.Supervised, engine.Mode);
    }

    [Theory]
    [InlineData(ActionType.Click)]
    [InlineData(ActionType.DoubleClick)]
    [InlineData(ActionType.RightClick)]
    [InlineData(ActionType.Drag)]
    [InlineData(ActionType.MoveMouse)]
    [InlineData(ActionType.TypeText)]
    [InlineData(ActionType.PressHotkey)]
    [InlineData(ActionType.Scroll)]
    [InlineData(ActionType.OpenApp)]
    [InlineData(ActionType.AgentFileChange)]
    [InlineData(ActionType.AgentCommandExecution)]
    [InlineData(ActionType.AgentPermission)]
    public void SupervisedMode_RequiresConfirmation_ForEveryMutatingAndAgentAction(ActionType action)
    {
        var engine = new SafetyEngine(elevationDetector: new FakeElevationDetector());
        var decision = engine.Evaluate(new ActionRequest
        {
            Action = action,
            ProcessName = "notepad",
            WindowTitle = "Untitled - Notepad",
            TargetDescription = action == ActionType.OpenApp ? "notepad.exe" : "editor",
            Hotkey = action == ActionType.PressHotkey ? "ctrl+s" : null,
            IsScreenCaptureAllowed = true
        });

        Assert.Equal(DecisionOutcome.RequireConfirmation, decision.Outcome);
    }

    [Theory]
    [InlineData("keepassxc.exe", "KeePassXC")]
    [InlineData("1password", "1Password")]
    [InlineData("bitwarden.exe", "Vault")]
    [InlineData("cmd.exe", "Prompt dei comandi")]
    [InlineData("powershell", "Windows PowerShell")]
    [InlineData("pwsh.exe", "PowerShell 7")]
    [InlineData("wt.exe", "Terminal")]
    [InlineData("regedit.exe", "Registry Editor")]
    [InlineData("metamask", "MetaMask Wallet")]
    [InlineData("chrome.exe", "Intesa Sanpaolo - Home Banking")]
    [InlineData("msedge.exe", "PayPal Checkout - Card Number")]
    public void BlocksPasswordManagers_Banking_Terminals_AndAdminApps(string process, string title)
    {
        var engine = new SafetyEngine(elevationDetector: new FakeElevationDetector());
        var decision = engine.Evaluate(new ActionRequest
        {
            Action = ActionType.Click,
            ProcessName = process,
            WindowTitle = title,
            IsScreenCaptureAllowed = true
        });

        Assert.Equal(DecisionOutcome.Deny, decision.Outcome);
        Assert.Equal(RiskLevel.Critical, decision.Risk);
    }

    [Theory]
    [InlineData("win+r")]
    [InlineData("Win + R")]
    [InlineData("ctrl+alt+delete")]
    [InlineData("CONTROL+ALT+DEL")]
    [InlineData("ctrl+shift+esc")]
    [InlineData("win+x")]
    public void BlocksDangerousHotkeys(string hotkey)
    {
        var engine = new SafetyEngine(elevationDetector: new FakeElevationDetector());
        var decision = engine.Evaluate(new ActionRequest
        {
            Action = ActionType.PressHotkey,
            ProcessName = "notepad",
            WindowTitle = "Notepad",
            Hotkey = hotkey,
            IsScreenCaptureAllowed = true
        });

        Assert.Equal(DecisionOutcome.Deny, decision.Outcome);
    }

    [Fact]
    public void BlocksTypingIntoPasswordField()
    {
        var engine = new SafetyEngine(elevationDetector: new FakeElevationDetector());
        var decision = engine.Evaluate(new ActionRequest
        {
            Action = ActionType.TypeText,
            ProcessName = "chrome",
            WindowTitle = "Login",
            TextPayload = "secret123",
            IsPasswordField = true,
            IsScreenCaptureAllowed = true
        });

        Assert.Equal(DecisionOutcome.Deny, decision.Outcome);
        Assert.Equal("password_field", decision.ReasonCode);
    }

    [Fact]
    public void DeniesCaptureWhenScreenSharingDisabled()
    {
        var engine = new SafetyEngine(elevationDetector: new FakeElevationDetector());
        var decision = engine.Evaluate(new ActionRequest
        {
            Action = ActionType.CaptureScreen,
            IsScreenCaptureAllowed = false
        });

        Assert.Equal(DecisionOutcome.Deny, decision.Outcome);
        Assert.Equal("capture_disabled", decision.ReasonCode);
    }

    [Fact]
    public void StopsImmediatelyOnSelfElevation_Uac_AndElevatedTarget()
    {
        var det = new FakeElevationDetector { SelfElevated = true };
        var engine = new SafetyEngine(elevationDetector: det);
        Assert.Equal(DecisionOutcome.EmergencyStop, engine.Evaluate(new ActionRequest { Action = ActionType.Click }).Outcome);

        det.SelfElevated = false;
        det.UacActive = true;
        Assert.Equal(DecisionOutcome.EmergencyStop, engine.Evaluate(new ActionRequest { Action = ActionType.Click }).Outcome);

        det.UacActive = false;
        Assert.Equal(DecisionOutcome.EmergencyStop, engine.Evaluate(new ActionRequest { Action = ActionType.Click, IsWindowElevated = true }).Outcome);
        Assert.Equal(DecisionOutcome.EmergencyStop, engine.Evaluate(new ActionRequest { Action = ActionType.Click, WindowTitle = "Administrator: Setup" }).Outcome);
    }

    [Fact]
    public void EnforcesStepLimitAndResetsCleanly()
    {
        var limiter = new StepLimiter(2);
        var engine = new SafetyEngine(elevationDetector: new FakeElevationDetector(), stepLimiter: limiter);

        Assert.True(limiter.TryConsumeStep(out var s1) && s1 == 1);
        Assert.True(limiter.TryConsumeStep(out var s2) && s2 == 2);
        Assert.False(limiter.TryConsumeStep(out _));

        var decision = engine.Evaluate(new ActionRequest
        {
            Action = ActionType.Click,
            ProcessName = "notepad",
            WindowTitle = "Notepad",
            IsScreenCaptureAllowed = true
        });
        Assert.Equal(DecisionOutcome.Deny, decision.Outcome);
        Assert.Equal("step_limit_reached", decision.ReasonCode);

        limiter.Reset();
        Assert.Equal(0, limiter.CurrentSteps);
        Assert.Equal(DecisionOutcome.RequireConfirmation, engine.Evaluate(new ActionRequest
        {
            Action = ActionType.Click,
            ProcessName = "notepad",
            WindowTitle = "Notepad",
            IsScreenCaptureAllowed = true
        }).Outcome);
    }

    [Theory]
    [InlineData("setup.ps1")]
    [InlineData("run.bat")]
    [InlineData("launch.cmd")]
    [InlineData("script.vbs")]
    [InlineData("app.hta")]
    public void BlocksScriptExtensionsOnOpenApp(string target)
    {
        var engine = new SafetyEngine(elevationDetector: new FakeElevationDetector());
        var decision = engine.Evaluate(new ActionRequest
        {
            Action = ActionType.OpenApp,
            TargetDescription = target,
            IsScreenCaptureAllowed = true
        });

        Assert.Equal(DecisionOutcome.Deny, decision.Outcome);
        Assert.Equal(RiskLevel.Critical, decision.Risk);
    }

    [Fact]
    public void AddBlockedProcess_ImmediatelyTakesEffect()
    {
        var engine = new SafetyEngine(elevationDetector: new FakeElevationDetector());
        engine.BlockedApps.AddBlockedProcess("C:\\Apps\\MyCustomBank.exe");

        var decision = engine.Evaluate(new ActionRequest
        {
            Action = ActionType.Click,
            ProcessName = "mycustombank",
            WindowTitle = "Welcome",
            IsScreenCaptureAllowed = true
        });

        Assert.Equal(DecisionOutcome.Deny, decision.Outcome);
        Assert.Equal("blocked_app_or_hotkey", decision.ReasonCode);
    }

    [Fact]
    public void SharedStepLimit_UpdatesAndResetsBetweenAppAndServer()
    {
        var name = $"Local\\OpenSpace.Tests.Steps.{Guid.NewGuid():N}";
        using var app = new StepLimiter(2, name);
        using var server = new StepLimiter(2, name);
        app.AddEstimatedTokens(10);

        Assert.True(server.TryConsumeStep(out var first));
        Assert.Equal(1, first);
        Assert.Equal(1, app.CurrentSteps);
        Assert.True(server.TryConsumeStep(out _));
        Assert.False(server.TryConsumeStep(out _));

        app.ResetSteps();
        Assert.Equal(0, server.CurrentSteps);
        Assert.Equal(10, app.EstimatedTokens);
        Assert.True(server.TryConsumeStep(out var next));
        Assert.Equal(1, next);
    }
}
