using Portal.Core.Battery;

namespace Portal.Core.Tray;

/// <summary>Explicit state for the tray flyout panel.</summary>
public enum TrayFlyoutState
{
    NoBattery,
    CheckingSupport,
    EditingWidgets,
    Busy,
    MonitorOnly,
    WriteGated,
    /// <summary>A saved charge state file is locked, damaged, newer or has lost the originals: no charge change works.</summary>
    SavedStateBlocked,
    /// <summary>The laptop's limit could not be read: neither on nor off is known, so nothing here changes it.</summary>
    LimitUnreadable,
    /// <summary>The limit is off and the user never chose one in this app: they choose it on the Charging page.</summary>
    LimitNotChosen,
    /// <summary>This version cannot change this laptop's limit (<see cref="LimitChangeBlock"/>): the cause and the maker's steps.</summary>
    CannotChange,
    TopUpRunning,
    LimitOn,
    LimitOff,
}

/// <summary>Single primary action offered by the tray flyout for the current state.</summary>
public enum TrayFlyoutPrimaryAction
{
    None,
    OpenApp,
    DoneEditing,
    ToggleLimit,
    StopTopUp,
    /// <summary>Read the laptop again. Never writes.</summary>
    ReadAgain,
    /// <summary>Open the Charging page to choose a limit. Never writes.</summary>
    ChooseLimit,
    /// <summary>Show how to set the limit in the laptop maker's own app. Never writes.</summary>
    ShowMakerSteps,
}

/// <summary>
/// Pure, unit-tested state model for <c>TrayFlyoutPanel</c>.
/// Each state has one honest status key naming the real cause, at most one primary action,
/// and explicit tile visibility and control enablement flags with disabled-reason keys.
/// </summary>
public sealed record TrayFlyoutStateModel(
    TrayFlyoutState State,
    string StatusKey,
    TrayFlyoutPrimaryAction PrimaryAction,
    string? PrimaryActionLabelKey,
    bool ShowBatteryTile,
    bool ShowLimitTile,
    bool ShowTopUpTile,
    bool ShowHeatTile,
    bool ShowHealthTile,
    bool ShowTopUpButton,
    bool ShowStopTopUpButton,
    bool CanToggleLimit,
    string? LimitDisabledReasonKey,
    bool CanStartTopUp,
    string? StartTopUpDisabledReasonKey,
    bool CanStopTopUp,
    string? StopTopUpDisabledReasonKey,
    bool CanEditWidgets,
    string? EditWidgetsDisabledReasonKey,
    bool CanOpenApp,
    bool ShowBusyIndicator)
{
    /// <summary>The limit switch is shown: only while it can show a limit the laptop reported (a switch at "off" would be a guess).</summary>
    public bool ShowLimitSwitch { get; init; } = true;

    /// <summary>"Try again" is shown in the limit tile: reads the laptop again, never writes.</summary>
    public bool ShowReadAgain => PrimaryAction == TrayFlyoutPrimaryAction.ReadAgain;

    /// <summary>"Choose a limit" is shown in the limit tile: opens the Charging page, never writes.</summary>
    public bool ShowChooseLimit => PrimaryAction == TrayFlyoutPrimaryAction.ChooseLimit;

    /// <summary>The maker's steps button is shown in the limit tile, in place of the switch.</summary>
    public bool ShowMakerSteps => PrimaryAction == TrayFlyoutPrimaryAction.ShowMakerSteps;

    /// <summary>"Check again" is shown next to the maker's steps: a device check that never writes (<see cref="LimitChangeBlocks.CanCheckAgain"/>).</summary>
    public bool ShowCheckAgain { get; init; }

    /// <summary>The value the switch turns the limit on at, named in the tile; null while the limit is on or not known, or no value is.</summary>
    public int? TurnsOnAt { get; init; }

    /// <summary>
    /// Why the panel holds every charge control back whatever the model says: a write holds the laptop, or nothing was
    /// read since it let go. Null when neither.
    /// </summary>
    public static string? HeldReasonKey(bool idle, bool readSinceWrite) =>
        !idle ? "TrayFlyoutDisabledBusy" : !readSinceWrite ? "TrayFlyoutDisabledNotReadYet" : null;

    /// <summary>The short text the limit tile shows in place of its own while <see cref="HeldReasonKey"/> gives a reason.</summary>
    public static string? HeldTextKey(bool idle, bool readSinceWrite) =>
        !idle ? "TrayFlyoutStatusBusy" : !readSinceWrite ? "TrayFlyoutStatusReading" : null;

    /// <summary>
    /// The lasting reason written under the limit switch while it is shown and off (a disabled switch shows no tooltip).
    /// Null while the switch works or is not shown, and while a change runs: that passes, and the tile's own text says it
    /// (<see cref="HeldTextKey"/>), so the panel doesn't change its height.
    /// </summary>
    public string? LimitReasonLineKey =>
        !ShowLimitSwitch || CanToggleLimit || State == TrayFlyoutState.Busy ? null : LimitDisabledReasonKey;

    public static TrayFlyoutStateModel Build(
        BatterySnapshot battery,
        DeviceSupport? support,
        bool hasChargeControl,
        int? currentLimit,
        bool gateAllowed,
        bool canStartTopUp,
        bool canStopTopUp,
        bool heatSwitchOffered,
        bool isEditing = false,
        bool isBusy = false,
        bool savedStateUsable = true,
        ChargeTurnOn turnOn = default,
        LimitChangeBlock block = LimitChangeBlock.None,
        bool checkNotAnswered = false)
    {
        // A hanging check: no switch and no "Check again", only the cause and the maker's steps, which need neither.
        if (checkNotAnswered && battery.Present)
            return CannotChange(BuildState(battery, support, false, currentLimit, false, false, false, heatSwitchOffered, isEditing, isBusy, savedStateUsable), "ChargeStatusCheckNotAnswered", checkAgain: false);
        if (block != LimitChangeBlock.None && battery.Present && support is not null)
            return CannotChange(BuildState(battery, support, false, currentLimit, false, false, false, heatSwitchOffered, isEditing, isBusy, savedStateUsable), LimitChangeBlocks.StatusKey(block), LimitChangeBlocks.CanCheckAgain(block, hasChargeControl));
        TrayFlyoutStateModel model = BuildState(battery, support, hasChargeControl, currentLimit, gateAllowed, canStartTopUp, canStopTopUp,
            heatSwitchOffered, isEditing, isBusy, savedStateUsable);
        if (currentLimit is int off and >= 100 && model.ShowLimitTile)
        {
            if (!turnOn.NeedsChoice) return model with { TurnsOnAt = turnOn.Percent };
            // A switch could only turn on at a value nobody chose. Whatever else is going on keeps its own reason.
            model = model with { ShowLimitSwitch = false, CanToggleLimit = false, LimitDisabledReasonKey = model.LimitDisabledReasonKey ?? "TrayFlyoutDisabledChooseLimit" };
            return model.State != TrayFlyoutState.LimitOff ? model : model with
            {
                State = TrayFlyoutState.LimitNotChosen,
                StatusKey = "TrayFlyoutStatusNotChosen",
                PrimaryAction = TrayFlyoutPrimaryAction.ChooseLimit,
                PrimaryActionLabelKey = "TrayChooseLimit",
            };
        }
        if (currentLimit is not null || !model.ShowLimitTile) return model;
        // Not read: whatever else is going on, the limit cannot be switched from here.
        return model with
        {
            ShowLimitSwitch = false,
            CanToggleLimit = false,
            LimitDisabledReasonKey = model.LimitDisabledReasonKey ?? ChargeStatusSentence.ResourceKey(ChargeStatusKind.Unreadable),
        };
    }

    // The limit tile stays, with the cause and the steps in place of the switch; nothing here can change the limit.
    private static TrayFlyoutStateModel CannotChange(TrayFlyoutStateModel model, string cause, bool checkAgain)
    {
        model = model with { ShowLimitTile = true, ShowLimitSwitch = false, CanToggleLimit = false, LimitDisabledReasonKey = cause };
        return model.State is TrayFlyoutState.EditingWidgets or TrayFlyoutState.Busy ? model : model with
        {
            State = TrayFlyoutState.CannotChange,
            StatusKey = cause,
            PrimaryAction = TrayFlyoutPrimaryAction.ShowMakerSteps,
            PrimaryActionLabelKey = LimitChangeBlocks.ActionLabelKey,
            ShowCheckAgain = checkAgain,
        };
    }

    private static TrayFlyoutStateModel BuildState(
        BatterySnapshot battery,
        DeviceSupport? support,
        bool hasChargeControl,
        int? currentLimit,
        bool gateAllowed,
        bool canStartTopUp,
        bool canStopTopUp,
        bool heatSwitchOffered,
        bool isEditing,
        bool isBusy,
        bool savedStateUsable)
    {
        if (!battery.Present)
        {
            return new TrayFlyoutStateModel(
                State: TrayFlyoutState.NoBattery,
                StatusKey: "TrayFlyoutStatusNoBattery",
                PrimaryAction: TrayFlyoutPrimaryAction.OpenApp,
                PrimaryActionLabelKey: "TrayOpenApp",
                ShowBatteryTile: false,
                ShowLimitTile: false,
                ShowTopUpTile: false,
                ShowHeatTile: false,
                ShowHealthTile: false,
                ShowTopUpButton: false,
                ShowStopTopUpButton: false,
                CanToggleLimit: false,
                LimitDisabledReasonKey: "TrayFlyoutDisabledNoBattery",
                CanStartTopUp: false,
                StartTopUpDisabledReasonKey: "TrayFlyoutDisabledNoBattery",
                CanStopTopUp: false,
                StopTopUpDisabledReasonKey: "TrayFlyoutDisabledNoBattery",
                CanEditWidgets: false,
                EditWidgetsDisabledReasonKey: "TrayFlyoutDisabledNoBattery",
                CanOpenApp: true,
                ShowBusyIndicator: false);
        }

        bool showLimit = hasChargeControl;
        bool showTopUpStart = showLimit && canStartTopUp;
        bool showTopUpStop = showLimit && canStopTopUp;
        bool showTopUpTile = showTopUpStart || showTopUpStop;
        bool showHeat = heatSwitchOffered;
        bool showHealth = battery.HealthPercent is not null;

        if (support is null)
        {
            return new TrayFlyoutStateModel(
                State: TrayFlyoutState.CheckingSupport,
                StatusKey: "TrayFlyoutStatusChecking",
                PrimaryAction: TrayFlyoutPrimaryAction.None,
                PrimaryActionLabelKey: null,
                ShowBatteryTile: true,
                ShowLimitTile: false,
                ShowTopUpTile: false,
                ShowHeatTile: showHeat,
                ShowHealthTile: showHealth,
                ShowTopUpButton: false,
                ShowStopTopUpButton: false,
                CanToggleLimit: false,
                LimitDisabledReasonKey: "TrayFlyoutDisabledChecking",
                CanStartTopUp: false,
                StartTopUpDisabledReasonKey: "TrayFlyoutDisabledChecking",
                CanStopTopUp: false,
                StopTopUpDisabledReasonKey: "TrayFlyoutDisabledChecking",
                CanEditWidgets: true,
                EditWidgetsDisabledReasonKey: null,
                CanOpenApp: true,
                ShowBusyIndicator: false);
        }

        if (isEditing)
        {
            return new TrayFlyoutStateModel(
                State: TrayFlyoutState.EditingWidgets,
                StatusKey: "TrayFlyoutStatusEditing",
                PrimaryAction: TrayFlyoutPrimaryAction.DoneEditing,
                PrimaryActionLabelKey: "TrayDoneEditing",
                ShowBatteryTile: true,
                ShowLimitTile: showLimit,
                ShowTopUpTile: showTopUpTile,
                ShowHeatTile: showHeat,
                ShowHealthTile: showHealth,
                ShowTopUpButton: showTopUpStart,
                ShowStopTopUpButton: showTopUpStop,
                CanToggleLimit: false,
                LimitDisabledReasonKey: "TrayFlyoutDisabledEditing",
                CanStartTopUp: false,
                StartTopUpDisabledReasonKey: "TrayFlyoutDisabledEditing",
                CanStopTopUp: false,
                StopTopUpDisabledReasonKey: "TrayFlyoutDisabledEditing",
                CanEditWidgets: true,
                EditWidgetsDisabledReasonKey: null,
                CanOpenApp: true,
                ShowBusyIndicator: false);
        }

        if (isBusy)
        {
            return new TrayFlyoutStateModel(
                State: TrayFlyoutState.Busy,
                StatusKey: "TrayFlyoutStatusBusy",
                PrimaryAction: TrayFlyoutPrimaryAction.None,
                PrimaryActionLabelKey: null,
                ShowBatteryTile: true,
                ShowLimitTile: showLimit,
                ShowTopUpTile: showTopUpTile,
                ShowHeatTile: showHeat,
                ShowHealthTile: showHealth,
                ShowTopUpButton: showTopUpStart,
                ShowStopTopUpButton: showTopUpStop,
                CanToggleLimit: false,
                LimitDisabledReasonKey: "TrayFlyoutDisabledBusy",
                CanStartTopUp: false,
                StartTopUpDisabledReasonKey: "TrayFlyoutDisabledBusy",
                CanStopTopUp: false,
                StopTopUpDisabledReasonKey: "TrayFlyoutDisabledBusy",
                CanEditWidgets: false,
                EditWidgetsDisabledReasonKey: "TrayFlyoutDisabledBusy",
                CanOpenApp: true,
                ShowBusyIndicator: true);
        }

        if (!showLimit)
        {
            return new TrayFlyoutStateModel(
                State: TrayFlyoutState.MonitorOnly,
                StatusKey: "TrayFlyoutStatusMonitorOnly",
                PrimaryAction: TrayFlyoutPrimaryAction.OpenApp,
                PrimaryActionLabelKey: "TrayOpenApp",
                ShowBatteryTile: true,
                ShowLimitTile: false,
                ShowTopUpTile: false,
                ShowHeatTile: showHeat,
                ShowHealthTile: showHealth,
                ShowTopUpButton: false,
                ShowStopTopUpButton: false,
                CanToggleLimit: false,
                LimitDisabledReasonKey: "TrayFlyoutDisabledMonitorOnly",
                CanStartTopUp: false,
                StartTopUpDisabledReasonKey: "TrayFlyoutDisabledMonitorOnly",
                CanStopTopUp: false,
                StopTopUpDisabledReasonKey: "TrayFlyoutDisabledMonitorOnly",
                CanEditWidgets: true,
                EditWidgetsDisabledReasonKey: null,
                CanOpenApp: true,
                ShowBusyIndicator: false);
        }

        if (!savedStateUsable)
        {
            // The saved charge state stops every change, so nothing here can write; the app names the cause and the fix.
            return new TrayFlyoutStateModel(
                State: TrayFlyoutState.SavedStateBlocked,
                StatusKey: "TrayFlyoutStatusSavedState",
                PrimaryAction: TrayFlyoutPrimaryAction.OpenApp,
                PrimaryActionLabelKey: "TrayOpenApp",
                ShowBatteryTile: true,
                ShowLimitTile: true,
                ShowTopUpTile: false,
                ShowHeatTile: showHeat,
                ShowHealthTile: showHealth,
                ShowTopUpButton: false,
                ShowStopTopUpButton: false,
                CanToggleLimit: false,
                LimitDisabledReasonKey: "TrayFlyoutDisabledSavedState",
                CanStartTopUp: false,
                StartTopUpDisabledReasonKey: "TrayFlyoutDisabledSavedState",
                CanStopTopUp: false,
                StopTopUpDisabledReasonKey: "TrayFlyoutDisabledSavedState",
                CanEditWidgets: true,
                EditWidgetsDisabledReasonKey: null,
                CanOpenApp: true,
                ShowBusyIndicator: false);
        }

        if (showTopUpStop)
        {
            // Stop top-up does not require the write gate; limit and start-top-up still do.
            return new TrayFlyoutStateModel(
                State: TrayFlyoutState.TopUpRunning,
                StatusKey: "TrayFlyoutStatusTopUpRunning",
                PrimaryAction: TrayFlyoutPrimaryAction.StopTopUp,
                PrimaryActionLabelKey: "FlyoutStopTopUp",
                ShowBatteryTile: true,
                ShowLimitTile: true,
                ShowTopUpTile: true,
                ShowHeatTile: showHeat,
                ShowHealthTile: showHealth,
                ShowTopUpButton: showTopUpStart,
                ShowStopTopUpButton: true,
                CanToggleLimit: gateAllowed,
                LimitDisabledReasonKey: gateAllowed ? null : "TrayFlyoutDisabledWriteGated",
                CanStartTopUp: showTopUpStart && gateAllowed,
                StartTopUpDisabledReasonKey: showTopUpStart && !gateAllowed ? "TrayFlyoutDisabledWriteGated" : null,
                CanStopTopUp: true,
                StopTopUpDisabledReasonKey: null,
                CanEditWidgets: true,
                EditWidgetsDisabledReasonKey: null,
                CanOpenApp: true,
                ShowBusyIndicator: false);
        }

        if (!gateAllowed)
        {
            return new TrayFlyoutStateModel(
                State: TrayFlyoutState.WriteGated,
                StatusKey: "TrayFlyoutStatusWriteGated",
                PrimaryAction: TrayFlyoutPrimaryAction.OpenApp,
                PrimaryActionLabelKey: "TrayOpenApp",
                ShowBatteryTile: true,
                ShowLimitTile: true,
                ShowTopUpTile: showTopUpTile,
                ShowHeatTile: showHeat,
                ShowHealthTile: showHealth,
                ShowTopUpButton: showTopUpStart,
                ShowStopTopUpButton: false,
                CanToggleLimit: false,
                LimitDisabledReasonKey: "TrayFlyoutDisabledWriteGated",
                CanStartTopUp: false,
                StartTopUpDisabledReasonKey: "TrayFlyoutDisabledWriteGated",
                CanStopTopUp: false,
                StopTopUpDisabledReasonKey: "TrayFlyoutDisabledWriteGated",
                CanEditWidgets: true,
                EditWidgetsDisabledReasonKey: null,
                CanOpenApp: true,
                ShowBusyIndicator: false);
        }

        if (currentLimit is null)
        {
            string cause = ChargeStatusSentence.ResourceKey(ChargeStatusKind.Unreadable);
            return new TrayFlyoutStateModel(
                State: TrayFlyoutState.LimitUnreadable,
                StatusKey: cause,
                PrimaryAction: TrayFlyoutPrimaryAction.ReadAgain,
                PrimaryActionLabelKey: "TrayReadAgain",
                ShowBatteryTile: true,
                ShowLimitTile: true,
                ShowTopUpTile: false,
                ShowHeatTile: showHeat,
                ShowHealthTile: showHealth,
                ShowTopUpButton: false,
                ShowStopTopUpButton: false,
                CanToggleLimit: false,
                LimitDisabledReasonKey: cause,
                CanStartTopUp: false,
                StartTopUpDisabledReasonKey: cause,
                CanStopTopUp: false,
                StopTopUpDisabledReasonKey: cause,
                CanEditWidgets: true,
                EditWidgetsDisabledReasonKey: null,
                CanOpenApp: true,
                ShowBusyIndicator: false);
        }

        bool limitOn = currentLimit < 100;
        return new TrayFlyoutStateModel(
            State: limitOn ? TrayFlyoutState.LimitOn : TrayFlyoutState.LimitOff,
            StatusKey: limitOn ? "TrayFlyoutStatusLimitOn" : "TrayFlyoutStatusLimitOff",
            PrimaryAction: TrayFlyoutPrimaryAction.ToggleLimit,
            PrimaryActionLabelKey: "FlyoutLimitTitle",
            ShowBatteryTile: true,
            ShowLimitTile: true,
            ShowTopUpTile: showTopUpTile,
            ShowHeatTile: showHeat,
            ShowHealthTile: showHealth,
            ShowTopUpButton: showTopUpStart,
            ShowStopTopUpButton: false,
            CanToggleLimit: true,
            LimitDisabledReasonKey: null,
            CanStartTopUp: showTopUpStart,
            StartTopUpDisabledReasonKey: null,
            CanStopTopUp: false,
            StopTopUpDisabledReasonKey: null,
            CanEditWidgets: true,
            EditWidgetsDisabledReasonKey: null,
            CanOpenApp: true,
            ShowBusyIndicator: false);
    }
}
