namespace Portal.Core.Battery;

/// <summary>Explicit state for the Power Flow page.</summary>
public enum PowerFlowPageState
{
    NoBattery,
    Simulated,
    TelemetryUnavailable,
    Charging,
    PluggedIn,
    OnBattery,
}

/// <summary>Single primary action offered by the Power Flow page for the current state.</summary>
public enum PowerFlowPrimaryAction
{
    None,
    RefreshReading,
    OpenCharging,
    OpenHistory,
    OpenSettings,
}

/// <summary>
/// Unit-tested state model for the Power Flow page.
/// Every state has one honest status key naming the real cause, a single primary action,
/// and explicit visibility/enablement flags with disabled-reason keys for every control.
/// </summary>
public sealed record PowerFlowPageStateModel(
    PowerFlowPageState State,
    string StatusKey,
    string SummaryKey,
    bool ShowFlowDiagram,
    bool ShowLegend,
    bool ShowSimulatedBadge,
    bool ShowPartialTelemetryNote,
    PowerFlowPrimaryAction PrimaryAction,
    string? PrimaryActionLabelKey,
    string? PrimaryActionHelpKey,
    bool CanRunPrimaryAction,
    string? PrimaryActionDisabledReasonKey,
    bool CanRefresh,
    string? RefreshDisabledReasonKey,
    LaptopPowerModel Model)
{
    public static PowerFlowPageStateModel Build(
        BatterySnapshot battery,
        EnergyMeterSample? meter = null,
        bool isBusy = false)
    {
        LaptopPowerModel model = LaptopPowerModelBuilder.Build(battery, meter);

        if (!battery.Present || model.State == LaptopPowerState.NoBattery)
        {
            return Create(
                state: PowerFlowPageState.NoBattery,
                statusKey: "PFStateNoBattery",
                summaryKey: "PFLineNoBattery",
                showFlowDiagram: false,
                showSimulatedBadge: false,
                showPartialTelemetryNote: false,
                primaryAction: PowerFlowPrimaryAction.RefreshReading,
                primaryActionLabelKey: "PFActionRefresh",
                primaryActionHelpKey: "PFActionRefreshHelp",
                isBusy: isBusy,
                model: model);
        }

        if (battery.IsSimulated)
        {
            return Create(
                state: PowerFlowPageState.Simulated,
                statusKey: "PFStateSimulated",
                summaryKey: "PFLineSimulated",
                showFlowDiagram: true,
                showSimulatedBadge: true,
                showPartialTelemetryNote: false,
                primaryAction: PowerFlowPrimaryAction.OpenSettings,
                primaryActionLabelKey: "PFActionOpenSettings",
                primaryActionHelpKey: "PFActionOpenSettingsHelp",
                isBusy: isBusy,
                model: model);
        }

        if (model.BatteryNotReported && model.SystemNotReported)
        {
            return Create(
                state: PowerFlowPageState.TelemetryUnavailable,
                statusKey: "PFStateTelemetryUnavailable",
                summaryKey: "PFLineTelemetryUnavailable",
                showFlowDiagram: true,
                showSimulatedBadge: false,
                showPartialTelemetryNote: false,
                primaryAction: PowerFlowPrimaryAction.RefreshReading,
                primaryActionLabelKey: "PFActionRefresh",
                primaryActionHelpKey: "PFActionRefreshHelp",
                isBusy: isBusy,
                model: model);
        }

        bool partialTelemetry = model.BatteryNotReported || model.SystemNotReported;

        return model.State switch
        {
            LaptopPowerState.Charging => Create(
                state: PowerFlowPageState.Charging,
                statusKey: "PFStateCharging",
                summaryKey: "PFLineCharging",
                showFlowDiagram: true,
                showSimulatedBadge: false,
                showPartialTelemetryNote: partialTelemetry,
                primaryAction: PowerFlowPrimaryAction.OpenCharging,
                primaryActionLabelKey: "PFActionOpenCharging",
                primaryActionHelpKey: "PFActionOpenChargingHelp",
                isBusy: isBusy,
                model: model),

            LaptopPowerState.PluggedIn => Create(
                state: PowerFlowPageState.PluggedIn,
                statusKey: "PFStatePluggedIn",
                summaryKey: "PFLinePluggedIn",
                showFlowDiagram: true,
                showSimulatedBadge: false,
                showPartialTelemetryNote: partialTelemetry,
                primaryAction: PowerFlowPrimaryAction.OpenCharging,
                primaryActionLabelKey: "PFActionOpenCharging",
                primaryActionHelpKey: "PFActionOpenChargingHelp",
                isBusy: isBusy,
                model: model),

            _ => Create(
                state: PowerFlowPageState.OnBattery,
                statusKey: "PFStateOnBattery",
                summaryKey: "PFLineOnBattery",
                showFlowDiagram: true,
                showSimulatedBadge: false,
                showPartialTelemetryNote: partialTelemetry,
                primaryAction: PowerFlowPrimaryAction.OpenHistory,
                primaryActionLabelKey: "PFActionOpenHistory",
                primaryActionHelpKey: "PFActionOpenHistoryHelp",
                isBusy: isBusy,
                model: model),
        };
    }

    private static PowerFlowPageStateModel Create(
        PowerFlowPageState state,
        string statusKey,
        string summaryKey,
        bool showFlowDiagram,
        bool showSimulatedBadge,
        bool showPartialTelemetryNote,
        PowerFlowPrimaryAction primaryAction,
        string? primaryActionLabelKey,
        string? primaryActionHelpKey,
        bool isBusy,
        LaptopPowerModel model)
    {
        bool canRunPrimary = primaryAction != PowerFlowPrimaryAction.None && !isBusy;
        string? primaryDisabledReason = primaryAction == PowerFlowPrimaryAction.None
            ? null
            : (isBusy ? "PFDisabledBusy" : null);
        bool canRefresh = !isBusy;
        string? refreshDisabledReason = isBusy ? "PFDisabledBusy" : null;

        return new PowerFlowPageStateModel(
            State: state,
            StatusKey: statusKey,
            SummaryKey: summaryKey,
            ShowFlowDiagram: showFlowDiagram,
            ShowLegend: showFlowDiagram,
            ShowSimulatedBadge: showSimulatedBadge,
            ShowPartialTelemetryNote: showPartialTelemetryNote,
            PrimaryAction: primaryAction,
            PrimaryActionLabelKey: primaryActionLabelKey,
            PrimaryActionHelpKey: primaryActionHelpKey,
            CanRunPrimaryAction: canRunPrimary,
            PrimaryActionDisabledReasonKey: primaryDisabledReason,
            CanRefresh: canRefresh,
            RefreshDisabledReasonKey: refreshDisabledReason,
            Model: model);
    }
}
