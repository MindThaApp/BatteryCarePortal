using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Portal.Core.Battery;
using Portal.Core.UI.Controls;

namespace BatteryCarePortal.Pages;

public sealed partial class PowerFlowPage : Page
{
    private readonly DispatcherQueue _dispatcher = DispatcherQueue.GetForCurrentThread();
    private readonly PowerFlowView _flow = new();
    private PowerFlowPrimaryAction _primaryAction = PowerFlowPrimaryAction.None;

    public PowerFlowPage()
    {
        InitializeComponent();
        Controls.ErrorCopy.Attach(ErrorInfo);
        LayoutHelper.AlignToStart(Column);
        LayoutHelper.AlignToStart(SimulatedChip);
        FlowHost.Child = _flow;
        LegendText.Text = Portal.Core.UI.Localization.Get("PowerFlowLegend");
        Loaded += (_, _) =>
        {
            AppServices.Battery.SnapshotChanged += OnSnapshotChanged;
            Refresh();
        };
        Unloaded += (_, _) => AppServices.Battery.SnapshotChanged -= OnSnapshotChanged;
    }

    private void OnSnapshotChanged(object? sender, BatterySnapshot snapshot) => _dispatcher.TryEnqueue(Refresh);

    private void Refresh()
    {
        try
        {
            BatterySnapshot battery = AppServices.Battery.Current;
            PowerFlowPageStateModel state = PowerFlowPageStateModel.Build(battery);
            _primaryAction = state.PrimaryAction;

            FlowHost.Visibility = state.ShowFlowDiagram ? Visibility.Visible : Visibility.Collapsed;
            LegendText.Visibility = state.ShowLegend ? Visibility.Visible : Visibility.Collapsed;
            if (state.ShowFlowDiagram)
            {
                _flow.Update(state.Model.Flow);
            }

            SimulatedChip.Visibility = state.ShowSimulatedBadge ? Visibility.Visible : Visibility.Collapsed;
            StateText.Text = Strings.Get(state.StatusKey);
            SummaryText.Text = Sentence(state);

            if (state.PrimaryAction != PowerFlowPrimaryAction.None && state.PrimaryActionLabelKey is not null)
            {
                PrimaryActionButton.Content = Strings.Get(state.PrimaryActionLabelKey);
                string? tipKey = state.CanRunPrimaryAction
                    ? state.PrimaryActionHelpKey
                    : state.PrimaryActionDisabledReasonKey;
                string tip = tipKey is not null ? Strings.Get(tipKey) : string.Empty;
                Controls.HostedButton.Apply(PrimaryActionButtonHost, PrimaryActionButton, visible: true, state.CanRunPrimaryAction, tip);
            }
            else
            {
                Controls.HostedButton.Apply(PrimaryActionButtonHost, PrimaryActionButton, visible: false, enabled: false, string.Empty);
            }
            ErrorInfo.IsOpen = false;
            ErrorInfo.Message = string.Empty;
        }
        catch (Exception ex)
        {
            PageErrors.Note("power flow page: refresh", ex);
            string message = string.Format(Strings.Get("PageRefreshFailed"), ex.Message);
            // Every battery update tries again; a bar the user closed stays closed while the cause is the same.
            if (ErrorInfo.Message == message) return;
            ErrorInfo.Message = message;
            ErrorInfo.IsOpen = true;
        }
    }

    private void OnPrimaryActionClick(object sender, RoutedEventArgs e)
    {
        switch (_primaryAction)
        {
            case PowerFlowPrimaryAction.RefreshReading:
                Refresh();
                break;
            case PowerFlowPrimaryAction.OpenCharging:
                Frame?.Navigate(typeof(ChargingPage));
                break;
            case PowerFlowPrimaryAction.OpenHistory:
                Frame?.Navigate(typeof(HistoryPage));
                break;
            case PowerFlowPrimaryAction.OpenSettings:
                Frame?.Navigate(typeof(SettingsPage));
                break;
        }
    }

    // The same data as the picture in words; a value the laptop does not report is said so, never filled in.
    private static string Sentence(PowerFlowPageStateModel state)
    {
        LaptopPowerModel m = state.Model;
        switch (state.State)
        {
            case PowerFlowPageState.NoBattery:
            case PowerFlowPageState.Simulated:
            case PowerFlowPageState.TelemetryUnavailable:
                return Strings.Get(state.SummaryKey);
        }

        var parts = new List<string>();
        switch (m.State)
        {
            case LaptopPowerState.Charging:
                parts.Add(m.BatteryNotReported
                    ? Strings.Get("PFBatteryNotReported")
                    : string.Format(Strings.Get("PFLineCharging"), BatteryFormat.Watts(Math.Abs(m.Flow.BatteryW.Watts!.Value)).TrimStart('+')));
                if (m.SystemNotReported) parts.Add(Strings.Get("PFSystemNotReported"));
                break;
            case LaptopPowerState.PluggedIn:
                parts.Add(Strings.Get("PFLinePluggedIn"));
                if (m.SystemNotReported) parts.Add(Strings.Get("PFSystemNotReported"));
                break;
            case LaptopPowerState.OnBattery:
                parts.Add(m.SystemNotReported
                    ? Strings.Get("PFSystemNotReported")
                    : string.Format(Strings.Get("PFLineOnBattery"), BatteryFormat.Watts(m.Flow.SystemW.Watts).TrimStart('+')));
                if (m.TimeRemaining is TimeSpan left && left > TimeSpan.Zero)
                    parts.Add(string.Format(Strings.Get("PFTimeLeft"), $"{(int)left.TotalHours} h {left.Minutes} min"));
                break;
        }
        return string.Join(" ", parts);
    }
}
