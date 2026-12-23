using Portal.Core.Tray;
using Xunit;

namespace Portal.Core.Tests;

/// <summary>
/// The flyout reads the laptop once at a time. While a device check has not answered it reads nothing, so that state shows
/// although an earlier read is stuck, and the stuck read's late result does not replace it.
/// </summary>
public class TrayRefreshGateTests
{
    [Fact]
    public void One_read_of_the_laptop_at_a_time_and_a_request_meanwhile_runs_afterwards()
    {
        var gate = new TrayRefreshGate();
        TrayRefreshGate.Ticket first = gate.Start(checkHangs: false)!.Value;
        Assert.True(first.ReadsLaptop);
        Assert.Null(gate.Start(false));
        Assert.Null(gate.Start(false));
        Assert.True(gate.TryApply(first, checkHangsNow: false));
        Assert.True(gate.End(first, checkHangsNow: false, askAgain: false));

        TrayRefreshGate.Ticket second = gate.Start(false)!.Value;
        Assert.True(gate.TryApply(second, false));
        Assert.False(gate.End(second, false, false));
    }

    [Fact]
    public void The_hanging_check_shows_beside_a_stuck_read_whose_late_result_is_dropped()
    {
        var gate = new TrayRefreshGate();
        TrayRefreshGate.Ticket stuck = gate.Start(false)!.Value;
        for (int i = 0; i < 3; i++)
        {
            TrayRefreshGate.Ticket hang = gate.Start(checkHangs: true)!.Value;
            Assert.False(hang.ReadsLaptop);
            Assert.True(gate.TryApply(hang, true));
            // It never asks for itself again, and it does not free the stuck read's place.
            Assert.False(gate.End(hang, true, false));
        }
        Assert.Null(gate.Start(false));
        Assert.False(gate.TryApply(stuck, checkHangsNow: true));
    }

    [Fact]
    public void A_refresh_asked_for_after_the_hang_is_not_lost()
    {
        var gate = new TrayRefreshGate();
        TrayRefreshGate.Ticket stuck = gate.Start(false)!.Value;
        TrayRefreshGate.Ticket hang = gate.Start(true)!.Value;
        Assert.True(gate.TryApply(hang, true));
        gate.End(hang, true, false);

        // The check ended; the read is still out, so nothing new is started yet.
        Assert.Null(gate.Start(false));
        Assert.False(gate.TryApply(stuck, false));
        Assert.True(gate.End(stuck, false, false));
        TrayRefreshGate.Ticket next = gate.Start(false)!.Value;
        Assert.True(gate.TryApply(next, false));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_result_from_before_the_check_changed_is_dropped_and_read_again(bool hangsAtStart)
    {
        var gate = new TrayRefreshGate();
        TrayRefreshGate.Ticket ticket = gate.Start(hangsAtStart)!.Value;
        Assert.False(gate.TryApply(ticket, !hangsAtStart));
        Assert.True(gate.End(ticket, !hangsAtStart, false));
    }

    [Fact]
    public void The_flyout_uses_the_gate_and_only_a_read_of_the_laptop_turns_its_controls_on()
    {
        string panel = File.ReadAllText(Path.Combine(ChargingPageRecoveryActionsTests.RepoRoot(), "src", "BatteryCarePortal.App", "TrayFlyoutPanel.xaml.cs"));
        string refresh = AccentThemeResourcesTests.Method(panel, "public async void Refresh()");
        Assert.Contains("_refreshGate.Start(checkHangs)", refresh, StringComparison.Ordinal);
        Assert.Contains("if (!_refreshGate.TryApply(ticket, AppServices.CheckNotAnswered)) return;", refresh, StringComparison.Ordinal);
        Assert.Contains("_refreshGate.End(ticket, AppServices.CheckNotAnswered, busyChanged)", refresh, StringComparison.Ordinal);
        Assert.Contains("_readSinceWrite = ticket.ReadsLaptop && TrayReadRule.ReadAfterWrite(", refresh, StringComparison.Ordinal);
        // A dropped result changes nothing on screen.
        Assert.True(refresh.IndexOf("TryApply(", StringComparison.Ordinal) < refresh.IndexOf("_readSinceWrite =", StringComparison.Ordinal));
        Assert.True(refresh.IndexOf("TryApply(", StringComparison.Ordinal) < refresh.IndexOf("_gateAllowed =", StringComparison.Ordinal));
    }
}
