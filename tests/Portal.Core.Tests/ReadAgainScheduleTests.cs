using Portal.Core.Tray;
using Xunit;

namespace Portal.Core.Tests;

/// <summary>The tray's own repeat of a failed read: 30 s, 60 s, 2 min, then every 5 min; short again after a read that worked.</summary>
public sealed class ReadAgainScheduleTests
{
    private static readonly double[] Pauses = { 30, 60, 120, 300, 300, 300 };

    [Fact]
    public void The_pauses_grow_to_five_minutes_and_start_again_after_a_success()
    {
        var schedule = new ReadAgainSchedule();
        for (int round = 0; round < 2; round++)
        {
            foreach (double seconds in Pauses)
            {
                Assert.Equal(TimeSpan.FromSeconds(seconds), schedule.ReadFailed());
                Assert.True(schedule.Fired());
            }
            schedule.ReadWorked();
        }
    }

    /// <summary>Red before the fix: every failed read in between (a battery change) started the running 30 s timer from zero again.</summary>
    [Fact]
    public void Failed_reads_in_between_neither_postpone_the_timer_nor_make_the_pauses_longer()
    {
        var schedule = new ReadAgainSchedule();
        Assert.Equal(TimeSpan.FromSeconds(30), schedule.ReadFailed());
        for (int i = 0; i < 10; i++) Assert.Null(schedule.ReadFailed());
        Assert.True(schedule.Fired());
        Assert.Equal(TimeSpan.FromSeconds(60), schedule.ReadFailed());
    }

    [Fact]
    public void Nothing_is_scheduled_or_read_after_the_app_closed()
    {
        var schedule = new ReadAgainSchedule();
        schedule.ReadFailed();
        schedule.Close();
        Assert.False(schedule.Fired());
        Assert.Null(schedule.ReadFailed());
        schedule.ReadWorked();
        Assert.Null(schedule.ReadFailed());
    }

    [Fact]
    public void The_tray_uses_the_schedule_with_one_timer_and_stops_it_on_exit()
    {
        string app = File.ReadAllText(Path.Combine(ChargingPageRecoveryActionsTests.RepoRoot(), "src", "BatteryCarePortal.App", "App.xaml.cs"));
        Assert.DoesNotContain("FromSeconds(30)", app, StringComparison.Ordinal);
        Assert.Contains("_readAgainSchedule.ReadFailed() is not TimeSpan pause", app, StringComparison.Ordinal);
        Assert.Contains("if (_readAgainSchedule.Fired()) UpdateTray();", app, StringComparison.Ordinal);
        string exit = AccentThemeResourcesTests.Method(app, "public void ExitApplication(");
        Assert.Contains("_readAgainSchedule.Close();", exit, StringComparison.Ordinal);
        Assert.Contains("_readAgain?.Stop();", exit, StringComparison.Ordinal);
    }
}
