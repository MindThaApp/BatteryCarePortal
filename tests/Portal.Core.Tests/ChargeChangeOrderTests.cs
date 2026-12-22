using Portal.Core.Battery;
using Xunit;

namespace Portal.Core.Tests;

/// <summary>
/// An older charge change never writes after a newer one: every user change is numbered on the click, and the controller
/// writes only while that number is still the newest, checked after it holds the write lock.
/// </summary>
public sealed class ChargeChangeOrderTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "bcp-order-test-" + Guid.NewGuid().ToString("N"));
    private readonly ChargeWriteLock _lock = new();

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); } catch { }
    }

    private (ChargeLimitController Controller, ChargeLimitControllerTests.BlockingBackend Backend) New()
    {
        var backend = new ChargeLimitControllerTests.BlockingBackend();
        backend.Release.SetResult();
        return (new ChargeLimitController(backend, new OriginalStateStore(_folder), new ChargeIntentStore(_folder), writeLock: _lock), backend);
    }

    [Fact]
    public async Task An_older_change_held_up_before_the_lock_is_refused_after_a_newer_one_wrote()
    {
        var (controller, backend) = New();
        long first = controller.IssueChange();   // click 1: its work has not started yet
        long second = controller.IssueChange();  // click 2

        Assert.True((await controller.SetLimitAsync(true, 70, change: second)).Succeeded);
        ChargeActionResult late = await controller.SetLimitAsync(true, 60, change: first);

        Assert.Equal(ChargeActionStatus.Superseded, late.Status);
        Assert.True(late.NotAttempted);
        Assert.Equal(1, backend.Writes);
        Assert.Equal(70, backend.Limit);
        Assert.Equal(70, controller.LoadIntent()!.Limit);
    }

    [Fact]
    public async Task Changes_that_run_in_click_order_both_write_and_the_newer_one_stays()
    {
        var (controller, backend) = New();
        long first = controller.IssueChange();
        Assert.True((await controller.SetLimitAsync(true, 60, change: first)).Succeeded);
        long second = controller.IssueChange();
        Assert.True((await controller.SetLimitAsync(true, 70, change: second)).Succeeded);

        Assert.Equal(2, backend.Writes);
        Assert.Equal(70, backend.Limit);
    }

    [Fact]
    public async Task The_number_is_checked_after_the_lock_is_taken()
    {
        var (controller, backend) = New();
        long first = controller.IssueChange();
        // A newer click lands exactly while the older change takes the lock.
        _lock.HeldChanged += held => { if (held && backend.Writes == 0) controller.IssueChange(); };

        ChargeActionResult result = await controller.SetLimitAsync(true, 60, change: first);

        Assert.Equal(ChargeActionStatus.Superseded, result.Status);
        Assert.Equal(0, backend.Writes);
    }

    [Fact]
    public async Task Every_user_action_refuses_an_older_number()
    {
        var (controller, backend) = New();
        long old = controller.IssueChange();
        controller.IssueChange();

        Assert.Equal(ChargeActionStatus.Superseded, (await controller.TurnOffWithoutOriginalsAsync(change: old)).Status);
        Assert.Equal(ChargeActionStatus.Superseded, (await controller.RestoreDefaultsAsync(change: old)).Status);
        Assert.Equal(ChargeActionStatus.Superseded, (await controller.StartTopUpAsync(TimeSpan.FromHours(1), change: old)).Status);
        Assert.Equal(ChargeActionStatus.Superseded, (await controller.EndTopUpAsync(change: old)).Status);
        Assert.Equal(ChargeActionStatus.Superseded, controller.ResetAppState(change: old).Status);
        Assert.Equal(ChargeActionStatus.Superseded, controller.KeepFirmwareValue(change: old).Status);
        Assert.Equal(0, backend.Writes);
    }

    [Fact]
    public async Task Unattended_work_without_a_number_is_not_refused()
    {
        var (controller, backend) = New();
        controller.IssueChange();

        Assert.True((await controller.SetLimitAsync(true, 70)).Succeeded);
        Assert.Equal(1, backend.Writes);
    }
}
