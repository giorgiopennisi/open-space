using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using OpenSpace.Mcp.Models;
using OpenSpace.Safety;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace OpenSpace.Mcp.Capture;

/// <summary>
/// Captures Windows displays or specific windows using Windows.Graphics.Capture (primary)
/// with a documented GDI BitBlt/CopyFromScreen fallback when hardware capture is unavailable
/// (e.g., headless RDP/VM sessions).
/// </summary>
public sealed class WindowsScreenCaptureService : IScreenCaptureService
{
    private readonly BlockedAppsPolicy _blockedApps;
    private readonly IElevationDetector _elevation;

    public WindowsScreenCaptureService(BlockedAppsPolicy blockedApps, IElevationDetector elevation)
    {
        _blockedApps = blockedApps;
        _elevation = elevation;
    }

    public IReadOnlyList<CaptureTargetDisplay> ListDisplays()
    {
        var displays = new List<CaptureTargetDisplay>();
        int index = 0;

        bool Callback(nint hMonitor, nint hdcMonitor, ref Rect lprcMonitor, nint dwData)
        {
            var mi = new MonitorInfoEx { cbSize = Marshal.SizeOf<MonitorInfoEx>() };
            if (GetMonitorInfo(hMonitor, ref mi))
            {
                displays.Add(new CaptureTargetDisplay(
                    Index: index++,
                    DeviceName: mi.szDevice,
                    Left: mi.rcMonitor.Left,
                    Top: mi.rcMonitor.Top,
                    Width: mi.rcMonitor.Right - mi.rcMonitor.Left,
                    Height: mi.rcMonitor.Bottom - mi.rcMonitor.Top,
                    IsPrimary: (mi.dwFlags & 1) != 0,
                    MonitorHandle: hMonitor));
            }
            return true;
        }

        EnumDisplayMonitors(0, 0, Callback, 0);
        return displays;
    }

    public IReadOnlyList<WindowTargetInfo> ListWindows()
    {
        var list = new List<WindowTargetInfo>();

        bool EnumProc(nint hwnd, nint lParam)
        {
            if (!IsWindowVisible(hwnd))
                return true;

            var info = GetWindowInfo(hwnd);
            if (info is null || info.Width < 20 || info.Height < 20 || string.IsNullOrWhiteSpace(info.Title))
                return true;

            list.Add(info);
            return true;
        }

        EnumWindows(EnumProc, 0);
        return list;
    }

    public WindowTargetInfo? GetWindowAtPoint(int x, int y)
    {
        var pt = new PointStruct { X = x, Y = y };
        var hwnd = WindowFromPoint(pt);
        if (hwnd == 0)
            return null;
        var root = GetAncestor(hwnd, GaRoot);
        return GetWindowInfo(root != 0 ? root : hwnd);
    }

    public WindowTargetInfo? GetForegroundWindowInfo()
    {
        var hwnd = GetForegroundWindow();
        return hwnd == 0 ? null : GetWindowInfo(hwnd);
    }

    public WindowTargetInfo? GetWindowInfo(nint hwnd)
    {
        if (hwnd == 0 || !IsWindow(hwnd))
            return null;

        var title = ReadWindowText(hwnd);
        var className = ReadClassName(hwnd);
        GetWindowRect(hwnd, out var rect);
        _ = GetWindowThreadProcessId(hwnd, out var pid);

        string procName = string.Empty;
        string? exePath = null;
        if (pid != 0)
        {
            try
            {
                using var proc = Process.GetProcessById((int)pid);
                procName = proc.ProcessName;
            }
            catch
            {
                // Protected/elevated process
            }

            exePath = TryGetProcessPath(pid);
            if (string.IsNullOrEmpty(procName) && !string.IsNullOrEmpty(exePath))
                procName = Path.GetFileNameWithoutExtension(exePath);
        }

        var isElevated = _elevation.IsWindowElevated(hwnd) || _elevation.IsWindowAdministratorByTitle(title);
        var (blocked, _, rule) = _blockedApps.Evaluate(new ActionRequest
        {
            Action = ActionType.ListWindows,
            ProcessName = procName,
            ExecutablePath = exePath,
            WindowTitle = title,
            WindowClassName = className,
            IsWindowElevated = isElevated
        });

        return new WindowTargetInfo(
            Hwnd: hwnd.ToInt64(),
            Title: title,
            ProcessName: procName,
            ExecutablePath: exePath,
            ClassName: className,
            Left: rect.Left,
            Top: rect.Top,
            Width: Math.Max(0, rect.Right - rect.Left),
            Height: Math.Max(0, rect.Bottom - rect.Top),
            IsElevated: isElevated,
            IsBlocked: blocked,
            BlockReason: rule);
    }

    public async Task<CapturedImageResult> CaptureScreenAsync(int? monitorIndex, CancellationToken ct)
    {
        var displays = ListDisplays();
        if (displays.Count == 0)
            throw new InvalidOperationException("No displays detected.");

        var target = monitorIndex.HasValue
            ? displays.FirstOrDefault(d => d.Index == monitorIndex.Value) ?? displays.FirstOrDefault(d => d.IsPrimary) ?? displays[0]
            : displays.FirstOrDefault(d => d.IsPrimary) ?? displays[0];

        if (GraphicsCaptureSession.IsSupported())
        {
            try
            {
                var item = GraphicsCaptureInterop.CreateForMonitor(target.MonitorHandle);
                var png = await CaptureItemToPngAsync(item, ct).ConfigureAwait(false);
                return new CapturedImageResult(
                    png.Bytes, png.Width, png.Height,
                    target.Left, target.Top,
                    "Windows.Graphics.Capture",
                    $"Display {target.Index} ({target.DeviceName})");
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[OpenSpace.Mcp] WGC monitor capture fallback to GDI: {ex.Message}");
            }
        }

        return CaptureRegionGdi(target.Left, target.Top, target.Width, target.Height, $"Display {target.Index} ({target.DeviceName})");
    }

    public async Task<CapturedImageResult> CaptureWindowAsync(nint hwnd, CancellationToken ct)
    {
        var info = GetWindowInfo(hwnd) ?? throw new InvalidOperationException($"Window {hwnd} not found.");

        if (GraphicsCaptureSession.IsSupported())
        {
            try
            {
                var item = GraphicsCaptureInterop.CreateForWindow(hwnd);
                var png = await CaptureItemToPngAsync(item, ct).ConfigureAwait(false);
                return new CapturedImageResult(
                    png.Bytes, png.Width, png.Height,
                    info.Left, info.Top,
                    "Windows.Graphics.Capture",
                    $"Window '{info.Title}' ({info.ProcessName})");
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[OpenSpace.Mcp] WGC window capture fallback to GDI: {ex.Message}");
            }
        }

        return CaptureRegionGdi(info.Left, info.Top, Math.Max(1, info.Width), Math.Max(1, info.Height), $"Window '{info.Title}' ({info.ProcessName})");
    }

    private static CapturedImageResult CaptureRegionGdi(int left, int top, int width, int height, string label)
    {
        var w = Math.Max(1, width);
        var h = Math.Max(1, height);
        using var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.CopyFromScreen(left, top, 0, 0, new Size(w, h), CopyPixelOperation.SourceCopy);
        }

        using var ms = new MemoryStream();
        bmp.Save(ms, ImageFormat.Png);
        return new CapturedImageResult(ms.ToArray(), w, h, left, top, "GDI.CopyFromScreen", label);
    }

    private static async Task<(byte[] Bytes, int Width, int Height)> CaptureItemToPngAsync(
        GraphicsCaptureItem item,
        CancellationToken ct)
    {
        using var device = GraphicsCaptureInterop.CreateDirect3DDevice();
        var size = item.Size;
        if (size.Width <= 0 || size.Height <= 0)
            throw new InvalidOperationException("Capture item has empty dimensions.");

        using var framePool = Direct3D11CaptureFramePool.CreateFreeThreaded(
            device,
            DirectXPixelFormat.B8G8R8A8UIntNormalized,
            numberOfBuffers: 1,
            size);

        var tcs = new TaskCompletionSource<SoftwareBitmap>(TaskCreationOptions.RunContinuationsAsynchronously);

        framePool.FrameArrived += (sender, _) =>
        {
            using var frame = sender.TryGetNextFrame();
            if (frame is null)
                return;

            _ = Task.Run(async () =>
            {
                try
                {
                    var softwareBitmap = await SoftwareBitmap
                        .CreateCopyFromSurfaceAsync(frame.Surface, BitmapAlphaMode.Premultiplied)
                        .AsTask(ct)
                        .ConfigureAwait(false);
                    tcs.TrySetResult(softwareBitmap);
                }
                catch (Exception ex)
                {
                    tcs.TrySetException(ex);
                }
            }, ct);
        };

        using var session = framePool.CreateCaptureSession(item);
        // Best-effort border/cursor behavior; leave default cursor visible so the agent sees pointer position.
        session.StartCapture();

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(5));
        using var reg = timeoutCts.Token.Register(() => tcs.TrySetCanceled(timeoutCts.Token));

        using var bitmap = await tcs.Task.ConfigureAwait(false);
        using var stream = new InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream).AsTask(ct).ConfigureAwait(false);
        encoder.SetSoftwareBitmap(bitmap);
        await encoder.FlushAsync().AsTask(ct).ConfigureAwait(false);

        var bytes = new byte[stream.Size];
        await stream.ReadAsync(bytes.AsBuffer(), (uint)bytes.Length, InputStreamOptions.None).AsTask(ct).ConfigureAwait(false);
        return (bytes, bitmap.PixelWidth, bitmap.PixelHeight);
    }

    private static string ReadWindowText(nint hwnd)
    {
        var len = GetWindowTextLength(hwnd);
        if (len <= 0)
            return string.Empty;
        var sb = new StringBuilder(len + 2);
        _ = GetWindowText(hwnd, sb, sb.Capacity);
        return sb.ToString();
    }

    private static string ReadClassName(nint hwnd)
    {
        var sb = new StringBuilder(256);
        _ = GetClassName(hwnd, sb, sb.Capacity);
        return sb.ToString();
    }

    private static string? TryGetProcessPath(uint pid)
    {
        var handle = OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, pid);
        if (handle == 0)
            return null;
        try
        {
            var sb = new StringBuilder(1024);
            var size = sb.Capacity;
            return QueryFullProcessImageName(handle, 0, sb, ref size) ? sb.ToString(0, size) : null;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    private const uint GaRoot = 2;

    [StructLayout(LayoutKind.Sequential)]
    private struct PointStruct { public int X; public int Y; }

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
    [DllImport("user32.dll")] private static extern bool IsWindow(nint hWnd);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern nint WindowFromPoint(PointStruct point);
    [DllImport("user32.dll")] private static extern nint GetAncestor(nint hwnd, uint gaFlags);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint hWnd, out Rect lpRect);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(nint hWnd, StringBuilder lpString, int nMaxCount);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextLength(nint hWnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(nint hWnd, StringBuilder lpClassName, int nMaxCount);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint hWnd, out uint lpdwProcessId);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern nint OpenProcess(uint dwDesiredAccess, bool bInheritHandle, uint dwProcessId);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool CloseHandle(nint hObject);
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] private static extern bool QueryFullProcessImageName(nint hProcess, uint dwFlags, StringBuilder lpExeName, ref int lpdwSize);
}

internal static class GraphicsCaptureInterop
{
    private static readonly Guid GraphicsCaptureItemGuid = new("79C3F95B-31F7-4EC2-A464-632EF5D30760");

    [ComImport]
    [Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IGraphicsCaptureItemInterop
    {
        nint CreateForWindow([In] nint window, [In] ref Guid iid);
        nint CreateForMonitor([In] nint monitor, [In] ref Guid iid);
    }

    [DllImport("d3d11.dll", ExactSpelling = true)]
    private static extern uint D3D11CreateDevice(
        nint pAdapter,
        int driverType,
        nint software,
        uint flags,
        int[]? pFeatureLevels,
        uint featureLevels,
        uint sdkVersion,
        out nint ppDevice,
        out int pFeatureLevel,
        out nint ppImmediateContext);

    [DllImport("d3d11.dll", ExactSpelling = true)]
    private static extern uint CreateDirect3D11DeviceFromDXGIDevice(
        nint dxgiDevice,
        out nint graphicsDevice);

    public static IDirect3DDevice CreateDirect3DDevice()
    {
        const int D3DDriverTypeHardware = 1;
        const uint D3D11CreateDeviceBgraSupport = 0x20;
        const uint D3D11SdkVersion = 7;

        var hr = D3D11CreateDevice(0, D3DDriverTypeHardware, 0, D3D11CreateDeviceBgraSupport, null, 0, D3D11SdkVersion, out var d3dDevice, out _, out var context);
        if (hr != 0)
            Marshal.ThrowExceptionForHR((int)hr);

        try
        {
            var dxgiGuid = new Guid("54ec77fa-1377-44e6-8c32-88fd5f44c84c");
            var qiHr = Marshal.QueryInterface(d3dDevice, in dxgiGuid, out var dxgiDevice);
            if (qiHr != 0)
                Marshal.ThrowExceptionForHR(qiHr);

            try
            {
                var interopHr = CreateDirect3D11DeviceFromDXGIDevice(dxgiDevice, out var inspectable);
                if (interopHr != 0)
                    Marshal.ThrowExceptionForHR((int)interopHr);

                try
                {
                    return WinRT.MarshalInterface<IDirect3DDevice>.FromAbi(inspectable);
                }
                finally
                {
                    Marshal.Release(inspectable);
                }
            }
            finally
            {
                Marshal.Release(dxgiDevice);
            }
        }
        finally
        {
            Marshal.Release(d3dDevice);
            if (context != 0)
                Marshal.Release(context);
        }
    }

    public static GraphicsCaptureItem CreateForWindow(nint hwnd)
    {
        var interop = GraphicsCaptureItem.As<IGraphicsCaptureItemInterop>();
        var guid = GraphicsCaptureItemGuid;
        var ptr = interop.CreateForWindow(hwnd, ref guid);
        try
        {
            return WinRT.MarshalInterface<GraphicsCaptureItem>.FromAbi(ptr);
        }
        finally
        {
            Marshal.Release(ptr);
        }
    }

    public static GraphicsCaptureItem CreateForMonitor(nint hMonitor)
    {
        var interop = GraphicsCaptureItem.As<IGraphicsCaptureItemInterop>();
        var guid = GraphicsCaptureItemGuid;
        var ptr = interop.CreateForMonitor(hMonitor, ref guid);
        try
        {
            return WinRT.MarshalInterface<GraphicsCaptureItem>.FromAbi(ptr);
        }
        finally
        {
            Marshal.Release(ptr);
        }
    }
}
