using System.Diagnostics;
using System.Runtime.InteropServices;
using OpenSpace.Mcp.Models;

namespace OpenSpace.Mcp.Input;

/// <summary>
/// Windows SendInput wrapper supporting multi-monitor absolute coordinates,
/// Unicode typing (accented Italian chars & symbols), scrolling, dragging, and safe hotkeys.
/// </summary>
public sealed class Win32InputService : IInputService
{
    public void MoveMouse(int x, int y)
    {
        var (nx, ny) = NormalizeVirtualScreenCoordinates(x, y);
        var input = new INPUT
        {
            type = InputMouse,
            U = new InputUnion
            {
                mi = new MOUSEINPUT
                {
                    dx = nx,
                    dy = ny,
                    dwFlags = MouseEventMove | MouseEventAbsolute | MouseEventVirtualDesk
                }
            }
        };
        SendOrThrow([input]);
    }

    public void Click(int x, int y, string button = "left", int clicks = 1)
    {
        MoveMouse(x, y);
        Thread.Sleep(25);

        var (down, up) = button.ToLowerInvariant() switch
        {
            "right" => (MouseEventRightDown, MouseEventRightUp),
            "middle" => (MouseEventMiddleDown, MouseEventMiddleUp),
            _ => (MouseEventLeftDown, MouseEventLeftUp)
        };

        var count = Math.Clamp(clicks, 1, 3);
        for (int i = 0; i < count; i++)
        {
            SendOrThrow([
                CreateMouseButton(down),
                CreateMouseButton(up)
            ]);
            if (i + 1 < count)
                Thread.Sleep(55);
        }
    }

    public void Drag(int fromX, int fromY, int toX, int toY, int steps = 12)
    {
        MoveMouse(fromX, fromY);
        Thread.Sleep(20);
        SendOrThrow([CreateMouseButton(MouseEventLeftDown)]);
        try
        {
            var n = Math.Clamp(steps, 2, 60);
            for (int i = 1; i <= n; i++)
            {
                var cx = fromX + ((toX - fromX) * i / n);
                var cy = fromY + ((toY - fromY) * i / n);
                MoveMouse(cx, cy);
                Thread.Sleep(12);
            }
        }
        finally
        {
            SendOrThrow([CreateMouseButton(MouseEventLeftUp)]);
        }
    }

    public void Scroll(int deltaX, int deltaY, int? x = null, int? y = null)
    {
        if (x.HasValue && y.HasValue)
        {
            MoveMouse(x.Value, y.Value);
            Thread.Sleep(15);
        }

        var inputs = new List<INPUT>();
        if (deltaY != 0)
        {
            inputs.Add(new INPUT
            {
                type = InputMouse,
                U = new InputUnion
                {
                    mi = new MOUSEINPUT
                    {
                        mouseData = unchecked((uint)deltaY),
                        dwFlags = MouseEventWheel
                    }
                }
            });
        }
        if (deltaX != 0)
        {
            inputs.Add(new INPUT
            {
                type = InputMouse,
                U = new InputUnion
                {
                    mi = new MOUSEINPUT
                    {
                        mouseData = unchecked((uint)deltaX),
                        dwFlags = MouseEventHWheel
                    }
                }
            });
        }

        if (inputs.Count > 0)
            SendOrThrow(inputs.ToArray());
    }

    public void TypeText(string text)
    {
        if (string.IsNullOrEmpty(text))
            return;

        // Send UTF-16 code units with KEYEVENTF_UNICODE (handles Italian accents & emojis cleanly).
        var inputs = new List<INPUT>(text.Length * 2);
        foreach (var ch in text)
        {
            if (ch == '\r')
                continue;

            if (ch == '\n')
            {
                inputs.Add(CreateVirtualKey(0x0D, keyUp: false));
                inputs.Add(CreateVirtualKey(0x0D, keyUp: true));
                continue;
            }

            if (ch == '\t')
            {
                inputs.Add(CreateVirtualKey(0x09, keyUp: false));
                inputs.Add(CreateVirtualKey(0x09, keyUp: true));
                continue;
            }

            inputs.Add(new INPUT
            {
                type = InputKeyboard,
                U = new InputUnion
                {
                    ki = new KEYBDINPUT { wScan = ch, dwFlags = KeyEventUnicode }
                }
            });
            inputs.Add(new INPUT
            {
                type = InputKeyboard,
                U = new InputUnion
                {
                    ki = new KEYBDINPUT { wScan = ch, dwFlags = KeyEventUnicode | KeyEventKeyUp }
                }
            });
        }

        const int ChunkSize = 64;
        for (int i = 0; i < inputs.Count; i += ChunkSize)
        {
            var count = Math.Min(ChunkSize, inputs.Count - i);
            SendOrThrow(inputs.GetRange(i, count).ToArray());
            Thread.Sleep(5);
        }
    }

    public void PressHotkey(string hotkey)
    {
        var keys = ParseHotkey(hotkey);
        if (keys.Count == 0)
            throw new ArgumentException($"Invalid hotkey: '{hotkey}'");

        var pressed = new List<ushort>();
        try
        {
            foreach (var vk in keys)
            {
                SendOrThrow([CreateVirtualKey(vk, keyUp: false)]);
                pressed.Add(vk);
                Thread.Sleep(15);
            }
            Thread.Sleep(25);
        }
        finally
        {
            for (int i = pressed.Count - 1; i >= 0; i--)
            {
                SendInput(1, [CreateVirtualKey(pressed[i], keyUp: true)], Marshal.SizeOf<INPUT>());
                Thread.Sleep(10);
            }
        }
    }

    public string OpenApp(string target, string? arguments = null)
    {
        if (string.IsNullOrWhiteSpace(target))
            throw new ArgumentException("App target cannot be empty.");

        var psi = new ProcessStartInfo
        {
            FileName = target.Trim().Trim('"'),
            Arguments = arguments ?? string.Empty,
            UseShellExecute = true
        };

        using var proc = Process.Start(psi);
        return proc is null ? $"Requested launch: {target}" : $"Launched {target} (PID {proc.Id})";
    }

    private static (int nx, int ny) NormalizeVirtualScreenCoordinates(int x, int y)
    {
        var left = GetSystemMetrics(SmXVirtualScreen);
        var top = GetSystemMetrics(SmYVirtualScreen);
        var width = Math.Max(1, GetSystemMetrics(SmCxVirtualScreen));
        var height = Math.Max(1, GetSystemMetrics(SmCyVirtualScreen));

        var nx = (int)Math.Round(((x - left) * 65535.0) / Math.Max(1, width - 1));
        var ny = (int)Math.Round(((y - top) * 65535.0) / Math.Max(1, height - 1));
        return (Math.Clamp(nx, 0, 65535), Math.Clamp(ny, 0, 65535));
    }

    private static List<ushort> ParseHotkey(string hotkey)
    {
        var result = new List<ushort>();
        var parts = hotkey.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var raw in parts)
        {
            var token = raw.ToLowerInvariant();
            ushort vk = token switch
            {
                "ctrl" or "control" => 0x11,
                "alt" or "menu" => 0x12,
                "shift" => 0x10,
                "win" or "windows" or "meta" or "super" => 0x5B,
                "enter" or "return" => 0x0D,
                "tab" => 0x09,
                "esc" or "escape" => 0x1B,
                "space" => 0x20,
                "backspace" or "bs" => 0x08,
                "del" or "delete" => 0x2E,
                "ins" or "insert" => 0x2D,
                "home" => 0x24,
                "end" => 0x23,
                "pgup" or "pageup" => 0x21,
                "pgdn" or "pagedown" => 0x22,
                "left" => 0x25,
                "up" => 0x26,
                "right" => 0x27,
                "down" => 0x28,
                _ when token.Length == 1 && token[0] is >= 'a' and <= 'z' => (ushort)char.ToUpperInvariant(token[0]),
                _ when token.Length == 1 && token[0] is >= '0' and <= '9' => (ushort)token[0],
                _ when token.StartsWith('f') && int.TryParse(token[1..], out var fn) && fn is >= 1 and <= 24 => (ushort)(0x6F + fn),
                _ => throw new ArgumentException($"Unsupported key token '{raw}' in hotkey '{hotkey}'.")
            };
            result.Add(vk);
        }
        return result;
    }

    private static INPUT CreateMouseButton(uint flags) => new()
    {
        type = InputMouse,
        U = new InputUnion { mi = new MOUSEINPUT { dwFlags = flags } }
    };

    private static INPUT CreateVirtualKey(ushort vk, bool keyUp) => new()
    {
        type = InputKeyboard,
        U = new InputUnion
        {
            ki = new KEYBDINPUT
            {
                wVk = vk,
                dwFlags = keyUp ? KeyEventKeyUp : 0
            }
        }
    };

    private static void SendOrThrow(INPUT[] inputs)
    {
        var sent = SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
        if (sent != inputs.Length)
        {
            var err = Marshal.GetLastWin32Error();
            throw new InvalidOperationException($"SendInput sent {sent}/{inputs.Length} events (Win32 error {err}). Windows may be blocking input into an elevated window.");
        }
    }

    private const int SmXVirtualScreen = 76;
    private const int SmYVirtualScreen = 77;
    private const int SmCxVirtualScreen = 78;
    private const int SmCyVirtualScreen = 79;

    private const uint InputMouse = 0;
    private const uint InputKeyboard = 1;

    private const uint MouseEventMove = 0x0001;
    private const uint MouseEventLeftDown = 0x0002;
    private const uint MouseEventLeftUp = 0x0004;
    private const uint MouseEventRightDown = 0x0008;
    private const uint MouseEventRightUp = 0x0010;
    private const uint MouseEventMiddleDown = 0x0020;
    private const uint MouseEventMiddleUp = 0x0040;
    private const uint MouseEventWheel = 0x0800;
    private const uint MouseEventHWheel = 0x1000;
    private const uint MouseEventVirtualDesk = 0x4000;
    private const uint MouseEventAbsolute = 0x8000;

    private const uint KeyEventKeyUp = 0x0002;
    private const uint KeyEventUnicode = 0x0004;

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public uint type;
        public InputUnion U;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public MOUSEINPUT mi;
        [FieldOffset(0)] public KEYBDINPUT ki;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int dx;
        public int dy;
        public uint mouseData;
        public uint dwFlags;
        public uint time;
        public nint dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public nint dwExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);
}
