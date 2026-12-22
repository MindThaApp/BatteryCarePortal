using Portal.Core.Battery;
using Xunit;

namespace Portal.Core.Tests;

/// <summary>
/// "Not answered" is timed from when the write took the laptop's write lock, not from when a page first saw it held:
/// a page opened late, a reopened page and a second write right after the first are all timed right.
/// </summary>
public sealed class WriteLockAgeTests
{
    private sealed class ManualTime : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
        public override long GetTimestamp() => Now.UtcTicks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    }

    private readonly ManualTime _time = new();

    [Fact]
    public void The_lock_knows_how_long_it_has_been_held_and_forgets_it_when_freed()
    {
        var writeLock = new ChargeWriteLock(_time);
        Assert.Null(writeLock.HeldFor);

        Assert.True(writeLock.TryEnter());
        _time.Now += TimeSpan.FromSeconds(42);
        Assert.Equal(TimeSpan.FromSeconds(42), writeLock.HeldFor);

        writeLock.Exit();
        Assert.Null(writeLock.HeldFor);
    }

    /// <summary>
    /// Red before the fix (no count; only the dispatcher-delivered event). Mutation red: drop either increment. The count
    /// has changed by the time anyone hears of a take or release, also a handler on the taking thread.
    /// </summary>
    [Fact]
    public async Task The_lock_counts_every_take_and_release_at_once()
    {
        var writeLock = new ChargeWriteLock(_time);
        var seen = new List<long>();
        writeLock.HeldChanged += _ => seen.Add(writeLock.Changes);

        Assert.True(writeLock.TryEnter());
        writeLock.Exit();
        await writeLock.EnterAsync();
        writeLock.Exit();

        Assert.Equal(new long[] { 1, 2, 3, 4 }, seen);
    }

    public enum During { Nothing, TakeAndRelease, TakeOnly, HeldAtStart }

    /// <summary>Red before the fix: only the end state was looked at. Mutation red: drop the start check or the count.</summary>
    [Theory]
    [InlineData(During.Nothing, true)]
    [InlineData(During.TakeAndRelease, false)]
    [InlineData(During.TakeOnly, false)]
    [InlineData(During.HeldAtStart, false)]
    public void A_read_ran_while_nothing_wrote_only_when_the_lock_was_free_at_both_ends_and_untouched(During during, bool clean)
    {
        var writeLock = new ChargeWriteLock(_time);
        if (during == During.HeldAtStart) Assert.True(writeLock.TryEnter());
        ChargeReadWindow read = writeLock.BeginRead();
        if (during == During.HeldAtStart) writeLock.Exit();
        if (during is During.TakeAndRelease or During.TakeOnly) Assert.True(writeLock.TryEnter());
        if (during == During.TakeAndRelease) writeLock.Exit();

        Assert.Equal(clean, read.RanWhileNothingWrote());
    }

    [Fact]
    public void A_write_first_seen_at_sixty_seconds_of_lock_age_is_not_answered_at_once()
    {
        var tracker = new ChargeChangeTracker(_time);

        ChargeChangeView view = tracker.Evaluate(lockHeldFor: ChargeChangeTracker.Timeout);

        Assert.True(view.NotAnswered);
        Assert.False(view.Busy);
    }

    [Fact]
    public void Reopening_the_page_keeps_the_age_of_the_write()
    {
        var writeLock = new ChargeWriteLock(_time);
        writeLock.TryEnter();
        Assert.True(new ChargeChangeTracker(_time).Evaluate(writeLock.HeldFor).Busy);

        _time.Now += TimeSpan.FromSeconds(40);
        var reopened = new ChargeChangeTracker(_time);
        ChargeChangeView view = reopened.Evaluate(writeLock.HeldFor);
        Assert.True(view.Busy);
        Assert.Equal(TimeSpan.FromSeconds(20), view.RecheckIn);

        _time.Now += TimeSpan.FromSeconds(20);
        Assert.True(reopened.Evaluate(writeLock.HeldFor).NotAnswered);
    }

    [Fact]
    public void Two_back_to_back_writes_are_timed_separately()
    {
        var writeLock = new ChargeWriteLock(_time);
        var tracker = new ChargeChangeTracker(_time);
        writeLock.TryEnter();
        Assert.True(tracker.Evaluate(writeLock.HeldFor).Busy);

        // The first write ends and the next one takes the lock before the page looks again.
        _time.Now += TimeSpan.FromSeconds(50);
        writeLock.Exit();
        writeLock.TryEnter();
        _time.Now += TimeSpan.FromSeconds(20);

        ChargeChangeView view = tracker.Evaluate(writeLock.HeldFor);
        Assert.Equal(TimeSpan.FromSeconds(20), writeLock.HeldFor);
        Assert.True(view.Busy);
        Assert.False(view.NotAnswered);
        Assert.Equal(TimeSpan.FromSeconds(40), view.RecheckIn);
    }

    /// <summary>The recheck timer and Check again show the state before any read: the reads of a laptop that does not answer may hang too.</summary>
    [Fact]
    public void A_recheck_shows_not_answered_before_its_reads_even_when_the_reads_hang()
    {
        TimeSpan? age = ChargeChangeTracker.Timeout + TimeSpan.FromSeconds(1);
        var shown = new List<ChargeChangeView>();
        var sequence = new ChargeChangeSequence(new ChargeChangeTracker(_time), () => age, () => 0, shown.Add);
        var applied = new List<ChargeChangeView>();
        var reads = new TaskCompletionSource<int>();

        Task<bool> refresh = sequence.RefreshAsync(() => reads.Task, (_, view) => applied.Add(view));

        Assert.False(refresh.IsCompleted);
        Assert.True(Assert.Single(shown).NotAnswered);
        Assert.Empty(applied);
    }

    [Fact]
    public void The_check_run_start_file_takes_never_with_hanging_reads()
    {
        CheckRunStart start = CheckRunStart.Parse("""{"Version":1,"WriteAnswer":"never-reads-hang"}""");

        Assert.True(start.FromFile);
        Assert.Equal(FakeWriteAnswer.NeverReadsHang, start.WriteAnswer);
    }

    [Fact]
    public void The_check_run_start_file_can_end_the_hang_after_a_set_time()
    {
        CheckRunStart start = CheckRunStart.Parse("""{"Version":1,"WriteAnswer":"never-reads-hang","HangEndsAfterSeconds":75}""");

        Assert.True(start.FromFile);
        Assert.Equal(TimeSpan.FromSeconds(75), start.HangEndsAfter);
        Assert.False(CheckRunStart.Parse("""{"Version":1,"WriteAnswer":"never-reads-hang","HangEndsAfterSeconds":0}""").FromFile);
        Assert.False(CheckRunStart.Parse("""{"Version":1,"WriteAnswer":"now","HangEndsAfterSeconds":75}""").FromFile);
    }

    [Fact]
    public async Task A_hang_with_an_end_answers_the_write_and_the_reads_after_that_time()
    {
        var battery = new FakeBattery();
        battery.Backend.SimulatedWriteAnswer = FakeWriteAnswer.NeverReadsHang;
        battery.Backend.SimulatedHangEndsAfter = TimeSpan.FromMilliseconds(300);

        BackendWriteResult result = await battery.Backend.SetLimitAsync(80).WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(result.Success);
        Assert.Equal(80, battery.Backend.GetState().Limit);
    }

    [Fact]
    public async Task With_hanging_reads_the_simulated_laptop_answers_reads_until_a_limit_write_starts_then_neither()
    {
        var battery = new FakeBattery();
        FakeChargeLimitBackend backend = battery.Backend;
        backend.SimulatedWriteAnswer = FakeWriteAnswer.NeverReadsHang;
        Assert.Equal(100, backend.GetState().Limit);

        using var cancel = new CancellationTokenSource();
        Task<BackendWriteResult> write = backend.SetLimitAsync(80, cancel.Token);
        Task<ChargeLimitState> read = Task.Run(backend.GetState);

        Task first = await Task.WhenAny(write, read, Task.Delay(TimeSpan.FromMilliseconds(400)));
        Assert.NotSame(write, first);
        Assert.NotSame(read, first);
        cancel.Cancel();
    }

    [Fact]
    public async Task In_the_never_mode_reads_still_answer()
    {
        var battery = new FakeBattery();
        battery.Backend.SimulatedWriteAnswer = FakeWriteAnswer.Never;
        using var cancel = new CancellationTokenSource();
        _ = battery.Backend.SetLimitAsync(80, cancel.Token);

        ChargeLimitState state = await Task.Run(battery.Backend.GetState).WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(100, state.Limit);
        cancel.Cancel();
    }
}
