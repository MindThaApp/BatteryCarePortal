namespace Portal.Core.Battery;

/// <summary>Explicit prerequisite and readiness state for the Charging page.</summary>
public enum ChargingPageState
{
    Checking,
    NoBattery,
    MonitorMode,
    OneStepMissing,
    NotDetected,
    BetaOff,
    NotVerified,
    OtherOwner,
    OtherOwnerUnconfirmed,
    StateFileUnusable,
    Busy,
    Ready,
}

/// <summary>The single primary action offered when the Charging page is blocked by a prerequisite.</summary>
public enum ChargingPrimaryAction
{
    None,
    CheckAgain,
    OpenSettings,
    OpenPowerPlanManager,
    ResetAppState,
}

/// <summary>Plain inputs for <see cref="ChargingPageStateModel.Resolve"/> so every state can be unit-tested without UI or hardware.</summary>
public sealed record ChargingPageStateInput
{
    public bool SupportChecked { get; init; } = true;
    public DeviceSupportState Support { get; init; } = DeviceSupportState.Supported;
    public bool HasController { get; init; }
    public bool BetaOptIn { get; init; }
    public bool Busy { get; init; }
    public WriteRefusal Refusal { get; init; } = WriteRefusal.None;
    public IntentFileState IntentState { get; init; } = IntentFileState.Ok;
    public bool LimitIsOn { get; init; }
    public bool CanStartTopUp { get; init; }
    public bool CanStopTopUp { get; init; }
}

/// <summary>Resolved UI state for the Charging page: one honest status line, one primary fix action, and exact control availability.</summary>
public sealed record ChargingPageStateView
{
    public ChargingPageState State { get; init; }
    public string StatusKey { get; init; } = string.Empty;
    public ChargingPrimaryAction PrimaryAction { get; init; }
    public string? PrimaryActionLabelKey { get; init; }
    public string? PrimaryActionTooltipKey { get; init; }
    public bool ShowLimitCard { get; init; }
    public bool ShowTopUpCard { get; init; }
    public bool ShowRestoreCard { get; init; }
    public bool ShowResetPanel { get; init; }
    public bool CanToggleLimit { get; init; }
    public bool CanEditValue { get; init; }
    public bool CanApplyValue { get; init; }
    public bool CanRestore { get; init; }
    public bool CanStartTopUp { get; init; }
    public bool CanStopTopUp { get; init; }
    public bool CanResetState { get; init; }
    public bool CanNoticePrimary { get; init; }
    public bool CanNoticeSecondary { get; init; }
    public string? ControlsDisabledReasonKey { get; init; }
    public string? ApplyDisabledReasonKey { get; init; }
}

/// <summary>
/// Single source of truth for the Charging page's Controls-rule state machine.
/// Every state has a distinct status resource key, at most one primary action that resolves the prerequisite,
/// and hides or disables with a reason tooltip any control that cannot take effect right now.
/// </summary>
public static class ChargingPageStateModel
{
    public static ChargingPageStateView Resolve(ChargingPageStateInput input)
    {
        if (!input.SupportChecked)
        {
            return Blocked(ChargingPageState.Checking, "SupportCheckingNote", ChargingPrimaryAction.None);
        }

        switch (input.Support)
        {
            case DeviceSupportState.NoBattery:
                return Blocked(ChargingPageState.NoBattery, ChargeStatusSentence.ResourceKey(ChargeStatusKind.NoBattery), ChargingPrimaryAction.None);
            case DeviceSupportState.MonitorMode:
                return Blocked(ChargingPageState.MonitorMode, ChargeStatusSentence.ResourceKey(ChargeStatusKind.MonitorMode), ChargingPrimaryAction.None);
            case DeviceSupportState.OneStepMissing:
                return Blocked(ChargingPageState.OneStepMissing, ChargeStatusSentence.ResourceKey(ChargeStatusKind.OneStepMissing),
                    ChargingPrimaryAction.CheckAgain, "ChargeActionCheckAgain", "ChargeActionCheckAgainTip");
        }

        if (!input.HasController)
        {
            if (input.Support == DeviceSupportState.OnTestList)
            {
                return input.BetaOptIn
                    ? Blocked(ChargingPageState.NotVerified, ChargeStatusSentence.ResourceKey(ChargeStatusKind.NotVerified), ChargingPrimaryAction.None)
                    : Blocked(ChargingPageState.BetaOff, ChargeStatusSentence.ResourceKey(ChargeStatusKind.BetaOff),
                        ChargingPrimaryAction.OpenSettings, "ChargeActionOpenSettings", "ChargeActionOpenSettingsTip");
            }

            return Blocked(ChargingPageState.NotDetected, ChargeStatusSentence.ResourceKey(ChargeStatusKind.NotDetected),
                ChargingPrimaryAction.CheckAgain, "ChargeActionCheckAgain", "ChargeActionCheckAgainTip");
        }

        if (input.IntentState == IntentFileState.Unusable)
        {
            return Blocked(ChargingPageState.StateFileUnusable, ChargeStatusSentence.ResourceKey(ChargeStatusKind.StateFileUnusable),
                ChargingPrimaryAction.ResetAppState, "ChargeActionResetState", "ChargeActionResetStateTip") with
            {
                CanResetState = !input.Busy,
                ControlsDisabledReasonKey = input.Busy ? "ChargeDisabledBusy" : null,
            };
        }

        switch (input.Refusal)
        {
            case WriteRefusal.OtherOwner:
                return Blocked(ChargingPageState.OtherOwner, ChargeStatusSentence.ResourceKey(ChargeStatusKind.PpmOwns),
                    ChargingPrimaryAction.OpenPowerPlanManager, "ChargeActionOpenPpm", "ChargeActionOpenPpmTip");
            case WriteRefusal.OtherOwnerUnconfirmed:
                return Blocked(ChargingPageState.OtherOwnerUnconfirmed, ChargeStatusSentence.ResourceKey(ChargeStatusKind.PpmUnconfirmed),
                    ChargingPrimaryAction.OpenPowerPlanManager, "ChargeActionOpenPpm", "ChargeActionOpenPpmTip");
            case WriteRefusal.BetaOff:
                return Blocked(ChargingPageState.BetaOff, ChargeStatusSentence.ResourceKey(ChargeStatusKind.BetaOff),
                    ChargingPrimaryAction.OpenSettings, "ChargeActionOpenSettings", "ChargeActionOpenSettingsTip");
            case WriteRefusal.NoReadBack:
                return Blocked(ChargingPageState.NotVerified, ChargeStatusSentence.ResourceKey(ChargeStatusKind.NotVerified), ChargingPrimaryAction.None);
            case WriteRefusal.NotDetected:
                return Blocked(ChargingPageState.NotDetected, ChargeStatusSentence.ResourceKey(ChargeStatusKind.NotDetected),
                    ChargingPrimaryAction.CheckAgain, "ChargeActionCheckAgain", "ChargeActionCheckAgainTip");
        }

        bool showTopUp = input.CanStartTopUp || input.CanStopTopUp;
        if (input.Busy)
        {
            return new ChargingPageStateView
            {
                State = ChargingPageState.Busy,
                StatusKey = ChargeStatusSentence.ResourceKey(ChargeStatusKind.Writing),
                PrimaryAction = ChargingPrimaryAction.None,
                ShowLimitCard = true,
                ShowTopUpCard = showTopUp,
                ShowRestoreCard = true,
                ShowResetPanel = false,
                CanToggleLimit = false,
                CanEditValue = false,
                CanApplyValue = false,
                CanRestore = false,
                CanStartTopUp = false,
                CanStopTopUp = false,
                CanResetState = false,
                CanNoticePrimary = false,
                CanNoticeSecondary = false,
                ControlsDisabledReasonKey = "ChargeDisabledBusy",
                ApplyDisabledReasonKey = "ChargeDisabledBusy",
            };
        }

        return new ChargingPageStateView
        {
            State = ChargingPageState.Ready,
            StatusKey = ChargeStatusSentence.ResourceKey(input.LimitIsOn ? ChargeStatusKind.On : ChargeStatusKind.Off),
            PrimaryAction = ChargingPrimaryAction.None,
            ShowLimitCard = true,
            ShowTopUpCard = showTopUp,
            ShowRestoreCard = true,
            ShowResetPanel = false,
            CanToggleLimit = true,
            CanEditValue = true,
            CanApplyValue = input.LimitIsOn,
            CanRestore = true,
            CanStartTopUp = input.CanStartTopUp,
            CanStopTopUp = input.CanStopTopUp,
            CanResetState = true,
            CanNoticePrimary = true,
            CanNoticeSecondary = true,
            ControlsDisabledReasonKey = null,
            ApplyDisabledReasonKey = input.LimitIsOn ? null : "ChargeDisabledLimitOff",
        };
    }

    private static ChargingPageStateView Blocked(
        ChargingPageState state,
        string statusKey,
        ChargingPrimaryAction action,
        string? labelKey = null,
        string? tooltipKey = null) => new()
    {
        State = state,
        StatusKey = statusKey,
        PrimaryAction = action,
        PrimaryActionLabelKey = labelKey,
        PrimaryActionTooltipKey = tooltipKey,
        ShowLimitCard = false,
        ShowTopUpCard = false,
        ShowRestoreCard = false,
        ShowResetPanel = false,
        CanToggleLimit = false,
        CanEditValue = false,
        CanApplyValue = false,
        CanRestore = false,
        CanStartTopUp = false,
        CanStopTopUp = false,
        CanResetState = false,
        CanNoticePrimary = false,
        CanNoticeSecondary = false,
    };
}
