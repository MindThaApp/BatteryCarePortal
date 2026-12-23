namespace Portal.Core.Battery;

/// <summary>Explicit Controls-rule state for the Heat protection page.</summary>
public enum HeatProtectionPageState
{
    NoBattery,
    NoTemperatureSensor,
    CheckingDeviceSupport,
    MonitorOnly,
    ReadyNormal,
    ReadyHot,
}

/// <summary>Single primary action offered by the Heat protection page for the current state.</summary>
public enum HeatProtectionPrimaryAction
{
    None,
    RefreshReading,
    OpenCharging,
    EnableEndTopUp,
}

/// <summary>
/// Unit-tested state model for the Heat protection page.
/// Every state has one honest status key naming the real cause, at most one primary action,
/// and explicit visibility/enabled flags with disabled-reason keys for every control.
/// </summary>
public sealed record HeatProtectionPageStateModel(
    HeatProtectionPageState State,
    HeatProtectionModel Model,
    string StatusKey,
    HeatProtectionPrimaryAction PrimaryAction,
    string? PrimaryActionLabelKey,
    string? PrimaryActionHelpKey,
    bool ShowScale,
    bool ShowThresholdControls,
    bool CanDecreaseThreshold,
    string? DecreaseDisabledReasonKey,
    bool CanIncreaseThreshold,
    string? IncreaseDisabledReasonKey,
    bool ShowWhatCard,
    bool ShowEndTopUpSwitch,
    bool CanToggleEndTopUp,
    string? EndTopUpDisabledReasonKey)
{
    /// <summary>The primary action works right now; when false, <see cref="PrimaryActionDisabledReasonKey"/> says why.</summary>
    public bool CanRunPrimaryAction { get; init; } = true;
    public string? PrimaryActionDisabledReasonKey { get; init; }

    /// <summary>
    /// While a device check has not answered (<paramref name="checkNotAnswered"/>), that is the status line, and "Check again"
    /// is off with that reason: it would do nothing. Settings and navigation keep working.
    /// </summary>
    public static HeatProtectionPageStateModel Build(
        BatterySnapshot battery,
        HeatProtectionSettings heat,
        ChargeLimitCapabilities? capabilities,
        bool supportCheckPending,
        bool checkNotAnswered)
    {
        const string hangs = "ChargeStatusCheckNotAnswered";
        HeatProtectionPageStateModel model = Build(battery, heat, capabilities, supportCheckPending);
        if (!checkNotAnswered) return model;
        bool checks = model.PrimaryAction == HeatProtectionPrimaryAction.RefreshReading;
        return model with
        {
            StatusKey = hangs,
            CanRunPrimaryAction = !checks,
            PrimaryActionDisabledReasonKey = checks ? hangs : null,
            EndTopUpDisabledReasonKey = model.State == HeatProtectionPageState.CheckingDeviceSupport ? hangs : model.EndTopUpDisabledReasonKey,
        };
    }

    public static HeatProtectionPageStateModel Build(
        BatterySnapshot battery,
        HeatProtectionSettings heat,
        ChargeLimitCapabilities? capabilities,
        bool supportCheckPending = false)
    {
        HeatProtectionModel model = HeatProtectionModel.Build(battery, heat, capabilities);

        if (!battery.Present)
        {
            return new HeatProtectionPageStateModel(
                State: HeatProtectionPageState.NoBattery,
                Model: model,
                StatusKey: "HeatStateNoBattery",
                PrimaryAction: HeatProtectionPrimaryAction.RefreshReading,
                PrimaryActionLabelKey: "HeatActionCheckAgain",
                PrimaryActionHelpKey: "HeatActionCheckAgainHelp",
                ShowScale: false,
                ShowThresholdControls: false,
                CanDecreaseThreshold: false,
                DecreaseDisabledReasonKey: "HeatDisabledNoBattery",
                CanIncreaseThreshold: false,
                IncreaseDisabledReasonKey: "HeatDisabledNoBattery",
                ShowWhatCard: false,
                ShowEndTopUpSwitch: false,
                CanToggleEndTopUp: false,
                EndTopUpDisabledReasonKey: "HeatDisabledNoBattery");
        }

        if (model.Behaviour == HeatBehaviour.NoReading)
        {
            return new HeatProtectionPageStateModel(
                State: HeatProtectionPageState.NoTemperatureSensor,
                Model: model,
                StatusKey: "HeatStateNoSensor",
                PrimaryAction: HeatProtectionPrimaryAction.RefreshReading,
                PrimaryActionLabelKey: "HeatActionCheckAgain",
                PrimaryActionHelpKey: "HeatActionCheckAgainHelp",
                ShowScale: false,
                ShowThresholdControls: false,
                CanDecreaseThreshold: false,
                DecreaseDisabledReasonKey: "HeatDisabledNoSensor",
                CanIncreaseThreshold: false,
                IncreaseDisabledReasonKey: "HeatDisabledNoSensor",
                ShowWhatCard: false,
                ShowEndTopUpSwitch: false,
                CanToggleEndTopUp: false,
                EndTopUpDisabledReasonKey: "HeatDisabledNoSensor");
        }

        bool canDecrease = model.ThresholdC > HeatProtectionModel.MinThresholdC;
        bool canIncrease = model.ThresholdC < HeatProtectionModel.MaxThresholdC;
        string? decReason = canDecrease ? null : "HeatThresholdAtMin";
        string? incReason = canIncrease ? null : "HeatThresholdAtMax";

        if (supportCheckPending)
        {
            return new HeatProtectionPageStateModel(
                State: HeatProtectionPageState.CheckingDeviceSupport,
                Model: model,
                StatusKey: "HeatStateCheckingSupport",
                PrimaryAction: HeatProtectionPrimaryAction.None,
                PrimaryActionLabelKey: null,
                PrimaryActionHelpKey: null,
                ShowScale: true,
                ShowThresholdControls: true,
                CanDecreaseThreshold: canDecrease,
                DecreaseDisabledReasonKey: decReason,
                CanIncreaseThreshold: canIncrease,
                IncreaseDisabledReasonKey: incReason,
                ShowWhatCard: true,
                ShowEndTopUpSwitch: false,
                CanToggleEndTopUp: false,
                EndTopUpDisabledReasonKey: "HeatDisabledCheckingSupport");
        }

        if (model.Behaviour == HeatBehaviour.MonitorOnly)
        {
            return new HeatProtectionPageStateModel(
                State: HeatProtectionPageState.MonitorOnly,
                Model: model,
                StatusKey: "HeatStateMonitorOnly",
                PrimaryAction: HeatProtectionPrimaryAction.OpenCharging,
                PrimaryActionLabelKey: "HeatActionOpenCharging",
                PrimaryActionHelpKey: "HeatActionOpenChargingHelp",
                ShowScale: true,
                ShowThresholdControls: true,
                CanDecreaseThreshold: canDecrease,
                DecreaseDisabledReasonKey: decReason,
                CanIncreaseThreshold: canIncrease,
                IncreaseDisabledReasonKey: incReason,
                ShowWhatCard: true,
                ShowEndTopUpSwitch: false,
                CanToggleEndTopUp: false,
                EndTopUpDisabledReasonKey: "HeatDisabledMonitorOnly");
        }

        bool isHot = model.Zone == HeatZone.Hot;
        if (isHot)
        {
            return new HeatProtectionPageStateModel(
                State: HeatProtectionPageState.ReadyHot,
                Model: model,
                StatusKey: heat.EndTopUpWhenHot ? "HeatStateHotActive" : "HeatStateHotSwitchOff",
                PrimaryAction: heat.EndTopUpWhenHot ? HeatProtectionPrimaryAction.None : HeatProtectionPrimaryAction.EnableEndTopUp,
                PrimaryActionLabelKey: heat.EndTopUpWhenHot ? null : "HeatActionEnableEndTopUp",
                PrimaryActionHelpKey: heat.EndTopUpWhenHot ? null : "HeatActionEnableEndTopUpHelp",
                ShowScale: true,
                ShowThresholdControls: true,
                CanDecreaseThreshold: canDecrease,
                DecreaseDisabledReasonKey: decReason,
                CanIncreaseThreshold: canIncrease,
                IncreaseDisabledReasonKey: incReason,
                ShowWhatCard: true,
                ShowEndTopUpSwitch: true,
                CanToggleEndTopUp: true,
                EndTopUpDisabledReasonKey: null);
        }

        return new HeatProtectionPageStateModel(
            State: HeatProtectionPageState.ReadyNormal,
            Model: model,
            StatusKey: heat.EndTopUpWhenHot ? "HeatStateReadyOn" : "HeatStateReadyOff",
            PrimaryAction: HeatProtectionPrimaryAction.None,
            PrimaryActionLabelKey: null,
            PrimaryActionHelpKey: null,
            ShowScale: true,
            ShowThresholdControls: true,
            CanDecreaseThreshold: canDecrease,
            DecreaseDisabledReasonKey: decReason,
            CanIncreaseThreshold: canIncrease,
            IncreaseDisabledReasonKey: incReason,
            ShowWhatCard: true,
            ShowEndTopUpSwitch: true,
            CanToggleEndTopUp: true,
            EndTopUpDisabledReasonKey: null);
    }
}
