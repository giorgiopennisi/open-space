using System.Diagnostics;
using OpenSpace.Providers.Models;

namespace OpenSpace.Providers.Discovery;

/// <summary>
/// Locates unmodified official provider executables on PATH and standard vendor directories.
/// Never reads tokens, OAuth files, or credential stores.
/// </summary>
public static class OfficialCliLocator
{
    public static string? FindExecutable(ProviderKind kind)
    {
        var (exeName, candidates) = kind switch
        {
            ProviderKind.GoogleAntigravity => ("agy.exe", GetAgyCandidates()),
            ProviderKind.CodexAppServer => ("codex.exe", GetCodexCandidates()),
            ProviderKind.ClaudeCode => ("claude.exe", GetClaudeCandidates()),
            _ => (string.Empty, Array.Empty<string>())
        };

        foreach (var path in candidates)
        {
            if (File.Exists(path))
                return path;
        }

        return FindOnPath(exeName);
    }

    public static async Task<(int ExitCode, string StdOut, string StdErr)> RunShortCommandAsync(
        string executable,
        string arguments,
        TimeSpan timeout,
        CancellationToken ct = default)
    {
        var psi = new ProcessStartInfo
        {
            FileName = executable,
            Arguments = arguments,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException($"Failed to launch {executable}");
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);

        var outTask = proc.StandardOutput.ReadToEndAsync(cts.Token);
        var errTask = proc.StandardError.ReadToEndAsync(cts.Token);

        try
        {
            await proc.WaitForExitAsync(cts.Token).ConfigureAwait(false);
            return (proc.ExitCode, await outTask.ConfigureAwait(false), await errTask.ConfigureAwait(false));
        }
        catch (OperationCanceledException)
        {
            try { proc.Kill(entireProcessTree: true); } catch { }
            ct.ThrowIfCancellationRequested();
            return (-1, string.Empty, "Timed out");
        }
    }

    private static string[] GetAgyCandidates()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return
        [
            Path.Combine(local, "agy", "bin", "agy.exe"),
            Path.Combine(local, "Programs", "Antigravity", "agy.exe"),
            Path.Combine(local, "Programs", "antigravity", "bin", "agy.exe")
        ];
    }

    private static string[] GetCodexCandidates()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return
        [
            Path.Combine(local, "Programs", "OpenAI", "Codex", "bin", "codex.exe"),
            Path.Combine(local, "OpenAI", "Codex", "bin", "codex.exe")
        ];
    }

    private static string[] GetClaudeCandidates()
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return
        [
            Path.Combine(profile, ".local", "bin", "claude.exe"),
            Path.Combine(local, "Programs", "Claude", "claude.exe")
        ];
    }

    private static string? FindOnPath(string exeName)
    {
        if (string.IsNullOrWhiteSpace(exeName))
            return null;

        var pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(pathEnv))
            return null;

        foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            try
            {
                var location = dir.Trim('"');
                if (!Path.IsPathFullyQualified(location))
                    continue;
                var candidate = Path.Combine(location, exeName);
                if (File.Exists(candidate))
                    return candidate;
            }
            catch
            {
                // Ignore invalid PATH segments
            }
        }
        return null;
    }
}
