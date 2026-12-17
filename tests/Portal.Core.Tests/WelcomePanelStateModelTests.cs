using Portal.Core.Battery;
using Xunit;

namespace Portal.Core.Tests;

public class WelcomePanelStateModelTests
{
    private static readonly PowerPlanManagerStatus NoPpm = PowerPlanManagerStatus.None;
    private static readonly PowerPlanManagerStatus PpmOwns = new(true, true, PowerPlanManagerChargeControl.Enabled);

    private static WelcomePanelInput MakeInput(
        FirstRunPlan? plan = null,
        int stepIndex = 0,
        bool isBusy = false,
        bool limitApplied = false,
        int? preferredLimit = 80,
        WelcomeStartupState startupState = WelcomeStartupState.Disabled,
        bool hasChargeController = true) =>
        new(
            Plan: plan ?? FirstRunLogic.For(DeviceSupportState.Supported, NoPpm),
            StepIndex: stepIndex,
            IsBusy: isBusy,
            LimitApplied: limitApplied,
            PreferredLimit: preferredLimit,
            StartupState: startupState,
            HasChargeController: hasChargeController);

    [Fact]
    public void Evaluate_throws_on_null_input()
    {
        Assert.Throws<ArgumentNullException>(() => WelcomePanelStateModel.Evaluate(null!));
    }

    [Theory]
    [InlineData(-5, 0, 1, true, false)]
    [InlineData(0, 0, 1, true, false)]
    [InlineData(1, 1, 2, false, false)]
    [InlineData(2, 2, 3, false, true)]
    [InlineData(99, 2, 3, false, true)]
    public void Evaluate_clamps_step_index_and_sets_step_flags(
        int rawIndex, int expectedIndex, int expectedNumber, bool expectedFirst, bool expectedLast)
    {
        WelcomePanelState state = WelcomePanelStateModel.Evaluate(MakeInput(stepIndex: rawIndex));

        Assert.Equal(expectedIndex, state.StepIndex);
        Assert.Equal(expectedNumber, state.StepNumber);
        Assert.Equal(WelcomePanelStateModel.PageCount, state.TotalSteps);
        Assert.Equal(expectedFirst, state.IsFirstStep);
        Assert.Equal(expectedLast, state.IsLastStep);
    }

    [Fact]
    public void Step0_shows_skip_recommended_and_next_but_hides_back()
    {
        WelcomePanelState state = WelcomePanelStateModel.Evaluate(MakeInput(stepIndex: 0));

        Assert.False(state.ShowBackButton);
        Assert.False(state.BackButtonEnabled);
        Assert.True(state.ShowSkipButton);
        Assert.True(state.ShowRecommendedButton);
        Assert.Equal("FirstRunNext", state.NextButtonResourceKey);
        Assert.True(state.NextButtonEnabled);
        Assert.True(state.SkipButtonEnabled);
        Assert.True(state.RecommendedButtonEnabled);
    }

    [Fact]
    public void Step1_shows_all_footer_buttons_with_next_label()
    {
        WelcomePanelState state = WelcomePanelStateModel.Evaluate(MakeInput(stepIndex: 1));

        Assert.True(state.ShowBackButton);
        Assert.True(state.BackButtonEnabled);
        Assert.True(state.ShowSkipButton);
        Assert.True(state.ShowRecommendedButton);
        Assert.Equal("FirstRunNext", state.NextButtonResourceKey);
    }

    [Fact]
    public void Step2_shows_back_and_done_and_hides_skip_and_recommended()
    {
        WelcomePanelState state = WelcomePanelStateModel.Evaluate(MakeInput(stepIndex: 2));

        Assert.True(state.ShowBackButton);
        Assert.True(state.BackButtonEnabled);
        Assert.False(state.ShowSkipButton);
        Assert.False(state.ShowRecommendedButton);
        Assert.Equal("FirstRunDone", state.NextButtonResourceKey);
        Assert.True(state.NextButtonEnabled);
    }

    [Fact]
    public void Busy_state_disables_all_buttons_and_shows_busy_ring()
    {
        WelcomePanelState state = WelcomePanelStateModel.Evaluate(MakeInput(stepIndex: 1, isBusy: true));

        Assert.False(state.BackButtonEnabled);
        Assert.False(state.NextButtonEnabled);
        Assert.False(state.SkipButtonEnabled);
        Assert.False(state.RecommendedButtonEnabled);
        Assert.False(state.LimitSection.ActionButtonEnabled);
        Assert.True(state.LimitSection.ShowBusyRing);
    }

    [Fact]
    public void Limit_offered_shows_limit_panel_and_preferred_value()
    {
        WelcomePanelState state = WelcomePanelStateModel.Evaluate(MakeInput(preferredLimit: 80, limitApplied: false));
        WelcomeLimitSectionState limit = state.LimitSection;

        Assert.Equal(WelcomeLimitMode.Offered, limit.Mode);
        Assert.Equal("WelcomeLimitTitle", limit.HeadingResourceKey);
        Assert.Equal("WelcomeLimitBody", limit.BodyResourceKey);
        Assert.True(limit.ShowLimitPanel);
        Assert.False(limit.ShowPpmPanel);
        Assert.False(limit.ShowUnavailablePanel);
        Assert.True(limit.ShowPreferredLimit);
        Assert.Equal(80, limit.PreferredLimit);
        Assert.True(limit.ShowActionButton);
        Assert.True(limit.ActionButtonEnabled);
        Assert.False(limit.ShowLimitDoneBanner);
    }

    [Fact]
    public void Limit_offered_without_preferred_value_hides_value_display()
    {
        WelcomePanelState state = WelcomePanelStateModel.Evaluate(MakeInput(preferredLimit: null));

        Assert.True(state.LimitSection.ShowLimitPanel);
        Assert.False(state.LimitSection.ShowPreferredLimit);
        Assert.Null(state.LimitSection.PreferredLimit);
        Assert.True(state.LimitSection.ShowActionButton);
    }

    [Fact]
    public void Limit_offered_without_controller_disables_action_button()
    {
        WelcomePanelState state = WelcomePanelStateModel.Evaluate(MakeInput(hasChargeController: false));

        Assert.True(state.LimitSection.ShowActionButton);
        Assert.False(state.LimitSection.ActionButtonEnabled);
    }

    [Fact]
    public void Limit_applied_hides_action_button_and_shows_done_banner()
    {
        WelcomePanelState state = WelcomePanelStateModel.Evaluate(MakeInput(limitApplied: true));

        Assert.True(state.LimitSection.ShowLimitPanel);
        Assert.False(state.LimitSection.ShowActionButton);
        Assert.False(state.LimitSection.ActionButtonEnabled);
        Assert.True(state.LimitSection.ShowLimitDoneBanner);
    }

    [Fact]
    public void Power_plan_manager_note_mode_shows_ppm_panel_only()
    {
        FirstRunPlan plan = FirstRunLogic.For(DeviceSupportState.Supported, PpmOwns);
        WelcomePanelState state = WelcomePanelStateModel.Evaluate(MakeInput(plan: plan, preferredLimit: 80));
        WelcomeLimitSectionState limit = state.LimitSection;

        Assert.Equal(WelcomeLimitMode.PowerPlanManagerNote, limit.Mode);
        Assert.Equal("WelcomeLimitTitleOff", limit.HeadingResourceKey);
        Assert.Equal("WelcomeLimitBodyOff", limit.BodyResourceKey);
        Assert.False(limit.ShowLimitPanel);
        Assert.True(limit.ShowPpmPanel);
        Assert.False(limit.ShowUnavailablePanel);
        Assert.False(limit.ShowPreferredLimit);
        Assert.Null(limit.PreferredLimit);
        Assert.False(limit.ShowActionButton);
        Assert.False(limit.ActionButtonEnabled);
        Assert.False(limit.ShowLimitDoneBanner);
    }

    [Theory]
    [InlineData(DeviceSupportState.OneStepMissing)]
    [InlineData(DeviceSupportState.OnTestList)]
    [InlineData(DeviceSupportState.MonitorMode)]
    [InlineData(DeviceSupportState.NoBattery)]
    public void Non_supported_devices_show_unavailable_limit_panel(DeviceSupportState deviceState)
    {
        FirstRunPlan plan = FirstRunLogic.For(deviceState, NoPpm);
        WelcomePanelState state = WelcomePanelStateModel.Evaluate(MakeInput(plan: plan, preferredLimit: 80));
        WelcomeLimitSectionState limit = state.LimitSection;

        Assert.Equal(WelcomeLimitMode.Unavailable, limit.Mode);
        Assert.Equal("WelcomeLimitTitleOff", limit.HeadingResourceKey);
        Assert.Equal("WelcomeLimitBodyOff", limit.BodyResourceKey);
        Assert.False(limit.ShowLimitPanel);
        Assert.False(limit.ShowPpmPanel);
        Assert.True(limit.ShowUnavailablePanel);
        Assert.False(limit.ShowActionButton);
        Assert.False(limit.ActionButtonEnabled);
    }

    [Theory]
    [InlineData(WelcomeStartupState.Unavailable, false, false, false, false, null)]
    [InlineData(WelcomeStartupState.Disabled, false, false, true, false, null)]
    [InlineData(WelcomeStartupState.DisabledByUser, false, true, false, true, "FirstRunStartupBlocked")]
    [InlineData(WelcomeStartupState.DisabledByPolicy, false, true, false, true, "FirstRunStartupBlocked")]
    [InlineData(WelcomeStartupState.Enabled, true, false, true, false, null)]
    [InlineData(WelcomeStartupState.EnabledByPolicy, true, false, true, false, null)]
    public void Startup_section_maps_every_startup_state_honestly(
        WelcomeStartupState startupState,
        bool expectedOn,
        bool expectedBlocked,
        bool expectedSwitchEnabled,
        bool expectedShowDetail,
        string? expectedDetailKey)
    {
        WelcomePanelState state = WelcomePanelStateModel.Evaluate(MakeInput(startupState: startupState));
        WelcomeStartupSectionState startup = state.StartupSection;

        Assert.True(startup.ShowStartupAndNotifyPanels);
        Assert.Equal(expectedOn, startup.StartupIsOn);
        Assert.Equal(expectedBlocked, startup.StartupIsBlocked);
        Assert.Equal(expectedSwitchEnabled, startup.StartupSwitchEnabled);
        Assert.Equal(expectedShowDetail, startup.ShowStartupBlockedDetail);
        Assert.Equal(expectedDetailKey, startup.StartupDetailResourceKey);
    }

    [Fact]
    public void No_battery_hides_startup_and_notify_panels_even_if_startup_blocked()
    {
        FirstRunPlan plan = FirstRunLogic.For(DeviceSupportState.NoBattery, NoPpm);
        WelcomePanelState state = WelcomePanelStateModel.Evaluate(MakeInput(plan: plan, startupState: WelcomeStartupState.DisabledByPolicy));

        Assert.False(state.StartupSection.ShowStartupAndNotifyPanels);
        Assert.False(state.StartupSection.StartupSwitchEnabled);
        Assert.False(state.StartupSection.ShowStartupBlockedDetail);
    }

    [Theory]
    [InlineData(0, false, 1, false)]
    [InlineData(1, false, 2, false)]
    [InlineData(2, false, 2, true)]
    [InlineData(0, true, 0, false)]
    [InlineData(2, true, 2, false)]
    public void StepNext_advances_or_finishes_when_not_busy(int current, bool busy, int expectedNext, bool expectedFinish)
    {
        WelcomeStepTransition result = WelcomePanelStateModel.StepNext(current, busy);

        Assert.Equal(expectedNext, result.StepIndex);
        Assert.Equal(expectedFinish, result.ShouldFinish);
    }

    [Theory]
    [InlineData(0, false, 0)]
    [InlineData(1, false, 0)]
    [InlineData(2, false, 1)]
    [InlineData(2, true, 2)]
    public void StepBack_decrements_when_not_busy_and_not_first(int current, bool busy, int expectedNext)
    {
        Assert.Equal(expectedNext, WelcomePanelStateModel.StepBack(current, busy));
    }

    [Theory]
    [InlineData(false, true, false, true)]
    [InlineData(true, true, false, false)]
    [InlineData(false, false, false, false)]
    [InlineData(false, true, true, false)]
    public void CanStartLimitAction_requires_idle_controller_and_not_applied(
        bool isBusy, bool hasController, bool limitApplied, bool expected)
    {
        Assert.Equal(expected, WelcomePanelStateModel.CanStartLimitAction(isBusy, hasController, limitApplied));
    }

    [Theory]
    [InlineData(false, true, true, WelcomeStartupState.Disabled, true)]
    [InlineData(true, true, true, WelcomeStartupState.Disabled, false)]
    [InlineData(false, false, true, WelcomeStartupState.Disabled, false)]
    [InlineData(false, true, false, WelcomeStartupState.Disabled, false)]
    [InlineData(false, true, true, WelcomeStartupState.Enabled, false)]
    [InlineData(false, true, true, WelcomeStartupState.EnabledByPolicy, false)]
    public void CanToggleStartupOn_only_allows_explicit_opt_in_from_disabled(
        bool isLoading, bool switchIsOn, bool switchIsEnabled, WelcomeStartupState currentState, bool expected)
    {
        Assert.Equal(expected, WelcomePanelStateModel.CanToggleStartupOn(isLoading, switchIsOn, switchIsEnabled, currentState));
    }

    [Theory]
    [InlineData(1.0, 400, false)]
    [InlineData(1.25, 280, false)]
    [InlineData(1.26, 400, true)]
    [InlineData(1.0, 279, true)]
    public void IsCompactHero_triggers_on_large_text_or_short_height(double textFactor, double height, bool expected)
    {
        Assert.Equal(expected, WelcomePanelStateModel.IsCompactHero(textFactor, height));
    }

    [Theory]
    [InlineData(100, 96, false)]
    [InlineData(100, 95.9, true)]
    [InlineData(0, 0, false)]
    public void ShouldShowMoreCue_triggers_when_more_than_threshold_remains(double scrollableHeight, double verticalOffset, bool expected)
    {
        Assert.Equal(expected, WelcomePanelStateModel.ShouldShowMoreCue(scrollableHeight, verticalOffset));
    }

    [Fact]
    public void ComputeFooterLayout_handles_single_row_stacked_and_vertical_left()
    {
        WelcomeFooterLayout singleRow = WelcomePanelStateModel.ComputeFooterLayout(availableWidth: 500, leftWidth: 200, rightWidth: 180, columnSpacing: 8);
        Assert.False(singleRow.Stack);
        Assert.False(singleRow.LeftVertical);

        WelcomeFooterLayout stacked = WelcomePanelStateModel.ComputeFooterLayout(availableWidth: 300, leftWidth: 200, rightWidth: 180, columnSpacing: 8);
        Assert.True(stacked.Stack);
        Assert.False(stacked.LeftVertical);

        WelcomeFooterLayout vertical = WelcomePanelStateModel.ComputeFooterLayout(availableWidth: 180, leftWidth: 200, rightWidth: 120, columnSpacing: 8);
        Assert.True(vertical.Stack);
        Assert.True(vertical.LeftVertical);
    }
}
