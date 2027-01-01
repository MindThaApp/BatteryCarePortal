using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Portal.Core.Battery;
using Portal.Core.Services;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Portal.Core.Localization;
using Windows.System;

namespace BatteryCarePortal.Pages;

public sealed partial class SettingsPage : Page
{
    private readonly string _resetHelp;
    private readonly string _betaHelp;
    private bool _updating;
    private bool _busy;
    private bool _isDefaultAppearance = true;
    private bool _betaOptIn;
    private string? _loadError;
    private string? _saveError;
    private SettingsPageStateModel? _stateModel;
    // Locked while the values on screen may be defaults that stand in for a file that could not be opened.
    private CrashChoiceProblem _shownProblem;
    private string _languageSetting = "";
    private Action? _syncLanguage;
    private Action? _openLanguageSheet;
    private Action? _closeLanguageSheet;

    public SettingsPage()
    {
        InitializeComponent();
        _resetHelp = AutomationProperties.GetHelpText(ResetAppearanceButton);
        _betaHelp = AutomationProperties.GetHelpText(BetaSwitch);
        StatusInfo.Closed += (_, e) =>
        {
            if (e.Reason == InfoBarCloseReason.CloseButton) ShowBetaReason(statusBarClosed: true);
        };
        LayoutHelper.AlignToStart(Column);
        AddLanguage();
        Controls.ErrorCopy.Attach(StatusInfo);
        Loaded += (_, _) =>
        {
            AppServices.CrashChoice.Changed -= OnCrashChoiceChanged;
            AppServices.CrashChoice.Changed += OnCrashChoiceChanged;
            AppServices.ChargeStateChanged += OnCheckAnswerMayHaveChanged;
            ShowStoredValue();
        };
        Unloaded += (_, _) =>
        {
            AppServices.CrashChoice.Changed -= OnCrashChoiceChanged;
            AppServices.ChargeStateChanged -= OnCheckAnswerMayHaveChanged;
        };
        ShowAbout();
        var escape = new KeyboardAccelerator { Key = VirtualKey.Escape };
        escape.Invoked += (_, e) =>
        {
            if (CloseLanguageSheetIfOpen()) e.Handled = true;
        };
        KeyboardAccelerators.Add(escape);
    }

    private const string IssuesUrl = "https://github.com/MindThaApp/BatteryCarePortal/issues";
    private const string PrivacyUrl = "https://github.com/MindThaApp/BatteryCarePortal/blob/main/docs/privacy-policy.md";

    private void ShowAbout()
    {
        string version = AppVersion.Short;
        AboutName.Text = Strings.Get("AppName");
        AboutVersion.Text = string.Format(Strings.Get("SettingsAboutVersion"), version.Length > 0 ? version : "?");
        AboutLicence.Text = Strings.Get("SettingsAboutLicence");
        CopyVersionButton.Content = Strings.Get("SettingsAboutCopy");
        WhatsNewButton.Content = Strings.Get("SettingsAboutWhatsNew");
        WhatsNewButton.Visibility = WhatsNewWindow.HasFor(version) ? Visibility.Visible : Visibility.Collapsed;
        FeedbackButton.Content = Strings.Get("SettingsAboutFeedback");
        EmailButton.Content = Strings.Get("SettingsAboutEmail");
        PrivacyButton.Content = Strings.Get("SettingsAboutPrivacy");
        DataFolderButton.Content = Strings.Get("SettingsAboutDataFolder");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(CopyVersionButton, Strings.Get("SettingsAboutCopyName"));
    }

    private void OnCopyVersion(object sender, RoutedEventArgs e)
    {
        try
        {
            var data = new Windows.ApplicationModel.DataTransfer.DataPackage();
            data.SetText($"{Strings.Get("AppName")} {AppVersion.Short}");
            Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(data);
        }
        catch (Exception ex) { ShowAboutFailure(ex); }
    }

    private void OnWhatsNew(object sender, RoutedEventArgs e) => App.Instance?.ShowWhatsNew();

    private async void OnFeedback(object sender, RoutedEventArgs e) => await OpenLinkAsync(IssuesUrl);

    private async void OnEmail(object sender, RoutedEventArgs e) => await OpenLinkAsync("mailto:mindthaapp@gmail.com");

    private async void OnPrivacy(object sender, RoutedEventArgs e) => await OpenLinkAsync(PrivacyUrl);

    private async Task OpenLinkAsync(string url)
    {
        try
        {
            if (!await Windows.System.Launcher.LaunchUriAsync(new Uri(url))) ShowAboutFailure(PageErrors.WithoutDetail("SettingsAboutFailed"));
        }
        catch (Exception ex) { ShowAboutFailure(ex); }
    }

    // Read only: Explorer opens the folder; the app changes nothing in it.
    private void OnOpenDataFolder(object sender, RoutedEventArgs e)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe") { ArgumentList = { AppServices.StateFolder }, UseShellExecute = false });
        }
        catch (Exception ex) { ShowAboutFailure(ex); }
    }

    private void ShowAboutFailure(Exception ex)
    {
        PageErrors.Note("settings page: about", ex);
        ShowAboutFailure(PageErrors.WithoutDetail("SettingsAboutFailed"));
    }

    private void ShowAboutFailure(string failed)
    {
        // A crash notice keeps its words and its button; the failure goes under it.
        if (_stateModel is { IsCrashNotice: true } model)
        {
            StatusInfo.Content = CrashNotice.Text(Strings.Get(model.StatusKey), model.ErrorDetail, model.OtherError, failed);
            StatusInfo.IsOpen = true;
            return;
        }

        StatusInfo.Severity = InfoBarSeverity.Warning;
        StatusInfo.Content = null;
        StatusInfo.Message = failed;
        StatusInfo.IsOpen = true;
        ShowBetaReason(statusBarClosed: true);
    }

    private void ShowStoredValue()
    {
        _updating = true;
        try
        {
            BatterySettings settings = AppServices.Settings.Load(out CrashChoiceRead read);
            AppServices.CrashChoice.Refresh();
            // The lock ended between the two reads: the stored values can be shown at once.
            if (read.File == AtomicJsonFile.ReadStatus.Locked && AppServices.CrashChoice.View.Problem != CrashChoiceProblem.Locked)
                settings = AppServices.Settings.Load(out read);
            _loadError = null;
            _betaOptIn = settings.BetaOtherBrandsOptIn;
            _isDefaultAppearance = settings.Appearance.IsDefault;
            BetaSwitch.IsOn = settings.BetaOtherBrandsOptIn;
            NotifyLimitSwitch.IsOn = settings.NotifyWhenLimitReached;
            NotifyPlugInSwitch.IsOn = settings.NotifyPlugIn;
            NotifyPlugInSwitch.Header = string.Format(Strings.Get("SettingsNotifyPlugIn"), settings.LowReminderPercent);
            NotifyTopUpSwitch.IsOn = settings.NotifyTopUpFinished;
            CrashSwitch.IsOn = AppServices.CrashChoice.IsOn;
            _shownProblem = read.File == AtomicJsonFile.ReadStatus.Locked ? CrashChoiceProblem.Locked : AppServices.CrashChoice.View.Problem;
            _languageSetting = settings.Language;
            _settingsNewer = read.File == AtomicJsonFile.ReadStatus.Newer;
            _syncLanguage?.Invoke();
            ShowAppearance(settings.Appearance);
        }
        catch (Exception ex)
        {
            PageErrors.Note("settings page: load", ex);
            _loadError = PageErrors.Describe(ex);
        }
        finally
        {
            _updating = false;
        }

        ApplyStateModel();
    }

    private bool _shownCheckNotAnswered;

    /// <summary>The settings file comes from a newer version, which this one never changes.</summary>
    private bool _settingsNewer;

    // On the UI thread. Only a check that stops answering, or ends, changes this page; other charge changes leave it alone.
    private void OnCheckAnswerMayHaveChanged()
    {
        if (AppServices.CheckNotAnswered == _shownCheckNotAnswered) return;
        // The laptop answered after all: a change refused for that reason alone can be made again.
        if (!AppServices.CheckNotAnswered && _saveError == Strings.Get("ChargeStatusCheckNotAnswered")) _saveError = null;
        ApplyStateModel();
    }

    private void ApplyStateModel()
    {
        _shownCheckNotAnswered = AppServices.CheckNotAnswered;
        bool betaActive = AppServices.Support is { BetaActive: true };
        bool hasSavedOriginals = AppServices.Charge is { HasSavedOriginals: true };

        SettingsPageStateModel model = SettingsPageStateModel.Build(
            block: LimitChangeBlocks.Of(AppServices.Support?.State),
            isBusy: _busy,
            isDefaultAppearance: _isDefaultAppearance,
            betaOptIn: _betaOptIn,
            betaActive: betaActive,
            hasSavedOriginals: hasSavedOriginals,
            loadError: _loadError,
            saveError: _saveError ?? (App.Instance?.LanguageRestartFailed == true ? Strings.Get("Language_RestartFailed") : null),
            checkNotAnswered: _shownCheckNotAnswered,
            crash: CrashChoiceNotice.For(AppServices.CrashChoice.View));
        _stateModel = model;

        ApplyControlState(ThemeCombo, model.CanEditAppearance, model.AppearanceDisabledReasonKey);
        ApplyControlState(AccentCombo, model.CanEditAppearance, model.AppearanceDisabledReasonKey);
        ApplyControlState(MaterialCombo, model.CanEditAppearance, model.AppearanceDisabledReasonKey);
        ApplyControlState(CornersCombo, model.CanEditAppearance, model.AppearanceDisabledReasonKey);
        ApplyControlState(DensityCombo, model.CanEditAppearance, model.AppearanceDisabledReasonKey);
        ApplyControlState(MotionCombo, model.CanEditAppearance, model.AppearanceDisabledReasonKey);
        ApplyControlState(TextSizeCombo, model.CanEditAppearance, model.AppearanceDisabledReasonKey);
        ShowResetButton(model);
        ApplyControlState(NotifyLimitSwitch, model.CanEditNotifications, model.NotificationsDisabledReasonKey);
        ApplyControlState(NotifyPlugInSwitch, model.CanEditNotifications, model.NotificationsDisabledReasonKey);
        ApplyControlState(NotifyTopUpSwitch, model.CanEditNotifications, model.NotificationsDisabledReasonKey);
        ApplyControlState(BetaSwitch, model.CanToggleBeta, model.BetaDisabledReasonKey);
        CrashNotice.EnableSwitch(CrashSwitch, model.CrashReportingDisabledReasonKey);

        StatusInfo.Severity = model.StatusSeverity switch
        {
            SettingsStatusSeverity.Error => InfoBarSeverity.Error,
            SettingsStatusSeverity.Warning => InfoBarSeverity.Warning,
            _ => InfoBarSeverity.Informational,
        };
        string statusText = Strings.Get(model.StatusKey);
        bool crashNotice = model.IsCrashNotice;
        if (crashNotice)
        {
            // The sentence stands as it is; a technical reason follows it. Both can be selected.
            StatusInfo.Message = string.Empty;
            StatusInfo.Content = CrashNotice.Text(statusText, model.ErrorDetail, model.OtherError);
        }
        else
        {
            StatusInfo.Content = null;
            StatusInfo.Message = model.ErrorDetail is { Length: > 0 } detail
                ? string.Format(statusText, detail)
                : statusText;
        }
        // What is true about crash reports, and the way to save again, stay in view.
        StatusInfo.IsClosable = !crashNotice && !model.StatusBarHoldsTheReason;

        if (model.PrimaryAction is SettingsPrimaryAction.RetryCrashSave or SettingsPrimaryAction.KeepCrashOff)
        {
            StatusInfo.ActionButton = CrashNotice.ActionButton(model.PrimaryActionLabelKey!, model.PrimaryActionHelpKey!, () =>
            {
                if (model.PrimaryAction == SettingsPrimaryAction.KeepCrashOff) AppServices.CrashChoice.Set(false);
                else AppServices.CrashChoice.Retry();
                ShowStoredValue();
            });
        }
        else if (model.PrimaryAction == SettingsPrimaryAction.ReloadSettings && model.PrimaryActionLabelKey is not null)
        {
            var actionButton = new Button { Content = Strings.Get(model.PrimaryActionLabelKey) };
            var host = new Border
            {
                Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 0, 0, 12),
                Child = actionButton,
            };
            string tip = !model.CanRunPrimaryAction && model.PrimaryActionDisabledReasonKey is { } reason
                ? Strings.Get(reason)
                : model.PrimaryActionHelpKey is { } help ? Strings.Get(help) : string.Empty;
            Controls.HostedButton.Apply(host, actionButton, visible: true, model.CanRunPrimaryAction, tip);
            actionButton.Click += (_, _) =>
            {
                _saveError = null;
                ShowStoredValue();
            };
            StatusInfo.ActionButton = null;
            StatusInfo.Content = host;
        }
        else
        {
            StatusInfo.ActionButton = null;
        }

        StatusInfo.IsOpen = model.ShowStatusBanner;
        ShowBetaReason(statusBarClosed: false);
    }

    private void ShowResetButton(SettingsPageStateModel model)
    {
        string tip = Strings.Get(!model.CanResetAppearance && model.ResetAppearanceDisabledReasonKey is { } reason
            ? reason : "SettingsAppearanceReset.[using:Microsoft.UI.Xaml.Controls]ToolTipService.ToolTip");
        Controls.HostedButton.Apply(ResetAppearanceButtonHost, ResetAppearanceButton, visible: true, model.CanResetAppearance, tip);
        if (model.CanResetAppearance) AutomationProperties.SetHelpText(ResetAppearanceButton, _resetHelp);
    }

    // A disabled switch shows no tooltip, so its reason is a line under it; screen readers get it as the help text.
    private void ShowBetaReason(bool statusBarClosed)
    {
        if (_stateModel is not { } model) return;
        string? line = model.BetaReasonLineKey(statusBarClosed) is { } key ? Strings.Get(key) : null;
        BetaReasonText.Text = line ?? string.Empty;
        BetaReasonText.Visibility = line is null ? Visibility.Collapsed : Visibility.Visible;
        AutomationProperties.SetHelpText(BetaSwitch,
            !model.CanToggleBeta && model.BetaDisabledReasonKey is { } reason ? Strings.Get(reason) : _betaHelp);
    }

    private static void ApplyControlState(Control control, bool isEnabled, string? disabledReasonKey)
    {
        Controls.HostedButton.Enable(control, isEnabled, disabledReasonKey is null ? null : Strings.Get(disabledReasonKey));
    }

    private void ShowAppearance(Portal.Core.Theming.AppearanceSettings a)
    {
        ThemeCombo.SelectedIndex = (int)a.Theme;
        AccentCombo.SelectedIndex = (int)a.Accent;
        MaterialCombo.SelectedIndex = (int)a.Material;
        CornersCombo.SelectedIndex = (int)a.Corners;
        DensityCombo.SelectedIndex = (int)a.Density;
        MotionCombo.SelectedIndex = (int)a.Motion;
        TextSizeCombo.SelectedIndex = (int)a.TextSize;
    }

    private static int Choice(ComboBox box) => box.SelectedItem is ComboBoxItem { Tag: string tag } && int.TryParse(tag, out int v) ? v : 0;

    private void OnAppearanceChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updating || sender is not ComboBox box) return;
        // Only the box that changed is saved: the others may show defaults.
        SaveAppearance(a =>
        {
            if (box == ThemeCombo) a.Theme = (Portal.Core.Theming.ThemeChoice)Choice(ThemeCombo);
            else if (box == AccentCombo) a.Accent = (Portal.Core.Theming.AccentChoice)Choice(AccentCombo);
            else if (box == MaterialCombo) a.Material = (Portal.Core.Theming.MaterialChoice)Choice(MaterialCombo);
            else if (box == CornersCombo) a.Corners = (Portal.Core.Theming.CornerChoice)Choice(CornersCombo);
            else if (box == DensityCombo) a.Density = (Portal.Core.Theming.DensityChoice)Choice(DensityCombo);
            else if (box == MotionCombo) a.Motion = (Portal.Core.Theming.MotionChoice)Choice(MotionCombo);
            else if (box == TextSizeCombo) a.TextSize = (Portal.Core.Theming.TextSizeChoice)Choice(TextSizeCombo);
        });
    }

    private void OnResetAppearance(object sender, RoutedEventArgs e) =>
        SaveAppearance(a => a.Reset());

    // Applies first so the change shows at once; a failed save is reported and the saved values come back on screen.
    private void SaveAppearance(Action<Portal.Core.Theming.AppearanceSettings> change)
    {
        try
        {
            BatterySettings saved = AppServices.Settings.Update(s => change(s.Appearance));
            _saveError = null;
            _isDefaultAppearance = saved.Appearance.IsDefault;
            AppAppearance.Apply(saved.Appearance);
            _updating = true;
            try { ShowAppearance(saved.Appearance); } finally { _updating = false; }
            ShowAfterSave();
        }
        catch (Exception ex)
        {
            PageErrors.Note("settings page: save appearance", ex);
            _saveError = PageErrors.Describe(ex);
            ShowStoredValue();
        }
    }

    private void OnShowWelcome(object sender, RoutedEventArgs e) => App.Instance?.ShowWelcome();

    private void OnNotifyToggled(object sender, RoutedEventArgs e)
    {
        if (_updating || sender is not ToggleSwitch toggle) return;
        bool on = toggle.IsOn;
        try
        {
            // Only the switch that changed is saved: the others may show defaults.
            AppServices.Settings.Update(s =>
            {
                if (toggle == NotifyLimitSwitch) s.NotifyWhenLimitReached = on;
                else if (toggle == NotifyPlugInSwitch) s.NotifyPlugIn = on;
                else if (toggle == NotifyTopUpSwitch) s.NotifyTopUpFinished = on;
            });
            _saveError = null;
            ShowAfterSave();
        }
        catch (Exception ex)
        {
            PageErrors.Note("settings page: save notification", ex);
            _saveError = PageErrors.Describe(ex);
            ShowStoredValue();
        }
    }

    // A save that worked means the file opens again, so defaults shown for a locked file give way to the stored values.
    private void ShowAfterSave()
    {
        if (_shownProblem == CrashChoiceProblem.Locked) ShowStoredValue();
        else ApplyStateModel();
    }

    // On any thread: the welcome window, or a read after a lock, changed what applies.
    private void OnCrashChoiceChanged() => DispatcherQueue.TryEnqueue(() =>
    {
        if (!IsLoaded) return;
        CrashChoiceProblem problem = AppServices.CrashChoice.View.Problem;
        if (SettingsPageStateModel.LockEnded(_shownProblem, problem))
        {
            ShowStoredValue();
            return;
        }
        _shownProblem = problem;
        _updating = true;
        try { CrashSwitch.IsOn = AppServices.CrashChoice.IsOn; } finally { _updating = false; }
        ApplyStateModel();
    });

    private void OnCrashToggled(object sender, RoutedEventArgs e)
    {
        if (_updating) return;
        CrashReportChoice choice = AppServices.CrashChoice;
        choice.Set(CrashSwitch.IsOn);
        // An unsaved switch off has its own state, and another failed save stays said; a failed switch on is the page's usual save error.
        if (choice.State != CrashChoiceState.OffNotSaved) _saveError = choice.State == CrashChoiceState.OnNotSaved ? choice.Error : null;
        ShowStoredValue();
    }

    // Turning beta on always needs the warning accepted; nothing is stored until the user confirms.
    // Async void: any exception is shown on the page, never let out (it would end the app).
    private async void OnBetaToggled(object sender, RoutedEventArgs e)
    {
        if (_updating || _busy) return;
        bool on = BetaSwitch.IsOn;
        _busy = true;
        _saveError = null;
        ApplyStateModel();
        try
        {
            bool confirmed = await ConfirmAsync(on);
            // A check may have stopped answering while the dialog was open: a saved choice would then get no check.
            if (!confirmed) return;
            if (AppServices.CheckNotAnswered)
            {
                _saveError = Strings.Get("ChargeStatusCheckNotAnswered");
                return;
            }
            AppServices.SetBetaOptIn(on);
            await AppServices.CheckDeviceAsync();
        }
        catch (Exception ex)
        {
            PageErrors.Note("settings page: beta toggle", ex);
            _saveError = PageErrors.Describe(ex);
        }
        finally
        {
            _busy = false;
            // The user may have left the page while the dialog or the device check ran.
            if (IsLoaded) ShowStoredValue();
        }
    }

    private async Task<bool> ConfirmAsync(bool turningOn)
    {
        bool betaChanges = !turningOn && AppServices.Support is { BetaActive: true } && AppServices.Charge is { HasSavedOriginals: true };
        if (!turningOn && !betaChanges) return true;

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = Strings.Get(turningOn ? "SettingsBetaConfirmTitle" : "SettingsBetaOffTitle"),
            Content = new TextBlock { Text = Strings.Get(turningOn ? "SettingsBetaConfirmText" : "SettingsBetaOffText"), TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true },
            PrimaryButtonText = Strings.Get(turningOn ? "SettingsBetaConfirmYes" : "SettingsBetaOffYes"),
            CloseButtonText = Strings.Get("DialogCancel"),
            DefaultButton = ContentDialogButton.Close,
        };
        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }

    private string CurrentLanguage() => string.IsNullOrEmpty(_languageSetting) ? Strings.ResolveWindowsLanguage() : _languageSetting;

    private void AddLanguage()
    {
        var picker = new LanguagePicker(CurrentLanguage());
        string? chosenTag = null;
        string? userTag = Strings.WindowsLanguages().FirstOrDefault();

        LanguageSheetState Evaluate() => LanguageSheetState.Evaluate(new LanguageSheetInput(CurrentLanguage(), chosenTag, userTag, _settingsNewer));

        var flag = new Image { Width = 32, Height = 24, Stretch = Stretch.UniformToFill, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetAccessibilityView(flag, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        var nativeName = new TextBlock { FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
        AutomationProperties.SetAutomationId(nativeName, "SettingsLanguageCurrent");
        var englishName = new TextBlock { Style = (Style)Application.Current.Resources["SecondaryTextStyle"], TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
        var how = new TextBlock { Text = Strings.Get("Language_Sheet_Current"), Style = (Style)Application.Current.Resources["SecondaryTextStyle"], TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
        AutomationProperties.SetAutomationId(how, "SettingsLanguageStatus");
        var names = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center, Children = { nativeName, englishName, how } };
        var head = new Grid { ColumnSpacing = 12 };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.Children.Add(flag);
        Grid.SetColumn(names, 1);
        head.Children.Add(names);

        Button change = IconButton("\uE774", Strings.Get("Language_Sheet_Open"), Strings.Get("Language_Sheet_Open_Tip"));
        AutomationProperties.SetAutomationId(change, "SettingsLanguageChangeButton");
        change.HorizontalAlignment = HorizontalAlignment.Right;

        var sheetTitle = new TextBlock { Text = Strings.Get("Language_Sheet_Title"), FontSize = 16, FontWeight = FontWeights.SemiBold, IsTextSelectionEnabled = true };
        AutomationProperties.SetHeadingLevel(sheetTitle, Microsoft.UI.Xaml.Automation.Peers.AutomationHeadingLevel.Level2);
        var line = new TextBlock { TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
        AutomationProperties.SetAutomationId(line, "SettingsLanguageSheetLine");
        AutomationProperties.SetLiveSetting(line, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        var apply = new Button
        {
            Content = new TextBlock { Text = Strings.Get("Language_ApplyButton"), TextWrapping = TextWrapping.Wrap },
            Style = (Style)Application.Current.Resources["AccentButtonStyle"],
        };
        AutomationProperties.SetName(apply, Strings.Get("Language_ApplyButton"));
        AutomationProperties.SetAutomationId(apply, "SettingsLanguageApplyButton");
        Button close = IconButton("\uE711", Strings.Get("Language_Close"), Strings.Get("Language_Close_Tip"));
        AutomationProperties.SetAutomationId(close, "SettingsLanguageCloseButton");
        close.HorizontalAlignment = HorizontalAlignment.Right;

        var sheetHead = new Grid { ColumnSpacing = 12 };
        sheetHead.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        sheetHead.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        sheetHead.Children.Add(sheetTitle);
        Grid.SetColumn(close, 1);
        sheetHead.Children.Add(close);
        var applyHost = new Border { Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), Child = apply, HorizontalAlignment = apply.HorizontalAlignment };
        var sheet = new StackPanel { Spacing = 10, Children = { sheetHead, picker, line, applyHost } };

        var card = new Border
        {
            Style = (Style)Application.Current.Resources["BcpSheetCardStyle"],
            Padding = new Thickness(18),
            MaxWidth = 440,
            Margin = new Thickness(24),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Child = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = sheet },
        };
        AutomationProperties.SetAutomationId(card, "SettingsLanguageSheet");
        AutomationProperties.SetName(card, Strings.Get("Language_Sheet_Title"));
        card.FlowDirection = Strings.IsRightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        var scrim = new Border { Style = (Style)Application.Current.Resources["BcpScrimStyle"] };
        AutomationProperties.SetAccessibilityView(scrim, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        SheetHost.Children.Add(scrim);
        SheetHost.Children.Add(card);

        void CloseSheet()
        {
            if (SheetHost.Visibility == Visibility.Collapsed) return;
            SheetHost.Visibility = Visibility.Collapsed;
            ContentScroll.IsEnabled = true;
            chosenTag = null;
            Render();
            change.Focus(FocusState.Programmatic);
        }

        void OpenSheet()
        {
            chosenTag = null;
            Render();
            ContentScroll.IsEnabled = false;
            SheetHost.Visibility = Visibility.Visible;
            picker.Focus(FocusState.Programmatic);
        }

        _openLanguageSheet = OpenSheet;
        _closeLanguageSheet = CloseSheet;
        change.Click += (_, _) => OpenSheet();
        close.Click += (_, _) => CloseSheet();
        scrim.Tapped += (_, _) => CloseSheet();

        void Render()
        {
            LanguageSheetState state = Evaluate();
            nativeName.Text = state.Current.NativeName;
            englishName.Text = state.Current.EnglishName == state.Current.NativeName ? "" : state.Current.EnglishName;
            englishName.Visibility = englishName.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            string flagCode = LanguageList.FlagCode(state.Current, userTag, Strings.WindowsRegion());
            string flagPath = Path.Combine(AppContext.BaseDirectory, "Assets", "Flags", flagCode + ".png");
            if (File.Exists(flagPath)) flag.Source = new BitmapImage(new Uri(flagPath)) { DecodePixelWidth = 80 };
            line.Text = state.Chosen is { } c ? Strings.Format(state.StatusKey, c.NativeName) : Strings.Get(state.StatusKey);
            string tip = state.ApplyEnabled ? Strings.Get("Language_SwitchBody") : Strings.Get(state.ApplyDisabledReasonKey ?? "Language_SwitchBody");
            Controls.HostedButton.Apply(applyHost, apply, state.ApplyVisible, state.ApplyEnabled, tip);
            picker.Select(state.Chosen?.Tag ?? state.Current.Tag);
            AutomationProperties.SetName(change, Strings.Get("Language_Sheet_Open") + ": " + state.Current.NativeName);
        }

        picker.Chosen += language => { chosenTag = language.Tag; Render(); };
        picker.CurrentSelected += () => { chosenTag = null; Render(); };
        apply.Click += (_, _) =>
        {
            if (Evaluate() is not { ApplyEnabled: true, Chosen: { } language }) return;
            try
            {
                if (App.Instance is { } app && !app.ChangeLanguage(language.Tag))
                {
                    _saveError = Strings.Get("Language_RestartFailed");
                    CloseSheet();
                    ApplyStateModel();
                }
            }
            catch (Exception ex)
            {
                // Nothing was saved, and the app did not restart.
                PageErrors.Note("settings page: language save", ex);
                _saveError = PageErrors.WithoutDetail("SettingsStateSaveFailed");
                CloseSheet();
                ApplyStateModel();
            }
        };
        _syncLanguage = Render;

        var cardGrid = new Grid { ColumnSpacing = 16 };
        cardGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        cardGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        cardGrid.Children.Add(head);
        Grid.SetColumn(change, 1);
        cardGrid.Children.Add(change);

        var border = new Border
        {
            Padding = new Thickness(16, 12, 16, 12),
            CornerRadius = (CornerRadius)Application.Current.Resources["BcpCardRadius"],
            BorderThickness = new Thickness(1),
            Child = cardGrid,
        };
        Controls.ThemeResources.Bind(border, Border.BackgroundProperty, "CardBackgroundFillColorDefaultBrush");
        Controls.ThemeResources.Bind(border, Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");
        LanguageSection.Children.Add(border);
        Render();
    }

    public bool OpenLanguageSheet()
    {
        if (_openLanguageSheet is null || !IsLoaded) return false;
        _openLanguageSheet();
        return true;
    }

    internal bool CloseLanguageSheetIfOpen()
    {
        if (SheetHost.Visibility != Visibility.Visible) return false;
        _closeLanguageSheet?.Invoke();
        return true;
    }

    private static Button IconButton(string glyph, string label, string tip)
    {
        var icon = new FontIcon { Glyph = glyph, FontSize = 14 };
        AutomationProperties.SetAccessibilityView(icon, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        var b = new Button
        {
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 6,
                Children = { icon, new TextBlock { Text = label } },
            },
        };
        AutomationProperties.SetName(b, label);
        ToolTipService.SetToolTip(b, tip);
        AutomationProperties.SetHelpText(b, tip);
        return b;
    }
}
