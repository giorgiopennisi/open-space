using OpenSpace.Safety;

namespace OpenSpace.Mcp.Models;

public sealed record CaptureTargetDisplay(
    int Index,
    string DeviceName,
    int Left,
    int Top,
    int Width,
    int Height,
    bool IsPrimary,
    nint MonitorHandle);

public sealed record WindowTargetInfo(
    long Hwnd,
    string Title,
    string ProcessName,
    string? ExecutablePath,
    string ClassName,
    int Left,
    int Top,
    int Width,
    int Height,
    bool IsElevated,
    bool IsBlocked,
    string? BlockReason,
    uint? ProcessId = null);

public sealed record CapturedImageResult(
    byte[] PngBytes,
    int Width,
    int Height,
    int OriginX,
    int OriginY,
    string MethodUsed,
    string TargetLabel);

public sealed record McpToolContent(
    string Type,
    string? Text = null,
    string? Data = null,
    string? MimeType = null);

public sealed record McpToolCallResult(
    IReadOnlyList<McpToolContent> Content,
    bool IsError = false)
{
    public static McpToolCallResult Text(string text, bool isError = false) =>
        new([new McpToolContent("text", Text: text)], isError);

    public static McpToolCallResult TextWithOptionalImage(string text, CapturedImageResult? image, bool isError = false)
    {
        var list = new List<McpToolContent>
        {
            new("text", Text: text)
        };
        if (image is not null && image.PngBytes.Length > 0)
        {
            list.Add(new McpToolContent(
                "image",
                Data: Convert.ToBase64String(image.PngBytes),
                MimeType: "image/png"));
        }
        return new McpToolCallResult(list, isError);
    }
}

public sealed record McpServerOptions
{
    public SafetyMode Mode { get; init; } = SafetyMode.Supervised;
    public string? ApprovalPipeName { get; init; }
    public string? StopEventName { get; init; }
    public string? StepCounterName { get; init; }
    public int MaxSteps { get; init; } = 20;
    public bool ScreenCaptureEnabled { get; init; } = false;
    public bool CaptureOnDemand { get; init; }
    public int? AllowedMonitorIndex { get; init; }
    public string? AllowedDisplayName { get; init; }
    public long? AllowedWindowHwnd { get; init; }
    public uint? AllowedWindowProcessId { get; init; }
    public string Language { get; init; } = "it";
    public string ProviderName { get; init; } = "standalone";
    public string? LogFilePath { get; init; }
    public bool InteractiveConsoleApproval { get; init; } = false;
    public IReadOnlyList<string> ExtraBlockedApps { get; init; } = [];
}

public interface IScreenCaptureService
{
    IReadOnlyList<CaptureTargetDisplay> ListDisplays();
    IReadOnlyList<WindowTargetInfo> ListWindows();
    WindowTargetInfo? GetWindowAtPoint(int x, int y);
    WindowTargetInfo? GetWindowAtCursor();
    WindowTargetInfo? GetForegroundWindowInfo();
    WindowTargetInfo? GetWindowInfo(nint hwnd);
    Task<CapturedImageResult> CaptureScreenAsync(int? monitorIndex, CancellationToken ct, string? displayName = null);
    Task<CapturedImageResult> CaptureWindowAsync(nint hwnd, CancellationToken ct);
}

public interface IInputService
{
    void MoveMouse(int x, int y);
    void Click(int x, int y, string button = "left", int clicks = 1);
    void Drag(int fromX, int fromY, int toX, int toY, int steps = 12);
    void Scroll(int deltaX, int deltaY, int? x = null, int? y = null);
    void TypeText(string text);
    void PressHotkey(string hotkey);
    string OpenApp(string target, string? arguments = null);
}

public interface IUiAutomationService
{
    bool IsFocusedElementPasswordField();
    GuardedContent GetUiTree(nint? hwnd = null, int maxNodes = 80);
}
