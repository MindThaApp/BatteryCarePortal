using System.Text.RegularExpressions;
using Portal.Core.Battery;
using Portal.Core.Services;
using Portal.Core.Tray;
using Xunit;

namespace Portal.Core.Tests;

/// <summary>A disabled control shows no tooltip of its own, so its reason has to be where the user can see it.</summary>
public sealed class DisabledReasonTests
{
    private const string Hangs = "ChargeStatusCheckNotAnswered";

    private static SettingsPageStateModel Settings(LimitChangeBlock block = LimitChangeBlock.None, bool busy = false, bool optIn = false,
        string? loadError = null, string? saveError = null, bool hangs = false, CrashChoiceNotice? crash = null) =>
        SettingsPageStateModel.Build(block, busy, true, optIn, false, false, loadError, saveError, checkNotAnswered: hangs, crash: crash);

    private static CrashChoiceNotice Notice() =>
        CrashChoiceNotice.For(new CrashChoiceView(IsOn: false, Problem: CrashChoiceProblem.Damaged))!;

    [Fact]
    public void The_beta_switch_has_no_line_while_it_works()
    {
        foreach (SettingsPageStateModel model in new[]
        {
            Settings(), Settings(optIn: true), Settings(saveError: "Disk full."), Settings(crash: Notice()),
            Settings(LimitChangeBlock.HelperOnly, optIn: true),
        })
        {
            Assert.True(model.CanToggleBeta);
            Assert.Null(model.BetaReasonLineKey());
            Assert.Null(model.BetaReasonLineKey(statusBarClosed: true));
        }
    }

    [Fact]
    public void Each_state_that_disables_the_beta_switch_writes_its_reason_under_it()
    {
        Assert.Equal("SettingsDisabledLoadFailed", Settings(loadError: "Refused.").BetaReasonLineKey());
        Assert.Equal("SettingsDisabledBusy", Settings(busy: true).BetaReasonLineKey());
        foreach (LimitChangeBlock block in new[] { LimitChangeBlock.HelperOnly, LimitChangeBlock.NotReported, LimitChangeBlock.ReadRefused })
        {
            Assert.Equal(LimitChangeBlocks.StatusKey(block), Settings(block).BetaReasonLineKey());
            Assert.Equal(LimitChangeBlocks.StatusKey(block), Settings(block, crash: Notice()).BetaReasonLineKey());
        }
    }

    [Fact]
    public void The_status_bar_stays_while_it_alone_says_why_the_boxes_and_reminders_are_off()
    {
        Assert.True(Settings(loadError: "Refused.").StatusBarHoldsTheReason);
        Assert.True(Settings(busy: true).StatusBarHoldsTheReason);
        Assert.False(Settings().StatusBarHoldsTheReason);
        Assert.False(Settings(saveError: "Disk full.").StatusBarHoldsTheReason);
        string page = File.ReadAllText(Path.Combine(ChargingPageRecoveryActionsTests.RepoRoot(), "src", "BatteryCarePortal.App", "Pages", "SettingsPage.xaml.cs"));
        Assert.Contains("StatusInfo.IsClosable = !crashNotice && !model.StatusBarHoldsTheReason;", page, StringComparison.Ordinal);
    }

    [Fact]
    public void The_hanging_check_is_not_said_twice()
    {
        SettingsPageStateModel model = Settings(hangs: true);
        Assert.Equal(Hangs, model.StatusKey);
        Assert.Null(model.BetaReasonLineKey());
        // With the status bar closed, or showing another sentence, the line is the only place that says it.
        Assert.Equal(Hangs, model.BetaReasonLineKey(statusBarClosed: true));
    }

    [Fact]
    public void The_hanging_check_is_said_under_the_switch_when_the_status_bar_has_something_else_to_say()
    {
        Assert.Equal(Hangs, Settings(hangs: true, loadError: "Refused.").BetaReasonLineKey());
        Assert.Equal(Hangs, Settings(hangs: true, saveError: "Disk full.").BetaReasonLineKey());
        SettingsPageStateModel crash = Settings(hangs: true, crash: Notice());
        Assert.True(crash.IsCrashNotice);
        Assert.Equal(Hangs, crash.BetaReasonLineKey());
    }

    [Theory]
    [InlineData(true, true, null)]
    [InlineData(false, true, "TrayFlyoutDisabledBusy")]
    [InlineData(false, false, "TrayFlyoutDisabledBusy")]
    [InlineData(true, false, "TrayFlyoutDisabledNotReadYet")]
    public void The_tray_names_why_it_holds_the_charge_controls_back(bool idle, bool readSinceWrite, string? key) =>
        Assert.Equal(key, TrayFlyoutStateModel.HeldReasonKey(idle, readSinceWrite));

    [Theory]
    [InlineData(true, true, null)]
    [InlineData(false, true, "TrayFlyoutStatusBusy")]
    [InlineData(false, false, "TrayFlyoutStatusBusy")]
    [InlineData(true, false, "TrayFlyoutStatusReading")]
    public void The_limit_tile_says_what_holds_the_controls_back(bool idle, bool readSinceWrite, string? key) =>
        Assert.Equal(key, TrayFlyoutStateModel.HeldTextKey(idle, readSinceWrite));

    [Fact]
    public void The_tray_panel_keeps_its_height_while_a_change_runs()
    {
        TrayFlyoutStateModel busy = Tray(limit: 80, gateAllowed: true, busy: true);
        Assert.False(busy.CanToggleLimit);
        Assert.Equal("TrayFlyoutDisabledBusy", busy.LimitDisabledReasonKey);
        Assert.Null(busy.LimitReasonLineKey);

        string panel = App("TrayFlyoutPanel.xaml.cs").ReplaceLineEndings("\n");
        // The tiles, the header and the grid stay as they are until the change has ended.
        int keeps = panel.IndexOf("if (_appliedWhileShown && view is { Kind: ChargeStatusKind.Writing })", StringComparison.Ordinal);
        Assert.InRange(keeps, 0, panel.IndexOf("HeaderText.Text = model.State", StringComparison.Ordinal));
        // The text that stands in for the tile's own gets that one's height.
        Assert.Contains("if (caption.ActualHeight > 0) caption.Height = caption.ActualHeight;", panel, StringComparison.Ordinal);
        string held = panel[panel.IndexOf("if (!idle || !_readSinceWrite)", StringComparison.Ordinal)..];
        held = held[..held.IndexOf("return;", StringComparison.Ordinal)];
        Assert.DoesNotContain("ShowLimitReason(", held, StringComparison.Ordinal);
        Assert.Contains("HoldLimitCaption(", held, StringComparison.Ordinal);
    }

    [Fact]
    public void The_tray_writes_a_reason_only_for_a_switch_that_is_shown_and_off()
    {
        TrayFlyoutStateModel on = Tray(limit: 80, gateAllowed: true);
        Assert.Null(on.LimitReasonLineKey);

        TrayFlyoutStateModel gated = Tray(limit: 80, gateAllowed: false);
        Assert.Equal("TrayFlyoutDisabledWriteGated", gated.LimitReasonLineKey);

        TrayFlyoutStateModel unreadable = Tray(limit: null, gateAllowed: true);
        Assert.False(unreadable.ShowLimitSwitch);
        Assert.Null(unreadable.LimitReasonLineKey);
    }

    private static TrayFlyoutStateModel Tray(int? limit, bool gateAllowed, bool busy = false) => TrayFlyoutStateModel.Build(
        new BatterySnapshot { Present = true }, new DeviceSupport { State = DeviceSupportState.Supported }, hasChargeControl: true,
        currentLimit: limit, gateAllowed: gateAllowed, canStartTopUp: false, canStopTopUp: false, heatSwitchOffered: false, isBusy: busy);

    /// <summary>
    /// Every tooltip set from code is listed here. A control that can be disabled may join only when its reason is also
    /// visible: on a tooltip host, in a line on the page, or in the status line of every state that disables it.
    /// </summary>
    [Theory]
    // control: only cleared, once; from then on the host around it has the tooltip.
    [InlineData("Pages/ChargingPage.xaml.cs", "SecondaryActionHost control")]
    [InlineData("Pages/HeatProtectionPage.xaml.cs", "")]
    [InlineData("Pages/HistoryPage.xaml.cs", "PrimaryActionButton")]
    [InlineData("Pages/OverviewPage.xaml.cs", "")]
    [InlineData("Pages/PowerFlowPage.xaml.cs", "")]
    // b: the small buttons of the language choice, never off.
    [InlineData("Pages/SettingsPage.xaml.cs", "b")]
    // The first four are never disabled. control: the limit switch (it has its own line) and the limit tile. caption: trimmed limit tile text.
    [InlineData("TrayFlyoutPanel.xaml.cs", "_readAgainButton _chooseLimitButton _makerStepsButton _checkAgainButton control caption caption")]
    public void No_new_reason_is_left_in_a_disabled_controls_own_tooltip(string file, string targets)
    {
        string source = App(file);
        Assert.Equal(targets.Split(' ', StringSplitOptions.RemoveEmptyEntries),
            Regex.Matches(source, @"ToolTipService\.SetToolTip\((\w+),").Select(m => m.Groups[1].Value));
    }

    [Fact]
    public void The_welcomes_recommended_button_says_why_it_is_off_on_the_step_it_is_shown_on()
    {
        Assert.Matches(@"<Border x:Name=""RecommendedButtonHost"" Background=""Transparent"">\s*<Button x:Name=""RecommendedButton""", App("WelcomePanel.xaml"));
        Assert.Contains("HostedButton.Apply(RecommendedButtonHost, RecommendedButton, state.ShowRecommendedButton, state.RecommendedButtonEnabled,",
            App("WelcomePanel.xaml.cs"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0, false, true, true, true, null)]
    [InlineData(0, true, true, true, false, "WelcomeRecommendedBusyTip")]
    [InlineData(1, false, false, true, false, "WelcomeRecommendedBlockedTip")]
    [InlineData(1, true, false, true, false, "WelcomeRecommendedBlockedTip")]
    [InlineData(2, false, true, false, true, null)]
    public void Welcome_recommended_button_state_and_disabled_reason_match_step_busy_and_saved_state(
        int stepIndex, bool isBusy, bool savedStateUsable, bool expectedShow, bool expectedEnabled, string? expectedReason)
    {
        FirstRunPlan plan = FirstRunLogic.For(DeviceSupportState.Supported, PowerPlanManagerStatus.None);
        var state = WelcomePanelStateModel.Evaluate(new WelcomePanelInput(
            Plan: plan,
            StepIndex: stepIndex,
            IsBusy: isBusy,
            LimitApplied: false,
            PreferredLimit: 80,
            StartupState: WelcomeStartupState.Disabled,
            HasChargeController: true,
            SavedStateUsable: savedStateUsable));

        Assert.Equal(expectedShow, state.ShowRecommendedButton);
        Assert.Equal(expectedEnabled, state.RecommendedButtonEnabled);
        Assert.Equal(expectedReason, state.RecommendedDisabledReasonKey);
    }

    [Fact]
    public void The_settings_reload_button_sits_in_a_tooltip_host()
    {
        string page = App("Pages/SettingsPage.xaml.cs");
        Assert.Contains("HostedButton.Apply(host, actionButton, visible: true, model.CanRunPrimaryAction, tip);", page, StringComparison.Ordinal);
        Assert.Contains("!model.CanRunPrimaryAction && model.PrimaryActionDisabledReasonKey is { } reason", page, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Refused.", false, SettingsPrimaryAction.ReloadSettings, true, null)]
    [InlineData("Refused.", true, SettingsPrimaryAction.ReloadSettings, false, "SettingsDisabledBusy")]
    [InlineData(null, false, SettingsPrimaryAction.None, false, null)]
    public void Settings_reload_button_reports_disabled_reason_when_busy_after_load_failure(
        string? loadError, bool isBusy, SettingsPrimaryAction expectedAction, bool expectedEnabled, string? expectedReason)
    {
        SettingsPageStateModel model = Settings(busy: isBusy, loadError: loadError);
        Assert.Equal(expectedAction, model.PrimaryAction);
        Assert.Equal(expectedEnabled, model.CanRunPrimaryAction);
        Assert.Equal(expectedReason, model.PrimaryActionDisabledReasonKey);
    }

    [Fact]
    public void The_beta_line_and_the_tray_line_can_be_selected()
    {
        Assert.Matches(@"x:Name=""BetaReasonText""[^>]*IsTextSelectionEnabled=""True""", App("Pages/SettingsPage.xaml"));
        Assert.Contains("_limitReasonText.IsTextSelectionEnabled = true;", App("TrayFlyoutPanel.xaml.cs"), StringComparison.Ordinal);
    }

    private static string App(string file) =>
        File.ReadAllText(Path.Combine(ChargingPageRecoveryActionsTests.RepoRoot(), "src", "BatteryCarePortal.App", file));
}
