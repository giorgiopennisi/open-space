using OpenSpace.App.Models;
using OpenSpace.App.Services;
using OpenSpace.Providers.Common;
using OpenSpace.Providers.Models;
using OpenSpace.Safety;
using Xunit;

namespace OpenSpace.Tests;

public sealed class DesktopAccessTests
{
    [Theory]
    [InlineData(SafetyMode.FullAccess, "never", "danger-full-access", "bypassPermissions", true)]
    [InlineData(SafetyMode.Guided, "on-request", "workspace-write", "default", false)]
    [InlineData(SafetyMode.Supervised, "on-request", "workspace-write", "default", false)]
    public void SessionConfiguration_MatchesAllThreeProviders(SafetyMode mode, string approval, string sandbox, string claude, bool full)
    {
        var access = new ProviderAccess(mode);
        Assert.Equal(approval, access.CodexApproval);
        Assert.Equal(sandbox, access.CodexSandbox);
        Assert.Equal(claude, access.ClaudePermission);
        Assert.Equal(full, access.GoogleArguments(false).Contains("--dangerously-skip-permissions"));
        Assert.Contains("--disable-telemetry", access.GoogleArguments(true));
        Assert.DoesNotContain("--disable-telemetry", access.GoogleArguments(false));
    }

    [Fact]
    public void DesktopDefaults_MigrateV1AndRetainExplicitChoices()
    {
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.json");
        try
        {
            var service = new AppSettingsService(path);
            Assert.Equal(SafetyMode.FullAccess, service.Load().SafetyMode);
            File.WriteAllText(path, """{"Language":"en","MaxSteps":34,"SafetyMode":0,"PreferredProvider":1}""");
            var settings = service.Load();
            Assert.Equal(SafetyMode.FullAccess, settings.SafetyMode);
            Assert.Equal(ProviderKind.CodexAppServer, settings.PreferredProvider);
            Assert.Equal("en", settings.Language);
            Assert.Equal(34, settings.MaxSteps);
            settings.SafetyMode = SafetyMode.Supervised;
            settings.ScreenOnDemand = false;
            settings.Theme = "dark";
            settings.SelectedModels[ProviderKind.CodexAppServer] = "test-model";
            service.Save(settings);
            var reloaded = service.Load();
            Assert.Equal(SafetyMode.Supervised, reloaded.SafetyMode);
            Assert.False(reloaded.ScreenOnDemand);
            Assert.Equal("dark", reloaded.Theme);
            Assert.Equal("test-model", reloaded.SelectedModels[ProviderKind.CodexAppServer]);
            File.WriteAllText(path, """{"DesktopAccess":99}""");
            Assert.Equal(SafetyMode.Supervised, service.Load().SafetyMode);
            File.WriteAllText(path, "{");
            Assert.Equal(SafetyMode.Supervised, service.Load().SafetyMode);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void OnDemand_RequiresFullAccessAndAnAvailableTarget()
    {
        var target = new CaptureTargetChoice("Display 1", false, MonitorIndex: 0);
        var settings = new AppSettings();
        Assert.True(OpenSpaceOrchestrator.OnDemand(settings, target));
        Assert.False(OpenSpaceOrchestrator.OnDemand(settings, null));
        Assert.False(OpenSpaceOrchestrator.OnDemand(settings, target with { IsBlocked = true }));
        settings.ScreenOnDemand = false;
        Assert.False(OpenSpaceOrchestrator.OnDemand(settings, target));
        settings.ScreenOnDemand = true;
        settings.SafetyMode = SafetyMode.Supervised;
        Assert.False(OpenSpaceOrchestrator.OnDemand(settings, target));
    }

    [Fact]
    public void FullAccess_PreservesHardStopsAndDoesNotPrompt()
    {
        var elevation = new FakeElevationDetector();
        var engine = new SafetyEngine(elevationDetector: elevation) { Mode = SafetyMode.FullAccess };
        var action = new ActionRequest { Action = ActionType.TypeText, ProcessName = "notepad" };
        foreach (var type in Enum.GetValues<ActionType>())
        {
            var request = action with { Action = type, IsScreenCaptureAllowed = true, TargetDescription = "notepad.exe" };
            Assert.Equal(DecisionOutcome.Allow, engine.Evaluate(request).Outcome);
        }
        Assert.Equal(DecisionOutcome.Deny, engine.Evaluate(action with { IsPasswordField = true }).Outcome);
        Assert.Equal(DecisionOutcome.Deny, engine.Evaluate(action with { ProcessName = "keepass" }).Outcome);
        Assert.Equal(DecisionOutcome.Deny, engine.Evaluate(action with { ContainsSuspiciousScreenText = true }).Outcome);
        Assert.Equal(DecisionOutcome.Deny, engine.Evaluate(action with { Action = ActionType.CaptureScreen }).Outcome);
        elevation.UacActive = true;
        Assert.Equal(DecisionOutcome.EmergencyStop, engine.Evaluate(action).Outcome);
        elevation.UacActive = false;
        engine.EmergencyStop.Trigger("STOP");
        Assert.Equal(DecisionOutcome.EmergencyStop, engine.Evaluate(action).Outcome);
    }

    [Fact]
    public void ActivityLog_CombinesSearchAndOutcome()
    {
        var row = new ActionLogEntry(DateTimeOffset.UtcNow, "open_app", "calc.exe", "automatic", "Medium", "ok", "Google");
        Assert.True(ActivityRow.Matches(row, "CALC", false));
        Assert.True(ActivityRow.Matches(row, "google", false));
        Assert.False(ActivityRow.Matches(row, "calc", true));
        Assert.False(ActivityRow.Matches(row, "notepad", false));
        Assert.True(ActivityRow.Matches(row with { Outcome = "denied" }, "calc", true));
    }
}
