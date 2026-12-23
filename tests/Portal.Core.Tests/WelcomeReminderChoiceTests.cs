using Portal.Core.Battery;
using Xunit;

namespace Portal.Core.Tests;

/// <summary>The welcome never turns on a reminder, or Start with Windows, that the user has switched off.</summary>
public sealed class WelcomeReminderChoiceTests
{
    private static readonly ReminderSwitches AllOn = new(true, true, true);
    private static readonly ReminderSwitches AllOff = new(false, false, false);
    private static readonly ReminderSwitches Mixed = new(false, true, false);

    [Fact]
    public void An_untouched_first_start_shows_the_reminders_on_and_leaves_the_defaults()
    {
        var settings = new BatterySettings();
        WelcomeReminderChoice reminders = WelcomeReminderChoice.From(settings);

        Assert.True(reminders.IsOn);
        Assert.Null(reminders.ToSave);
        Assert.Equal(AllOn, new ReminderSwitches(settings.NotifyWhenLimitReached, settings.NotifyPlugIn, settings.NotifyTopUpFinished));
    }

    /// <summary>The recommended settings save <see cref="WelcomeReminderChoice.ToSave"/>, as every click does.</summary>
    [Fact]
    public void Off_then_recommended_stays_off()
    {
        WelcomeReminderChoice reminders = WelcomeReminderChoice.From(new BatterySettings());
        reminders.Switch(false);

        Assert.False(reminders.IsOn);
        Assert.Equal(AllOff, reminders.ToSave);
    }

    [Fact]
    public void On_then_recommended_stays_on()
    {
        WelcomeReminderChoice reminders = WelcomeReminderChoice.From(new BatterySettings());
        reminders.Switch(false);
        reminders.Switch(true);

        Assert.True(reminders.IsOn);
        Assert.Equal(AllOn, reminders.ToSave);
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(false, true, false)]
    [InlineData(false, false, false)]
    public void Shown_again_and_untouched_it_shows_what_is_stored_and_saves_nothing(bool limit, bool plugIn, bool topUp)
    {
        WelcomeReminderChoice reminders = WelcomeReminderChoice.From(
            new BatterySettings { NotifyWhenLimitReached = limit, NotifyPlugIn = plugIn, NotifyTopUpFinished = topUp });

        Assert.Equal(limit || plugIn || topUp, reminders.IsOn);
        Assert.Null(reminders.ToSave);
    }

    [Fact]
    public void Shown_again_a_change_is_saved_both_ways()
    {
        var off = new WelcomeReminderChoice(AllOn);
        off.Switch(false);
        Assert.Equal(AllOff, off.ToSave);

        var on = new WelcomeReminderChoice(AllOff);
        on.Switch(true);
        Assert.Equal(AllOn, on.ToSave);
    }

    [Fact]
    public void Off_and_on_again_does_not_turn_on_a_reminder_that_was_off()
    {
        var reminders = new WelcomeReminderChoice(Mixed);
        reminders.Switch(false);
        reminders.Switch(true);

        Assert.Equal(Mixed, reminders.ToSave);
    }

    // ---- Start with Windows -------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(false, false, true, WelcomeStartupState.Enabled, true)]
    [InlineData(false, false, true, WelcomeStartupState.EnabledByPolicy, true)]
    [InlineData(false, true, true, WelcomeStartupState.Enabled, false)]
    [InlineData(true, false, true, WelcomeStartupState.Enabled, false)]
    [InlineData(false, false, false, WelcomeStartupState.Enabled, false)]
    [InlineData(false, false, true, WelcomeStartupState.Disabled, false)]
    [InlineData(false, false, true, WelcomeStartupState.DisabledByUser, false)]
    [InlineData(false, false, true, WelcomeStartupState.Unavailable, false)]
    public void Start_with_windows_is_turned_off_only_by_a_click_while_it_is_on(
        bool isLoading, bool switchIsOn, bool switchIsEnabled, WelcomeStartupState state, bool expected)
    {
        Assert.Equal(expected, WelcomePanelStateModel.CanToggleStartupOff(isLoading, switchIsOn, switchIsEnabled, state));
        Assert.False(WelcomePanelStateModel.CanToggleStartupOff(isLoading, switchIsOn, switchIsEnabled, state, checkRun: true));
    }

    // ---- the panel ----------------------------------------------------------------------------------------------------

    /// <summary>The panel can't run here: it leaves the choice to the class above and sets no switch for the recommended settings.</summary>
    [Fact]
    public void The_recommended_button_touches_no_switch()
    {
        string source = File.ReadAllText(Path.Combine(ChargingPageRecoveryActionsTests.RepoRoot(), "src", "BatteryCarePortal.App", "WelcomePanel.xaml.cs"));
        int start = source.IndexOf("private void OnRecommended(", StringComparison.Ordinal);
        int end = source.IndexOf("private void SetCrashTickQuietly(", StringComparison.Ordinal);

        Assert.InRange(start, 0, end);
        Assert.DoesNotContain(".IsOn =", source[start..end], StringComparison.Ordinal);
        Assert.Contains("SaveNotifications();", source[start..end], StringComparison.Ordinal);
        Assert.Contains("if (_reminders?.ToSave is not { } wanted) return;", source, StringComparison.Ordinal);
        Assert.Contains("NotifySwitch.IsOn = _reminders.IsOn;", source, StringComparison.Ordinal);
    }
}
