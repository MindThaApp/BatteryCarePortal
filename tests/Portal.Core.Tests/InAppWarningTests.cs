using Portal.Core.Battery;
using Xunit;

namespace Portal.Core.Tests;

/// <summary>Warnings about the charge or the battery's health show inside the app whatever the notification settings say.</summary>
public sealed class InAppWarningTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 22, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Unplug_and_a_top_up_ended_by_heat_are_warnings_the_rest_are_not()
    {
        Assert.True(new BatteryToast(BatteryToastKind.Unplug, 80, 80).IsWarning);
        Assert.True(new BatteryToast(BatteryToastKind.TopUpFinished, 70, 80) { TooHot = true }.IsWarning);
        Assert.False(new BatteryToast(BatteryToastKind.TopUpFinished, 100, 80) { Full = true }.IsWarning);
        Assert.False(new BatteryToast(BatteryToastKind.LimitReached, 80, 80).IsWarning);
        Assert.False(new BatteryToast(BatteryToastKind.PlugIn, 20, 20).IsWarning);
    }

    [Fact]
    public void The_unplug_warning_is_due_with_its_notification_off_and_shows_only_in_the_app()
    {
        var settings = new BatterySettings().Normalize();
        settings.NotifyWhenLimitReached = false;
        var planner = new BatteryToastPlanner();
        planner.Evaluate(new BatteryToastInput { Percent = 75, OnAc = true, Charging = true, UnplugAt = 80 }, settings, T0);

        BatteryToast toast = Assert.Single(planner.Evaluate(new BatteryToastInput { Percent = 80, OnAc = true, Charging = true, UnplugAt = 80 }, settings, T0.AddMinutes(1)));

        Assert.Equal(BatteryToastKind.Unplug, toast.Kind);
        Assert.False(toast.ShowsNotification);
    }

    [Fact]
    public void The_unplug_warning_with_its_notification_on_shows_a_notification_too()
    {
        var settings = new BatterySettings().Normalize();
        var planner = new BatteryToastPlanner();
        planner.Evaluate(new BatteryToastInput { Percent = 75, OnAc = true, Charging = true, UnplugAt = 80 }, settings, T0);

        BatteryToast toast = Assert.Single(planner.Evaluate(new BatteryToastInput { Percent = 80, OnAc = true, Charging = true, UnplugAt = 80 }, settings, T0.AddMinutes(1)));

        Assert.True(toast.ShowsNotification);
    }

    [Fact]
    public void A_top_up_ended_by_heat_is_due_with_its_notification_off_and_shows_only_in_the_app()
    {
        var settings = new BatterySettings().Normalize();
        settings.NotifyTopUpFinished = false;
        var ended = new TopUpCheckResult(TopUpEndReason.TooHot, new ChargeActionResult(ChargeActionStatus.Applied, ""), 80);

        BatteryToast? toast = new BatteryToastPlanner().TopUpEnded(ended, 70, settings, T0);

        Assert.NotNull(toast);
        Assert.True(toast!.TooHot);
        Assert.False(toast.ShowsNotification);
    }

    [Fact]
    public void Information_with_its_notification_off_stays_off()
    {
        var settings = new BatterySettings().Normalize();
        settings.NotifyTopUpFinished = false;
        settings.NotifyWhenLimitReached = false;
        var planner = new BatteryToastPlanner();
        var full = new TopUpCheckResult(TopUpEndReason.Full, new ChargeActionResult(ChargeActionStatus.Applied, ""), 80);
        Assert.Null(planner.TopUpEnded(full, 100, settings, T0));

        planner.Evaluate(new BatteryToastInput { Percent = 70, OnAc = true, Charging = true, HoldLimit = 80 }, settings, T0);
        Assert.Empty(planner.Evaluate(new BatteryToastInput { Percent = 80, OnAc = true, Charging = false, HoldLimit = 80 }, settings, T0.AddMinutes(1)));
    }
}
