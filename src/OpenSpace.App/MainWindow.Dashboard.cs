using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using OpenSpace.App.Models;
using OpenSpace.App.Services;
using OpenSpace.Providers.Models;
using OpenSpace.Safety;
using Windows.ApplicationModel.DataTransfer;
using Windows.System;

namespace OpenSpace.App;

public sealed partial class MainWindow
{
    private string _page = "chat";
    private bool _loadingModels;
    private bool _showingOnDemand;
    private readonly Dictionary<ProviderKind, ProviderStatus> _providerStatus = [];
    private readonly int[] _refreshRevisions = new int[Enum.GetValues<ProviderKind>().Length];
    private IReadOnlyList<ActionLogEntry> _recentLog = [];

    private string T(string key) => AppLocalizer.Get(key, _settings.Language);

    private IEnumerable<(Button Button, TextBlock Label)> NavigationItems =>
    [
        (NavChat, NavChatLabel), (NavAccounts, NavAccountsLabel), (NavScreen, NavScreenLabel),
        (NavSafety, NavSafetyLabel), (NavLog, NavLogLabel), (NavSettings, NavSettingsLabel)
    ];

    private static void Label(FrameworkElement element, string label)
    {
        AutomationProperties.SetName(element, label);
        ToolTipService.SetToolTip(element, label);
    }

    private void LocalizeDashboard()
    {
        NewChatLabel.Text = T("btn.new");
        WelcomeKicker.Text = T("chat.kicker");
        WelcomeTitle.Text = T("chat.welcome");
        WelcomeSubtitle.Text = T("chat.subtitle");
        QuickLabel.Text = T("chat.quick");
        StarterTitle0.Text = T("chat.title0");
        StarterTitle1.Text = T("chat.title1");
        StarterTitle2.Text = T("chat.title2");
        StarterHint0.Text = T("chat.hint0");
        StarterHint1.Text = T("chat.hint1");
        StarterHint2.Text = T("chat.hint2");
        AutomationProperties.SetName(Starter0, StarterTitle0.Text);
        AutomationProperties.SetName(Starter1, StarterTitle1.Text);
        AutomationProperties.SetName(Starter2, StarterTitle2.Text);
        Label(NewChatButton, $"{NewChatLabel.Text} (Ctrl+N)");
        Label(TopModelCombo, T("lbl.model"));
        Label(TopProviderCombo, T("lbl.account"));
        Label(EmergencyStopButton, _hotkey.IsRegistered ? T("btn.stop") : "STOP");
        Label(VoiceButton, T("btn.voice"));
        Label(SendButton, T("chat.input"));
        AutomationProperties.SetName(PromptBox, T("chat.input"));
        TopModelCombo.PlaceholderText = T("lbl.model");
        VersionText.Text = $"Open Space  {typeof(MainWindow).Assembly.GetName().Version!.ToString(3)}  ·  WinUI 3";
        HotkeyStatusText.Text = T(_hotkey.IsRegistered ? "settings.hotkey" : "settings.nohotkey");
        McpPathStatusText.Text = $"OpenSpace.Mcp  ·  {_orchestrator.FindMcpExecutablePath() ?? T("status.missing")}";
        ThemeLabel.Text = T("settings.theme");
        ThemeCombo.SelectedItem = null;
        SystemThemeOption.Content = T("theme.system");
        LightThemeOption.Content = T("theme.light");
        DarkThemeOption.Content = T("theme.dark");
        ThemeCombo.SelectedItem = _settings.Theme switch
        {
            "light" => LightThemeOption,
            "dark" => DarkThemeOption,
            _ => SystemThemeOption
        };
        RefreshLogButton.Content = T("btn.refresh");
        LogSearch.PlaceholderText = T("log.search");
        IssuesOnly.Content = T("log.issues");
        OnDemandCheck.Content = T("screen.check");
        GoogleInstallText.Text = _orchestrator.GetProvider(ProviderKind.GoogleAntigravity).GetInstallInstructions(_settings.Language);
        CodexInstallText.Text = _orchestrator.GetProvider(ProviderKind.CodexAppServer).GetInstallInstructions(_settings.Language);
        ClaudeInstallText.Text = _orchestrator.GetProvider(ProviderKind.ClaudeCode).GetInstallInstructions(_settings.Language);
        foreach (var kind in Enum.GetValues<ProviderKind>())
            GetProviderStatusText(kind).Text = _providerStatus.TryGetValue(kind, out var status)
                ? ProviderStatusLabel(status) : T("status.unchecked");
        UpdateNavigation();
        RefreshAccessLabels();
        if (!_isAgentBusy) SetReadyStatus();
    }

    private void Navigate_Click(object sender, RoutedEventArgs args)
    {
        if (sender is Button { Tag: string page })
            Navigate(page);
    }

    private void UpdateNavigation()
    {
        PageTitle.Visibility = _page == "chat" ? Visibility.Collapsed : Visibility.Visible;
        PageTitle.Text = T($"nav.{_page}");
        foreach (var (button, label) in NavigationItems)
        {
            var selected = (string)button.Tag == _page;
            Label(button, label.Text);
            button.Background = new SolidColorBrush(Windows.UI.Color.FromArgb(selected ? (byte)36 : (byte)0, 0, 165, 146));
            button.FontWeight = selected ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal;
        }
    }

    private void Layout_Changed(object sender, SizeChangedEventArgs args)
    {
        var width = args.NewSize.Width;
        var compact = width < 1000;
        var showLabels = compact ? Visibility.Collapsed : Visibility.Visible;
        Rail.Width = compact ? 74 : 222;
        Rail.Padding = new Thickness(compact ? 14 : 16, 18, compact ? 14 : 16, 14);
        foreach (var (_, label) in NavigationItems)
            label.Visibility = showLabels;
        NewChatLabel.Visibility = Wordmark.Visibility = showLabels;
        QuotaPanel.Visibility = compact || args.NewSize.Height < 575 ? Visibility.Collapsed : Visibility.Visible;
        PageBody.Padding = new Thickness(compact ? 18 : 32, args.NewSize.Height < 650 ? 14 : 24, compact ? 18 : 32, 18);
        StatusPanel.Visibility = width < 740 ? Visibility.Collapsed : Visibility.Visible;
        TopProviderCombo.Width = width < 740 ? 119 : 156;
        TopModelCombo.Width = Math.Clamp(width - Rail.Width - (width < 740 ? 300 : 481), 85, 270);
        VoiceLabel.Visibility = width < 840 ? Visibility.Collapsed : Visibility.Visible;
        ScreenLinkLabel.Visibility = width < 720 ? Visibility.Collapsed : Visibility.Visible;
        ModeLinkLabel.Visibility = width < 555 ? Visibility.Collapsed : Visibility.Visible;
        Landscape.Visibility = width < 695 ? Visibility.Collapsed : Visibility.Visible;
        Landscape.Width = width < 850 ? 310 : 420;
        WelcomeCopy.MaxWidth = Math.Clamp(width - Rail.Width - Landscape.Width - 35, 285, 410);
        WelcomeTitle.FontSize = width < 850 ? 23 : 29;
    }

    private void MatchTitleBar()
    {
        var bar = AppWindow.TitleBar;
        var dark = RootGrid.ActualTheme == ElementTheme.Dark;
        var background = dark ? Windows.UI.Color.FromArgb(255, 25, 35, 45) : Microsoft.UI.Colors.White;
        bar.BackgroundColor = bar.ButtonBackgroundColor = bar.InactiveBackgroundColor = bar.ButtonInactiveBackgroundColor = background;
        bar.ForegroundColor = bar.ButtonForegroundColor = dark ? Microsoft.UI.Colors.White : Microsoft.UI.Colors.Black;
    }

    private void UpdateProviderCard(ProviderKind kind, ProviderStatus status)
    {
        var hint = kind switch
        {
            ProviderKind.GoogleAntigravity => GoogleInstallText,
            ProviderKind.CodexAppServer => CodexInstallText,
            _ => ClaudeInstallText
        };
        hint.Visibility = status is ProviderStatus.NotInstalled or ProviderStatus.Error ||
            (kind == ProviderKind.ClaudeCode && status == ProviderStatus.NeedsSignIn)
            ? Visibility.Visible : Visibility.Collapsed;
        if (kind == ProviderKind.GoogleAntigravity)
        {
            GoogleCodeRow.Visibility = status == ProviderStatus.WaitingForCode ? Visibility.Visible : Visibility.Collapsed;
            if (status != ProviderStatus.WaitingForCode) GoogleCodeBox.Password = string.Empty;
        }
    }

    private async Task ShowModelsAsync(ProviderKind kind)
    {
        if (_isAgentBusy || _sessionChanges != 0) return;
        Navigate("chat");
        if (_orchestrator.ActiveKind != kind)
        {
            await SwitchProviderAsync(kind);
            SelectProvider(_orchestrator.ActiveKind);
        }
        else
            await RefreshProviderStatusAndModelsAsync(kind);
        if (!_isClosing && TopModelCombo.IsEnabled && TopModelCombo.Items.Count > 0)
            TopModelCombo.IsDropDownOpen = true;
    }

    private void ShowToolActivity(ToolCallEvent tool)
    {
        var status = tool.Status switch
        {
            "in_progress" or "pending" or "running" => T("status.running"),
            "completed" => T("tool.done"),
            "failed" => T("tool.failed"),
            _ => tool.Status
        };
        if (tool.CallId is { Length: > 0 } id && _toolsInTurn.TryGetValue(id, out var item))
        {
            item.Text = status;
            return;
        }
        AddMessage(tool.ToolName, status, "#8372CE");
        if (!string.IsNullOrEmpty(tool.CallId)) _toolsInTurn[tool.CallId] = _messages[^1];
    }

    private void Theme_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializing || ThemeCombo.SelectedItem is not ComboBoxItem { Tag: string theme } || _settings.Theme == theme)
            return;
        _settings.Theme = theme;
        ApplyTheme();
        _settingsService.Save(_settings);
    }

    private void ApplyTheme() => RootGrid.RequestedTheme = _settings.Theme switch
    {
        "light" => ElementTheme.Light,
        "dark" => ElementTheme.Dark,
        _ => ElementTheme.Default
    };

    private string ProviderStatusLabel(ProviderStatus status) => T(status switch
    {
        ProviderStatus.Ready => "status.ready",
        ProviderStatus.NotInstalled => "status.missing",
        ProviderStatus.NeedsSignIn or ProviderStatus.WaitingForCode => "status.login",
        _ => "status.error"
    });

    private void SetReadyStatus()
    {
        var known = _providerStatus.TryGetValue(_orchestrator.ActiveKind, out var status);
        StatusText.Text = _voice.IsListening ? T("status.voice_listening")
            : known ? ProviderStatusLabel(status) : T("status.checking");
        StatusDot.Fill = new SolidColorBrush(known && status == ProviderStatus.Ready
            ? Windows.UI.Color.FromArgb(255, 31, 181, 145) : Microsoft.UI.Colors.DarkOrange);
    }

    private void Model_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializing || _loadingModels || TopModelCombo.SelectedItem is not AgentModelInfo model) return;
        _settings.SelectedModels[_orchestrator.ActiveKind] = model.Id;
        _settingsService.Save(_settings);
    }

    private void Prompt_Changed(object sender, TextChangedEventArgs e)
    {
        if (!_isInitializing)
            SendButton.IsEnabled = !_isAgentBusy && _sessionChanges == 0 && !string.IsNullOrWhiteSpace(PromptBox.Text);
    }

    private void Starter_Click(object sender, RoutedEventArgs e)
    {
        var suggestion = T(ReferenceEquals(sender, Starter0) ? "chat.prompt0" : ReferenceEquals(sender, Starter1) ? "chat.prompt1" : "chat.prompt2");
        PromptBox.Text = string.IsNullOrWhiteSpace(PromptBox.Text) ? suggestion : PromptBox.Text.TrimEnd() + "\r" + suggestion;
        PromptBox.Focus(FocusState.Programmatic);
        PromptBox.SelectionStart = PromptBox.Text.Length;
    }

    private async void NewChat_Click(object sender, RoutedEventArgs e)
    {
        if (_isAgentBusy || _sessionChanges != 0) return;
        await EndActiveSessionAsync("New chat");
        if (_isClosing) return;
        _orchestrator.Safety.StepLimiter.Reset();
        _messages.Clear();
        ChatListView.Visibility = Visibility.Collapsed;
        StartPage.Visibility = Visibility.Visible;
        SteerBox.Text = PromptBox.Text = string.Empty;
        Navigate("chat");
        SetReadyStatus();
        PromptBox.Focus(FocusState.Programmatic);
    }

    private ChatMessageItem NewMessage(string role, string content, string accent) =>
        new(role, content, accent) { CopyLabel = T("btn.copy") };

    private async void CopyMessage_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: ChatMessageItem message, Content: FontIcon icon }) return;
        try
        {
            var data = new DataPackage();
            data.SetText(message.Text);
            Clipboard.SetContent(data);
            icon.Glyph = "\uE73E";
            await Task.Delay(1300, _windowLifetime.Token);
            icon.Glyph = "\uE8C8";
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { AddMessage(T("chat.notice"), ex.Message, "#9D5D00"); }
    }

    private void SteerBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter) return;
        e.Handled = true;
        SteerButton_Click(sender, e);
    }

    private bool CanReadOnDemand => OpenSpaceOrchestrator.OnDemand(_settings, CaptureTargetCombo.SelectedItem as CaptureTargetChoice)
        && _orchestrator.FindMcpExecutablePath() is not null;

    private void RefreshAccessLabels()
    {
        var full = _settings.SafetyMode == SafetyMode.FullAccess;
        var mode = _settings.SafetyMode switch
        {
            SafetyMode.FullAccess => "full",
            SafetyMode.Guided => "guided",
            _ => "supervised"
        };
        ModeLinkLabel.Text = T($"lbl.mode_{mode}");
        AccessNotice.Text = T($"mode.{mode}");
        ModeDetail.Text = AccessNotice.Text + " " + T("mode.detail");
        OnDemandCheck.Visibility = full ? Visibility.Visible : Visibility.Collapsed;
        CaptureInfo.Text = T(full ? "screen.info" : "screen.full");
        ScreenLinkLabel.Text = T(_isCaptureEnabled || _showingOnDemand ? "screen.on" :
            CanReadOnDemand ? "screen.demand" : "screen.off");
        ScreenStatusText.Text = ScreenLinkLabel.Text;
        Label(ModeLink, ModeLinkLabel.Text);
        Label(ScreenLink, CaptureTargetCombo.SelectedItem is CaptureTargetChoice choice
            ? $"{ScreenLinkLabel.Text} · {choice.DisplayLabel}" : ScreenLinkLabel.Text);
    }

    private bool EnsureCaptureIndicator()
    {
        if (_isCaptureEnabled || _showingOnDemand) return true;
        if (!CanReadOnDemand) return false;
        try
        {
            _indicator.AppWindow.Show(false);
            _showingOnDemand = true;
            CaptureActiveBar.IsOpen = true;
            RefreshAccessLabels();
            return true;
        }
        catch { return false; }
    }

    private void HideOnDemandIndicator()
    {
        if (!_showingOnDemand || _isClosing) return;
        _indicator.AppWindow.Hide();
        _showingOnDemand = false;
        CaptureActiveBar.IsOpen = false;
        RefreshAccessLabels();
    }

    private async void OnDemand_Click(object sender, RoutedEventArgs e)
    {
        _settings.ScreenOnDemand = OnDemandCheck.IsChecked == true;
        _settingsService.Save(_settings);
        RefreshAccessLabels();
        await EndActiveSessionAsync("On-demand capture changed");
    }

    private void Target_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_isInitializing) RefreshAccessLabels();
    }

    private void LogSearch_Changed(object sender, TextChangedEventArgs e)
    {
        if (!_isInitializing) FilterLog();
    }

    private void LogFilter_Click(object sender, RoutedEventArgs e) => FilterLog();

    private void FilterLog()
    {
        var rows = _recentLog.Where(item => ActivityRow.Matches(item, LogSearch.Text.Trim(), IssuesOnly.IsChecked == true))
            .Select(item => new ActivityRow(item)).ToList();
        LogList.ItemsSource = rows;
        LogCount.Text = rows.Count == 0 ? T("log.empty") : $"{rows.Count} / {_recentLog.Count}";
    }
}
