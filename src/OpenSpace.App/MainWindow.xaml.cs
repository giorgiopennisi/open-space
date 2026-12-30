using System.Collections.ObjectModel;
using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using OpenSpace.App.Models;
using OpenSpace.App.Services;
using OpenSpace.Providers.Models;
using OpenSpace.Safety;
using Windows.System;
using WinRT.Interop;

namespace OpenSpace.App;

public sealed partial class MainWindow : Window
{
    private readonly AppSettingsService _settingsService = new();
    private readonly AppSettings _settings;
    private readonly OpenSpaceOrchestrator _orchestrator;
    private readonly VoiceCommandService _voice = new();
    private readonly GlobalHotkeyService _hotkey = new();
    private readonly CaptureIndicatorWindow _indicator = new();
    private readonly ObservableCollection<ChatMessageItem> _messages = [];
    private readonly SemaphoreSlim _dialogLock = new(1, 1);
    private readonly CancellationTokenSource _windowLifetime = new();
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer _quotaTimer;

    private bool _isInitializing = true;
    private bool _isCaptureEnabled;
    private bool _isAgentBusy;
    private bool _isClosing;
    private int _sessionChanges;
    private CancellationTokenSource? _turnCancellation;
    private ContentDialog? _approvalDialog;
    private ChatMessageItem? _streamingAssistantMessage;
    private readonly Dictionary<string, ChatMessageItem> _toolsInTurn = [];

    public MainWindow()
    {
        InitializeComponent();

        var icon = Path.Combine(AppContext.BaseDirectory, "Assets", "OpenSpace.ico");
        if (File.Exists(icon)) AppWindow.SetIcon(icon);
        _settings = _settingsService.Load();
        RootGrid.ActualThemeChanged += (_, _) => MatchTitleBar();
        MatchTitleBar();
        _orchestrator = new OpenSpaceOrchestrator(_settings, HandleMcpApprovalRequestAsync);
        _orchestrator.ProviderEventReceived += OnProviderEvent;
        _quotaTimer = DispatcherQueue.CreateTimer();
        _quotaTimer.Interval = TimeSpan.FromMilliseconds(400);
        _quotaTimer.Tick += async (_, _) =>
        {
            UpdateQuotaBadges();
            if (_isAgentBusy && _sessionChanges == 0 &&
                _orchestrator.Safety.EmergencyStop.CheckExternalStopSignal())
                await TriggerEmergencyStopAsync("MCP emergency stop");
        };

        _voice.PhraseRecognized += OnVoicePhraseRecognized;
        _voice.ErrorOccurred += (_, msg) => RunOnUi(() => AddMessage("Voice", msg, "#9D5D00"));
        _voice.ListeningEnded += (_, _) => RunOnUi(() =>
        {
            VoiceLabel.Text = AppLocalizer.Get("btn.voice", _settings.Language);
            if (!_isAgentBusy)
                StatusText.Text = AppLocalizer.Get("status.ready", _settings.Language);
        });
        _indicator.StopRequested += async (_, _) => await TriggerEmergencyStopAsync("Indicator STOP button");
        _indicator.AppWindow.Closing += (_, args) =>
        {
            if (_isClosing)
                return;
            args.Cancel = true;
            DispatcherQueue.TryEnqueue(async () => await TriggerEmergencyStopAsync("Capture indicator closed"));
        };

        ChatListView.ItemsSource = _messages;
        Closed += MainWindow_Closed;

        var hwnd = WindowNative.GetWindowHandle(this);
        _hotkey.Register(hwnd);
        _hotkey.HotkeyPressed += async (_, _) => await TriggerEmergencyStopAsync("Ctrl+Alt+S");

        PopulateStaticControls();
        ApplyLocalization();
        UpdateElevationBanner();
        UpdateQuotaBadges();
        RefreshCaptureTargets();
        RefreshAccessLabels();
        RefreshBlockedAppsView();
        RefreshLogView();

        Navigate("chat");
        _isInitializing = false;
        _quotaTimer.Start();
        UpdateTurnControls();

        _ = RefreshProviderStatusAndModelsAsync(_settings.PreferredProvider);
    }

    private void PopulateStaticControls()
    {
        SelectProvider(_settings.PreferredProvider);

        MaxStepsBox.Value = _settings.MaxSteps;
        DisableAgyTelemetrySwitch.IsOn = _settings.DisableAgyTelemetry;
        OnDemandCheck.IsChecked = _settings.ScreenOnDemand;
        ApplyTheme();
        LanguageCombo.SelectedIndex = _settings.Language == "en" ? 1 : 0;
    }

    private void ApplyLocalization()
    {
        var l = _settings.Language;
        Title = AppLocalizer.Get("app.title", l);
        NavChatLabel.Text = AppLocalizer.Get("nav.chat", l);
        NavAccountsLabel.Text = AppLocalizer.Get("nav.accounts", l);
        NavScreenLabel.Text = AppLocalizer.Get("nav.screen", l);
        NavSafetyLabel.Text = AppLocalizer.Get("nav.safety", l);
        NavLogLabel.Text = AppLocalizer.Get("nav.log", l);
        NavSettingsLabel.Text = AppLocalizer.Get("nav.settings", l);
        SendLabel.Text = AppLocalizer.Get("btn.send", l);
        VoiceLabel.Text = _voice.IsListening ? AppLocalizer.Get("btn.voice_stop", l) : AppLocalizer.Get("btn.voice", l);
        SteerButton.Content = AppLocalizer.Get("btn.steer", l);
        ClearLogButton.Content = AppLocalizer.Get("btn.clear_log", l);
        ExportLogButton.Content = AppLocalizer.Get("btn.export_log", l);
        GoogleDetectButton.Content = AppLocalizer.Get("btn.detect_cli", l);
        CodexDetectButton.Content = AppLocalizer.Get("btn.detect_cli", l);
        GoogleLoginButton.Content = AppLocalizer.Get("btn.login_google", l);
        GoogleSubmitCodeButton.Content = AppLocalizer.Get("btn.submit_code", l);
        GoogleModelsButton.Content = AppLocalizer.Get("btn.refresh_models", l);
        CodexLoginButton.Content = AppLocalizer.Get("btn.login_codex", l);
        CodexModelsButton.Content = AppLocalizer.Get("btn.refresh_models", l);
        ClaudeCheckButton.Content = AppLocalizer.Get("btn.check_claude", l);
        RefreshTargetsButton.Content = AppLocalizer.Get("btn.refresh_targets", l);
        ToggleCaptureButton.Content = _isCaptureEnabled ? AppLocalizer.Get("btn.stop_capture", l) : AppLocalizer.Get("btn.start_capture", l);
        PromptBox.PlaceholderText = AppLocalizer.Get("lbl.prompt_placeholder", l);
        SteerBox.PlaceholderText = AppLocalizer.Get("lbl.steer_placeholder", l);
        GoogleCodeBox.PlaceholderText = AppLocalizer.Get("lbl.google_code_hint", l);
        DisableAgyTelemetrySwitch.Header = AppLocalizer.Get("lbl.disable_agy_telemetry", l);
        ScreenPrivacyNotice.Message = AppLocalizer.Get("lbl.privacy_notice", l);
        CaptureActiveBar.Message = AppLocalizer.Get("lbl.capture_active", l);
        AdminWarningBar.Message = AppLocalizer.Get("lbl.admin_warning", l);
        ScreenStatusText.Text = _isCaptureEnabled ? AppLocalizer.Get("lbl.capture_active", l) : AppLocalizer.Get("lbl.capture_off", l);
        SafetyModeLabel.Text = AppLocalizer.Get("lbl.mode", l);
        SafetyModeCombo.SelectedItem = null;
        FullSafetyOption.Content = T("lbl.mode_full");
        SupervisedSafetyOption.Content = AppLocalizer.Get("lbl.mode_supervised", l);
        GuidedSafetyOption.Content = AppLocalizer.Get("lbl.mode_guided", l);
        SafetyModeCombo.SelectedItem = _settings.SafetyMode switch
        {
            SafetyMode.FullAccess => FullSafetyOption,
            SafetyMode.Guided => GuidedSafetyOption,
            _ => SupervisedSafetyOption
        };
        LocalizeDashboard();
        MaxStepsBox.Header = AppLocalizer.Get("lbl.max_steps", l);
        BlockedAppsLabel.Text = AppLocalizer.Get("lbl.blocked_apps", l);
        VmTipText.Text = AppLocalizer.Get("lbl.vm_tip", l);
        LanguageLabel.Text = AppLocalizer.Get("lbl.language", l);
        _indicator.UpdateLabel(AppLocalizer.Get("lbl.indicator_banner", l), "STOP");
        UpdateQuotaBadges();
        UpdateElevationBanner();
    }

    private void UpdateElevationBanner()
    {
        var elevated = _orchestrator.Safety.ElevationDetector.IsCurrentProcessElevated();
        AdminWarningBar.IsOpen = elevated;
        ElevationStatusText.Text = elevated
            ? AppLocalizer.Get("lbl.admin_warning", _settings.Language)
            : AppLocalizer.Get("status.no_elevated_ok", _settings.Language);
    }

    private void UpdateQuotaBadges()
    {
        var l = _settings.Language;
        var lim = _orchestrator.Safety.StepLimiter;
        StepProgress.Maximum = lim.MaxSteps;
        StepProgress.Value = lim.CurrentSteps;
        StepsBadgeText.Text = $"{AppLocalizer.Get("lbl.steps", l)}: {lim.CurrentSteps}/{lim.MaxSteps}";
        var tokens = lim.EstimatedTokens == 0 ? "—" : lim.EstimatedTokens.ToString("N0");
        TokensBadgeText.Text = $"{AppLocalizer.Get("lbl.tokens", l)}: {tokens}";
    }

    private void Navigate(string tag)
    {
        _page = tag;
        UpdateNavigation();
        ChatPage.Visibility = tag == "chat" ? Visibility.Visible : Visibility.Collapsed;
        AccountsPage.Visibility = tag == "accounts" ? Visibility.Visible : Visibility.Collapsed;
        ScreenPage.Visibility = tag == "screen" ? Visibility.Visible : Visibility.Collapsed;
        SafetyPage.Visibility = tag == "safety" ? Visibility.Visible : Visibility.Collapsed;
        LogPage.Visibility = tag == "log" ? Visibility.Visible : Visibility.Collapsed;
        SettingsPage.Visibility = tag == "settings" ? Visibility.Visible : Visibility.Collapsed;

        if (tag == "accounts")
            foreach (var kind in Enum.GetValues<ProviderKind>())
                if (_providerStatus.GetValueOrDefault(kind) != ProviderStatus.WaitingForCode)
                    _ = RefreshProviderStatusAndModelsAsync(kind, loadModels: kind == _orchestrator.ActiveKind && TopModelCombo.Items.Count == 0);
        if (tag == "screen" && !_isCaptureEnabled && !_isAgentBusy)
            RefreshCaptureTargets();
        if (tag == "log")
            RefreshLogView();
    }

    private void SelectProvider(ProviderKind kind)
    {
        var tag = kind.ToString();
        TopProviderCombo.SelectedItem = TopProviderCombo.Items.OfType<ComboBoxItem>()
            .First(item => item.Tag is string choice && choice == tag);
    }

    private async void TopProviderCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializing || _isClosing || TopProviderCombo.SelectedItem is not ComboBoxItem { Tag: string tag } ||
            !Enum.TryParse<ProviderKind>(tag, out var kind) || kind == _orchestrator.ActiveKind)
            return;

        await SwitchProviderAsync(kind);
    }

    private async Task SwitchProviderAsync(ProviderKind kind)
    {
        _sessionChanges++;
        UpdateTurnControls();
        try
        {
            await EndActiveSessionAsync("Provider changed");
            await _orchestrator.SwitchProviderAsync(kind);
            _settings.PreferredProvider = kind;
            _settingsService.Save(_settings);
            TopModelCombo.ItemsSource = null;
            SetReadyStatus();
            await RefreshProviderStatusAndModelsAsync(kind);
        }
        catch (Exception ex)
        {
            SelectProvider(_orchestrator.ActiveKind);
            AddMessage("Error", ex.Message, "#C42B1C");
        }
        finally
        {
            _sessionChanges--;
            UpdateTurnControls();
        }
    }

    private async Task RefreshProviderStatusAndModelsAsync(ProviderKind kind, bool loadModels = true)
    {
        try
        {
            var provider = _orchestrator.GetProvider(kind);
            var revision = ++_refreshRevisions[(int)kind];
            var detect = await provider.DetectAsync(_windowLifetime.Token);
            var models = loadModels ? await provider.ListModelsAsync(_windowLifetime.Token) : null;

            RunOnUi(() =>
            {
                if (_refreshRevisions[(int)kind] != revision || _providerStatus.GetValueOrDefault(kind) == ProviderStatus.WaitingForCode) return;
                _providerStatus[kind] = detect.Status;
                UpdateProviderCard(kind, detect.Status);
                GetProviderStatusText(kind).Text = ProviderStatusLabel(detect.Status) +
                    (detect.VersionText is null ? "" : $"  ·  {detect.VersionText}");

                if (_orchestrator.ActiveKind == kind && !_isAgentBusy) SetReadyStatus();
                if (_orchestrator.ActiveKind == kind && models is not null)
                {
                    var selectedId = TopModelCombo.SelectedValue as string ?? _settings.SelectedModels.GetValueOrDefault(kind);
                    _loadingModels = true;
                    try
                    {
                        TopModelCombo.ItemsSource = models;
                        TopModelCombo.SelectedItem = models.FirstOrDefault(m => m.Id == selectedId) ??
                            models.FirstOrDefault(m => m.IsDefault) ?? models.FirstOrDefault();
                    }
                    finally { _loadingModels = false; }
                }
            });
        }
        catch (Exception ex)
        {
            RunOnUi(() => AddMessage("Error", ex.Message, "#C42B1C"));
        }
    }

    private TextBlock GetProviderStatusText(ProviderKind kind) => kind switch
    {
        ProviderKind.GoogleAntigravity => GoogleStatusText,
        ProviderKind.CodexAppServer => CodexStatusText,
        _ => ClaudeStatusText
    };

    private void UpdateTurnControls()
    {
        var idle = !_isClosing && _sessionChanges == 0;
        SendButton.IsEnabled = idle && !_isAgentBusy && !string.IsNullOrWhiteSpace(PromptBox.Text);
        GoogleModelsButton.IsEnabled = CodexModelsButton.IsEnabled = idle && !_isAgentBusy;
        GoogleLoginButton.IsEnabled = CodexLoginButton.IsEnabled = idle && !_isAgentBusy;
        NewChatButton.IsEnabled = idle && !_isAgentBusy;
        SteerRow.Visibility = _isAgentBusy ? Visibility.Visible : Visibility.Collapsed;
        WorkingRing.IsActive = _isAgentBusy;
        WorkingRing.Visibility = SteerRow.Visibility;
        StatusDot.Visibility = _isAgentBusy ? Visibility.Collapsed : Visibility.Visible;
        CaptureTargetCombo.IsEnabled = RefreshTargetsButton.IsEnabled = !_isCaptureEnabled && !_isAgentBusy && idle;
        OnDemandCheck.IsEnabled = idle && !_isAgentBusy && !_isCaptureEnabled;
        SafetyModeCombo.IsEnabled = idle && !_isAgentBusy;
        MaxStepsBox.IsEnabled = idle && !_isAgentBusy;
        TopProviderCombo.IsEnabled = idle && !_isAgentBusy;
        TopModelCombo.IsEnabled = idle && !_isAgentBusy;
        SteerButton.IsEnabled = idle && _isAgentBusy;
    }

    private void FinishTurn()
    {
        var cancellation = _turnCancellation;
        _turnCancellation = null;
        cancellation?.Cancel();
        cancellation?.Dispose();
        _isAgentBusy = false;
        _toolsInTurn.Clear();
        HideOnDemandIndicator();
        SteerBox.Text = string.Empty;
        _streamingAssistantMessage = null;
        UpdateTurnControls();
        UpdateQuotaBadges();
    }

    private async void PromptBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter && !Microsoft.UI.Input.InputKeyboardSource
            .GetKeyStateForCurrentThread(VirtualKey.Shift).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down))
        {
            e.Handled = true;
            await SendCurrentPromptAsync();
        }
    }

    private async void SendButton_Click(object sender, RoutedEventArgs e) => await SendCurrentPromptAsync();

    private async Task SendCurrentPromptAsync()
    {
        var prompt = PromptBox.Text.Trim();
        if (string.IsNullOrEmpty(prompt))
            return;

        if (VoiceCommandService.IsStopCommand(prompt))
        {
            PromptBox.Text = string.Empty;
            await TriggerEmergencyStopAsync("Text stop command");
            return;
        }

        if (_isAgentBusy || _isClosing || _sessionChanges != 0)
            return;

        PromptBox.Text = string.Empty;
        AddMessage(T("chat.you"), prompt, "#00897B");
        _streamingAssistantMessage = null;
        _isAgentBusy = true;
        var cancellation = new CancellationTokenSource();
        _turnCancellation = cancellation;
        var ct = cancellation.Token;
        UpdateTurnControls();
        StatusText.Text = AppLocalizer.Get("status.running", _settings.Language);

        try
        {
            var selectedModel = TopModelCombo.SelectedValue as string;
            var target = CaptureTargetCombo.SelectedItem as CaptureTargetChoice;
            await _orchestrator.EnsureSessionAsync(_settings, selectedModel, _isCaptureEnabled, target, ct);
            ct.ThrowIfCancellationRequested();
            await _orchestrator.ActiveProvider.SendPromptAsync(prompt, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            if (ReferenceEquals(_turnCancellation, cancellation))
            {
                AddMessage("Error", ex.Message, "#C42B1C");
                await EndActiveSessionAsync("Provider request failed");
                if (!_isClosing)
                    StatusText.Text = AppLocalizer.Get("status.ready", _settings.Language);
            }
        }
    }

    private async void SteerButton_Click(object sender, RoutedEventArgs e)
    {
        var correction = SteerBox.Text.Trim();
        if (string.IsNullOrEmpty(correction))
            return;
        SteerBox.Text = string.Empty;
        await SendLiveCorrectionAsync(correction);
    }

    private async Task SendLiveCorrectionAsync(string correction)
    {
        if (VoiceCommandService.IsStopCommand(correction))
        {
            await TriggerEmergencyStopAsync("Voice/Steer stop command");
            return;
        }

        if (_turnCancellation is not { IsCancellationRequested: false } turn || _sessionChanges != 0)
            return;

        var ct = turn.Token;
        AddMessage(T("btn.steer"), correction, "#9D5D00");
        try
        {
            await _orchestrator.ActiveProvider.SteerAsync(correction, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            AddMessage("Error", ex.Message, "#C42B1C");
        }
    }

    private async void VoiceButton_Click(object sender, RoutedEventArgs e)
    {
        VoiceButton.IsEnabled = false;
        try
        {
            var started = false;
            if (_voice.IsListening)
                await _voice.StopListeningAsync();
            else
                started = await _voice.StartListeningAsync(_settings.Language, _windowLifetime.Token);
            if (_isClosing)
                return;
            VoiceLabel.Text = started ? AppLocalizer.Get("btn.voice_stop", _settings.Language) : AppLocalizer.Get("btn.voice", _settings.Language);
            if (!_isAgentBusy)
                StatusText.Text = AppLocalizer.Get(started ? "status.voice_listening" : "status.ready", _settings.Language);
        }
        finally
        {
            if (!_isClosing)
                VoiceButton.IsEnabled = true;
        }
    }

    private void OnVoicePhraseRecognized(object? sender, string phrase)
    {
        RunOnUi(async () =>
        {
            if (!_voice.IsListening) return;
            if (VoiceCommandService.IsStopCommand(phrase))
            {
                await TriggerEmergencyStopAsync($"Voice stop: '{phrase}'");
                return;
            }

            if (_isAgentBusy)
            {
                await SendLiveCorrectionAsync(phrase);
            }
            else
            {
                PromptBox.Text = phrase;
                await SendCurrentPromptAsync();
            }
        });
    }

    private async void EmergencyStopButton_Click(object sender, RoutedEventArgs e) =>
        await TriggerEmergencyStopAsync("STOP button");

    private async Task TriggerEmergencyStopAsync(string reason)
    {
        var ending = EndActiveSessionAsync(reason, force: true);
        var silence = _voice.StopListeningAsync();
        VoiceLabel.Text = T("btn.voice");
        SetCaptureState(false);
        StatusText.Text = T("status.stopped");
        StatusDot.Fill = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.IndianRed);
        AddMessage("STOP", reason, "#C42B1C");
        _orchestrator.ActionLog.Record(new ActionLogEntry(
            DateTimeOffset.UtcNow, "emergency_stop", "global", "stop", "Critical", "stopped", _orchestrator.ActiveKind.ToString(), reason));
        await Task.WhenAll(ending, silence);
    }

    private async Task EndActiveSessionAsync(string reason, bool force = false)
    {
        if (!force && !_isAgentBusy && !_orchestrator.IsSessionStarted)
            return;

        _sessionChanges++;
        _orchestrator.Safety.EmergencyStop.Trigger(reason);
        _turnCancellation?.Cancel();
        _approvalDialog?.Hide();
        UpdateTurnControls();
        try
        {
            await _orchestrator.EndSessionAsync();
        }
        catch (Exception ex)
        {
            if (!_isClosing)
                AddMessage("Error", ex.Message, "#C42B1C");
        }
        finally
        {
            _sessionChanges--;
            FinishTurn();
        }
    }

    private void OnProviderEvent(object? sender, ProviderEvent evt)
    {
        if (sender is not IAgentProvider provider)
            return;

        RunOnUi(async () =>
        {
            if (evt is StatusEvent status)
            {
                _providerStatus[provider.Kind] = status.Status;
                UpdateProviderCard(provider.Kind, status.Status);
                GetProviderStatusText(provider.Kind).Text = status.Message;
            }

            if (evt is ApprovalRequestedEvent approval)
            {
                await HandleNativeAgentApprovalAsync(provider, approval.Request);
                return;
            }

            if (provider.Kind != _orchestrator.ActiveKind)
                return;
            if (evt is TextDeltaEvent or ToolCallEvent or TurnCompletedEvent &&
                (!_isAgentBusy || _turnCancellation?.IsCancellationRequested != false))
                return;

            switch (evt)
            {
                case TextDeltaEvent td:
                    if (td.IsThought) break;
                    if (_streamingAssistantMessage is null)
                    {
                        _streamingAssistantMessage = NewMessage(_orchestrator.ActiveProvider.DisplayName, td.Text, "#009781");
                        _messages.Add(_streamingAssistantMessage);
                    }
                    else
                    {
                        _streamingAssistantMessage.Text += td.Text;
                    }
                    ChatListView.ScrollIntoView(_streamingAssistantMessage);
                    break;

                case ToolCallEvent tc:
                    _streamingAssistantMessage = null;
                    ShowToolActivity(tc);
                    break;

                case StatusEvent st:
                    if (!_isAgentBusy && _sessionChanges == 0)
                        StatusText.Text = ProviderStatusLabel(st.Status);
                    break;

                case LoginUrlEvent lu:
                    GetProviderStatusText(provider.Kind).Text = lu.Instructions;
                    break;

                case UsageEvent:
                    UpdateQuotaBadges();
                    break;

                case TurnCompletedEvent:
                    FinishTurn();
                    SetReadyStatus();
                    break;

                case ProviderErrorEvent err:
                    AddMessage(T("chat.notice"), LogRedactor.Redact(err.Message), "#9D5D00");
                    break;

            }
        });
    }

    private async Task<ApprovalResponseMessage> HandleMcpApprovalRequestAsync(ApprovalRequestMessage req, CancellationToken ct)
    {
        var tcs = new TaskCompletionSource<ApprovalResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!RunOnUi(async () =>
        {
            if (_turnCancellation is not { IsCancellationRequested: false } turn || _sessionChanges != 0)
            {
                tcs.TrySetResult(new ApprovalResponseMessage(req.RequestId, Approved: false, Note: "no_active_turn"));
                return;
            }

            if (req.Action == "active_turn" || _settings.SafetyMode == SafetyMode.FullAccess)
            {
                var ready = req.Action == "active_turn" && _settings.SafetyMode == SafetyMode.FullAccess &&
                    !_orchestrator.Safety.EmergencyStop.CheckExternalStopSignal() && !ct.IsCancellationRequested;
                if (ready && req.TargetDescription is "capture_screen" or "capture_window" or "get_ui_tree")
                    ready = EnsureCaptureIndicator();
                tcs.TrySetResult(new ApprovalResponseMessage(req.RequestId, ready, Note: "desktop_turn"));
                return;
            }

            var entered = false;
            try
            {
                using var approvalLifetime = CancellationTokenSource.CreateLinkedTokenSource(ct, turn.Token);
                approvalLifetime.CancelAfter(TimeSpan.FromMinutes(2));
                await _dialogLock.WaitAsync(approvalLifetime.Token);
                entered = true;
                var l = _settings.Language;
                var reason = l == "en" ? req.ReasonEn : req.ReasonIt;
                var body = new StackPanel { Spacing = 8 };
                if (req.SuspiciousScreenText)
                {
                    body.Children.Add(new InfoBar
                    {
                        Severity = InfoBarSeverity.Error,
                        IsOpen = true,
                        IsClosable = false,
                        Message = AppLocalizer.Get("dlg.suspicious_banner", l)
                    });
                }
                body.Children.Add(new TextBlock { Text = $"{req.Action} — {req.TargetDescription}", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
                body.Children.Add(new TextBlock { Text = $"Risk: {req.RiskLevel}\n{reason}", TextWrapping = TextWrapping.Wrap });
                if (!string.IsNullOrWhiteSpace(req.DetailPreview))
                    body.Children.Add(new TextBox { Text = req.DetailPreview, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, MaxHeight = 140 });

                var dlg = new ContentDialog
                {
                    XamlRoot = RootGrid.XamlRoot,
                    Title = AppLocalizer.Get("dlg.confirm_title", l),
                    Content = body,
                    PrimaryButtonText = AppLocalizer.Get("btn.approve", l),
                    SecondaryButtonText = AppLocalizer.Get("btn.deny", l),
                    CloseButtonText = "STOP",
                    DefaultButton = ContentDialogButton.Secondary
                };

                var result = await ShowApprovalDialogAsync(dlg, approvalLifetime.Token);
                tcs.TrySetResult(result switch
                {
                    ContentDialogResult.Primary => new ApprovalResponseMessage(req.RequestId, Approved: true),
                    ContentDialogResult.None => new ApprovalResponseMessage(req.RequestId, Approved: false, EmergencyStop: true),
                    _ => new ApprovalResponseMessage(req.RequestId, Approved: false, Note: "user_denied")
                });
                if (result == ContentDialogResult.None)
                    DispatcherQueue.TryEnqueue(async () => await TriggerEmergencyStopAsync("Approval dialog STOP"));
            }
            catch
            {
                tcs.TrySetResult(new ApprovalResponseMessage(req.RequestId, Approved: false, Note: "dialog_unavailable"));
            }
            finally
            {
                if (entered)
                    _dialogLock.Release();
            }
        }))
            return new ApprovalResponseMessage(req.RequestId, Approved: false, Note: "window_unavailable");

        return await tcs.Task.WaitAsync(ct).ConfigureAwait(false);
    }

    private async Task HandleNativeAgentApprovalAsync(IAgentProvider provider, AgentApprovalRequest req)
    {
        if (provider.Kind != _orchestrator.ActiveKind ||
            _turnCancellation is not { IsCancellationRequested: false } turn || _sessionChanges != 0)
        {
            await provider.ResolveApprovalAsync(new AgentApprovalResponse(req.RequestId, Approved: false, CancelTurn: true));
            return;
        }

        if (_settings.SafetyMode == SafetyMode.FullAccess)
        {
            var allowed = !_orchestrator.Safety.EmergencyStop.CheckExternalStopSignal() &&
                req.Provider == provider.Kind && req.Kind is "command_execution" or "file_change" or "acp_permission";
            await provider.ResolveApprovalAsync(new AgentApprovalResponse(req.RequestId, allowed, CancelTurn: !allowed));
            return;
        }

        var entered = false;
        var stopRequested = false;
        var response = new AgentApprovalResponse(req.RequestId, Approved: false, CancelTurn: true);
        try
        {
            using var approvalLifetime = CancellationTokenSource.CreateLinkedTokenSource(turn.Token);
            approvalLifetime.CancelAfter(TimeSpan.FromMinutes(2));
            await _dialogLock.WaitAsync(approvalLifetime.Token);
            entered = true;
            var l = _settings.Language;
            var dlg = new ContentDialog
            {
                XamlRoot = RootGrid.XamlRoot,
                Title = req.Title,
                Content = new TextBox { Text = req.Details, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, MaxHeight = 200 },
                PrimaryButtonText = AppLocalizer.Get("btn.approve", l),
                SecondaryButtonText = AppLocalizer.Get("btn.deny", l),
                CloseButtonText = "STOP",
                DefaultButton = ContentDialogButton.Secondary
            };
            var res = await ShowApprovalDialogAsync(dlg, approvalLifetime.Token);
            stopRequested = res == ContentDialogResult.None;
            response = res switch
            {
                ContentDialogResult.Primary => new AgentApprovalResponse(req.RequestId, Approved: true),
                ContentDialogResult.None => new AgentApprovalResponse(req.RequestId, Approved: false, CancelTurn: true),
                _ => new AgentApprovalResponse(req.RequestId, Approved: false)
            };
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            if (!_isClosing)
                AddMessage("Error", ex.Message, "#C42B1C");
        }
        finally
        {
            if (entered)
                _dialogLock.Release();
        }
        await provider.ResolveApprovalAsync(response);
        if (stopRequested)
            await TriggerEmergencyStopAsync("Approval dialog STOP");
    }

    private async Task<ContentDialogResult> ShowApprovalDialogAsync(ContentDialog dialog, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var mainWindow = WindowNative.GetWindowHandle(this);
        var previousWindow = GetForegroundWindow();
        _approvalDialog = dialog;
        using var cancelDialog = ct.Register(() => DispatcherQueue.TryEnqueue(() =>
        {
            if (ReferenceEquals(_approvalDialog, dialog))
                dialog.Hide();
        }));
        try
        {
            var result = await dialog.ShowAsync();
            ct.ThrowIfCancellationRequested();
            if (result == ContentDialogResult.Primary && previousWindow != 0 &&
                previousWindow != mainWindow && GetForegroundWindow() == mainWindow)
                SetForegroundWindow(previousWindow);
            return result;
        }
        finally
        {
            _approvalDialog = null;
        }
    }

    private async void GoogleDetectButton_Click(object sender, RoutedEventArgs e) =>
        await RefreshProviderStatusAndModelsAsync(ProviderKind.GoogleAntigravity);

    private async void GoogleLoginButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            await _orchestrator.GetProvider(ProviderKind.GoogleAntigravity).StartLoginAsync();
            GoogleStatusText.Text = AppLocalizer.Get("status.google_waiting_code", _settings.Language);
        }
        catch (Exception ex)
        {
            GoogleStatusText.Text = ex.Message;
        }
    }

    private async void GoogleSubmitCodeButton_Click(object sender, RoutedEventArgs e)
    {
        var code = GoogleCodeBox.Password;
        GoogleCodeBox.Password = string.Empty; // Immediately clear pasted code from UI memory.
        try
        {
            await _orchestrator.GetProvider(ProviderKind.GoogleAntigravity).SubmitLoginCodeAsync(code);
            GoogleStatusText.Text = _settings.Language == "en"
                ? "Code sent to agy. Waiting for sign-in confirmation..."
                : "Codice inviato ad agy. In attesa di conferma accesso...";
        }
        catch (Exception ex)
        {
            GoogleStatusText.Text = ex.Message;
        }
    }

    private async void GoogleModelsButton_Click(object sender, RoutedEventArgs e) =>
        await ShowModelsAsync(ProviderKind.GoogleAntigravity);

    private async void DisableAgyTelemetrySwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (_isInitializing) return;
        _settings.DisableAgyTelemetry = DisableAgyTelemetrySwitch.IsOn;
        _settingsService.Save(_settings);
        if (_orchestrator.ActiveKind == ProviderKind.GoogleAntigravity)
            await EndActiveSessionAsync("Telemetry preference changed");
    }

    private async void CodexDetectButton_Click(object sender, RoutedEventArgs e) =>
        await RefreshProviderStatusAndModelsAsync(ProviderKind.CodexAppServer);

    private async void CodexLoginButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            await _orchestrator.GetProvider(ProviderKind.CodexAppServer).StartLoginAsync();
        }
        catch (Exception ex)
        {
            CodexStatusText.Text = ex.Message;
        }
    }

    private async void CodexModelsButton_Click(object sender, RoutedEventArgs e) =>
        await ShowModelsAsync(ProviderKind.CodexAppServer);

    private async void ClaudeCheckButton_Click(object sender, RoutedEventArgs e) =>
        await RefreshProviderStatusAndModelsAsync(ProviderKind.ClaudeCode);

    private void RefreshTargetsButton_Click(object sender, RoutedEventArgs e) => RefreshCaptureTargets();

    private void RefreshCaptureTargets()
    {
        if (_isCaptureEnabled || _isAgentBusy)
            return;
        var selected = CaptureTargetCombo.SelectedItem as CaptureTargetChoice;
        var targets = DisplayTargetEnumerator.ListTargets(_orchestrator.Safety.BlockedApps);
        CaptureTargetCombo.ItemsSource = targets;
        CaptureTargetCombo.SelectedItem = _isInitializing ? targets.FirstOrDefault(t => !t.IsWindow) :
            targets.FirstOrDefault(t => selected is not null && t.MonitorDeviceName == selected.MonitorDeviceName &&
                t.WindowHwnd == selected.WindowHwnd && t.WindowProcessId == selected.WindowProcessId);
    }

    private async void ToggleCaptureButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isClosing || _sessionChanges != 0)
            return;
        var enable = !_isCaptureEnabled;
        if (enable && (CaptureTargetCombo.SelectedItem is not CaptureTargetChoice { IsBlocked: false } ||
            _orchestrator.FindMcpExecutablePath() is null))
        {
            var message = _settings.Language == "en"
                ? "Screen sharing requires a selected target and OpenSpace.Mcp."
                : "Per condividere lo schermo seleziona un bersaglio e verifica che OpenSpace.Mcp sia disponibile.";
            ScreenStatusText.Text = message;
            return;
        }

        try
        {
            var ending = EndActiveSessionAsync("Screen sharing permission changed");
            SetCaptureState(enable);
            await ending;
            if (!_isClosing)
                StatusText.Text = AppLocalizer.Get("status.ready", _settings.Language);
        }
        catch (Exception ex)
        {
            SetCaptureState(false);
            AddMessage("Error", ex.Message, "#C42B1C");
        }
    }

    private void SetCaptureState(bool enabled)
    {
        if (enabled)
        {
            _indicator.UpdateLabel(AppLocalizer.Get("lbl.indicator_banner", _settings.Language), "STOP");
            _indicator.AppWindow.Show(false);
        }
        else if (_isCaptureEnabled || _showingOnDemand)
        {
            _indicator.AppWindow.Hide();
        }

        _showingOnDemand = false;
        _isCaptureEnabled = enabled;
        CaptureTargetCombo.IsEnabled = !enabled;
        RefreshTargetsButton.IsEnabled = !enabled;
        CaptureActiveBar.IsOpen = enabled;
        ToggleCaptureButton.Content = enabled
            ? AppLocalizer.Get("btn.stop_capture", _settings.Language)
            : AppLocalizer.Get("btn.start_capture", _settings.Language);
        RefreshAccessLabels();
        if (!_isClosing) UpdateTurnControls();
    }

    private async void SafetyModeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializing || SafetyModeCombo.SelectedItem is not ComboBoxItem selected)
            return;
        var mode = selected == FullSafetyOption ? SafetyMode.FullAccess :
            selected == GuidedSafetyOption ? SafetyMode.Guided : SafetyMode.Supervised;
        if (mode == _settings.SafetyMode)
            return;
        _settings.SafetyMode = mode;
        _orchestrator.Safety.Mode = mode;
        _settingsService.Save(_settings);
        SetCaptureState(false);
        await EndActiveSessionAsync("Safety mode changed");
        SetReadyStatus();
    }

    private async void MaxStepsBox_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (_isInitializing || double.IsNaN(args.NewValue))
            return;
        var value = Math.Clamp((int)args.NewValue, 1, 500);
        _settings.MaxSteps = value;
        _orchestrator.Safety.StepLimiter.MaxSteps = value;
        _settingsService.Save(_settings);
        await EndActiveSessionAsync("Step limit changed");
        UpdateQuotaBadges();
    }

    private async void AddBlockedAppButton_Click(object sender, RoutedEventArgs e)
    {
        var raw = ExtraBlockedAppBox.Text.Trim();
        if (string.IsNullOrEmpty(raw))
            return;
        var norm = BlockedAppsPolicy.NormalizeProcessName(raw);
        if (!_settings.ExtraBlockedApps.Contains(norm, StringComparer.OrdinalIgnoreCase))
        {
            _settings.ExtraBlockedApps.Add(norm);
            _orchestrator.Safety.BlockedApps.AddBlockedProcess(norm);
            _settingsService.Save(_settings);
            var ending = EndActiveSessionAsync("Blocked apps changed");
            SetCaptureState(false);
            await ending;
        }
        ExtraBlockedAppBox.Text = string.Empty;
        RefreshBlockedAppsView();
        RefreshCaptureTargets();
    }

    private void RefreshBlockedAppsView()
    {
        var all = _orchestrator.Safety.BlockedApps.BlockedProcesses
            .Concat(_settings.ExtraBlockedApps)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(x => x);
        BlockedAppsTextBox.Text = string.Join(", ", all);
    }

    private void RefreshLogButton_Click(object sender, RoutedEventArgs e) => RefreshLogView();

    private void RefreshLogView()
    {
        LogPathText.Text = _orchestrator.ActionLog.FilePath;
        _recentLog = _orchestrator.ActionLog.GetRecent(500).Reverse().ToArray();
        FilterLog();
    }

    private void ExportLogButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var reportPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                $"open-space-log-{DateTime.Now:yyyyMMdd-HHmmss}.md");
            File.WriteAllText(reportPath, _orchestrator.ActionLog.ExportReadableReport(_settings.Language));
            LogPathText.Text = $"{T("log.exported")} {reportPath}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogPathText.Text = ex.Message;
        }
    }

    private void ClearLogButton_Click(object sender, RoutedEventArgs e)
    {
        _orchestrator.ActionLog.Clear();
        RefreshLogView();
    }

    private void LanguageCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializing || LanguageCombo.SelectedItem is not ComboBoxItem item || item.Tag is not string lang)
            return;
        _settings.Language = lang;
        _settingsService.Save(_settings);
        ApplyLocalization();
        RefreshLogView();
    }

    private void AddMessage(string role, string text, string accentHex)
    {
        StartPage.Visibility = Visibility.Collapsed;
        ChatListView.Visibility = Visibility.Visible;
        _messages.Add(NewMessage(role, text, accentHex));
        if (_messages.Count > 0)
            ChatListView.ScrollIntoView(_messages[^1]);
    }

    private bool RunOnUi(Action action)
    {
        if (_isClosing)
            return false;
        if (DispatcherQueue.HasThreadAccess)
        {
            action();
            return true;
        }
        return DispatcherQueue.TryEnqueue(() =>
        {
            if (!_isClosing)
                action();
        });
    }

    private async void MainWindow_Closed(object sender, WindowEventArgs args)
    {
        _isClosing = true;
        _windowLifetime.Cancel();
        _quotaTimer.Stop();
        _orchestrator.Safety.EmergencyStop.Trigger("Open Space closed");
        _turnCancellation?.Cancel();
        _approvalDialog?.Hide();
        _hotkey.Dispose();
        try { _indicator.Close(); } catch { }
        await EndActiveSessionAsync("Open Space closed", force: true);
        await _voice.DisposeAsync();
        await _orchestrator.DisposeAsync();
        _windowLifetime.Dispose();
    }

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(nint hwnd);
}
