using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using OpenSpace.App.Models;
using OpenSpace.Safety;

namespace OpenSpace.App.Services;

public static class DisplayTargetEnumerator
{
    public static IReadOnlyList<CaptureTargetChoice> ListTargets(BlockedAppsPolicy blockedApps)
    {
        var items = new List<CaptureTargetChoice>();
        var idx = 0;

        bool MonitorProc(nint hMon, nint hdc, ref Rect rect, nint data)
        {
            var mi = new MonitorInfoEx { cbSize = Marshal.SizeOf<MonitorInfoEx>() };
            if (GetMonitorInfo(hMon, ref mi))
            {
                var w = mi.rcMonitor.Right - mi.rcMonitor.Left;
                var h = mi.rcMonitor.Bottom - mi.rcMonitor.Top;
                var prim = (mi.dwFlags & 1) != 0 ? " ★" : "";
                items.Add(new CaptureTargetChoice(
                    $"[Display {idx}]{prim} {mi.szDevice} ({w}x{h})",
                    IsWindow: false,
                    MonitorIndex: idx,
                    MonitorDeviceName: mi.szDevice));
                idx++;
            }
            return true;
        }

        EnumDisplayMonitors(0, 0, MonitorProc, 0);

        bool WinProc(nint hwnd, nint lParam)
        {
            if (!IsWindowVisible(hwnd))
                return true;

            var len = GetWindowTextLength(hwnd);
            if (len <= 0)
                return true;

            var sb = new StringBuilder(len + 2);
            _ = GetWindowText(hwnd, sb, sb.Capacity);
            var title = sb.ToString();
            if (string.IsNullOrWhiteSpace(title))
                return true;

            if (!GetWindowRect(hwnd, out var rect) || rect.Right - rect.Left < 40 || rect.Bottom - rect.Top < 40)
                return true;

            _ = GetWindowThreadProcessId(hwnd, out var pid);
            if (pid == 0)
                return true;
            string procName = string.Empty;
            try
            {
                using var proc = Process.GetProcessById((int)pid);
                procName = proc.ProcessName;
            }
            catch { }

            var (blocked, _, _) = blockedApps.Evaluate(new ActionRequest
            {
                Action = ActionType.ListWindows,
                ProcessName = procName,
                WindowTitle = title
            });

            if (blocked)
                return true; // Do not offer blocked apps in the capture target selector.

            items.Add(new CaptureTargetChoice(
                $"[Window] {title} ({procName})",
                IsWindow: true,
                WindowHwnd: hwnd.ToInt64(),
                WindowProcessId: pid));
            return true;
        }

        EnumWindows(WinProc, 0);
        return items;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left; public int Top; public int Right; public int Bottom; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MonitorInfoEx
    {
        public int cbSize;
        public Rect rcMonitor;
        public Rect rcWork;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string szDevice;
    }

    private delegate bool MonitorEnumProc(nint hMonitor, nint hdcMonitor, ref Rect lprcMonitor, nint dwData);
    private delegate bool EnumWindowsProc(nint hwnd, nint lParam);

    [DllImport("user32.dll")] private static extern bool EnumDisplayMonitors(nint hdc, nint lprcClip, MonitorEnumProc lpfnEnum, nint dwData);
    [DllImport("user32.dll", CharSet = CharSet.Auto)] private static extern bool GetMonitorInfo(nint hMonitor, ref MonitorInfoEx lpmi);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, nint lParam);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint hWnd);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint hWnd, out Rect lpRect);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(nint hWnd, StringBuilder lpString, int nMaxCount);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextLength(nint hWnd);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint hWnd, out uint lpdwProcessId);
}
