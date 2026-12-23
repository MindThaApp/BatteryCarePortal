using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Portal.Core.Battery;
using Portal.Core.Services;
using Windows.UI;

namespace BatteryCarePortal.Pages;

public sealed partial class HeatProtectionPage : Page
{
    private readonly DispatcherQueue _dispatcher = DispatcherQueue.GetForCurrentThread();
    private readonly VisualFirstRunner _runner = new();
    private HeatProtectionPageStateModel? _pageState;

    public HeatProtectionPage()
    {
        InitializeComponent();
        LayoutHelper.AlignToStart(Column);
        LayoutHelper.AlignToStart(SimulatedChip);
        SwitchTitle.Text = Strings.Get("HeatSwitchHeader");
        ThresholdTitle.Text = Strings.Get("HeatThresholdTitle");
        ThresholdRange.Text = Strings.Get("HeatThresholdRange");
        WhatTitle.Text = Strings.Get("HeatWhatTitle");
        NotActiveText.Text = Strings.Get("HeatNotActive");
        Scale.SizeChanged += (_, _) => DrawScale();
        ActualThemeChanged += (_, _) => DrawScale();
        HighContrastWatcher.FollowWhileLoaded(this, DrawScale);
        Loaded += (_, _) =>
        {
            AppServices.Battery.SnapshotChanged += OnSnapshotChanged;
            AppServices.SupportChanged += Refresh;
            // Also raised when a check stops answering and when it ends.
            AppServices.ChargeStateChanged += Refresh;
            Refresh();
        };
        Unloaded += (_, _) =>
        {
            AppServices.Battery.SnapshotChanged -= OnSnapshotChanged;
            AppServices.SupportChanged -= Refresh;
            AppServices.ChargeStateChanged -= Refresh;
        };
    }

    private void OnSnapshotChanged(object? sender, BatterySnapshot snapshot) => _dispatcher.TryEnqueue(Refresh);

    private async void Refresh()
    {
        try
        {
            BatterySnapshot battery = AppServices.Battery.Current;
            ChargeLimitCapabilities? caps = AppServices.Charge?.Capabilities;
            bool supportCheckPending = AppServices.Support is null;
            HeatProtectionSettings heat = await Task.Run(() => AppServices.Settings.LoadLastGood().HeatProtection);
            HeatProtectionPageStateModel state = HeatProtectionPageStateModel.Build(battery, heat, caps, supportCheckPending, AppServices.CheckNotAnswered);
            Show(state, battery.IsSimulated, heat.EndTopUpWhenHot);
        }
        catch (Exception) { }
    }

    private static string ThresholdTip(string? disabledReasonKey, string uid) =>
        Strings.Get(disabledReasonKey ?? uid + ".[using:Microsoft.UI.Xaml.Controls]ToolTipService.ToolTip");

    private void Show(HeatProtectionPageStateModel state, bool simulated, bool endTopUpWhenHot)
    {
        _pageState = state;
        HeatProtectionModel m = state.Model;

        SimulatedChip.Visibility = simulated ? Visibility.Visible : Visibility.Collapsed;
        StateStatusText.Text = Strings.Get(state.StatusKey);

        if (state.PrimaryAction != HeatProtectionPrimaryAction.None && state.PrimaryActionLabelKey is not null)
        {
            string label = Strings.Get(state.PrimaryActionLabelKey);
            string help = state.PrimaryActionHelpKey is not null ? Strings.Get(state.PrimaryActionHelpKey) : label;
            PrimaryActionButton.Content = label;
            if (!state.CanRunPrimaryAction && state.PrimaryActionDisabledReasonKey is string why) help = Strings.Get(why);
            AutomationProperties.SetName(PrimaryActionButton, label);
            Controls.HostedButton.Apply(PrimaryActionButtonHost, PrimaryActionButton, visible: true, state.CanRunPrimaryAction, help);
        }
        else
        {
            Controls.HostedButton.Apply(PrimaryActionButtonHost, PrimaryActionButton, visible: false, enabled: false, string.Empty);
        }

        _updatingSwitch = true;
        EndTopUpSwitch.IsOn = endTopUpWhenHot;
        _updatingSwitch = false;
        EndTopUpSwitch.Visibility = state.ShowEndTopUpSwitch ? Visibility.Visible : Visibility.Collapsed;
        EndTopUpSwitch.IsEnabled = state.CanToggleEndTopUp;
        if (state.EndTopUpDisabledReasonKey is not null)
        {
            string reason = Strings.Get(state.EndTopUpDisabledReasonKey);
            ToolTipService.SetToolTip(EndTopUpSwitch, reason);
            AutomationProperties.SetHelpText(EndTopUpSwitch, reason);
        }
        else
        {
            ToolTipService.SetToolTip(EndTopUpSwitch, null);
            AutomationProperties.SetHelpText(EndTopUpSwitch, string.Empty);
        }

        ThresholdValue.Text = BatteryFormat.Temperature(m.ThresholdC);
        Controls.HostedButton.Apply(LessButtonHost, LessButton, visible: true, state.CanDecreaseThreshold,
            ThresholdTip(state.DecreaseDisabledReasonKey, "HeatLess"));
        Controls.HostedButton.Apply(MoreButtonHost, MoreButton, visible: true, state.CanIncreaseThreshold,
            ThresholdTip(state.IncreaseDisabledReasonKey, "HeatMore"));
        // A button that works keeps its own help text.
        if (state.CanDecreaseThreshold) AutomationProperties.SetHelpText(LessButton, Strings.Get("HeatLess.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.HelpText"));
        if (state.CanIncreaseThreshold) AutomationProperties.SetHelpText(MoreButton, Strings.Get("HeatMore.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.HelpText"));

        Scale.Visibility = state.ShowScale ? Visibility.Visible : Visibility.Collapsed;
        ThresholdRow.Visibility = state.ShowThresholdControls ? Visibility.Visible : Visibility.Collapsed;
        WhatCard.Visibility = state.ShowWhatCard ? Visibility.Visible : Visibility.Collapsed;
        NotActiveText.Visibility = state.ShowWhatCard ? Visibility.Visible : Visibility.Collapsed;

        if (!state.ShowScale)
        {
            NowText.Visibility = Visibility.Collapsed;
            return;
        }

        NowText.Visibility = Visibility.Visible;
        NowText.Text = string.Format(Strings.Get("HeatNow"), BatteryFormat.Temperature(m.TemperatureC),
            BatteryFormat.Temperature(m.ThresholdC), BatteryFormat.Temperature(m.ResumeC));
        WhatText.Text = m.Behaviour switch
        {
            HeatBehaviour.PausesCharging => Strings.Get("HeatBehPause"),
            HeatBehaviour.EndsTopUp => Strings.Get("HeatBehTopUp"),
            _ => Strings.Get("HeatBehMonitor"),
        };
        DrawScale();
    }

    private async void OnPrimaryAction(object sender, RoutedEventArgs e)
    {
        if (_pageState is null) return;
        switch (_pageState.PrimaryAction)
        {
            case HeatProtectionPrimaryAction.RefreshReading:
                try
                {
                    await Task.Run(() => AppServices.Battery.Refresh());
                    await AppServices.CheckDeviceAsync();
                }
                catch (Exception) { }
                Refresh();
                break;
            case HeatProtectionPrimaryAction.OpenCharging:
                App.Instance?.OpenPage("Charging");
                break;
            case HeatProtectionPrimaryAction.EnableEndTopUp:
                try { await Task.Run(() => AppServices.Settings.Update(s => s.HeatProtection.EndTopUpWhenHot = true)); }
                catch (Exception) { }
                Refresh();
                break;
        }
    }

    private bool _updatingSwitch;

    // Only the saved setting changes here; nothing is sent to the charge limit controller.
    private async void OnEndTopUpToggled(object sender, RoutedEventArgs e)
    {
        if (_updatingSwitch) return;
        bool on = EndTopUpSwitch.IsOn;
        await _runner.ExecuteAsync(
            previousState: !on,
            optimisticState: on,
            applyVisual: _ => { },
            workAsync: () => Task.Run(() => AppServices.Settings.Update(s => s.HeatProtection.EndTopUpWhenHot = on)),
            rollbackVisual: previous =>
            {
                _updatingSwitch = true;
                EndTopUpSwitch.IsOn = previous;
                _updatingSwitch = false;
            });
        Refresh();
    }

    // Only the threshold in the settings file changes here; nothing is sent to the charge limit controller.
    private async void OnLess(object sender, RoutedEventArgs e) => await StepAsync(-1);
    private async void OnMore(object sender, RoutedEventArgs e) => await StepAsync(1);

    private async Task StepAsync(int step)
    {
        if (_pageState is null) return;
        double previous = _pageState.Model.ThresholdC;
        double next = HeatProtectionModel.StepThreshold(previous, step);
        if (Math.Abs(next - previous) < 0.001) return;

        BatterySnapshot battery = AppServices.Battery.Current;
        ChargeLimitCapabilities? caps = AppServices.Charge?.Capabilities;
        bool endTopUp = EndTopUpSwitch.IsOn;
        bool supportCheckPending = AppServices.Support is null;
        void ShowThreshold(double value) => Show(
            HeatProtectionPageStateModel.Build(battery, new HeatProtectionSettings { MaxTempC = value, EndTopUpWhenHot = endTopUp }, caps, supportCheckPending, AppServices.CheckNotAnswered),
            battery.IsSimulated,
            endTopUp);

        await _runner.ExecuteAsync(
            previousState: previous,
            optimisticState: next,
            applyVisual: ShowThreshold,
            workAsync: () => Task.Run(() => AppServices.Settings.Update(s => s.HeatProtection.MaxTempC = next)),
            rollbackVisual: ShowThreshold);
        Refresh();
    }

    private void DrawScale()
    {
        Scale.Children.Clear();
        HeatProtectionModel? m = _pageState?.Model;
        double w = Scale.ActualWidth;
        if (m is null || m.TemperatureC is null || w < 100) return;

        Brush hot = BatteryCarePortal.Controls.ThemeResources.Brush(this, "SystemFillColorCautionBrush");
        Brush hotSoft = BatteryCarePortal.Controls.ThemeResources.Brush(this, "SystemFillColorCautionBackgroundBrush");
        Brush accent = BatteryCarePortal.Controls.ThemeResources.Brush(this, "AccentFillColorDefaultBrush");
        Brush track = BatteryCarePortal.Controls.ThemeResources.Brush(this, "ControlStrongStrokeColorDefaultBrush");
        Brush text = BatteryCarePortal.Controls.ThemeResources.Brush(this, "TextFillColorSecondaryBrush");
        Brush surface = BatteryCarePortal.Controls.ThemeResources.Brush(this, "CardBackgroundFillColorDefaultBrush");

        const double pad = 20, barY = 26, barH = 8;
        double span = w - 2 * pad;
        double now = pad + span * m.TemperatureFraction!.Value;
        double limit = pad + span * m.ThresholdFraction;
        Brush fill = m.Zone == HeatZone.Hot ? hot : accent;

        Add(new Rectangle { Width = span, Height = barH, RadiusX = 4, RadiusY = 4, Fill = track, Opacity = 0.35 }, pad, barY);
        Add(new Rectangle { Width = Math.Max(0, pad + span - limit), Height = barH, RadiusX = 4, RadiusY = 4, Fill = hotSoft, Stroke = hot, StrokeThickness = 1 }, limit, barY);
        Add(new Rectangle { Width = Math.Max(0, now - pad), Height = barH, RadiusX = 4, RadiusY = 4, Fill = fill }, pad, barY);
        Add(new Rectangle { Width = 2, Height = 28, Fill = hot }, limit - 1, 16);
        Add(new Ellipse { Width = 16, Height = 16, Fill = surface, Stroke = fill, StrokeThickness = 4 }, now - 8, barY + barH / 2 - 8);

        // The threshold label drops below the scale line when it would collide with the reading.
        bool clash = Math.Abs(limit - now) < 120;
        AddLabel(string.Format(Strings.Get("HeatScaleNow"), BatteryFormat.Temperature(m.TemperatureC)), now, 0, text, center: true);
        AddLabel(string.Format(Strings.Get("HeatScaleThreshold"), BatteryFormat.Temperature(m.ThresholdC)), limit + 4, clash ? 44 : 0, text, center: false);
        foreach (int t in new[] { 20, 30, 40, 50, 60 })
            AddLabel(t == 60 ? "60 °C" : t.ToString(), pad + span * HeatProtectionModel.ScaleFraction(t), 66, text, center: true);

        AutomationProperties.SetName(Scale, string.Format(Strings.Get("HeatScaleAria"),
            BatteryFormat.Temperature(m.TemperatureC), BatteryFormat.Temperature(m.ThresholdC)));
    }

    private void Add(UIElement element, double x, double y)
    {
        Canvas.SetLeft(element, x);
        Canvas.SetTop(element, y);
        Scale.Children.Add(element);
    }

    private void AddLabel(string content, double x, double y, Brush brush, bool center)
    {
        var label = new TextBlock { Text = content, Foreground = brush, FontSize = 12 };
        label.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
        Add(label, center ? x - label.DesiredSize.Width / 2 : x, y);
    }
}
