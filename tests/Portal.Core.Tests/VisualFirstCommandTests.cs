using Portal.Core.Services;
using Xunit;

namespace Portal.Core.Tests;

public sealed class VisualFirstCommandTests
{
    [Fact]
    public async Task ExecuteAsync_AppliesVisualStateBeforeAsyncWorkCompletes()
    {
        var runner = new VisualFirstRunner();
        var tcs = new TaskCompletionSource<string>();
        bool visual = false;
        bool rolledBack = false;

        Task<VisualCommandOutcome<bool, string>> task = runner.ExecuteAsync(
            previousState: false,
            optimisticState: true,
            applyVisual: v => visual = v,
            workAsync: () => tcs.Task,
            isSuccess: r => r == "ok",
            rollbackVisual: v =>
            {
                rolledBack = true;
                visual = v;
            });

        // Visual feedback must already be applied synchronously before work finishes.
        Assert.True(visual);
        Assert.True(runner.IsBusy);
        Assert.Equal(VisualCommandPhase.Running, runner.Phase);
        Assert.False(rolledBack);

        tcs.SetResult("ok");
        VisualCommandOutcome<bool, string> outcome = await task;

        Assert.True(outcome.Succeeded);
        Assert.False(outcome.RolledBack);
        Assert.False(outcome.WasBusy);
        Assert.Equal("ok", outcome.Result);
        Assert.True(visual);
        Assert.False(runner.IsBusy);
        Assert.Equal(VisualCommandPhase.Succeeded, runner.Phase);
    }

    [Fact]
    public async Task ExecuteAsync_RollsBackVisualStateWhenWorkReturnsFailure()
    {
        var runner = new VisualFirstRunner();
        int displayedThreshold = 42;
        var phases = new List<VisualCommandPhase>();
        runner.PhaseChanged += phases.Add;

        VisualCommandOutcome<int, bool> outcome = await runner.ExecuteAsync(
            previousState: 42,
            optimisticState: 44,
            applyVisual: v => displayedThreshold = v,
            workAsync: () => Task.FromResult(false),
            isSuccess: ok => ok,
            rollbackVisual: v => displayedThreshold = v);

        Assert.False(outcome.Succeeded);
        Assert.True(outcome.RolledBack);
        Assert.False(outcome.WasBusy);
        Assert.Equal(42, outcome.PreviousState);
        Assert.Equal(44, outcome.AttemptedState);
        Assert.Equal(42, displayedThreshold);
        Assert.False(runner.IsBusy);
        Assert.Equal(new[] { VisualCommandPhase.Running, VisualCommandPhase.RolledBack }, phases);
    }

    [Fact]
    public async Task ExecuteAsync_RollsBackVisualStateWhenWorkThrows()
    {
        var runner = new VisualFirstRunner();
        bool switchOn = false;

        VisualCommandOutcome<bool, string> outcome = await runner.ExecuteAsync(
            previousState: false,
            optimisticState: true,
            applyVisual: v => switchOn = v,
            workAsync: () => Task.FromException<string>(new InvalidOperationException("write failed")),
            isSuccess: _ => true,
            rollbackVisual: v => switchOn = v);

        Assert.False(outcome.Succeeded);
        Assert.True(outcome.RolledBack);
        Assert.False(switchOn);
        Assert.IsType<InvalidOperationException>(outcome.Error);
        Assert.False(runner.IsBusy);
        Assert.Equal(VisualCommandPhase.RolledBack, runner.Phase);
    }

    [Fact]
    public async Task ExecuteAsync_RejectsReentrantCallWhileBusy()
    {
        var runner = new VisualFirstRunner();
        var tcs = new TaskCompletionSource<bool>();
        int applyCount = 0;
        int workCount = 0;
        int rollbackCount = 0;

        Task<VisualCommandOutcome<bool, bool>> first = runner.ExecuteAsync(
            previousState: false,
            optimisticState: true,
            applyVisual: _ => applyCount++,
            workAsync: () =>
            {
                workCount++;
                return tcs.Task;
            },
            isSuccess: ok => ok,
            rollbackVisual: _ => rollbackCount++);

        VisualCommandOutcome<bool, bool> second = await runner.ExecuteAsync(
            previousState: true,
            optimisticState: false,
            applyVisual: _ => applyCount++,
            workAsync: () =>
            {
                workCount++;
                return Task.FromResult(true);
            },
            isSuccess: ok => ok,
            rollbackVisual: _ => rollbackCount++);

        Assert.True(second.WasBusy);
        Assert.False(second.Succeeded);
        Assert.False(second.RolledBack);
        Assert.Equal(1, applyCount);
        Assert.Equal(1, workCount);
        Assert.Equal(0, rollbackCount);

        tcs.SetResult(true);
        VisualCommandOutcome<bool, bool> firstOutcome = await first;
        Assert.True(firstOutcome.Succeeded);
        Assert.False(runner.IsBusy);
    }

    [Fact]
    public async Task ExecuteAsync_VoidOverload_AppliesVisualFirstAndRollsBackOnException()
    {
        var runner = new VisualFirstRunner();
        double threshold = 40.0;

        VisualCommandOutcome<double, bool> outcome = await runner.ExecuteAsync(
            previousState: 40.0,
            optimisticState: 42.0,
            applyVisual: v => threshold = v,
            workAsync: () => Task.FromException(new IOException("disk full")),
            rollbackVisual: v => threshold = v);

        Assert.False(outcome.Succeeded);
        Assert.True(outcome.RolledBack);
        Assert.Equal(40.0, threshold);
        Assert.IsType<IOException>(outcome.Error);
    }
}
