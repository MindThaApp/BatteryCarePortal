using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Portal.Core.Localization;
using Windows.System;

namespace BatteryCarePortal.Pages;

public sealed partial class SettingsPage : Page
{
    private bool _updating;
    private bool _busy;
    private string _languageSetting = "";
    private Action? _syncLanguage;
    private Action? _openLanguageSheet;
    private Action? _closeLanguageSheet;

    public SettingsPage()
    {
        InitializeComponent();
        LayoutHelper.AlignToStart(Column);
        AddLanguage();
        Loaded += (_, _) => ShowStoredValue();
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
        try { await Windows.System.Launcher.LaunchUriAsync(new Uri(url)); }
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
        StatusInfo.Severity = InfoBarSeverity.Warning;
        StatusInfo.Message = string.Format(Strings.Get("SettingsAboutFailed"), ex.Message);
        StatusInfo.IsOpen = true;
    }

    private void ShowStoredValue()
    {
        _updating = true;
        Portal.Core.Battery.BatterySettings settings = AppServices.Settings.Load();
        BetaSwitch.IsOn = settings.BetaOtherBrandsOptIn;
        NotifyLimitSwitch.IsOn = settings.NotifyWhenLimitReached;
        NotifyPlugInSwitch.IsOn = settings.NotifyPlugIn;
        NotifyPlugInSwitch.Header = string.Format(Strings.Get("SettingsNotifyPlugIn"), settings.LowReminderPercent);
        NotifyTopUpSwitch.IsOn = settings.NotifyTopUpFinished;
        CrashSwitch.IsOn = settings.SendCrashReports;
        _languageSetting = settings.Language;
        _syncLanguage?.Invoke();
        ShowAppearance(settings.Appearance);
        _updating = false;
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
        if (_updating) return;
        SaveAppearance(a =>
        {
            a.Theme = (Portal.Core.Theming.ThemeChoice)Choice(ThemeCombo);
            a.Accent = (Portal.Core.Theming.AccentChoice)Choice(AccentCombo);
            a.Material = (Portal.Core.Theming.MaterialChoice)Choice(MaterialCombo);
            a.Corners = (Portal.Core.Theming.CornerChoice)Choice(CornersCombo);
            a.Density = (Portal.Core.Theming.DensityChoice)Choice(DensityCombo);
            a.Motion = (Portal.Core.Theming.MotionChoice)Choice(MotionCombo);
            a.TextSize = (Portal.Core.Theming.TextSizeChoice)Choice(TextSizeCombo);
        });
    }

    private void OnResetAppearance(object sender, RoutedEventArgs e) =>
        SaveAppearance(a => a.Reset());

    // Applies first so the change shows at once; a failed save is reported and the saved values come back on screen.
    private void SaveAppearance(Action<Portal.Core.Theming.AppearanceSettings> change)
    {
        try
        {
            Portal.Core.Battery.BatterySettings saved = AppServices.Settings.Update(s => change(s.Appearance));
            AppAppearance.Apply(saved.Appearance);
            _updating = true;
            try { ShowAppearance(saved.Appearance); } finally { _updating = false; }
        }
        catch (Exception ex)
        {
            StatusInfo.Severity = InfoBarSeverity.Error;
            StatusInfo.Message = string.Format(Strings.Get("SettingsAppearanceFailed"), ex.Message);
            StatusInfo.IsOpen = true;
            try { ShowStoredValue(); } catch (Exception) { }
        }
    }

    private void OnShowWelcome(object sender, RoutedEventArgs e) => App.Instance?.ShowWelcome();

    private void OnNotifyToggled(object sender, RoutedEventArgs e)
    {
        if (_updating) return;
        bool limit = NotifyLimitSwitch.IsOn, plugIn = NotifyPlugInSwitch.IsOn, topUp = NotifyTopUpSwitch.IsOn;
        try
        {
            AppServices.Settings.Update(s =>
            {
                s.NotifyWhenLimitReached = limit;
                s.NotifyPlugIn = plugIn;
                s.NotifyTopUpFinished = topUp;
            });
        }
        catch (Exception ex)
        {
            StatusInfo.Severity = InfoBarSeverity.Error;
            StatusInfo.Message = string.Format(Strings.Get("SettingsNotifyFailed"), ex.Message);
            StatusInfo.IsOpen = true;
            try { ShowStoredValue(); } catch (Exception) { }
        }
    }

    private void OnCrashToggled(object sender, RoutedEventArgs e)
    {
        if (_updating) return;
        bool on = CrashSwitch.IsOn;
        try
        {
            AppServices.Settings.Update(s => s.SendCrashReports = on);
            CrashReporting.Apply(on);
        }
        catch (Exception ex)
        {
            StatusInfo.Severity = InfoBarSeverity.Error;
            StatusInfo.Message = string.Format(Strings.Get("SettingsNotifyFailed"), ex.Message);
            StatusInfo.IsOpen = true;
            try { ShowStoredValue(); } catch (Exception) { }
        }
    }

    // Turning beta on always needs the warning accepted; nothing is stored until the user confirms.
    // Async void: any exception is shown on the page, never let out (it would end the app).
    private async void OnBetaToggled(object sender, RoutedEventArgs e)
    {
        if (_updating || _busy) return;
        bool on = BetaSwitch.IsOn;
        _busy = true;
        BetaSwitch.IsEnabled = false;
        StatusInfo.IsOpen = false;
        try
        {
            bool confirmed = await ConfirmAsync(on);
            if (!confirmed) return;
            AppServices.SetBetaOptIn(on);
            await AppServices.CheckDeviceAsync();
        }
        catch (Exception ex)
        {
            StatusInfo.Severity = InfoBarSeverity.Error;
            StatusInfo.Message = string.Format(Strings.Get("SettingsBetaFailed"), ex.Message);
            StatusInfo.IsOpen = true;
        }
        finally
        {
            _busy = false;
            BetaSwitch.IsEnabled = true;
            try { ShowStoredValue(); } catch (Exception) { }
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
            Content = new TextBlock { Text = Strings.Get(turningOn ? "SettingsBetaConfirmText" : "SettingsBetaOffText"), TextWrapping = TextWrapping.Wrap },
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

        LanguageSheetState Evaluate() => LanguageSheetState.Evaluate(new LanguageSheetInput(CurrentLanguage(), chosenTag, userTag, false));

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
        var sheet = new StackPanel { Spacing = 10, Children = { sheetHead, picker, line, apply } };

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
            chosenTag = null;
            Render();
            change.Focus(FocusState.Programmatic);
        }

        void OpenSheet()
        {
            chosenTag = null;
            Render();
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
            apply.Visibility = state.ApplyVisible ? Visibility.Visible : Visibility.Collapsed;
            apply.IsEnabled = state.ApplyEnabled;
            string tip = state.ApplyEnabled ? Strings.Get("Language_SwitchBody") : Strings.Get(state.ApplyDisabledReasonKey ?? "Language_SwitchBody");
            ToolTipService.SetToolTip(apply, tip);
            AutomationProperties.SetHelpText(apply, tip);
            picker.Select(state.Chosen?.Tag ?? state.Current.Tag);
            AutomationProperties.SetName(change, Strings.Get("Language_Sheet_Open") + ": " + state.Current.NativeName);
        }

        picker.Chosen += language => { chosenTag = language.Tag; Render(); };
        picker.CurrentSelected += () => { chosenTag = null; Render(); };
        apply.Click += (_, _) =>
        {
            if (Evaluate() is not { ApplyEnabled: true, Chosen: { } language }) return;
            App.Instance?.ChangeLanguage(language.Tag);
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
            Background = (Brush)Application.Current.Resources["CardBackgroundFillColorDefaultBrush"],
            BorderBrush = (Brush)Application.Current.Resources["CardStrokeColorDefaultBrush"],
            BorderThickness = new Thickness(1),
            Child = cardGrid,
        };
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
