using Portal.Core.Battery;
using Xunit;

namespace Portal.Core.Tests;

/// <summary>
/// A write that has not answered keeps every write off in every state of the Charging page, also in the saved-state
/// guards and a write-gate refusal: those states say the laptop has not answered and offer only to read it again.
/// </summary>
public sealed class ChargingNotAnsweredGuardTests
{
    private static ChargingPageStateInput Base => new()
    {
        HasController = true,
        LimitIsOn = true,
        NotAnswered = true,
        Busy = false,
        CanStartTopUp = true,
    };

    private static void AssertNotAnsweredView(ChargingPageStateView view)
    {
        Assert.Equal(ChargingPageState.NotAnswered, view.State);
        Assert.Equal("ChargeStatusNotAnswered", view.StatusKey);
        Assert.Equal(ChargingPrimaryAction.CheckAgain, view.PrimaryAction);
        Assert.Equal("ChargeActionCheckAgain", view.PrimaryActionLabelKey);
        Assert.Equal("ChargeActionReadAgainTip", view.PrimaryActionTooltipKey);
        Assert.True(view.CanPrimaryAction);
        Assert.Equal("ChargeDisabledNotAnswered", view.ControlsDisabledReasonKey);
        AssertNoWrite(view);
    }

    private static void AssertNoWrite(ChargingPageStateView view, string? context = null)
    {
        Assert.False(view.CanToggleLimit, context);
        Assert.False(view.CanEditValue, context);
        Assert.False(view.CanApplyValue, context);
        Assert.False(view.CanRestore, context);
        Assert.False(view.CanStartTopUp, context);
        Assert.False(view.CanStopTopUp, context);
        Assert.False(view.CanResetState, context);
        Assert.False(view.CanNoticePrimary, context);
        Assert.False(view.CanNoticeSecondary, context);
        bool writingAction = view.PrimaryAction is ChargingPrimaryAction.ResetAppState or ChargingPrimaryAction.TurnOffLimit;
        Assert.False(writingAction && view.CanPrimaryAction, context);
        // The second button is only ever the device check, which reads.
        Assert.True(view.SecondaryAction is ChargingPrimaryAction.None or ChargingPrimaryAction.CheckAgain, context);
    }

    [Fact]
    public void Newer_intent_file_with_restore_possible_offers_no_restore_while_not_answered()
    {
        ChargingPageStateView view = ChargingPageStateModel.Resolve(Base with { IntentState = IntentFileState.Newer });

        AssertNotAnsweredView(view);
        Assert.True(view.SavedStateBlocked);
    }

    [Fact]
    public void Newer_file_without_restore_says_not_answered()
    {
        ChargingPageStateView view = ChargingPageStateModel.Resolve(Base with { OriginalsState = IntentFileState.Newer });

        AssertNotAnsweredView(view);
        Assert.True(view.SavedStateBlocked);
    }

    [Fact]
    public void Locked_file_says_not_answered()
    {
        ChargingPageStateView view = ChargingPageStateModel.Resolve(Base with { IntentState = IntentFileState.Locked });

        AssertNotAnsweredView(view);
        Assert.True(view.SavedStateBlocked);
    }

    [Fact]
    public void Lost_originals_with_the_limit_off_offer_no_reset_while_not_answered()
    {
        ChargingPageStateView view = ChargingPageStateModel.Resolve(Base with
        {
            OriginalsState = IntentFileState.Unusable,
            LimitIsOn = false,
            LimitReportedOff = true,
        });

        AssertNotAnsweredView(view);
        Assert.True(view.SavedStateBlocked);
    }

    [Fact]
    public void Lost_originals_with_the_limit_on_offer_no_turn_off_while_not_answered()
    {
        ChargingPageStateView view = ChargingPageStateModel.Resolve(Base with { OriginalsState = IntentFileState.Unusable });

        AssertNotAnsweredView(view);
        Assert.True(view.SavedStateBlocked);
    }

    [Fact]
    public void Lost_originals_with_a_refused_gate_say_not_answered()
    {
        ChargingPageStateView view = ChargingPageStateModel.Resolve(Base with
        {
            OriginalsState = IntentFileState.Unusable,
            Refusal = WriteRefusal.OtherOwner,
        });

        AssertNotAnsweredView(view);
        Assert.True(view.SavedStateBlocked);
    }

    [Fact]
    public void Damaged_intent_file_offers_no_reset_while_not_answered()
    {
        ChargingPageStateView view = ChargingPageStateModel.Resolve(Base with { IntentState = IntentFileState.Unusable });

        AssertNotAnsweredView(view);
        Assert.True(view.SavedStateBlocked);
    }

    [Theory]
    [InlineData(WriteRefusal.OtherOwner)]
    [InlineData(WriteRefusal.OtherOwnerUnconfirmed)]
    [InlineData(WriteRefusal.BetaOff)]
    [InlineData(WriteRefusal.NoReadBack)]
    [InlineData(WriteRefusal.NotDetected)]
    public void A_refused_gate_says_not_answered(WriteRefusal refusal)
    {
        ChargingPageStateView view = ChargingPageStateModel.Resolve(Base with { Refusal = refusal });

        AssertNotAnsweredView(view);
    }

    [Fact]
    public void The_status_line_while_not_answered_is_its_own_line_also_in_a_saved_state_guard()
    {
        ChargingPageStateView view = ChargingPageStateModel.Resolve(Base with { IntentState = IntentFileState.Unusable });

        Assert.True(ChargingPageStateModel.ShowsStatusKey(view, busy: false, hasSentence: true));
        Assert.True(ChargingPageStateModel.ShowsStatusKey(view, busy: false, hasSentence: false));
    }

    [Fact]
    public void A_running_write_in_a_saved_state_guard_says_changing()
    {
        ChargingPageStateView view = ChargingPageStateModel.Resolve(Base with { NotAnswered = false, Busy = true, IntentState = IntentFileState.Unusable });

        Assert.True(view.SavedStateBlocked);
        Assert.False(ChargingPageStateModel.ShowsStatusKey(view, busy: true, hasSentence: true));
        Assert.True(ChargingPageStateModel.ShowsStatusKey(view, busy: false, hasSentence: true));
    }

    /// <summary>A device check that hangs: no "Check again" that would do nothing and no change, but an action that works. A write that hangs keeps its own line.</summary>
    [Fact]
    public void A_check_that_does_not_answer_leaves_only_an_action_that_works()
    {
        foreach (bool supportChecked in new[] { false, true })
        foreach (bool controller in new[] { false, true })
        foreach (bool waiting in new[] { false, true })
        foreach (DeviceSupportState support in Enum.GetValues<DeviceSupportState>())
        foreach (IntentFileState intent in Enum.GetValues<IntentFileState>())
        {
            var input = new ChargingPageStateInput
            {
                SupportChecked = supportChecked, HasController = controller, Support = support, IntentState = intent, LimitNotBack = waiting,
                LimitIsOn = true, CanStopTopUp = true, CheckNotAnswered = true,
            };
            ChargingPageStateView view = ChargingPageStateModel.Resolve(input);
            Assert.True((ChargingPageState.CheckNotAnswered, "ChargeStatusCheckNotAnswered") == (view.State, view.StatusKey), input.ToString());
            Assert.Equal((ChargingPrimaryAction.ShowMakerSteps, true, ChargingPrimaryAction.None), (view.PrimaryAction, view.CanPrimaryAction, view.SecondaryAction));
            Assert.True(ChargingPageStateModel.ShowsStatusKey(view, busy: false, hasSentence: true));
            Assert.False(ChargingPageStateModel.ShowsNotice(view));
            AssertNoWrite(view, input.ToString());
        }
        AssertNotAnsweredView(ChargingPageStateModel.Resolve(Base with { CheckNotAnswered = true }));
    }

    private static IEnumerable<ChargingPageStateInput> EveryInput(bool notAnswered)
    {
        bool[] tf = [false, true];
        foreach (bool supportChecked in tf)
        foreach (DeviceSupportState support in Enum.GetValues<DeviceSupportState>())
        foreach (bool hasController in tf)
        foreach (bool beta in tf)
        foreach (bool busy in tf)
        foreach (WriteRefusal refusal in Enum.GetValues<WriteRefusal>())
        foreach (IntentFileState intent in Enum.GetValues<IntentFileState>())
        foreach (IntentFileState originals in Enum.GetValues<IntentFileState>())
        foreach (bool limitOn in tf)
        foreach (bool reportedOff in tf)
        foreach (bool canStart in tf)
        foreach (bool canStop in tf)
        foreach (bool valueActive in tf)
            yield return new ChargingPageStateInput
            {
                SupportChecked = supportChecked,
                Support = support,
                HasController = hasController,
                // Read without a controller only.
                LimitNotBack = reportedOff,
                BetaOptIn = beta,
                Busy = busy,
                NotAnswered = notAnswered,
                Refusal = refusal,
                IntentState = intent,
                OriginalsState = originals,
                LimitIsOn = limitOn,
                LimitReportedOff = reportedOff,
                LimitReadable = limitOn || reportedOff,
                // The model's own meaning: a top-up is saved as running and the laptop reports that the limit is off.
                TopUpUnfinished = reportedOff && !limitOn && canStop,
                CanStartTopUp = canStart,
                CanStopTopUp = canStop,
                ValueIsActive = valueActive,
            };
    }

    /// <summary>The rule over every state and branch of the model: while a write has not answered, nothing that writes is enabled.</summary>
    [Fact]
    public void Rule_while_not_answered_no_control_that_writes_is_enabled_in_any_state()
    {
        // The grid reaches every state of the model (so no state is left out of the rule).
        var reached = EveryInput(notAnswered: false).Select(i => ChargingPageStateModel.Resolve(i).State).ToHashSet();
        reached.UnionWith(EveryInput(notAnswered: true).Select(i => ChargingPageStateModel.Resolve(i).State));
        reached.Add(ChargingPageStateModel.Resolve(new ChargingPageStateInput { CheckNotAnswered = true }).State);
        foreach (ChargingPageState state in Enum.GetValues<ChargingPageState>())
            Assert.Contains(state, reached);

        foreach (ChargingPageStateInput input in EveryInput(notAnswered: true))
        {
            ChargingPageStateView view = ChargingPageStateModel.Resolve(input);
            AssertNoWrite(view, input.ToString());
            bool controllerStates = input.SupportChecked && input.HasController
                && input.Support is not (DeviceSupportState.NoBattery or DeviceSupportState.MonitorMode or DeviceSupportState.OneStepMissing
                    or DeviceSupportState.HelperOnly or DeviceSupportState.NotReported);
            if (controllerStates)
            {
                Assert.True(view.State == ChargingPageState.NotAnswered, input.ToString());
                Assert.Equal("ChargeStatusNotAnswered", view.StatusKey);
                Assert.Equal(ChargingPrimaryAction.CheckAgain, view.PrimaryAction);
            }
        }
    }
}
