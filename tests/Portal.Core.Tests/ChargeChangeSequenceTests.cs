using Portal.Core.Battery;
using Xunit;

namespace Portal.Core.Tests;

/// <summary>
/// The Charging page's step order, with a fake write lock, reads that finish when the test says, and a fake page thread
/// (a dispatcher queue the test runs). Each test fails for one wrong order: the busy state read before the reads, an older
/// refresh applied over a newer one, a refresh asked for before the change is finished, a late change touching a newer one.
/// </summary>
public sealed class ChargeChangeSequenceTests
{
    private sealed class ManualTime : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
        public override long GetTimestamp() => Now.UtcTicks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    }

    /// <summary>The page's thread: posted work runs only when the test runs the queue.</summary>
    private sealed class ManualDispatcher : SynchronizationContext
    {
        private readonly Queue<(SendOrPostCallback Callback, object? State)> _queue = new();
        public override void Post(SendOrPostCallback d, object? state) => _queue.Enqueue((d, state));
        public override void Send(SendOrPostCallback d, object? state) => d(state);

        public void RunAll()
        {
            SynchronizationContext? previous = Current;
            SetSynchronizationContext(this);
            try
            {
                while (_queue.TryDequeue(out var item)) item.Callback(item.State);
            }
            finally { SetSynchronizationContext(previous); }
        }

        public void Run(Action action) => Post(_ => action(), null);
    }

    /// <summary>A page: records what it showed; a notification starts a refresh, as the subscribed page does.</summary>
    private sealed class Page : IChargeChangeHost
    {
        private readonly ChargeChangeSequence _sequence;
        public readonly List<TaskCompletionSource<string>> Reads = new();
        public readonly List<(string Reads, ChargeChangeView View)> Applied = new();
        public readonly List<ChargeChangeView> Presented = new();
        public readonly List<ChargeActionResult?> Completions = new();
        public bool RefreshOnNotify { get; set; } = true;
        public bool ReadsAnswerAtOnce { get; set; }

        public Page(ChargeChangeSequence sequence) => _sequence = sequence;

        public void Refresh(string name)
        {
            var read = new TaskCompletionSource<string>();
            Reads.Add(read);
            if (ReadsAnswerAtOnce) read.SetResult(name);
            _ = _sequence.RefreshAsync(() => read.Task, (reads, view) => Applied.Add((reads, view)));
        }

        public void Present() => Presented.Add(_sequence.Evaluate());
        public void Completed(ChargeActionResult? result) => Completions.Add(result);
        public void NotifyChanged() { if (RefreshOnNotify) Refresh("after change"); }
    }

    private static readonly ChargeActionResult Applied = new(ChargeActionStatus.Applied, "Applied (simulated).");

    private readonly ManualDispatcher _ui = new();
    private readonly ManualTime _time = new();
    private bool _held;
    private long _lockChanges;
    private readonly ChargeChangeSequence _sequence;
    private readonly Page _page;

    /// <summary>The fake write lock: every take and release counts, as on the real lock.</summary>
    private bool _lockHeld
    {
        get => _held;
        set { if (_held != value) _lockChanges++; _held = value; }
    }

    public ChargeChangeSequenceTests()
    {
        _sequence = new ChargeChangeSequence(new ChargeChangeTracker(_time), () => _lockHeld ? TimeSpan.Zero : null, () => _lockChanges);
        _page = new Page(_sequence);
    }

    private TaskCompletionSource<ChargeActionResult> StartChange()
    {
        var write = new TaskCompletionSource<ChargeActionResult>();
        _ui.Run(() => _ = _sequence.RunAsync(() => write.Task, _page));
        _ui.RunAll();
        return write;
    }

    /// <summary>Mutation: the busy state captured before the reads (the old page). The refresh started while busy and is still the newest when its reads finish.</summary>
    [Fact]
    public void A_refresh_reads_the_busy_state_when_it_applies_not_when_it_starts()
    {
        _page.RefreshOnNotify = false;
        TaskCompletionSource<ChargeActionResult> write = StartChange();
        _ui.Run(() => _page.Refresh("while busy"));
        _ui.RunAll();

        write.SetResult(Applied);
        _ui.RunAll();
        _page.Reads[0].SetResult("while busy");
        _ui.RunAll();

        var (reads, view) = Assert.Single(_page.Applied);
        Assert.Equal("while busy", reads);
        Assert.False(view.Busy);
        Assert.Equal(ChargeChangeOutcome.Result, view.Outcome);
    }

    /// <summary>
    /// Mutation: no newest-refresh check. The walk's stuck state: the lock's release queues a refresh before the change's
    /// own continuation; that refresh's reads finish after the refresh that followed the result.
    /// </summary>
    [Fact]
    public void A_refresh_queued_by_the_lock_release_never_applies_over_the_newer_one()
    {
        _lockHeld = true;
        TaskCompletionSource<ChargeActionResult> write = StartChange();

        _lockHeld = false;
        _ui.Run(() => _page.Refresh("lock released"));   // queued first, as the release event is
        write.SetResult(Applied);                          // the change's continuation is queued after it
        _ui.RunAll();
        Assert.Equal(2, _page.Reads.Count);

        _page.Reads[1].SetResult("after change");
        _ui.RunAll();
        _page.Reads[0].SetResult("lock released");
        _ui.RunAll();

        // Both reads started after the write let go, so both may show; the newer one is applied last.
        Assert.Equal("after change", _page.Applied[^1].Reads);
        Assert.All(_page.Applied, a =>
        {
            Assert.False(a.View.Busy);
            Assert.Equal(ChargeChangeOutcome.Result, a.View.Outcome);
        });
    }

    /// <summary>Mutation: views asked to read again before the change is finished. A read that answers at once then shows "Changing" for good.</summary>
    [Fact]
    public void The_change_is_finished_before_any_view_reads_again()
    {
        _page.ReadsAnswerAtOnce = true;
        TaskCompletionSource<ChargeActionResult> write = StartChange();

        write.SetResult(Applied);
        _ui.RunAll();

        var (_, view) = Assert.Single(_page.Applied);
        Assert.False(view.Busy);
        Assert.Equal(ChargeChangeOutcome.Result, view.Outcome);
        Assert.False(_page.Presented[^1].Busy);
    }

    /// <summary>Mutation: a late change completes the page's state of a newer one (switch rollback, value edit, last action).</summary>
    [Fact]
    public void A_change_that_answers_after_its_timeout_never_touches_a_newer_change()
    {
        TaskCompletionSource<ChargeActionResult> first = StartChange();
        _time.Now += ChargeChangeTracker.Timeout + TimeSpan.FromSeconds(1);
        TaskCompletionSource<ChargeActionResult> second = StartChange();

        first.SetResult(new ChargeActionResult(ChargeActionStatus.Failed, "late"));
        _ui.RunAll();

        Assert.Empty(_page.Completions);
        ChargeChangeView now = _sequence.Evaluate();
        Assert.True(now.Busy);
        Assert.Equal(ChargeChangeTracker.Timeout, now.RecheckIn);

        second.SetResult(Applied);
        _ui.RunAll();
        Assert.Same(Applied, Assert.Single(_page.Completions));
    }

    [Fact]
    public void A_second_change_does_not_start_while_one_runs()
    {
        StartChange();
        bool started = false;
        _ui.Run(() => _ = _sequence.RunAsync(() => { started = true; return Task.FromResult(Applied); }, _page));
        _ui.RunAll();

        Assert.False(started);
    }

    [Fact]
    public void An_exception_ends_busy_with_its_message()
    {
        _page.RefreshOnNotify = false;
        _ui.Run(() => _ = _sequence.RunAsync(() => Task.FromException<ChargeActionResult>(new IOException("The helper stopped.")), _page));
        _ui.RunAll();

        ChargeChangeView view = _page.Presented[^1];
        Assert.False(view.Busy);
        Assert.Equal(ChargeChangeOutcome.Error, view.Outcome);
        Assert.Equal("The helper stopped.", view.Error);
        Assert.Null(Assert.Single(_page.Completions));
    }
}
