using System.ComponentModel;
using System.Runtime.CompilerServices;
using OpenSpace.Providers.Models;
using OpenSpace.Safety;

namespace OpenSpace.App.Models;

/// <summary>
/// Non-secret user preferences persisted locally.
/// NEVER stores tokens, auth codes, API keys, or screenshots.
/// </summary>
public sealed class AppSettings
{
    public string Language { get; set; } = "it";
    public ProviderKind PreferredProvider { get; set; } = ProviderKind.GoogleAntigravity;
    // v1 wrote a SafetyMode value but always reset it on startup. Persist the v2 choice separately.
    [System.Text.Json.Serialization.JsonPropertyName("DesktopAccess")]
    public SafetyMode SafetyMode { get; set; } = SafetyMode.FullAccess;
    public bool ScreenOnDemand { get; set; } = true;
    public string Theme { get; set; } = "system";
    public Dictionary<ProviderKind, string> SelectedModels { get; set; } = [];
    public int MaxSteps { get; set; } = 20;
    public bool DisableAgyTelemetry { get; set; } = true;
    public List<string> ExtraBlockedApps { get; set; } = [];
    public string WorkingDirectory { get; set; } = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
}

public sealed class ChatMessageItem : INotifyPropertyChanged
{
    private string _text;

    public string RoleLabel { get; }
    public string TimestampText { get; }
    public string AccentHex { get; }
    public string CopyLabel { get; init; } = string.Empty;

    public string Text
    {
        get => _text;
        set
        {
            if (_text != value)
            {
                _text = value;
                OnPropertyChanged();
            }
        }
    }

    public ChatMessageItem(string roleLabel, string text, string accentHex = "#0078D4")
    {
        RoleLabel = roleLabel;
        _text = text;
        AccentHex = accentHex;
        TimestampText = DateTime.Now.ToString("HH:mm:ss");
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public sealed record CaptureTargetChoice(
    string DisplayLabel,
    bool IsWindow,
    int? MonitorIndex = null,
    long? WindowHwnd = null,
    bool IsBlocked = false,
    string? MonitorDeviceName = null,
    uint? WindowProcessId = null)
{
    public override string ToString() => DisplayLabel;
}

public sealed record ActivityRow(ActionLogEntry Entry)
{
    public string Heading => $"{Entry.TimestampUtc.ToLocalTime():g}   ·   {Entry.Action}";
    public string Outcome => Entry.Outcome;
    public string Target => Entry.Target;
    public string Description => string.Join("   ·   ", new[] { Entry.Provider, Entry.Risk, Entry.Decision, Entry.Details }
        .Where(value => !string.IsNullOrEmpty(value)));

    public static bool Matches(ActionLogEntry entry, string query, bool issuesOnly) =>
        (!issuesOnly || entry.Outcome != "ok") &&
        (query.Length == 0 || new[] { entry.Target, entry.Action, entry.Provider, entry.Outcome, entry.Details, entry.Decision, entry.Risk }
            .Any(value => value?.Contains(query, StringComparison.OrdinalIgnoreCase) == true));
}
