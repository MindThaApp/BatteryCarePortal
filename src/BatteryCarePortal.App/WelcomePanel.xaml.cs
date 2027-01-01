using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Portal.Core.Battery;
using Portal.Core.Services;
using Portal.Core.UI;
using Windows.ApplicationModel;

namespace BatteryCarePortal;

/// <summary>
/// The welcome flow, three steps: why a charge limit helps and your laptop, picking the limit, and where the tray is plus your
/// choices. Choices apply as they are made, so Skip keeps them. The charge limit goes only through
/// <see cref="ChargeLimitController.SetLimitAsync"/> from the user's click on its button; Start with recommended settings
/// and Skip never write to the firmware.
/// </summary>
public sealed partial class WelcomePanel : UserControl
{
    private const string StartupTaskId = "BatteryCarePortalStartup";
    private const int PageCount = WelcomePanelStateModel.PageCount;
    private const float SlideDistance = 24f;

    private FirstRunPlan _plan = new(FirstRunNextAction.NothingToDo, Array.Empty<FirstRunStep>());
    private int _index;
    private int _visiblePage = -1;
    private bool _busy;
    private bool _limitDone;
    private bool _loading = true;
    private bool _settingCrashSwitch = true;
    private bool _followsCrashChoice;
    private bool _crashChoiceShown;
    private bool _windowsAnimations = ReadWindowsAnimations();
    private int? _preferredLimit;
    private StartupTaskState? _startupState;
    private WelcomeReminderChoice? _reminders;
    private readonly ScrollViewer[] _pages;
    private readonly BatteryCarePortal.Controls.BatteryRing _ring;

    private static readonly Windows.UI.ViewManagement.UISettings SharedUiSettings = new();

    public event Action? Finished;

    public WelcomePanel()
    {
        InitializeComponent();
        Controls.ErrorCopy.Attach(ResultInfo);
        Controls.ErrorCopy.Attach(PrefsInfo);
        Controls.ErrorCopy.Attach(CrashInfo);
        Loaded += (_, _) =>
        {
            FollowCrashChoice(true);
            _windowsAnimations = ReadWindowsAnimations();
            try { SharedUiSettings.AnimationsEnabledChanged += OnAnimationsEnabledChanged; } catch (Exception) { }
        };
        Unloaded += (_, _) =>
        {
            FollowCrashChoice(false);
            try { SharedUiSettings.AnimationsEnabledChanged -= OnAnimationsEnabledChanged; } catch (Exception) { }
        };
        _pages = new[] { Page0, Page1, Page2 };
        foreach (ScrollViewer page in _pages) ElementCompositionPreview.SetIsTranslationEnabled(page, true);
        try
        {
            if (new Windows.UI.ViewManagement.AccessibilitySettings().HighContrast)
                Tint0.Visibility = Tint1.Visibility = Tint2.Visibility = Visibility.Collapsed;
        }
        catch (Exception) { }
        LayoutHelper.AlignToStart(BusyRing);
        BackButton.Content = Strings.Get("FirstRunBack");
        SkipButton.Content = Strings.Get("FirstRunSkip");
        RecommendedButton.Content = Strings.Get("FirstRunRecommended");
        StartupTitle.Text = Strings.Get("FirstRunStartupSwitch");
        AutomationProperties.SetName(StartupSwitch, StartupTitle.Text);
        AutomationProperties.SetName(NotifySwitch, Strings.Get("WelcomeRemindersTitle"));
        CrashLine.Text = Strings.Get("WelcomeCrashLine");
        AutomationProperties.SetName(CrashSwitch, CrashLine.Text);
        CrashLink.Content = Strings.Get("CrashWhatsSent");
        AutomationProperties.SetName(CrashLink, Strings.Get("CrashWhatsSent"));
        CrashFlyoutTitle.Text = Strings.Get("CrashWhatsSent");
        CrashSentText.Text = Strings.Get("WelcomeCrashSent");
        CrashNotSentText.Text = Strings.Get("WelcomeCrashNotSent");
        CrashRetentionText.Text = Strings.Get("WelcomeCrashRetention");
        CrashPrivacyLink.Content = Strings.Get("WelcomeCrashPrivacy");
        AutomationProperties.SetName(CrashPrivacyLink, Strings.Get("WelcomeCrashPrivacy"));
        CrashLink.Click += (_, _) => FlyoutBase.ShowAttachedFlyout(CrashLink);
        StartupText.Text = Strings.Get("WelcomeStartupText");
        NotifyTitle.Text = Strings.Get("WelcomeRemindersTitle");
        NotifyText.Text = Strings.Get("WelcomeRemindersText");
        TitleText.Text = Strings.Get("WelcomeHelloTitle");
        BodyText.Text = Strings.Get("WelcomeWhyBody");
        DeviceTitle.Text = Strings.Get("FirstRunCheckTitle");
        LimitValueCaption.Text = Strings.Get("WelcomeLimitValueCaption");
        LimitText.Text = Strings.Get("FirstRunLimitText");
        ActionButton.Content = Strings.Get("FirstRunLimitTurnOn");
        UnavailableTitle.Text = Strings.Get("WelcomeLimitUnavailableTitle");
        MakerStepsButton.Content = Strings.Get(LimitChangeBlocks.ActionLabelKey);
        ToolTipService.SetToolTip(MakerStepsButton, Strings.Get(LimitChangeBlocks.ActionTooltipKey));
        AutomationProperties.SetHelpText(MakerStepsButton, Strings.Get(LimitChangeBlocks.ActionTooltipKey));
        PpmTitle.Text = Strings.Get("FirstRunPpmTitle");
        PpmText.Text = Strings.Get("FirstRunPpmText");
        TrayTitle.Text = Strings.Get("WelcomeTrayTitle");
        TrayText.Text = Strings.Get("WelcomeTrayBody");
        AutomationProperties.SetName(TrayIllustration, Strings.Get("WelcomeTrayIllustration"));
        FreeText.Text = Strings.Get("WelcomeFreeLine");
        _ring = new BatteryCarePortal.Controls.BatteryRing();
        RingHost.Child = _ring;
        MoreText.Text = Strings.Get("WelcomeMoreBelow");
        foreach (ScrollViewer page in _pages) page.ViewChanged += (_, _) => UpdateScrollCue();
        Pages.SizeChanged += (_, _) => UpdateHeroMode();
        Pages.LayoutUpdated += (_, _) => UpdateScrollCue();
        Footer.LayoutUpdated += (_, _) => UpdateFooterLayout();
        AddKey(Windows.System.VirtualKey.Enter, () => { if (!_busy) OnNext(this, new RoutedEventArgs()); }, skipWhenControlFocused: true);
        AddKey(Windows.System.VirtualKey.Escape, () => OnSkip(this, new RoutedEventArgs()), skipWhenControlFocused: false);
    }

    // Enter on a focused button or switch keeps its own meaning; elsewhere it is Next.
    private void AddKey(Windows.System.VirtualKey key, Action action, bool skipWhenControlFocused)
    {
        var accelerator = new KeyboardAccelerator { Key = key };
        accelerator.Invoked += (_, args) =>
        {
            if (skipWhenControlFocused && XamlRoot is not null
                && Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(XamlRoot) is Microsoft.UI.Xaml.Controls.Primitives.ButtonBase or ToggleSwitch) return;
            args.Handled = true;
            action();
        };
        KeyboardAccelerators.Add(accelerator);
    }

    private void UpdateDots()
    {
        for (int i = 0; i < Dots.Children.Count; i++)
            if (Dots.Children[i] is Grid dot)
            {
                dot.Width = i == _index ? 20 : 8;
                dot.Children[1].Visibility = i == _index ? Visibility.Visible : Visibility.Collapsed;
            }
        AutomationProperties.SetName(Dots, string.Format(Strings.Get("FirstRunStepOf"), _index + 1, PageCount));
    }
    /// <summary>Call once the device check has finished (<see cref="AppServices.Support"/> is not null). Step is zero-based.</summary>
    public async Task StartAsync(int initialStep = 0)
    {
        DeviceSupport support = AppServices.Support!;
        PowerPlanManagerStatus ppm = await Task.Run(AppServices.CheckPowerPlanManager);
        _plan = FirstRunLogic.For(support.State, ppm, support.DriverCause);
        _index = Math.Clamp(initialStep, 0, PageCount - 1);
        _limitDone = false;
        _loading = true;
        BatterySnapshot snap = AppServices.Battery.Current;
        _ring.Set(snap.Percent, null, snap.IsCharging);
        _reminders = WelcomeReminderChoice.From(AppServices.Settings.Load());
        NotifySwitch.IsOn = _reminders.IsOn;
        AppServices.CrashChoice.Refresh();
        ShowCrashChoice();
        await LoadStartupStateAsync();
        _loading = false;

        // Read only: the value the button would use. Nothing is written here.
        _preferredLimit = null;
        _limitIsSuggestion = false;
        _limitUnreadable = false;
        ChargeStatusView status = await Task.Run(() => ChargeStatusView.Build(null, false));
        // The welcome has no Check again button, so a cause whose Charging-page sentence names one gets the welcome's own text.
        string welcomeKey = WelcomePanelStateModel.SavedStateTextKey(status.Kind);
        _savedStateProblem = status.SavedStateUsable ? null
            : welcomeKey == ChargeStatusSentence.ResourceKey(status.Kind) ? status.Sentence : Strings.Get(welcomeKey);
        _block = status.Block;
        if (OffersLimit && AppServices.Charge is { } controller)
            (_preferredLimit, _limitUnreadable, _limitIsSuggestion) = await Task.Run<(int?, bool, bool)>(() =>
            {
                try
                {
                    // One reading for both answers.
                    (ChargeLimitState state, ChargeIntent? intent) = (controller.ReadState(), controller.LoadIntent());
                    (int? value, bool unreadable) = WelcomePanelStateModel.LimitToOffer(controller.Capabilities, state, intent);
                    return (value, unreadable, WelcomePanelStateModel.IsSuggestion(controller.Capabilities, state, intent));
                }
                catch (Exception ex)
                {
                    PageErrors.Note("welcome: reading the charge limit", ex);
                    return (null, true, false);
                }
            });
        ActionButton.Content = _preferredLimit is int offered ? string.Format(Strings.Get("FirstRunLimitTurnOnAt"), offered) : Strings.Get("FirstRunLimitTurnOn");

        DeviceText.Text = DeviceNameText.Join(support.Device.Manufacturer, support.Device.Family.Length > 0 ? support.Device.Family : support.Device.Model);
        DeviceText.Visibility = DeviceText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        DetailText.Text = Strings.Get(support.TitleKey) + ". " + (_savedStateProblem ?? Strings.Get("FirstRunAction" + _plan.Action));
        UnavailableText.Text = _block != LimitChangeBlock.None ? Strings.Get(WelcomePanelStateModel.BlockTextKey(_block)) : _savedStateProblem ?? (_limitUnreadable ? Strings.Get("WelcomeLimitUnreadable") : Strings.Get("FirstRunAction" + _plan.Action));
        Show();
    }

    private static WelcomeStartupState MapStartupState(StartupTaskState? state) => state switch
    {
        StartupTaskState.Disabled => WelcomeStartupState.Disabled,
        StartupTaskState.DisabledByUser => WelcomeStartupState.DisabledByUser,
        StartupTaskState.DisabledByPolicy => WelcomeStartupState.DisabledByPolicy,
        StartupTaskState.Enabled => WelcomeStartupState.Enabled,
        StartupTaskState.EnabledByPolicy => WelcomeStartupState.EnabledByPolicy,
        _ => WelcomeStartupState.Unavailable,
    };

    private WelcomePanelState EvaluateState() => WelcomePanelStateModel.Evaluate(new WelcomePanelInput(
        Plan: _plan,
        StepIndex: _index,
        IsBusy: _busy,
        LimitApplied: _limitDone,
        PreferredLimit: _preferredLimit,
        StartupState: MapStartupState(_startupState),
        HasChargeController: AppServices.Charge is not null,
        SavedStateUsable: _savedStateProblem is null,
        CheckRun: AppComposition.IsCheckRun,
        LimitUnreadable: _limitUnreadable,
        Block: _block));

    private async Task LoadStartupStateAsync()
    {
        // A check run never reaches the real Start with Windows entry, not even to read it.
        if (AppComposition.IsCheckRun) { _startupState = null; return; }
        try { _startupState = (await StartupTask.GetAsync(StartupTaskId)).State; }
        catch (Exception ex)
        {
            PageErrors.Note("welcome: reading Start with Windows", ex);
            _startupState = null;
        }
        // Already on: show it as on; only the user's click turns it off.
        StartupSwitch.IsOn = WelcomePanelStateModel.IsStartupEnabled(MapStartupState(_startupState));
    }

    /// <summary>Why the saved charge settings stop every change, or null.</summary>
    private string? _savedStateProblem;

    /// <summary>The laptop's limit could not be read and the app knows none of its own: no value is offered.</summary>
    private bool _limitUnreadable;
    private bool _limitIsSuggestion;

    /// <summary>Why this version cannot change this laptop's limit.</summary>
    private LimitChangeBlock _block;

    private bool OffersLimit => _plan.OffersChargeLimit && _savedStateProblem is null && _block == LimitChangeBlock.None;

    private async void OnMakerSteps(object sender, RoutedEventArgs e)
    {
        try { await MakerStepsDialog.ShowAsync(XamlRoot); }
        catch (Exception ex)
        {
            PageErrors.Note("welcome: action", ex);
            ShowResult(InfoBarSeverity.Error, PageErrors.Describe(ex));
        }
    }

    private void Show()
    {
        WelcomePanelState state = EvaluateState();
        _index = state.StepIndex;
        BackButton.Visibility = state.ShowBackButton ? Visibility.Visible : Visibility.Collapsed;
        NextButton.Content = Strings.Get(state.NextButtonResourceKey);
        SkipButton.Visibility = state.ShowSkipButton ? Visibility.Visible : Visibility.Collapsed;

        WelcomeLimitSectionState limit = state.LimitSection;
        LimitHeading.Text = Strings.Get(limit.HeadingResourceKey);
        LimitBody.Text = Strings.Get(limit.BodyResourceKey);
        LimitPanel.Visibility = limit.ShowLimitPanel ? Visibility.Visible : Visibility.Collapsed;
        PpmPanel.Visibility = limit.ShowPpmPanel ? Visibility.Visible : Visibility.Collapsed;
        UnavailablePanel.Visibility = limit.ShowUnavailablePanel ? Visibility.Visible : Visibility.Collapsed;
        LimitValue.Text = limit.ShowPreferredLimit ? string.Format(Strings.Get("WelcomeLimitValue"), limit.PreferredLimit) : string.Empty;
        LimitValue.Visibility = LimitValueCaption.Visibility = limit.ShowPreferredLimit ? Visibility.Visible : Visibility.Collapsed;
        ActionButton.Visibility = limit.ShowActionButton ? Visibility.Visible : Visibility.Collapsed;
        MakerStepsButton.Visibility = limit.ShowMakerSteps ? Visibility.Visible : Visibility.Collapsed;
        if (limit.ShowLimitDoneBanner) ShowResult(InfoBarSeverity.Success, Strings.Get("FirstRunLimitDone"));

        WelcomeStartupSectionState startup = state.StartupSection;
        StartupPanel.Visibility = NotifyPanel.Visibility = startup.ShowStartupAndNotifyPanels ? Visibility.Visible : Visibility.Collapsed;
        StartupSwitch.IsEnabled = startup.StartupSwitchEnabled;
        StartupDetail.Text = startup.StartupDetailResourceKey is not null ? Strings.Get(startup.StartupDetailResourceKey) : string.Empty;
        StartupDetail.Visibility = startup.ShowStartupBlockedDetail ? Visibility.Visible : Visibility.Collapsed;
        UpdateDots();
        ApplyEnabled(state);
        int previous = _visiblePage;
        _visiblePage = _index;
        SwitchPages(previous, _index);
        // Programmatic focus draws no focus visual; otherwise the step's ScrollViewer takes initial focus and shows a heavy rectangle.
        NextButton.Focus(FocusState.Programmatic);
        UpdateFooterLayout();
        UpdateHeroMode();
        ApplyCaptureScale();
    }

    private enum PageMotion { None, FadeQuick, Fade, SlideAndFade }

    // Motion Off, a safe start, or Windows animations off is instant; Reduced is fade only.
    private PageMotion CurrentMotion()
    {
        if (UiSafeMode.Enabled || UiMotion.Mode == UiMotionMode.Off) return PageMotion.None;
        bool windowsAnimations = _windowsAnimations;
        if (!windowsAnimations) return PageMotion.None;
        return UiMotion.Mode == UiMotionMode.Reduced ? PageMotion.Fade : PageMotion.SlideAndFade;
    }

    private static bool ReadWindowsAnimations()
    {
        try { return SharedUiSettings.AnimationsEnabled; }
        catch (Exception) { return true; }
    }

    private void OnAnimationsEnabledChanged(Windows.UI.ViewManagement.UISettings sender, Windows.UI.ViewManagement.UISettingsAnimationsEnabledChangedEventArgs args)
    {
        try
        {
            DispatcherQueue.TryEnqueue(() =>
            {
                _windowsAnimations = ReadWindowsAnimations();
                if (_windowsAnimations) return;
                for (int i = 0; i < _pages.Length; i++)
                {
                    if (i != _visiblePage) _pages[i].Visibility = Visibility.Collapsed;
                    ResetVisual(_pages[i]);
                }
            });
        }
        catch (Exception) { }
    }

    private static void ResetVisual(UIElement page)
    {
        Visual visual = ElementCompositionPreview.GetElementVisual(page);
        visual.StopAnimation("Opacity");
        visual.StopAnimation("Translation");
        visual.Opacity = 1f;
        visual.Properties.InsertVector3("Translation", Vector3.Zero);
    }

    // Arriving takes 333 ms (slide 24 px + fade in, decelerating), leaving 222 ms; both start together and the arriving
    // fade holds back until the leaving page has mostly gone.
    private void SwitchPages(int from, int to)
    {
        for (int i = 0; i < _pages.Length; i++)
        {
            if (i == to) continue;
            if (i == from && from >= 0 && CurrentMotion() != PageMotion.None) continue;
            _pages[i].Visibility = Visibility.Collapsed;
            ResetVisual(_pages[i]);
        }
        ScrollViewer target = _pages[to];
        target.Visibility = Visibility.Visible;
        target.ChangeView(null, 0, null, disableAnimation: true);
        ResetVisual(target);

        PageMotion motion = CurrentMotion();
        if (from < 0 || from == to || motion == PageMotion.None) return;
        try
        {
            ScrollViewer leaving = _pages[from];
            Visual outVisual = ElementCompositionPreview.GetElementVisual(leaving);
            Visual inVisual = ElementCompositionPreview.GetElementVisual(target);
            Compositor compositor = inVisual.Compositor;
            float dir = to > from ? 1f : -1f;
            bool slide = motion == PageMotion.SlideAndFade;
            TimeSpan arrive = motion == PageMotion.FadeQuick ? TimeSpan.FromMilliseconds(83) : TimeSpan.FromMilliseconds(333);
            TimeSpan leave = motion == PageMotion.FadeQuick ? TimeSpan.FromMilliseconds(55) : TimeSpan.FromMilliseconds(222);
            CubicBezierEasingFunction easeIn = compositor.CreateCubicBezierEasingFunction(new Vector2(0.1f, 0.9f), new Vector2(0.2f, 1f));
            CubicBezierEasingFunction easeOut = compositor.CreateCubicBezierEasingFunction(new Vector2(0.7f, 0f), new Vector2(1f, 0.5f));

            CompositionScopedBatch batch = compositor.CreateScopedBatch(CompositionBatchTypes.Animation);

            ScalarKeyFrameAnimation fadeOut = compositor.CreateScalarKeyFrameAnimation();
            fadeOut.InsertKeyFrame(0f, 1f);
            fadeOut.InsertKeyFrame(1f, 0f, easeOut);
            fadeOut.Duration = leave;
            outVisual.StartAnimation("Opacity", fadeOut);

            ScalarKeyFrameAnimation fadeIn = compositor.CreateScalarKeyFrameAnimation();
            fadeIn.InsertKeyFrame(0f, 0f);
            fadeIn.InsertKeyFrame(1f, 1f, easeIn);
            fadeIn.Duration = arrive - TimeSpan.FromMilliseconds(motion == PageMotion.FadeQuick ? 0 : 111);
            fadeIn.DelayTime = TimeSpan.FromMilliseconds(motion == PageMotion.FadeQuick ? 0 : 111);
            inVisual.Opacity = 0f;
            inVisual.StartAnimation("Opacity", fadeIn);

            if (slide)
            {
                Vector3KeyFrameAnimation moveOut = compositor.CreateVector3KeyFrameAnimation();
                moveOut.InsertKeyFrame(0f, Vector3.Zero);
                moveOut.InsertKeyFrame(1f, new Vector3(-dir * SlideDistance, 0f, 0f), easeOut);
                moveOut.Duration = leave;
                outVisual.StartAnimation("Translation", moveOut);

                Vector3KeyFrameAnimation moveIn = compositor.CreateVector3KeyFrameAnimation();
                moveIn.InsertKeyFrame(0f, new Vector3(dir * SlideDistance, 0f, 0f));
                moveIn.InsertKeyFrame(1f, Vector3.Zero, easeIn);
                moveIn.Duration = arrive;
                inVisual.StartAnimation("Translation", moveIn);
            }
            batch.End();
            int leftIndex = from;
            batch.Completed += (_, _) =>
            {
                if (_visiblePage == leftIndex) return;
                leaving.Visibility = Visibility.Collapsed;
                ResetVisual(leaving);
            };
        }
        catch (Exception)
        {
            // Motion is decoration only: show the new page as it is.
            for (int i = 0; i < _pages.Length; i++)
            {
                _pages[i].Visibility = i == to ? Visibility.Visible : Visibility.Collapsed;
                ResetVisual(_pages[i]);
            }
        }
    }

    // Text factor the user effectively has: the app's text-size step (or the capture override) times Windows text scaling.
    public static double EffectiveTextFactor(double? captureFactor)
    {
        double windows = 1;
        try { windows = Math.Max(1, new Windows.UI.ViewManagement.UISettings().TextScaleFactor); } catch (Exception) { }
        return (captureFactor ?? AppAppearance.EffectiveTextFactor) * windows;
    }

    // With large text or a short content area the hero shrinks to a thin strip so the words get the room.
    private void UpdateHeroMode()
    {
        bool compact = WelcomePanelStateModel.IsCompactHero(EffectiveTextFactor(CaptureTextFactor), Pages.ActualHeight);
        double height = compact ? 56 : 104;
        Hero0.MinHeight = Hero1.MinHeight = Hero2.MinHeight = height;
        RingHost.Height = 88;
        RingHost.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        Glyph1.FontSize = compact ? 28 : 56;
    }

    // A fade and a chevron at the bottom of the content while the open step can scroll further.
    private void UpdateScrollCue()
    {
        if (_visiblePage < 0) return;
        ScrollViewer page = _pages[_visiblePage];
        bool more = WelcomePanelStateModel.ShouldShowMoreCue(page.ScrollableHeight, page.VerticalOffset);
        MoreCue.Visibility = more ? Visibility.Visible : Visibility.Collapsed;
    }
    // Screenshot runs only: scale the text of the open step through the same walker the Text size setting uses.
    public double? CaptureTextFactor { get; set; }

    private void ApplyCaptureScale()
    {
        if (CaptureTextFactor is not double f) return;
        AppAppearance.ScaleText(this, f);
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => AppAppearance.ScaleText(this, f));
    }

    private void OnFooterSizeChanged(object sender, SizeChangedEventArgs e) => UpdateFooterLayout();

    private string _footerSignature = string.Empty;
    private bool _leftVertical;

    // Re-checked on every layout pass, so it follows text scaling and step changes: when both button groups no longer fit
    // in one row, Back/Next get their own right-aligned row above Skip/Recommended.
    private void UpdateFooterLayout()
    {
        // The window's width, not Footer.ActualWidth: an element wider than its slot is arranged at its desired width and
        // clipped, so its own ActualWidth would always say everything fits.
        double windowWidth = XamlRoot?.Size.Width ?? Footer.ActualWidth;
        double available = Math.Min(windowWidth, Footer.ActualWidth) - Footer.Padding.Left - Footer.Padding.Right;
        if (available <= 0) return;
        FooterLeft.Orientation = Orientation.Horizontal;
        FooterLeft.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
        FooterRight.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
        double left = FooterLeft.DesiredSize.Width, right = FooterRight.DesiredSize.Width;
        string signature = $"{available:F0}|{left:F0}|{right:F0}";
        if (signature == _footerSignature)
        {
            if (_leftVertical) FooterLeft.Orientation = Orientation.Vertical;
            return;
        }
        _footerSignature = signature;
        WelcomeFooterLayout layout = WelcomePanelStateModel.ComputeFooterLayout(available, left, right, Footer.ColumnSpacing);
        bool stack = layout.Stack;
        Grid.SetColumn(FooterLeft, 0);
        Grid.SetColumnSpan(FooterLeft, stack ? 3 : 1);
        Grid.SetRow(FooterLeft, stack ? 1 : 0);
        Grid.SetRow(FooterRight, 0);
        Grid.SetColumn(FooterRight, stack ? 0 : 2);
        Grid.SetColumnSpan(FooterRight, stack ? 3 : 1);
        _leftVertical = layout.LeftVertical;
        if (_leftVertical) FooterLeft.Orientation = Orientation.Vertical;
    }
    private void ApplyEnabled(WelcomePanelState state)
    {
        BackButton.IsEnabled = state.BackButtonEnabled;
        NextButton.IsEnabled = state.NextButtonEnabled;
        SkipButton.IsEnabled = state.SkipButtonEnabled;
        // Disabled, it says why in its tooltip and help text; enabled, it gets its own text back.
        _recommendedOwnTip ??= (ToolTipService.GetToolTip(RecommendedButton), AutomationProperties.GetHelpText(RecommendedButton));
        ControlHint hint = ControlHints.For(state.RecommendedButtonEnabled,
            state.RecommendedDisabledReasonKey is { } reason ? Strings.Get(reason) : null, _recommendedOwnTip.Value.ToolTip, _recommendedOwnTip.Value.HelpText);
        Controls.HostedButton.Apply(RecommendedButtonHost, RecommendedButton, state.ShowRecommendedButton, state.RecommendedButtonEnabled, hint.ToolTip as string ?? string.Empty);
        AutomationProperties.SetHelpText(RecommendedButton, hint.HelpText);
        ActionButton.IsEnabled = state.LimitSection.ActionButtonEnabled;
    }

    private (object? ToolTip, string? HelpText)? _recommendedOwnTip;

    private void UpdateEnabled() => ApplyEnabled(EvaluateState());

    private void ShowResult(InfoBarSeverity severity, string message)
    {
        ResultInfo.Severity = severity;
        ResultInfo.Message = message;
        ResultInfo.IsOpen = true;
    }

    private void ShowPrefsResult(InfoBarSeverity severity, string message)
    {
        PrefsInfo.Severity = severity;
        PrefsInfo.Message = message;
        PrefsInfo.IsOpen = true;
    }
    // The only place the first-run flow can start a firmware change: user pressed the button, the controller gates and reads back.
    private async void OnAction(object sender, RoutedEventArgs e)
    {
        if (!WelcomePanelStateModel.CanStartLimitAction(_busy, AppServices.Charge is not null, _limitDone)
            || AppServices.Charge is not { } controller) return;
        _busy = true;
        BusyRing.IsActive = true;
        UpdateEnabled();
        try
        {
            // Numbered on the click: the controller never writes it after a newer change from any surface.
            // Writes exactly the value the button names.
            long number = controller.IssueChange();
            int? shown = _preferredLimit;
            bool suggested = _limitIsSuggestion;
            ChargeActionResult result = await Task.Run(() => ChargeClicks.WelcomeTurnOn(controller, number, shown, suggested));
            if (result.Succeeded)
            {
                _limitDone = true;
                AppServices.ClearReapplyNotice();
                ActionButton.Visibility = Visibility.Collapsed;
                ShowResult(InfoBarSeverity.Success, Strings.Get("FirstRunLimitDone"));
            }
            else if (LimitChangeBlocks.Of(null, result.Refusal) is var block and not LimitChangeBlock.None)
            {
                // Only the try could show it (the driver refused the write): from now on the card with the cause and the steps.
                _block = block;
                UnavailableText.Text = Strings.Get(WelcomePanelStateModel.BlockTextKey(block));
                Show();
            }
            else
            {
                string reason = result.Status switch
                {
                    ChargeActionStatus.Refused => ChargeStatusView.RefusalText(result.Refusal, result.Message),
                    ChargeActionStatus.ClickExpired => string.Format(Strings.Get("ChargeResultClickExpired"), ChargeWriteLock.ClickValidFor.TotalSeconds),
                    ChargeActionStatus.HelperExpired => Strings.Get("ChargeResultHelperExpired"),
                    _ => result.Message ?? string.Empty,
                };
                ShowResult(InfoBarSeverity.Warning, reason.Length > 0
                    ? string.Format(Strings.Get("FirstRunLimitNotDone"), reason)
                    : Strings.Get("FirstRunLimitNotDoneNoReason"));
            }
        }
        catch (Exception ex)
        {
            ShowResult(InfoBarSeverity.Error, PageErrors.Format("FirstRunLimitNotDone", ex));
        }
        finally
        {
            _busy = false;
            BusyRing.IsActive = false;
            UpdateEnabled();
            AppServices.NotifyChargeChanged();
        }
    }

    private void OnNext(object sender, RoutedEventArgs e)
    {
        WelcomeStepTransition transition = WelcomePanelStateModel.StepNext(_index, _busy);
        if (transition.ShouldFinish) { Finished?.Invoke(); return; }
        if (transition.StepIndex == _index) return;
        _index = transition.StepIndex;
        Show();
    }

    /// <summary>Contrast check of a check run only: shows one step without changing anything.</summary>
    internal void ShowStepForCheck(int step)
    {
        _index = Math.Clamp(step, 0, PageCount - 1);
        Show();
    }

    private void OnBack(object sender, RoutedEventArgs e)
    {
        int next = WelcomePanelStateModel.StepBack(_index, _busy);
        if (next == _index) return;
        _index = next;
        Show();
    }

    // Skip only closes the window: what was chosen so far stays.
    private void OnSkip(object sender, RoutedEventArgs e)
    {
        if (!_busy) Finished?.Invoke();
    }

    // Only non-firmware recommendations: the three reminders, on by default and never turned on over the user's choice
    // (WelcomeReminderChoice). Crash reports keep the tick box as the user left it (on by default), and the charge limit and
    // Start with Windows stay the user's own choice.
    private void OnRecommended(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        try { SaveNotifications(); }
        catch (Exception ex)
        {
            // The message is on the last step, beside the switch.
            PageErrors.Note("welcome: saving preferences", ex);
            _index = PageCount - 1;
            Show();
            ShowPrefsResult(InfoBarSeverity.Error, PageErrors.WithoutDetail("SettingsStateSaveFailed"));
            return;
        }
        Finished?.Invoke();
    }

    // Not a click. Its own guard, so a click while the rest still loads counts.
    private void SetCrashTickQuietly(bool on)
    {
        _settingCrashSwitch = true;
        try { CrashSwitch.IsOn = on; } finally { _settingCrashSwitch = false; }
    }

    /// <summary>Shows what Settings, or a read after a lock, changed about crash reports. The window ends it when it closes.</summary>
    internal void FollowCrashChoice(bool follow)
    {
        if (follow == _followsCrashChoice) return;
        _followsCrashChoice = follow;
        if (!follow)
        {
            AppServices.CrashChoice.Changed -= OnCrashChoiceChanged;
            return;
        }

        AppServices.CrashChoice.Changed += OnCrashChoiceChanged;
        // A change made while nothing listened is shown now.
        if (_crashChoiceShown) ShowCrashChoice();
    }

    // On any thread.
    private void OnCrashChoiceChanged() => DispatcherQueue.TryEnqueue(() => { if (_followsCrashChoice) ShowCrashChoice(); });

    // Only the user's own click changes the task; the switch then shows what Windows made of it.
    private async void OnStartupToggled(object sender, RoutedEventArgs e)
    {
        bool turnOn = WelcomePanelStateModel.CanToggleStartupOn(_loading, StartupSwitch.IsOn, StartupSwitch.IsEnabled, MapStartupState(_startupState),
            checkRun: AppComposition.IsCheckRun);
        if (!turnOn && !WelcomePanelStateModel.CanToggleStartupOff(_loading, StartupSwitch.IsOn, StartupSwitch.IsEnabled, MapStartupState(_startupState),
                checkRun: AppComposition.IsCheckRun)) return;
        PrefsInfo.IsOpen = false;
        try
        {
            StartupTask task = await StartupTask.GetAsync(StartupTaskId);
            if (!turnOn) task.Disable();
            StartupTaskState state = turnOn ? await task.RequestEnableAsync() : task.State;
            _startupState = state;
            bool on = WelcomePanelStateModel.IsStartupEnabled(MapStartupState(state));
            SetSwitchQuietly(StartupSwitch, on);
            if (turnOn && !on) ShowPrefsResult(InfoBarSeverity.Warning, Strings.Get("FirstRunStartupBlocked"));
        }
        catch (Exception ex)
        {
            SetSwitchQuietly(StartupSwitch, !turnOn);
            ShowPrefsResult(InfoBarSeverity.Warning, turnOn ? PageErrors.Format("FirstRunStartupFailed", ex) : PageErrors.Describe(ex));
        }
    }

    private void SetSwitchQuietly(ToggleSwitch toggle, bool on)
    {
        _loading = true;
        try { toggle.IsOn = on; } finally { _loading = false; }
    }

    private void OnNotifyToggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _reminders?.Switch(NotifySwitch.IsOn);
        try { SaveNotifications(); }
        catch (Exception ex)
        {
            PageErrors.Note("welcome: saving notifications", ex);
            ShowPrefsResult(InfoBarSeverity.Error, PageErrors.WithoutDetail("SettingsStateSaveFailed"));
        }
    }

    private async void OnCrashWhatsSent(object sender, RoutedEventArgs e)
    {
        try
        {
            if (!await Windows.System.Launcher.LaunchUriAsync(new Uri("https://github.com/MindThaApp/BatteryCarePortal/blob/main/docs/privacy-policy.md#crash-reports-on-by-default")))
                ShowPrefsResult(InfoBarSeverity.Error, PageErrors.WithoutDetail("SettingsAboutFailed"));
        }
        catch (Exception ex)
        {
            PageErrors.Note("welcome: opening privacy link", ex);
            ShowPrefsResult(InfoBarSeverity.Error, PageErrors.WithoutDetail("SettingsAboutFailed"));
        }
    }

    private void OnCrashToggled(object sender, RoutedEventArgs e)
    {
        if (_settingCrashSwitch) return;
        SaveCrashReports();
    }

    private void SaveNotifications()
    {
        if (_reminders?.ToSave is not { } wanted) return;
        (bool limit, bool plugIn, bool topUp) = wanted;
        BatterySettings current = AppServices.Settings.Load();
        if (current.NotifyWhenLimitReached == limit && current.NotifyPlugIn == plugIn && current.NotifyTopUpFinished == topUp) return;
        AppServices.Settings.Update(s =>
        {
            s.NotifyWhenLimitReached = limit;
            s.NotifyPlugIn = plugIn;
            s.NotifyTopUpFinished = topUp;
        });
    }

    private void SaveCrashReports()
    {
        AppServices.CrashChoice.Set(CrashSwitch.IsOn);
        ShowCrashChoice();
    }

    // Shows what applies, and what is true when the choice could not be saved or read.
    private void ShowCrashChoice()
    {
        _crashChoiceShown = true;
        CrashReportChoice choice = AppServices.CrashChoice;
        CrashChoiceView view = choice.View;
        CrashChoiceNotice? notice = CrashChoiceNotice.For(view);
        SetCrashTickQuietly(view.IsOn);
        CrashNotice.EnableSwitch(CrashSwitch, notice?.SwitchDisabledReasonKey);
        CrashInfo.IsOpen = false;
        CrashInfo.ActionButton = null;
        CrashInfo.Content = null;
        string? onFailed = view.State == CrashChoiceState.OnNotSaved ? view.Error : null;
        if (notice is null)
        {
            if (onFailed is null) return;
            CrashInfo.Content = CrashNotice.Text(string.Format(Strings.Get("SettingsStateSaveFailed"), onFailed), null);
        }
        else
        {
            CrashInfo.Content = CrashNotice.Text(Strings.Get(notice.TextKey), notice.Detail, onFailed);
            if (notice is { ActionLabelKey: { } label, ActionHelpKey: { } help })
            {
                CrashInfo.ActionButton = CrashNotice.ActionButton(label, help, () =>
                {
                    if (notice.Action == CrashNoticeAction.KeepOff) choice.Set(false);
                    else choice.Retry();
                    ShowCrashChoice();
                });
            }
        }
        CrashInfo.Severity = notice is { IsError: false } && onFailed is null ? InfoBarSeverity.Warning : InfoBarSeverity.Error;
        CrashInfo.IsOpen = true;
    }
}
