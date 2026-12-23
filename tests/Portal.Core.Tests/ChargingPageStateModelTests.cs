using Portal.Core.Battery;
using Xunit;

namespace Portal.Core.Tests;

public sealed class ChargingPageStateModelTests
{
    [Fact]
    public void Checking_hides_cards_and_has_no_primary_action()
    {
        ChargingPageStateView view = ChargingPageStateModel.Resolve(new ChargingPageStateInput
        {
            SupportChecked = false,
        });

        Assert.Equal(ChargingPageState.Checking, view.State);
        Assert.Equal("SupportCheckingNote", view.StatusKey);
        Assert.Equal(ChargingPrimaryAction.None, view.PrimaryAction);
        Assert.False(view.ShowLimitCard);
        Assert.False(view.ShowTopUpCard);
        Assert.False(view.ShowRestoreCard);
        Assert.False(view.CanToggleLimit);
    }

    [Theory]
    [InlineData(DeviceSupportState.NoBattery, ChargingPageState.NoBattery, "ChargeStatusNoBattery", ChargingPrimaryAction.None)]
    [InlineData(DeviceSupportState.MonitorMode, ChargingPageState.MonitorMode, "ChargeStatusMonitorMode", ChargingPrimaryAction.None)]
    [InlineData(DeviceSupportState.OneStepMissing, ChargingPageState.OneStepMissing, "ChargeStatusOneStepMissing", ChargingPrimaryAction.CheckAgain)]
    public void Unsupported_hardware_states_have_distinct_status_and_hide_controls(
        DeviceSupportState support,
        ChargingPageState expectedState,
        string expectedKey,
        ChargingPrimaryAction expectedAction)
    {
        ChargingPageStateView view = ChargingPageStateModel.Resolve(new ChargingPageStateInput
        {
            SupportChecked = true,
            Support = support,
            HasController = false,
        });

        Assert.Equal(expectedState, view.State);
        Assert.Equal(expectedKey, view.StatusKey);
        Assert.Equal(expectedAction, view.PrimaryAction);
        Assert.False(view.ShowLimitCard);
        Assert.False(view.ShowTopUpCard);
        Assert.False(view.ShowRestoreCard);
        if (expectedAction != ChargingPrimaryAction.None)
        {
            Assert.False(string.IsNullOrWhiteSpace(view.PrimaryActionLabelKey));
            Assert.False(string.IsNullOrWhiteSpace(view.PrimaryActionTooltipKey));
        }
    }

    [Fact]
    public void No_controller_on_test_list_with_beta_off_offers_open_settings()
    {
        ChargingPageStateView view = ChargingPageStateModel.Resolve(new ChargingPageStateInput
        {
            SupportChecked = true,
            Support = DeviceSupportState.OnTestList,
            HasController = false,
            BetaOptIn = false,
        });

        Assert.Equal(ChargingPageState.BetaOff, view.State);
        Assert.Equal("ChargeStatusBetaOff", view.StatusKey);
        Assert.Equal(ChargingPrimaryAction.OpenSettings, view.PrimaryAction);
        Assert.Equal("ChargeActionOpenSettings", view.PrimaryActionLabelKey);
        Assert.Equal("ChargeActionOpenSettingsTip", view.PrimaryActionTooltipKey);
        Assert.False(view.ShowLimitCard);
    }

    [Fact]
    public void No_controller_on_test_list_with_beta_on_reports_not_verified()
    {
        ChargingPageStateView view = ChargingPageStateModel.Resolve(new ChargingPageStateInput
        {
            SupportChecked = true,
            Support = DeviceSupportState.OnTestList,
            HasController = false,
            BetaOptIn = true,
        });

        Assert.Equal(ChargingPageState.NotVerified, view.State);
        Assert.Equal("ChargeStatusNotVerified", view.StatusKey);
        Assert.Equal(ChargingPrimaryAction.None, view.PrimaryAction);
        Assert.False(view.ShowLimitCard);
    }

    [Theory]
    [InlineData(WriteRefusal.OtherOwner, ChargingPageState.OtherOwner, "ChargeStatusPpmOwns", ChargingPrimaryAction.OpenPowerPlanManager)]
    [InlineData(WriteRefusal.OtherOwnerUnconfirmed, ChargingPageState.OtherOwnerUnconfirmed, "ChargeStatusPpmUnconfirmed", ChargingPrimaryAction.OpenPowerPlanManager)]
    [InlineData(WriteRefusal.BetaOff, ChargingPageState.BetaOff, "ChargeStatusBetaOff", ChargingPrimaryAction.OpenSettings)]
    [InlineData(WriteRefusal.NoReadBack, ChargingPageState.NotReported, "ChargeStatusNotReported", ChargingPrimaryAction.ShowMakerSteps)]
    [InlineData(WriteRefusal.HelperOnly, ChargingPageState.HelperOnly, "ChargeStatusHelperOnly", ChargingPrimaryAction.ShowMakerSteps)]
    [InlineData(WriteRefusal.NotDetected, ChargingPageState.NotDetected, "ChargeStatusNotDetected", ChargingPrimaryAction.CheckAgain)]
    public void Write_gate_refusals_hide_cards_and_surface_fix_action(
        WriteRefusal refusal,
        ChargingPageState expectedState,
        string expectedKey,
        ChargingPrimaryAction expectedAction)
    {
        ChargingPageStateView view = ChargingPageStateModel.Resolve(new ChargingPageStateInput
        {
            SupportChecked = true,
            Support = DeviceSupportState.Supported,
            HasController = true,
            Refusal = refusal,
        });

        Assert.Equal(expectedState, view.State);
        Assert.Equal(expectedKey, view.StatusKey);
        Assert.Equal(expectedAction, view.PrimaryAction);
        Assert.False(view.ShowLimitCard);
        Assert.False(view.ShowRestoreCard);
        Assert.False(view.CanToggleLimit);
    }

    [Fact]
    public void Unusable_state_file_offers_reset_app_state()
    {
        ChargingPageStateView view = ChargingPageStateModel.Resolve(new ChargingPageStateInput
        {
            SupportChecked = true,
            Support = DeviceSupportState.Supported,
            HasController = true,
            IntentState = IntentFileState.Unusable,
        });

        Assert.Equal(ChargingPageState.StateFileUnusable, view.State);
        Assert.Equal("ChargeStatusStateFileUnusable", view.StatusKey);
        Assert.Equal(ChargingPrimaryAction.ResetAppState, view.PrimaryAction);
        Assert.True(view.CanResetState);
        Assert.False(view.ShowLimitCard);
    }

    [Fact]
    public void Busy_keeps_cards_visible_and_disables_controls_with_reason_tooltip()
    {
        ChargingPageStateView view = ChargingPageStateModel.Resolve(new ChargingPageStateInput
        {
            SupportChecked = true,
            Support = DeviceSupportState.Supported,
            HasController = true,
            Busy = true,
            LimitIsOn = true,
            CanStartTopUp = true,
        });

        Assert.Equal(ChargingPageState.Busy, view.State);
        Assert.Equal("ChargeStatusWriting", view.StatusKey);
        Assert.True(view.ShowLimitCard);
        Assert.True(view.ShowTopUpCard);
        Assert.True(view.ShowRestoreCard);
        Assert.False(view.CanToggleLimit);
        Assert.False(view.CanEditValue);
        Assert.False(view.CanApplyValue);
        Assert.False(view.CanRestore);
        Assert.False(view.CanStartTopUp);
        Assert.Equal("ChargeDisabledBusy", view.ControlsDisabledReasonKey);
        Assert.Equal("ChargeDisabledBusy", view.ApplyDisabledReasonKey);
    }

    [Fact]
    public void Ready_with_limit_off_disables_apply_with_reason_and_enables_toggle()
    {
        ChargingPageStateView view = ChargingPageStateModel.Resolve(new ChargingPageStateInput
        {
            SupportChecked = true,
            Support = DeviceSupportState.Supported,
            HasController = true,
            LimitIsOn = false,
        });

        Assert.Equal(ChargingPageState.Ready, view.State);
        Assert.Equal("ChargeStatusOff", view.StatusKey);
        Assert.True(view.ShowLimitCard);
        Assert.False(view.ShowTopUpCard);
        Assert.True(view.ShowRestoreCard);
        Assert.True(view.CanToggleLimit);
        Assert.True(view.CanEditValue);
        Assert.False(view.CanApplyValue);
        Assert.Null(view.ControlsDisabledReasonKey);
        Assert.Equal("ChargeDisabledChooseFirst", view.ApplyDisabledReasonKey);
    }

    [Fact]
    public void Ready_with_limit_on_and_top_up_enables_all_working_controls()
    {
        ChargingPageStateView view = ChargingPageStateModel.Resolve(new ChargingPageStateInput
        {
            SupportChecked = true,
            Support = DeviceSupportState.Supported,
            HasController = true,
            LimitIsOn = true,
            CanStartTopUp = true,
        });

        Assert.Equal(ChargingPageState.Ready, view.State);
        Assert.Equal("ChargeStatusOn", view.StatusKey);
        Assert.True(view.ShowLimitCard);
        Assert.True(view.ShowTopUpCard);
        Assert.True(view.ShowRestoreCard);
        Assert.True(view.CanToggleLimit);
        Assert.True(view.CanEditValue);
        Assert.True(view.CanApplyValue);
        Assert.True(view.CanRestore);
        Assert.True(view.CanStartTopUp);
        Assert.False(view.CanStopTopUp);
        Assert.Null(view.ControlsDisabledReasonKey);
        Assert.Null(view.ApplyDisabledReasonKey);
    }

    [Fact]
    public void Every_blocked_and_ready_state_has_a_unique_status_key()
    {
        ChargingPageStateView[] views =
        {
            ChargingPageStateModel.Resolve(new ChargingPageStateInput { SupportChecked = false }),
            ChargingPageStateModel.Resolve(new ChargingPageStateInput { Support = DeviceSupportState.NoBattery }),
            ChargingPageStateModel.Resolve(new ChargingPageStateInput { Support = DeviceSupportState.MonitorMode }),
            ChargingPageStateModel.Resolve(new ChargingPageStateInput { Support = DeviceSupportState.OneStepMissing }),
            ChargingPageStateModel.Resolve(new ChargingPageStateInput { HasController = false }),
            ChargingPageStateModel.Resolve(new ChargingPageStateInput { Support = DeviceSupportState.OnTestList, HasController = false, BetaOptIn = false }),
            ChargingPageStateModel.Resolve(new ChargingPageStateInput { Support = DeviceSupportState.OnTestList, HasController = false, BetaOptIn = true }),
            ChargingPageStateModel.Resolve(new ChargingPageStateInput { HasController = true, Refusal = WriteRefusal.OtherOwner }),
            ChargingPageStateModel.Resolve(new ChargingPageStateInput { HasController = true, Refusal = WriteRefusal.OtherOwnerUnconfirmed }),
            ChargingPageStateModel.Resolve(new ChargingPageStateInput { HasController = true, IntentState = IntentFileState.Unusable }),
            ChargingPageStateModel.Resolve(new ChargingPageStateInput { HasController = true, Busy = true }),
            ChargingPageStateModel.Resolve(new ChargingPageStateInput { HasController = true, LimitIsOn = true }),
            ChargingPageStateModel.Resolve(new ChargingPageStateInput { HasController = true, LimitIsOn = false }),
        };

        var keys = views.Select(v => v.StatusKey).ToList();
        Assert.Equal(keys.Count, keys.Distinct(StringComparer.Ordinal).Count());
    }
}
