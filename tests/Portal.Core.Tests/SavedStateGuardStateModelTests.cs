using Portal.Core.Battery;
using Portal.Core.Tray;
using Xunit;

namespace Portal.Core.Tests;

/// <summary>
/// The saved-state guards (a locked, damaged or newer state file, or lost originals) in the one Charging page state model,
/// the unapplied-choice model, the shared status view, the tray flyout and the welcome panel.
/// </summary>
public sealed class SavedStateGuardStateModelTests
{
    private static readonly ChargeLimitCapabilities Range = new() { Kind = ChargeLimitKind.ContinuousRange, MinLimit = 50, MaxLimit = 100 };
    private readonly object _controller = new();

    public enum Guard { Locked, Damaged, Newer, LostOriginals }

    public static TheoryData<Guard, bool> EveryGuardWithAndWithoutPendingChoice()
    {
        var data = new TheoryData<Guard, bool>();
        foreach (Guard g in Enum.GetValues<Guard>())
        {
            data.Add(g, true);
            data.Add(g, false);
        }
        return data;
    }

    private static (IntentFileState Intent, IntentFileState Originals) FilesFor(Guard guard) => guard switch
    {
        Guard.Locked => (IntentFileState.Locked, IntentFileState.Ok),
        Guard.Damaged => (IntentFileState.Unusable, IntentFileState.Ok),
        Guard.Newer => (IntentFileState.Newer, IntentFileState.Ok),
        Guard.LostOriginals => (IntentFileState.Ok, IntentFileState.Unusable),
        _ => throw new ArgumentOutOfRangeException(nameof(guard)),
    };

    private static ChargingPageStateInput ReadyInput(Guard guard, bool limitOn = true)
    {
        (IntentFileState intent, IntentFileState originals) = FilesFor(guard);
        return new ChargingPageStateInput
        {
            SupportChecked = true,
            Support = DeviceSupportState.Supported,
            HasController = true,
            IntentState = intent,
            OriginalsState = originals,
            LimitIsOn = limitOn,
            LimitReportedOff = !limitOn,
            CanStartTopUp = true,
            CanStopTopUp = true,
        };
    }

    private static (ChargingPageState State, string Key, ChargingPrimaryAction Action) Expected(Guard guard) => guard switch
    {
        Guard.Locked => (ChargingPageState.StateFileLocked, "ChargeStatusStateFileLocked", ChargingPrimaryAction.ReadSavedStateAgain),
        Guard.Damaged => (ChargingPageState.StateFileUnusable, "ChargeStatusStateFileUnusable", ChargingPrimaryAction.ResetAppState),
        // Only the intent is newer and the originals are good: Restore still works, and the status line says so.
        Guard.Newer => (ChargingPageState.StateFileNewer, "ChargeStatusStateFileNewerRestore", ChargingPrimaryAction.UpdateApp),
        Guard.LostOriginals => (ChargingPageState.OriginalsUnusable, "ChargeStatusOriginalsUnusableLimitOn", ChargingPrimaryAction.TurnOffLimit),
        _ => throw new ArgumentOutOfRangeException(nameof(guard)),
    };

    [Theory]
    [MemberData(nameof(EveryGuardWithAndWithoutPendingChoice))]
    public void Guard_state_hides_limit_controls_names_the_cause_and_drops_a_pending_choice(Guard guard, bool pendingChoice)
    {
        ChargingPageStateView page = ChargingPageStateModel.Resolve(ReadyInput(guard));
        (ChargingPageState state, string key, ChargingPrimaryAction action) = Expected(guard);

        Assert.Equal(state, page.State);
        Assert.Equal(key, page.StatusKey);
        Assert.Equal(action, page.PrimaryAction);
        Assert.NotNull(page.PrimaryActionLabelKey);
        Assert.NotNull(page.PrimaryActionTooltipKey);
        Assert.True(page.SavedStateBlocked);
        Assert.False(page.ShowLimitCard);
        Assert.False(page.ShowTopUpCard);
        // The controller restores with a newer intent file and good originals, so only that guard keeps Restore.
        Assert.Equal(guard == Guard.Newer, page.ShowRestoreCard);
        Assert.False(page.CanToggleLimit);
        Assert.False(page.CanEditValue);
        Assert.False(page.CanApplyValue);
        Assert.Equal(guard == Guard.Newer, page.CanRestore);
        Assert.False(page.CanStartTopUp);
        Assert.False(page.CanStopTopUp);
        Assert.False(page.CanNoticePrimary);

        var edit = new ChargeValueEditModel();
        edit.Refresh(_controller, Range, hardwareLimit: 80, savedLimit: 80);
        if (pendingChoice) Assert.True(edit.UserChose(65).IsPending);

        ChargeValueEditView v = edit.Refresh(_controller, Range, hardwareLimit: 80, savedLimit: 80, savedStateUsable: !page.SavedStateBlocked);

        Assert.Null(edit.Choice);
        Assert.False(v.IsPending);
        Assert.Null(v.PendingKey);
        Assert.True(v.PushDisplayValue);
        Assert.Equal(80, v.DisplayValue);
        // The active line follows the hardware only, never the dropped choice.
        Assert.Equal(80, v.ActiveLimit);
        if (pendingChoice)
        {
            Assert.Equal(ChargeValueDiscardReason.SavedStateBlocked, v.Discarded);
            Assert.Equal("ChargeValueDiscardedSavedState", v.DiscardedKey);
        }
        else
        {
            Assert.Equal(ChargeValueDiscardReason.None, v.Discarded);
            Assert.Null(v.DiscardedKey);
        }
    }

    [Theory]
    [MemberData(nameof(EveryGuardWithAndWithoutPendingChoice))]
    public void A_dropped_choice_does_not_come_back_when_the_files_are_usable_again(Guard guard, bool pendingChoice)
    {
        ChargingPageStateView blocked = ChargingPageStateModel.Resolve(ReadyInput(guard));
        var edit = new ChargeValueEditModel();
        edit.Refresh(_controller, Range, 80, 80);
        if (pendingChoice) edit.UserChose(65);
        edit.Refresh(_controller, Range, 80, 80, savedStateUsable: !blocked.SavedStateBlocked);
        // A late failure report of an earlier apply must not revive the "not applied" line either.
        edit.ApplyFailed();

        ChargeValueEditView back = edit.Refresh(_controller, Range, 80, 80, savedStateUsable: true);

        Assert.Null(edit.Choice);
        Assert.False(back.IsPending);
        Assert.Equal(ChargeValueDiscardReason.None, back.Discarded);
        Assert.Equal(80, back.DisplayValue);
    }

    [Fact]
    public void A_pending_choice_stays_while_the_saved_files_are_usable()
    {
        var edit = new ChargeValueEditModel();
        edit.Refresh(_controller, Range, 80, 80);
        edit.UserChose(65);

        ChargeValueEditView v = edit.Refresh(_controller, Range, 80, 80, savedStateUsable: true);

        Assert.Equal(65, edit.Choice);
        Assert.True(v.IsPending);
        Assert.Equal(ChargeValueDiscardReason.None, v.Discarded);
    }

    [Theory]
    [InlineData(IntentFileState.Newer, IntentFileState.Locked, ChargingPageState.StateFileNewer)]
    [InlineData(IntentFileState.Locked, IntentFileState.Newer, ChargingPageState.StateFileNewer)]
    [InlineData(IntentFileState.Locked, IntentFileState.Unusable, ChargingPageState.StateFileLocked)]
    [InlineData(IntentFileState.Unusable, IntentFileState.Locked, ChargingPageState.StateFileLocked)]
    [InlineData(IntentFileState.Unusable, IntentFileState.Unusable, ChargingPageState.OriginalsUnusable)]
    [InlineData(IntentFileState.Ok, IntentFileState.Newer, ChargingPageState.StateFileNewer)]
    [InlineData(IntentFileState.Ok, IntentFileState.Locked, ChargingPageState.StateFileLocked)]
    public void Guards_resolve_in_the_same_order_as_the_status_sentence(IntentFileState intent, IntentFileState originals, ChargingPageState expected)
    {
        ChargingPageStateView page = ChargingPageStateModel.Resolve(new ChargingPageStateInput
        {
            HasController = true,
            IntentState = intent,
            OriginalsState = originals,
        });
        ChargeStatusKind sentence = ChargeStatusSentence.Resolve(new ChargeStatusInput
        {
            Support = DeviceSupportState.Supported,
            HasController = true,
            IntentState = intent,
            OriginalsState = originals,
        });

        Assert.Equal(expected, page.State);
        // The page may name the cause more exactly (limit on or off), never a different one.
        Assert.StartsWith(ChargeStatusSentence.ResourceKey(sentence), page.StatusKey, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(WriteRefusal.OtherOwner, false)]
    [InlineData(WriteRefusal.BetaOff, false)]
    [InlineData(WriteRefusal.None, true)]
    public void Guards_win_over_a_write_gate_refusal_and_over_busy(WriteRefusal refusal, bool busy)
    {
        foreach (Guard guard in Enum.GetValues<Guard>())
        {
            ChargingPageStateView page = ChargingPageStateModel.Resolve(ReadyInput(guard) with { Refusal = refusal, Busy = busy });
            Assert.Equal(Expected(guard).State, page.State);
            Assert.True(page.SavedStateBlocked);
        }
    }

    [Fact]
    public void Lost_originals_offer_turn_off_instead_of_the_reset_while_the_laptop_still_reports_a_limit()
    {
        ChargingPageStateView on = ChargingPageStateModel.Resolve(ReadyInput(Guard.LostOriginals, limitOn: true));
        ChargingPageStateView off = ChargingPageStateModel.Resolve(ReadyInput(Guard.LostOriginals, limitOn: false));
        ChargingPageStateView unknown = ChargingPageStateModel.Resolve(ReadyInput(Guard.LostOriginals, limitOn: false) with { LimitReportedOff = false });

        Assert.False(on.CanResetState);
        Assert.Equal(ChargingPrimaryAction.TurnOffLimit, on.PrimaryAction);
        Assert.Null(on.PrimaryActionDisabledReasonKey);
        Assert.False(unknown.CanResetState);
        // A limit the laptop does not report: Turn off is never offered, only reading it again.
        Assert.Equal(ChargingPrimaryAction.CheckAgain, unknown.PrimaryAction);
        Assert.Equal(ChargingPrimaryAction.ResetAppState, off.PrimaryAction);
        Assert.True(off.CanResetState);
        Assert.Null(off.PrimaryActionDisabledReasonKey);
        Assert.Equal("ChargeActionResetOriginalsTip", off.PrimaryActionTooltipKey);
    }

    [Fact]
    public void Damaged_intent_reset_works_whatever_the_laptop_limit()
    {
        Assert.True(ChargingPageStateModel.Resolve(ReadyInput(Guard.Damaged, limitOn: true)).CanResetState);
        Assert.True(ChargingPageStateModel.Resolve(ReadyInput(Guard.Damaged, limitOn: false)).CanResetState);
    }

    [Fact]
    public void Busy_disables_the_reset_of_a_guard_state()
    {
        ChargingPageStateView page = ChargingPageStateModel.Resolve(ReadyInput(Guard.Damaged) with { Busy = true });
        Assert.False(page.CanResetState);
        Assert.Equal("ChargeDisabledBusy", page.PrimaryActionDisabledReasonKey);
    }

    [Theory]
    [InlineData(Guard.Locked)]
    [InlineData(Guard.Newer)]
    public void Check_again_and_update_actions_always_work(Guard guard)
    {
        ChargingPageStateView page = ChargingPageStateModel.Resolve(ReadyInput(guard) with { Busy = true });
        Assert.Null(page.PrimaryActionDisabledReasonKey);
        Assert.True(page.CanPrimaryAction);
    }

    [Fact]
    public void Every_guard_state_has_its_own_status_key_and_none_reuses_a_ready_key()
    {
        string[] keys = Enum.GetValues<Guard>().Select(g => ChargingPageStateModel.Resolve(ReadyInput(g)).StatusKey).ToArray();
        Assert.Equal(keys.Length, keys.Distinct(StringComparer.Ordinal).Count());
        Assert.DoesNotContain(ChargingPageStateModel.Resolve(new ChargingPageStateInput { HasController = true, LimitIsOn = true }).StatusKey, keys);
    }

    [Fact]
    public void Usable_files_keep_the_ready_state()
    {
        ChargingPageStateView page = ChargingPageStateModel.Resolve(new ChargingPageStateInput { HasController = true, LimitIsOn = true });
        Assert.Equal(ChargingPageState.Ready, page.State);
        Assert.False(page.SavedStateBlocked);
        Assert.True(page.CanApplyValue);
    }

    [Theory]
    [InlineData(IntentFileState.Locked, IntentFileState.Ok, ChargeStatusKind.StateFileLocked, false)]
    [InlineData(IntentFileState.Ok, IntentFileState.Locked, ChargeStatusKind.StateFileLocked, false)]
    [InlineData(IntentFileState.Newer, IntentFileState.Ok, ChargeStatusKind.StateFileNewer, true)]
    [InlineData(IntentFileState.Unusable, IntentFileState.Ok, ChargeStatusKind.StateFileUnusable, true)]
    [InlineData(IntentFileState.Ok, IntentFileState.Unusable, ChargeStatusKind.OriginalsUnusable, false)]
    public void Status_view_names_the_guard_and_offers_no_top_up(IntentFileState intent, IntentFileState originals, ChargeStatusKind kind, bool restoreUsable)
    {
        ChargeStatusViewState view = ChargeStatusViewStateModel.Evaluate(new ChargeStatusViewInput
        {
            HasSupport = true,
            SupportState = DeviceSupportState.Supported,
            HasController = true,
            GateAllowed = true,
            IntentState = intent,
            OriginalsState = originals,
            Intent = null,
            FirmwareLimit = 80,
            BatteryPercent = 70,
            TopUpSupported = true,
        });

        Assert.Equal(kind, view.Kind);
        Assert.False(view.SavedStateUsable);
        Assert.Equal(restoreUsable, view.RestoreUsable);
        Assert.False(view.CanStartTopUp);
        Assert.False(view.CanStopTopUp);
    }

    [Fact]
    public void Status_view_with_usable_files_is_usable()
    {
        ChargeStatusViewState view = ChargeStatusViewStateModel.Evaluate(new ChargeStatusViewInput { HasController = true, GateAllowed = true, FirmwareLimit = 80 });
        Assert.True(view.SavedStateUsable);
        Assert.True(view.RestoreUsable);
    }

    [Fact]
    public void Tray_disables_the_limit_with_a_saved_state_reason()
    {
        TrayFlyoutStateModel tray = TrayFlyoutStateModel.Build(
            battery: new BatterySnapshot { Present = true, Percent = 70 },
            support: new DeviceSupport { State = DeviceSupportState.Supported },
            hasChargeControl: true,
            currentLimit: 80,
            gateAllowed: true,
            canStartTopUp: true,
            canStopTopUp: true,
            heatSwitchOffered: false,
            savedStateUsable: false);

        Assert.Equal(TrayFlyoutState.SavedStateBlocked, tray.State);
        Assert.Equal("TrayFlyoutStatusSavedState", tray.StatusKey);
        Assert.False(tray.CanToggleLimit);
        Assert.Equal("TrayFlyoutDisabledSavedState", tray.LimitDisabledReasonKey);
        Assert.False(tray.ShowTopUpTile);
        Assert.False(tray.CanStartTopUp);
        Assert.False(tray.CanStopTopUp);
        Assert.Equal(TrayFlyoutPrimaryAction.OpenApp, tray.PrimaryAction);
    }

    [Fact]
    public void Welcome_does_not_offer_the_limit_while_the_saved_state_blocks_it()
    {
        FirstRunPlan plan = FirstRunLogic.For(DeviceSupportState.Supported, PowerPlanManagerStatus.None);
        Assert.True(plan.OffersChargeLimit);

        WelcomePanelState state = WelcomePanelStateModel.Evaluate(new WelcomePanelInput(
            plan, StepIndex: 1, IsBusy: false, LimitApplied: false, PreferredLimit: 80,
            StartupState: WelcomeStartupState.Disabled, HasChargeController: true, SavedStateUsable: false));

        Assert.Equal(WelcomeLimitMode.SavedStateBlocked, state.LimitSection.Mode);
        Assert.False(state.LimitSection.ShowLimitPanel);
        Assert.True(state.LimitSection.ShowUnavailablePanel);
        Assert.False(state.LimitSection.ShowActionButton);
        Assert.False(state.LimitSection.ActionButtonEnabled);
        Assert.False(state.LimitSection.ShowPreferredLimit);
    }
}
