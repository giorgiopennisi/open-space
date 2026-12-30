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
    public SafetyMode SafetyMode { get; set; } = SafetyMode.Supervised;
    public int MaxSteps { get; set; } = 20;
    public bool DisableAgyTelemetry { get; set; } = true;
    public bool AnthropicComplianceAcknowledged { get; set; } = false;
    public List<string> ExtraBlockedApps { get; set; } = [];
    public string WorkingDirectory { get; set; } = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
}

public sealed class ChatMessageItem : INotifyPropertyChanged
{
    private string _text;

    public string RoleLabel { get; }
    public string TimestampText { get; }
    public string AccentHex { get; }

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
