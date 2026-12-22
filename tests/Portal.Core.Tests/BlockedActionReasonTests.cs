using Portal.Core.Battery;
using Xunit;

namespace Portal.Core.Tests;

/// <summary>Controls that cannot work right now are disabled with their reason, and no text names a button that is not shown.</summary>
public sealed class BlockedActionReasonTests
{
    private static WelcomePanelInput Welcome(bool savedStateUsable, bool busy = false, int step = 1) => new(
        Plan: FirstRunLogic.For(DeviceSupportState.Supported, PowerPlanManagerStatus.None),
        StepIndex: step,
        IsBusy: busy,
        LimitApplied: false,
        PreferredLimit: 80,
        StartupState: WelcomeStartupState.Disabled,
        HasChargeController: true,
        SavedStateUsable: savedStateUsable);

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void Recommended_settings_are_disabled_with_the_reason_while_the_saved_state_blocks(int step)
    {
        WelcomePanelState state = WelcomePanelStateModel.Evaluate(Welcome(savedStateUsable: false, step: step));

        Assert.True(state.ShowRecommendedButton);
        Assert.False(state.RecommendedButtonEnabled);
        Assert.Equal("WelcomeRecommendedBlockedTip", state.RecommendedDisabledReasonKey);
    }

    [Fact]
    public void Recommended_settings_work_when_nothing_blocks()
    {
        WelcomePanelState state = WelcomePanelStateModel.Evaluate(Welcome(savedStateUsable: true));

        Assert.True(state.RecommendedButtonEnabled);
        Assert.Null(state.RecommendedDisabledReasonKey);
    }

    [Fact]
    public void Recommended_settings_while_busy_say_why()
    {
        WelcomePanelState state = WelcomePanelStateModel.Evaluate(Welcome(savedStateUsable: true, busy: true));

        Assert.False(state.RecommendedButtonEnabled);
        Assert.Equal("WelcomeRecommendedBusyTip", state.RecommendedDisabledReasonKey);
    }

    [Fact]
    public void Locked_welcome_text_does_not_name_a_check_again_button_the_welcome_does_not_have()
    {
        // The Charging and Overview pages have Check again; the welcome steps do not.
        Assert.Equal("WelcomeSavedStateLocked", WelcomePanelStateModel.SavedStateTextKey(ChargeStatusKind.StateFileLocked));
    }

    [Theory]
    [InlineData(ChargeStatusKind.StateFileUnusable)]
    [InlineData(ChargeStatusKind.StateFileNewer)]
    [InlineData(ChargeStatusKind.OriginalsUnusable)]
    public void Other_saved_state_causes_keep_their_own_sentence(ChargeStatusKind kind) =>
        Assert.Equal(ChargeStatusSentence.ResourceKey(kind), WelcomePanelStateModel.SavedStateTextKey(kind));

    private static ChargingPageStateInput Ready(bool valueIsActive) => new()
    {
        SupportChecked = true,
        Support = DeviceSupportState.Supported,
        HasController = true,
        LimitIsOn = true,
        ValueIsActive = valueIsActive,
    };

    [Fact]
    public void Apply_is_disabled_with_the_reason_when_the_value_is_the_active_limit()
    {
        ChargingPageStateView view = ChargingPageStateModel.Resolve(Ready(valueIsActive: true));

        Assert.False(view.CanApplyValue);
        Assert.Equal("ChargeDisabledValueActive", view.ApplyDisabledReasonKey);
        // Only Apply: the slider and the switch still work.
        Assert.True(view.CanEditValue);
        Assert.True(view.CanToggleLimit);
    }

    [Fact]
    public void Apply_works_for_another_value()
    {
        ChargingPageStateView view = ChargingPageStateModel.Resolve(Ready(valueIsActive: false));

        Assert.True(view.CanApplyValue);
        Assert.Null(view.ApplyDisabledReasonKey);
    }
}
