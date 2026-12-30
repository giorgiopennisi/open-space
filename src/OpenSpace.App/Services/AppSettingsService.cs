using System.Text.Json;
using OpenSpace.App.Models;
using OpenSpace.Providers.Models;
using OpenSpace.Safety;

namespace OpenSpace.App.Services;

public sealed class AppSettingsService
{
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    public string SettingsPath { get; }

    public AppSettingsService(string? customPath = null)
    {
        SettingsPath = customPath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "OpenSpace",
            "settings.json");
    }

    public AppSettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                var json = File.ReadAllText(SettingsPath);
                var parsed = JsonSerializer.Deserialize<AppSettings>(json, JsonOpts);
                if (parsed is not null)
                {
                    parsed.MaxSteps = Math.Clamp(parsed.MaxSteps, 1, 500);
                    parsed.Language = string.Equals(parsed.Language, "en", StringComparison.OrdinalIgnoreCase) ? "en" : "it";
                    parsed.PreferredProvider = Enum.IsDefined(parsed.PreferredProvider) ? parsed.PreferredProvider : ProviderKind.GoogleAntigravity;
                    if (!Enum.IsDefined(parsed.SafetyMode))
                        parsed.SafetyMode = SafetyMode.Supervised;
                    if (parsed.Theme is not ("light" or "dark"))
                        parsed.Theme = "system";
                    parsed.SelectedModels ??= [];
                    parsed.ExtraBlockedApps ??= [];
                    if (string.IsNullOrWhiteSpace(parsed.WorkingDirectory))
                        parsed.WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                    return parsed;
                }
            }
        }
        catch
        {
            return new AppSettings { SafetyMode = SafetyMode.Supervised };
        }
        return new AppSettings();
    }

    public void Save(AppSettings settings)
    {
        try
        {
            var dir = Path.GetDirectoryName(SettingsPath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            settings.MaxSteps = Math.Clamp(settings.MaxSteps, 1, 500);
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(settings, JsonOpts));
        }
        catch
        {
            // Non-fatal
        }
    }
}
