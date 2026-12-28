using System.Runtime.InteropServices;

namespace OpenSpace.App.Services;

/// <summary>
/// Registers global emergency stop hotkey (Ctrl+Alt+S) via Win32 RegisterHotKey
/// and subclasses the WinUI 3 HWND to dispatch WM_HOTKEY reliably from any app.
/// </summary>
public sealed class GlobalHotkeyService : IDisposable
{
    private const int HotkeyId = 0x5041;
    private const uint WmHotkey = 0x0312;
    private const uint ModAlt = 0x0001;
    private const uint ModControl = 0x0002;
    private const uint ModNoRepeat = 0x4000;
    private const uint VkS = 0x53;
    private const int GwlWndProc = -4;

    private delegate nint WndProcDelegate(nint hwnd, uint msg, nint wParam, nint lParam);

    private nint _hwnd;
    private nint _originalWndProc;
    private WndProcDelegate? _wndProcDelegate;
    private bool _registered;

    public event EventHandler? HotkeyPressed;
    public bool IsRegistered => _registered;

    public bool Register(nint hwnd)
    {
        if (hwnd == 0)
            return false;

        _hwnd = hwnd;
        _registered = RegisterHotKey(_hwnd, HotkeyId, ModControl | ModAlt | ModNoRepeat, VkS);
        if (_registered)
        {
            _wndProcDelegate = WndProc;
            _originalWndProc = SetWindowLongPtr(_hwnd, GwlWndProc, Marshal.GetFunctionPointerForDelegate(_wndProcDelegate));
        }
        return _registered;
    }

    private nint WndProc(nint hwnd, uint msg, nint wParam, nint lParam)
    {
        if (msg == WmHotkey && wParam == HotkeyId)
        {
            HotkeyPressed?.Invoke(this, EventArgs.Empty);
            return 0;
        }
        return CallWindowProc(_originalWndProc, hwnd, msg, wParam, lParam);
    }

    public void Dispose()
    {
        if (_hwnd != 0)
        {
            if (_registered)
            {
                UnregisterHotKey(_hwnd, HotkeyId);
                _registered = false;
            }
            if (_originalWndProc != 0)
            {
                SetWindowLongPtr(_hwnd, GwlWndProc, _originalWndProc);
                _originalWndProc = 0;
            }
            _hwnd = 0;
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(nint hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(nint hWnd, int id);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static extern nint SetWindowLongPtr(nint hWnd, int nIndex, nint dwNewLong);

    [DllImport("user32.dll", EntryPoint = "CallWindowProcW")]
    private static extern nint CallWindowProc(nint lpPrevWndFunc, nint hWnd, uint msg, nint wParam, nint lParam);
}
