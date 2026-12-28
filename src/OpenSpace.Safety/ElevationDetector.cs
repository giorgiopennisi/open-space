using System.Diagnostics;
using System.Runtime.InteropServices;

namespace OpenSpace.Safety;

public interface IElevationDetector
{
    bool IsCurrentProcessElevated();
    bool IsWindowElevated(IntPtr hwnd);
    bool IsUacPromptActive();
    bool IsWindowAdministratorByTitle(string? title);
}

/// <summary>
/// Detects UAC prompts, elevated target windows, and whether Open Space itself
/// was accidentally launched as Administrator. Fail-safe on access denied.
/// </summary>
public sealed class WindowsElevationDetector : IElevationDetector
{
    private const uint TokenQuery = 0x0008;
    private const int TokenElevationInfoClass = 20;
    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const int ErrorAccessDenied = 5;

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool OpenProcessToken(IntPtr processHandle, uint desiredAccess, out IntPtr tokenHandle);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool GetTokenInformation(
        IntPtr tokenHandle,
        int tokenInformationClass,
        out int tokenInformation,
        int tokenInformationLength,
        out int returnLength);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint desiredAccess, bool inheritHandle, uint processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    public bool IsCurrentProcessElevated()
    {
        if (!OperatingSystem.IsWindows())
            return false;

        using var current = Process.GetCurrentProcess();
        return IsProcessHandleElevated(current.Handle);
    }

    public bool IsWindowElevated(IntPtr hwnd)
    {
        if (!OperatingSystem.IsWindows() || hwnd == IntPtr.Zero)
            return false;

        _ = GetWindowThreadProcessId(hwnd, out var pid);
        if (pid == 0)
            return false;

        var hProcess = OpenProcess(ProcessQueryLimitedInformation, false, pid);
        if (hProcess == IntPtr.Zero)
        {
            var err = Marshal.GetLastWin32Error();
            // Fail-safe: if a non-elevated Open Space cannot inspect a window's process,
            // treat it as potentially elevated/protected and stop.
            return err == ErrorAccessDenied;
        }

        try
        {
            return IsProcessHandleElevated(hProcess);
        }
        finally
        {
            CloseHandle(hProcess);
        }
    }

    public bool IsUacPromptActive()
    {
        if (!OperatingSystem.IsWindows())
            return false;

        try
        {
            var consent = Process.GetProcessesByName("consent");
            var active = consent.Length > 0;
            foreach (var p in consent)
                p.Dispose();
            return active;
        }
        catch
        {
            return false;
        }
    }

    public bool IsWindowAdministratorByTitle(string? title)
    {
        if (string.IsNullOrWhiteSpace(title))
            return false;

        return title.Contains("Administrator:", StringComparison.OrdinalIgnoreCase) ||
               title.Contains("Amministratore:", StringComparison.OrdinalIgnoreCase) ||
               title.Contains("(Administrator)", StringComparison.OrdinalIgnoreCase) ||
               title.Contains("(Amministratore)", StringComparison.OrdinalIgnoreCase) ||
               title.Contains("User Account Control", StringComparison.OrdinalIgnoreCase) ||
               title.Contains("Controllo dell'account utente", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsProcessHandleElevated(IntPtr processHandle)
    {
        if (!OpenProcessToken(processHandle, TokenQuery, out var token))
        {
            var err = Marshal.GetLastWin32Error();
            return err == ErrorAccessDenied;
        }

        try
        {
            if (GetTokenInformation(token, TokenElevationInfoClass, out var elevated, sizeof(int), out _))
                return elevated != 0;
            return false;
        }
        finally
        {
            CloseHandle(token);
        }
    }
}
