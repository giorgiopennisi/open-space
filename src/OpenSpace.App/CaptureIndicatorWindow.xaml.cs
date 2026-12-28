using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Windows.Graphics;
using WinRT.Interop;

namespace OpenSpace.App;

/// <summary>
/// Persistent always-on-top indicator shown whenever screen capture permission is active.
/// </summary>
public sealed partial class CaptureIndicatorWindow : Window
{
    public event EventHandler? StopRequested;

    public CaptureIndicatorWindow()
    {
        InitializeComponent();
        ConfigureOverlayWindow();
    }

    public void UpdateLabel(string text, string stopButtonText)
    {
        IndicatorText.Text = text;
        QuickStopButton.Content = stopButtonText;
    }

    private void ConfigureOverlayWindow()
    {
        var hwnd = WindowNative.GetWindowHandle(this);
        var windowId = Win32Interop.GetWindowIdFromWindow(hwnd);
        var appWindow = AppWindow.GetFromWindowId(windowId);

        if (appWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsAlwaysOnTop = true;
            presenter.IsResizable = false;
            presenter.IsMinimizable = false;
            presenter.IsMaximizable = false;
            presenter.SetBorderAndTitleBar(hasBorder: false, hasTitleBar: false);
        }

        appWindow.IsShownInSwitchers = false;

        var width = 390;
        var height = 42;
        appWindow.Resize(new SizeInt32(width, height));

        var display = DisplayArea.GetFromWindowId(windowId, DisplayAreaFallback.Primary);
        var x = display.WorkArea.X + (display.WorkArea.Width - width) / 2;
        var y = display.WorkArea.Y + 8;
        appWindow.Move(new PointInt32(x, y));
    }

    private void QuickStopButton_Click(object sender, RoutedEventArgs e)
    {
        StopRequested?.Invoke(this, EventArgs.Empty);
    }
}
