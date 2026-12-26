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
    /// <summary>The intent file is damaged or does not fit this laptop.</summary>
    StateFileUnusable,
    /// <summary>A saved state file cannot be read now (in use by another program, or access refused).</summary>
    StateFileLocked,
    /// <summary>A saved state file comes from a newer version of the app; this version never changes it.</summary>
    StateFileNewer,
    /// <summary>The saved original firmware values are damaged, or gone while the app's own limit is on.</summary>
    OriginalsUnusable,
    Busy,
    /// <summary>A write has held the laptop's write lock past the timeout: no "Changing" for ever, no result claimed, no write.</summary>
    NotAnswered,
    /// <summary>A device check has not answered (<see cref="DeviceCheckFlow.NotAnswered"/>): no other check can start until it ends.</summary>
    CheckNotAnswered,
    /// <summary>See <see cref="LimitChangeBlock.HelperOnly"/>.</summary>
    HelperOnly,
    /// <summary>See <see cref="LimitChangeBlock.NotReported"/>.</summary>
    NotReported,
    /// <summary>See <see cref="LimitChangeBlock.ReadRefused"/>.</summary>
    ReadRefused,
    /// <summary>See <see cref="LimitChangeBlock.TopUpUnfinished"/>.</summary>
    TopUpUnfinished,
    /// <summary>The laptop's limit could not be read just now: neither on nor off is known, and nothing is written then.</summary>
    LimitUnreadable,
    /// <summary>No way to change the limit was found, and the saved limit still has to be put back.</summary>
    LimitNotBack,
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
    /// <summary>Read the saved state files again (they were in use).</summary>
    ReadSavedStateAgain,
    /// <summary>Open the Store's updates page (a saved file is from a newer version).</summary>
    UpdateApp,
    /// <summary>Show how to set the limit in the laptop maker's own app. Opens nothing and writes nothing.</summary>
    ShowMakerSteps,
    /// <summary>Read the laptop's limit again. Never writes.</summary>
    ReadLimitAgain,
    /// <summary>Set the charge limit to 100 % on the user's click while the saved originals are lost (never automatic).</summary>
    TurnOffLimit,
}

/// <summary>Plain inputs for <see cref="ChargingPageStateModel.Resolve"/> so every state can be unit-tested without UI or hardware.</summary>
public sealed record ChargingPageStateInput
{
    public bool SupportChecked { get; init; } = true;
    public DeviceSupportState Support { get; init; } = DeviceSupportState.Supported;
    public bool HasController { get; init; }
    /// <summary>See <see cref="ChargeStatusInput.LimitNotBack"/>.</summary>
    public bool LimitNotBack { get; init; }
    /// <summary>See <see cref="DeviceSupport.DriverCause"/>.</summary>
    public OneStepCause DriverCause { get; init; }
    /// <summary>See <see cref="DeviceCheckFlow.NotAnswered"/>.</summary>
    public bool CheckNotAnswered { get; init; }
    public bool BetaOptIn { get; init; }
    public bool Busy { get; init; }
    /// <summary>A write has held the write lock past the timeout (see <see cref="ChargeChangeView.NotAnswered"/>).</summary>
    public bool NotAnswered { get; init; }
    public WriteRefusal Refusal { get; init; } = WriteRefusal.None;
    public IntentFileState IntentState { get; init; } = IntentFileState.Ok;
    /// <summary>How the saved original firmware values stand (see <c>ChargeLimitController.OriginalsState</c>).</summary>
    public IntentFileState OriginalsState { get; init; } = IntentFileState.Ok;
    /// <summary>The laptop's limit was read; false: the read failed or was refused.</summary>
    public bool LimitReadable { get; init; } = true;
    public bool LimitIsOn { get; init; }
    /// <summary>The laptop reports that no limit is set (exactly 100%). Unknown counts as not off.</summary>
    public bool LimitReportedOff { get; init; }
    public bool CanStartTopUp { get; init; }
    public bool CanStopTopUp { get; init; }
    /// <summary>See <see cref="LimitChangeBlocks.TopUpIsUnfinished"/>.</summary>
    public bool TopUpUnfinished { get; init; }
    /// <summary>The value the page shows is the limit the laptop reports now, so Apply would change nothing.</summary>
    public bool ValueIsActive { get; init; }
    /// <summary>The user never chose a limit in this app and the laptop reports none: the switch has no value to turn on at.</summary>
    public bool NeedsChoice { get; init; }
    /// <summary>The Apply button has a value to write; while the limit is not on, its label names it ("Turn on at 80%").</summary>
    public bool HasValueToApply { get; init; }
}

/// <summary>Resolved UI state for the Charging page: one honest status line, one primary fix action, and exact control availability.</summary>
public sealed record ChargingPageStateView
{
    public ChargingPageState State { get; init; }
    public string StatusKey { get; init; } = string.Empty;
    public ChargingPrimaryAction PrimaryAction { get; init; }
    public string? PrimaryActionLabelKey { get; init; }
    public string? PrimaryActionTooltipKey { get; init; }
    /// <summary>The primary action works right now; when false, <see cref="PrimaryActionDisabledReasonKey"/> says why.</summary>
    public bool CanPrimaryAction { get; init; } = true;
    public string? PrimaryActionDisabledReasonKey { get; init; }
    /// <summary>A second way out next to the primary action: only "Check again" where the driver refused, a device check that never writes.</summary>
    public ChargingPrimaryAction SecondaryAction { get; init; }
    public string? SecondaryActionLabelKey { get; init; }
    public string? SecondaryActionTooltipKey { get; init; }
    public bool CanSecondaryAction { get; init; }
    public string? SecondaryActionDisabledReasonKey { get; init; }
    /// <summary>
    /// A saved state file (intent or originals) is locked, damaged, newer or lost: no charge change works, and an unapplied
    /// limit choice is dropped, never kept for later.
    /// </summary>
    public bool SavedStateBlocked { get; init; }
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
    /// <summary>Why only the switch is off (the other controls work).</summary>
    public string? ToggleDisabledReasonKey { get; init; }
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
        ChargingPageStateView view = ResolveCause(input);
        // A write that has not answered overrides every state that has a controller, also the saved-state guards and a
        // refused gate: its own line, every write off with that reason, and one action that only reads the laptop again.
        // What the state shows (cards, saved-state block) stays, so an unapplied choice is still dropped in a guard.
        if (input.NotAnswered && HasControllerState(input)) return NotAnsweredOver(view);
        // A check that hangs overrides the rest: "Check again" would do nothing, and a change would wait for the same laptop.
        // The maker's steps need neither.
        return input.CheckNotAnswered
            ? Blocked(ChargingPageState.CheckNotAnswered, "ChargeStatusCheckNotAnswered",
                ChargingPrimaryAction.ShowMakerSteps, LimitChangeBlocks.ActionLabelKey, LimitChangeBlocks.ActionTooltipKey) with { SavedStateBlocked = view.SavedStateBlocked }
            : view;
    }

    private static bool HasControllerState(ChargingPageStateInput input) =>
        input.SupportChecked && input.HasController
        && input.Support is not (DeviceSupportState.NoBattery or DeviceSupportState.MonitorMode or DeviceSupportState.OneStepMissing
            or DeviceSupportState.HelperOnly or DeviceSupportState.NotReported);

    private static ChargingPageStateView NotAnsweredOver(ChargingPageStateView view) => view with
    {
        State = ChargingPageState.NotAnswered,
        StatusKey = "ChargeStatusNotAnswered",
        PrimaryAction = ChargingPrimaryAction.CheckAgain,
        PrimaryActionLabelKey = "ChargeActionCheckAgain",
        PrimaryActionTooltipKey = "ChargeActionReadAgainTip",
        CanPrimaryAction = true,
        PrimaryActionDisabledReasonKey = null,
        SecondaryAction = ChargingPrimaryAction.None,
        CanSecondaryAction = false,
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
        ControlsDisabledReasonKey = "ChargeDisabledNotAnswered",
        ApplyDisabledReasonKey = "ChargeDisabledNotAnswered",
    };

    private static ChargingPageStateView ResolveCause(ChargingPageStateInput input)
    {
        // A write that has not answered holds every write like a running one (see Resolve for its own line).
        bool hold = input.Busy || input.NotAnswered;
        if (!input.SupportChecked)
        {
            return Blocked(ChargingPageState.Checking, "SupportCheckingNote", ChargingPrimaryAction.None);
        }

        if (!input.HasController && ChargeStatusSentence.NotBack(input.Support, input.BetaOptIn, input.LimitNotBack, input.IntentState) is { } waiting)
        {
            // The reset needs a controller, so for a damaged file a new check comes first; the update needs none.
            string key = ChargeStatusSentence.ResourceKey(waiting);
            if (waiting == ChargeStatusKind.StateFileNewer)
                return Blocked(ChargingPageState.StateFileNewer, key, ChargingPrimaryAction.UpdateApp, "ChargeActionUpdateApp", "ChargeActionUpdateAppTip");
            return Blocked(waiting switch
                {
                    ChargeStatusKind.LimitNotBack => ChargingPageState.LimitNotBack,
                    ChargeStatusKind.SavedChoiceUnusable => ChargingPageState.StateFileUnusable,
                    _ => ChargingPageState.StateFileLocked,
                }, key, ChargingPrimaryAction.CheckAgain, "ChargeActionCheckAgain", "ChargeActionCheckAgainTip");
        }

        switch (input.Support)
        {
            case DeviceSupportState.NoBattery:
                return Blocked(ChargingPageState.NoBattery, ChargeStatusSentence.ResourceKey(ChargeStatusKind.NoBattery), ChargingPrimaryAction.None);
            case DeviceSupportState.MonitorMode:
                return Blocked(ChargingPageState.MonitorMode, ChargeStatusSentence.ResourceKey(ChargeStatusKind.MonitorMode), ChargingPrimaryAction.None);
            case DeviceSupportState.OneStepMissing:
                return Blocked(ChargingPageState.OneStepMissing,
                    ChargeStatusSentence.ResourceKey(ChargeStatusSentence.OneStep(input.DriverCause, input.LimitNotBack, input.IntentState)),
                    ChargingPrimaryAction.CheckAgain, "ChargeActionCheckAgain", "ChargeActionCheckAgainTip");
            case DeviceSupportState.HelperOnly:
            case DeviceSupportState.NotReported:
                return CannotChange(LimitChangeBlocks.Of(input.Support), hasController: false, hold);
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

        // The saved-state guards come before every other state: no write gate answer and no pending choice gets past them.
        // Same order as ChargeStatusSentence.Resolve: a newer or locked file also stops the reset, so those come first.
        if (input.IntentState == IntentFileState.Newer || input.OriginalsState == IntentFileState.Newer)
        {
            ChargingPageStateView newer = Blocked(ChargingPageState.StateFileNewer, ChargeStatusSentence.ResourceKey(ChargeStatusKind.StateFileNewer),
                ChargingPrimaryAction.UpdateApp, "ChargeActionUpdateApp", "ChargeActionUpdateAppTip") with { SavedStateBlocked = true };
            // The controller restores the originals when only the intent file is newer (it leaves that file as it is), so
            // Restore stays while the originals are good and the write gate allows it. Update app is not a write.
            bool restoreWorks = input.IntentState == IntentFileState.Newer && input.OriginalsState == IntentFileState.Ok
                && input.Refusal == WriteRefusal.None;
            return restoreWorks
                ? newer with
                {
                    StatusKey = newer.StatusKey + "Restore",
                    ShowRestoreCard = true,
                    CanRestore = !hold,
                    ControlsDisabledReasonKey = hold ? "ChargeDisabledBusy" : null,
                }
                : newer;
        }

        if (input.IntentState == IntentFileState.Locked || input.OriginalsState == IntentFileState.Locked)
        {
            return Blocked(ChargingPageState.StateFileLocked, ChargeStatusSentence.ResourceKey(ChargeStatusKind.StateFileLocked),
                ChargingPrimaryAction.ReadSavedStateAgain, "ChargeActionCheckSavedState", "ChargeActionCheckSavedStateTip") with { SavedStateBlocked = true };
        }

        if (input.OriginalsState == IntentFileState.Unusable)
        {
            // The reset sets damaged originals aside only while the laptop reports no limit: a limit that is still on may
            // be the app's own, and the next capture would save it as the original. Until then the one action is the
            // user's own Turn off (limit 100 %); it is never done automatically. Limit setting and top-up stay hidden.
            // A limit the laptop does not report is neither: the one action is to read it again.
            // Turn off goes through the write gate; when the gate refuses it, the page offers that cause's own action
            // (Open Power Plan Manager, Open Settings, Check again) and never a Turn off that is certain to be refused.
            // A change the laptop did not confirm has no action of its own; here the user can still read the laptop again.
            if (input.LimitIsOn && !input.LimitReportedOff && RefusalView(input, hold) is { } refused)
                return (refused.PrimaryAction == ChargingPrimaryAction.None
                    ? refused with
                    {
                        PrimaryAction = ChargingPrimaryAction.CheckAgain,
                        PrimaryActionLabelKey = "ChargeActionCheckAgain",
                        PrimaryActionTooltipKey = "ChargeActionCheckAgainTip",
                    }
                    : refused) with { State = ChargingPageState.OriginalsUnusable, SavedStateBlocked = true };

            string? busyReason = hold ? "ChargeDisabledBusy" : null;
            string sentenceKey = ChargeStatusSentence.ResourceKey(ChargeStatusKind.OriginalsUnusable);
            ChargingPageStateView view = input.LimitReportedOff
                ? Blocked(ChargingPageState.OriginalsUnusable, sentenceKey + "LimitOff",
                    ChargingPrimaryAction.ResetAppState, "ChargeActionResetState", "ChargeActionResetOriginalsTip") with { CanResetState = !hold }
                : input.LimitIsOn
                    ? Blocked(ChargingPageState.OriginalsUnusable, sentenceKey + "LimitOn",
                        ChargingPrimaryAction.TurnOffLimit, "ChargeActionTurnOff", "ChargeActionTurnOffTip")
                    : Blocked(ChargingPageState.OriginalsUnusable, sentenceKey + "LimitUnknown",
                        ChargingPrimaryAction.CheckAgain, "ChargeActionCheckAgain", "ChargeActionCheckAgainTip");
            return view with
            {
                SavedStateBlocked = true,
                CanPrimaryAction = !hold,
                PrimaryActionDisabledReasonKey = busyReason,
                ControlsDisabledReasonKey = busyReason,
            };
        }

        if (input.IntentState == IntentFileState.Unusable)
        {
            return Blocked(ChargingPageState.StateFileUnusable, ChargeStatusSentence.ResourceKey(ChargeStatusKind.StateFileUnusable),
                ChargingPrimaryAction.ResetAppState, "ChargeActionResetState", "ChargeActionResetStateTip") with
            {
                SavedStateBlocked = true,
                CanResetState = !hold,
                CanPrimaryAction = !hold,
                PrimaryActionDisabledReasonKey = hold ? "ChargeDisabledBusy" : null,
                ControlsDisabledReasonKey = hold ? "ChargeDisabledBusy" : null,
            };
        }

        if (RefusalView(input, hold) is { } refusal) return refusal;

        bool showTopUp = input.CanStartTopUp || input.CanStopTopUp;
        if (input.NotAnswered)
        {
            // The way out of a write that hangs: the line says the laptop has not answered and shows the last reading as
            // such; every write stays off with that reason; the one action reads the laptop again and never writes.
            return new ChargingPageStateView
            {
                State = ChargingPageState.NotAnswered,
                StatusKey = "ChargeStatusNotAnswered",
                PrimaryAction = ChargingPrimaryAction.CheckAgain,
                PrimaryActionLabelKey = "ChargeActionCheckAgain",
                PrimaryActionTooltipKey = "ChargeActionReadAgainTip",
                ShowLimitCard = true,
                ShowTopUpCard = showTopUp,
                ShowRestoreCard = true,
                ControlsDisabledReasonKey = "ChargeDisabledNotAnswered",
                ApplyDisabledReasonKey = "ChargeDisabledNotAnswered",
            };
        }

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

        if (!input.LimitReadable)
        {
            // A switch or a value would aim at a state nobody knows, and the write would be refused. Reading again is the way out.
            return Blocked(ChargingPageState.LimitUnreadable, ChargeStatusSentence.ResourceKey(ChargeStatusKind.Unreadable),
                ChargingPrimaryAction.ReadLimitAgain, "TrayReadAgain", "ChargeActionReadAgainTip");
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
            CanToggleLimit = input.LimitIsOn || !input.NeedsChoice,
            ToggleDisabledReasonKey = !input.LimitIsOn && input.NeedsChoice ? "ChargeDisabledChooseFirst" : null,
            CanEditValue = true,
            // While the limit is on, Apply changes something only for another value than the one the laptop reports now;
            // otherwise it turns the limit on at the value its label names.
            CanApplyValue = input.LimitIsOn ? !input.ValueIsActive : input.HasValueToApply,
            CanRestore = true,
            CanStartTopUp = input.CanStartTopUp,
            CanStopTopUp = input.CanStopTopUp,
            // Usable files: the controller's reset would only answer "nothing to do", so it is not offered.
            CanResetState = false,
            CanNoticePrimary = true,
            CanNoticeSecondary = true,
            ControlsDisabledReasonKey = null,
            ApplyDisabledReasonKey = input.LimitIsOn ? (input.ValueIsActive ? "ChargeDisabledValueActive" : null)
                : input.HasValueToApply ? null : "ChargeDisabledChooseFirst",
        };
    }

    /// <summary>
    /// Whether the page shows the model's own line (<see cref="ChargingPageStateView.StatusKey"/>) instead of the sentence
    /// it was given ("Changing" while busy, otherwise the read-back sentence). Not answered always shows its own line; a
    /// saved-state guard shows its cause, except while a write runs: then "Changing".
    /// </summary>
    public static bool ShowsStatusKey(ChargingPageStateView view, bool busy, bool hasSentence) =>
        view.State is ChargingPageState.NotAnswered or ChargingPageState.CheckNotAnswered or ChargingPageState.LimitUnreadable || !hasSentence || (view.SavedStateBlocked && !busy);

    /// <summary>The blocked view for a write-gate refusal: its own status line and the one action that resolves it, or null.</summary>
    private static ChargingPageStateView? RefusalView(ChargingPageStateInput input, bool hold) => input.Refusal switch
    {
        WriteRefusal.OtherOwner => Blocked(ChargingPageState.OtherOwner, ChargeStatusSentence.ResourceKey(ChargeStatusKind.PpmOwns),
            ChargingPrimaryAction.OpenPowerPlanManager, "ChargeActionOpenPpm", "ChargeActionOpenPpmTip"),
        WriteRefusal.OtherOwnerUnconfirmed => Blocked(ChargingPageState.OtherOwnerUnconfirmed, ChargeStatusSentence.ResourceKey(ChargeStatusKind.PpmUnconfirmed),
            ChargingPrimaryAction.OpenPowerPlanManager, "ChargeActionOpenPpm", "ChargeActionOpenPpmTip"),
        WriteRefusal.BetaOff => Blocked(ChargingPageState.BetaOff, ChargeStatusSentence.ResourceKey(ChargeStatusKind.BetaOff),
            ChargingPrimaryAction.OpenSettings, "ChargeActionOpenSettings", "ChargeActionOpenSettingsTip"),
        WriteRefusal.HelperOnly or WriteRefusal.NoReadBack or WriteRefusal.ReadRefused =>
            CannotChange(LimitChangeBlocks.Of(null, input.Refusal, input.TopUpUnfinished), input.HasController, hold),
        WriteRefusal.NotDetected => Blocked(ChargingPageState.NotDetected, ChargeStatusSentence.ResourceKey(ChargeStatusKind.NotDetected),
            ChargingPrimaryAction.CheckAgain, "ChargeActionCheckAgain", "ChargeActionCheckAgainTip"),
        _ => null,
    };

    /// <summary>This version cannot change this laptop's limit: the cause, and the steps for the maker's own app.</summary>
    private static ChargingPageStateView CannotChange(LimitChangeBlock block, bool hasController, bool hold)
    {
        ChargingPageStateView view = Blocked(block switch
            {
                LimitChangeBlock.HelperOnly => ChargingPageState.HelperOnly,
                LimitChangeBlock.ReadRefused => ChargingPageState.ReadRefused,
                LimitChangeBlock.TopUpUnfinished => ChargingPageState.TopUpUnfinished,
                _ => ChargingPageState.NotReported,
            }, LimitChangeBlocks.StatusKey(block),
            ChargingPrimaryAction.ShowMakerSteps, LimitChangeBlocks.ActionLabelKey, LimitChangeBlocks.ActionTooltipKey);
        return !LimitChangeBlocks.CanCheckAgain(block, hasController) ? view : view with
        {
            SecondaryAction = ChargingPrimaryAction.CheckAgain,
            SecondaryActionLabelKey = "ChargeActionCheckAgain",
            SecondaryActionTooltipKey = "ChargeActionCheckAgainTip",
            CanSecondaryAction = !hold,
            SecondaryActionDisabledReasonKey = hold ? "ChargeDisabledBusy" : null,
        };
    }

    /// <summary>The page shows one sentence and what helps, and no card: this version cannot change the limit, or cannot read it now.</summary>
    public static bool IsOneSentence(ChargingPageStateView view) => view.State is ChargingPageState.HelperOnly or ChargingPageState.NotReported
        or ChargingPageState.ReadRefused or ChargingPageState.TopUpUnfinished or ChargingPageState.LimitUnreadable or ChargingPageState.CheckNotAnswered;

    /// <summary>The notice bar may show: its buttons change the limit, so not in a state where no change can work.</summary>
    public static bool ShowsNotice(ChargingPageStateView view) =>
        !view.SavedStateBlocked && !IsOneSentence(view);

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

/// <summary>The cause behind the Charging page's notice bar.</summary>
public enum ChargingNoticeKind
{
    None,
    NeedsReapply,
    ReapplyFailed,
    ChangedElsewhere,
    /// <summary>The saved limit was asked for, nothing proves that it was ever set, and the laptop does not report it.</summary>
    WrittenNotKnown,
    /// <summary>The limit was turned off in this app, nothing shows that the laptop took it, and it still reports a limit.</summary>
    OffNotConfirmed,
}

/// <summary>What the main button of the notice does with the laptop's limit.</summary>
public enum ChargingNoticeClick
{
    /// <summary>No notice: a click that still arrives does nothing.</summary>
    Nothing,
    TurnOn,
    TurnOff,
}

/// <summary>Whether the notice bar is open, and whether this is the first time its cause is shown.</summary>
public readonly record struct ChargingNoticeView(ChargingNoticeKind Kind, bool IsOpen, bool IsNew);

/// <summary>Shows a notice once per cause: it stays closed after the user closes it until the cause changes.</summary>
public sealed class ChargingNoticeModel
{
    /// <summary>The cause for what is saved, what the laptop reports (null: not read) and the last unattended result.</summary>
    public static ChargingNoticeKind KindOf(ChargeIntent? intent, int? limit, ChargeActionStatus? lastReapply)
    {
        if (intent is not { Managed: true }) return ChargingNoticeKind.None;
        if (intent.LimitOn)
        {
            if (intent.ReapplyFailed) return ChargingNoticeKind.ReapplyFailed;
            if (!intent.IsProven) return limit == intent.Limit ? ChargingNoticeKind.None : ChargingNoticeKind.WrittenNotKnown;
            if (intent.NeedsReapply) return ChargingNoticeKind.NeedsReapply;
        }
        if (intent.OffNotConfirmed && limit is < 100) return ChargingNoticeKind.OffNotConfirmed;
        return lastReapply == ChargeActionStatus.ChangedElsewhere ? ChargingNoticeKind.ChangedElsewhere : ChargingNoticeKind.None;
    }

    public static ChargingNoticeClick ClickFor(ChargingNoticeKind shown) => shown switch
    {
        ChargingNoticeKind.NeedsReapply or ChargingNoticeKind.ReapplyFailed or ChargingNoticeKind.ChangedElsewhere or ChargingNoticeKind.WrittenNotKnown => ChargingNoticeClick.TurnOn,
        ChargingNoticeKind.OffNotConfirmed => ChargingNoticeClick.TurnOff,
        _ => ChargingNoticeClick.Nothing,
    };

    private ChargingNoticeKind _kind;
    private string? _cause;
    private bool _dismissed;

    /// <param name="cause">What identifies this occurrence (for example the time of the failed re-apply or the message): the same cause is shown once.</param>
    /// <param name="changing">A change runs: what it asked for is saved already and can't be confirmed yet, which is no news.</param>
    public ChargingNoticeView Update(ChargingNoticeKind kind, string? cause = null, bool changing = false)
    {
        if (changing && kind is ChargingNoticeKind.WrittenNotKnown or ChargingNoticeKind.OffNotConfirmed)
            return new ChargingNoticeView(ChargingNoticeKind.None, false, false);
        bool isNew = kind != _kind || !string.Equals(cause, _cause, StringComparison.Ordinal);
        if (isNew)
        {
            _kind = kind;
            _cause = cause;
            _dismissed = false;
        }

        bool open = kind != ChargingNoticeKind.None && !_dismissed;
        return new ChargingNoticeView(kind, open, open && isNew);
    }

    /// <summary>The user closed the notice: it stays closed until the cause changes.</summary>
    public void Dismissed()
    {
        if (_kind != ChargingNoticeKind.None) _dismissed = true;
    }
}

/// <summary>Why an unapplied value choice was dropped.</summary>
public enum ChargeValueDiscardReason
{
    None,
    CapabilitiesChanged,
    ControllerLost,
    /// <summary>A saved state file became locked, damaged or newer, or lost its originals: the choice can never be applied to it.</summary>
    SavedStateBlocked,
}

/// <summary>What the Charging page's value control and its "not applied" line should show after a refresh or an edit.</summary>
public sealed record ChargeValueEditView
{
    /// <summary>Value the slider or list shows: the user's unapplied choice if any, otherwise the saved or hardware value.</summary>
    public int? DisplayValue { get; init; }
    /// <summary>
    /// The capabilities or controller changed: rebuild the slider range or the list of values, then call
    /// <see cref="ChargeValueEditModel.ChoicesBuilt"/>. Asked for again at every refresh until that call.
    /// </summary>
    public bool RebuildChoices { get; init; }
    /// <summary>Set the control to <see cref="DisplayValue"/>. False while the user has an unapplied choice, so it never snaps back.</summary>
    public bool PushDisplayValue { get; init; }
    public bool IsPending { get; init; }
    public string? PendingKey { get; init; }
    /// <summary>The limit the hardware reports. The "currently active" line uses only this, never the pending choice.</summary>
    public int? ActiveLimit { get; init; }
    public ChargeValueDiscardReason Discarded { get; init; }
    public string? DiscardedKey { get; init; }
}

/// <summary>
/// Keeps the user's unapplied charge-limit choice across page refreshes and charge events.
/// The choice is cleared only by a successful apply, or discarded (with a reason) when the controller or its capabilities change.
/// </summary>
public sealed class ChargeValueEditModel
{
    private object? _controller;
    private ChargeLimitCapabilities? _caps;
    private int? _hardware;
    private int? _saved;
    private bool _applyFailed;
    private bool _choicesBuilt;

    /// <summary>The user's unapplied choice, or null when the control follows the saved or hardware value.</summary>
    public int? Choice { get; private set; }

    /// <param name="savedStateUsable">False while the Charging page is in one of the saved-state guard states: the choice is dropped.</param>
    public ChargeValueEditView Refresh(object? controller, ChargeLimitCapabilities? caps, int? hardwareLimit, int? savedLimit, bool savedStateUsable = true)
    {
        bool changed = !ReferenceEquals(controller, _controller) || !SameCapabilities(caps, _caps);
        // Until the page says the control was rebuilt it still shows the old choices (or none), however often it failed.
        if (changed) _choicesBuilt = false;
        var discarded = ChargeValueDiscardReason.None;
        if ((changed || !savedStateUsable) && Choice is not null)
        {
            discarded = controller is null || caps is null ? ChargeValueDiscardReason.ControllerLost
                : changed ? ChargeValueDiscardReason.CapabilitiesChanged
                : ChargeValueDiscardReason.SavedStateBlocked;
            Choice = null;
            _applyFailed = false;
        }

        _controller = controller;
        _caps = caps;
        _hardware = hardwareLimit;
        _saved = savedLimit;
        return Build(rebuild: !_choicesBuilt && controller is not null && caps is not null, discarded);
    }

    /// <summary>The page rebuilt the slider range or the list completely, without an error.</summary>
    public void ChoicesBuilt() => _choicesBuilt = true;

    /// <summary>
    /// The value a click writes: the user's choice, else the saved limit, else the limit the laptop reports. Never read from
    /// the control, which may be empty or hold an old range, and null when none of them is known (<see cref="ChargeValueEditView.DisplayValue"/>
    /// is only a suggestion then): the app writes no value of its own.
    /// </summary>
    public int? ValueToWrite => _caps is not null && KnownValue is int value ? ChargeLimitChoice.Nearest(_caps, value) : null;

    /// <summary>
    /// The laptop takes a value, but the user chose none and none is saved or reported: turning on needs a choice first.
    /// </summary>
    public bool NeedsChoice => _caps is not null && ChargeLimitChoice.Suggestion(_caps) is not null && KnownValue is null;

    /// <summary>
    /// The value the page's own button writes. While the laptop reports that the limit is off, the button names it ("Turn on
    /// at 80%"), so the suggestion the control shows can be chosen with it; only once the control really shows it.
    /// </summary>
    public int? ValueToApply => ValueToWrite
        ?? (_hardware >= 100 && _choicesBuilt && _caps is not null ? ChargeLimitChoice.Suggestion(_caps) : null);

    private int? _buttonNames;
    private int? _switchNames;
    private bool _switchNamesOwnChoice;
    private bool _buttonNamesOwnChoice;

    /// <summary>The page's button now names (or, while the limit is on, stands next to) <see cref="ValueToApply"/>.</summary>
    public void ShownOnButton()
    {
        _buttonNames = ValueToApply;
        // Without any known value the button names the app's suggestion: pressing it is choosing that one.
        _buttonNamesOwnChoice = ValueToWrite is null || (Choice is int chosen && chosen == _buttonNames);
    }

    /// <summary>The page's switch now names <see cref="ValueToWrite"/>.</summary>
    public void ShownOnSwitch()
    {
        _switchNames = ValueToWrite;
        _switchNamesOwnChoice = Choice is int chosen && chosen == _switchNames;
    }

    /// <summary>
    /// The switch named a value the user set here and has not applied yet. Any other one is the saved limit, the nearest
    /// this laptop offers or one the laptop reports: using it never replaces the user's own limit.
    /// </summary>
    public bool SwitchValueIsOwnChoice => _switchNamesOwnChoice && SwitchValue is not null;

    /// <summary>As <see cref="SwitchValueIsOwnChoice"/>, for the button; also true for the suggestion while no value is known at all.</summary>
    public bool ButtonValueIsOwnChoice => _buttonNamesOwnChoice && ButtonValue is not null;

    /// <summary>
    /// What a click on the button writes: exactly the value it showed. A refresh that failed before the text changed leaves
    /// the old text, so it also leaves this value. Null (nothing is written) when the laptop does not offer it any more.
    /// </summary>
    public int? ButtonValue => Offered(_buttonNames);

    /// <summary>What turning the switch on writes: exactly the value it named, as <see cref="ButtonValue"/>.</summary>
    public int? SwitchValue => Offered(_switchNames);

    private int? Offered(int? shown) => shown is int value && _caps is not null && ChargeLimitChoice.Nearest(_caps, value) == value ? value : null;

    private int? KnownValue => Choice ?? _saved ?? (_hardware is int h && h < 100 ? h : null);

    public ChargeValueEditView UserChose(int value)
    {
        Choice = value;
        _applyFailed = false;
        return Build(rebuild: false, ChargeValueDiscardReason.None);
    }

    /// <summary>The value was written and confirmed: the next refresh follows the saved value again.</summary>
    public void ApplySucceeded()
    {
        Choice = null;
        _applyFailed = false;
    }

    /// <summary>The apply failed, was refused or was cancelled: the choice stays and is reported as not applied.</summary>
    public void ApplyFailed()
    {
        if (Choice is not null) _applyFailed = true;
    }

    private ChargeValueEditView Build(bool rebuild, ChargeValueDiscardReason discarded)
    {
        int? display = _caps is null ? null : ChargeLimitChoice.Nearest(_caps, KnownValue ?? ChargeLimitChoice.SuggestedPercent);
        bool hardwareOn = _hardware is int hw && hw < 100;
        bool pending = Choice is int c && _hardware != c && (hardwareOn || _applyFailed);
        return new ChargeValueEditView
        {
            DisplayValue = display,
            RebuildChoices = rebuild,
            PushDisplayValue = rebuild || Choice is null,
            IsPending = pending,
            PendingKey = !pending ? null : _applyFailed ? "ChargeValueNotAppliedFailed" : "ChargeValueNotApplied",
            ActiveLimit = _hardware,
            Discarded = discarded,
            DiscardedKey = discarded switch
            {
                ChargeValueDiscardReason.CapabilitiesChanged => "ChargeValueDiscardedChanged",
                ChargeValueDiscardReason.ControllerLost => "ChargeValueDiscardedLost",
                ChargeValueDiscardReason.SavedStateBlocked => "ChargeValueDiscardedSavedState",
                _ => null,
            },
        };
    }

    private static bool SameCapabilities(ChargeLimitCapabilities? a, ChargeLimitCapabilities? b)
    {
        if (a is null || b is null) return a is null && b is null;
        return a.Kind == b.Kind && a.MinLimit == b.MinLimit && a.MaxLimit == b.MaxLimit
            && a.ConservationPercent == b.ConservationPercent && a.DiscreteValues.SequenceEqual(b.DiscreteValues);
    }
}
