using Portal.Core.Battery;
using Portal.Core.Services;
using Xunit;

namespace Portal.Core.Tests;

/// <summary>
/// Rules for every refresh of the Charging page, whoever asked for it (a write started elsewhere, the lock's release, the
/// recheck timer, Check again, opening the page): it shows the change state before its reads while the write lock is held;
/// one read runs at a time and requests that come meanwhile make one more; after "not answered" no old reading offers the
/// controls again until a read has come back.
/// </summary>
public sealed class ChargeRefreshRuleTests
{
    private sealed class ManualTime : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
        public override long GetTimestamp() => Now.UtcTicks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    }

    private readonly ManualTime _time = new();
    private TimeSpan? _age;
    private long _lockChanges;
    private readonly List<ChargeChangeView> _presented = new();
    private readonly List<(int Reads, ChargeChangeView View)> _applied = new();
    private readonly List<TaskCompletionSource<int>> _reads = new();
    private readonly ChargeChangeSequence _sequence;

    /// <summary>Called on every apply, after it is recorded.</summary>
    private Action? _onApply;

    public ChargeRefreshRuleTests() =>
        _sequence = new ChargeChangeSequence(new ChargeChangeTracker(_time), () => _lockAge, () => Interlocked.Read(ref _lockChanges), _presented.Add);

    /// <summary>The fake write lock's age, null when free: a take and a release count, as on the real lock.</summary>
    private TimeSpan? _lockAge
    {
        get => _age;
        set
        {
            if ((_age is null) != (value is null)) Interlocked.Increment(ref _lockChanges);
            _age = value;
        }
    }

    /// <summary>A refresh whose read waits until the test answers it; the number of the read is what it "reads".</summary>
    private Task<bool> Refresh() => _sequence.RefreshAsync(() =>
    {
        var read = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_reads) _reads.Add(read);
        return read.Task;
    }, (reads, view) =>
    {
        lock (_applied) _applied.Add((reads, view));
        _onApply?.Invoke();
    });

    private void Answer(int index)
    {
        lock (_reads) _reads[index].SetResult(index);
    }

    private int ReadCount { get { lock (_reads) return _reads.Count; } }

    private int AppliedCount { get { lock (_applied) return _applied.Count; } }

    private static async Task Until(Func<bool> condition)
    {
        for (int i = 0; i < 200 && !condition(); i++) await Task.Delay(10);
    }

    public static TheoryData<double?> LockAges() => new()
    {
        null, 0, 30, ChargeChangeTracker.Timeout.TotalSeconds - 1, ChargeChangeTracker.Timeout.TotalSeconds, ChargeChangeTracker.Timeout.TotalSeconds + 120,
    };

    /// <summary>
    /// The rule, over every lock state. Red before the fix: a refresh asked for by a write started elsewhere showed
    /// nothing until its reads came back, and those reads hang. Mutation red: drop the present-first step.
    /// </summary>
    [Theory]
    [MemberData(nameof(LockAges))]
    public void Any_refresh_shows_the_change_state_before_its_reads_while_the_lock_is_held(double? ageSeconds)
    {
        _lockAge = ageSeconds is double s ? TimeSpan.FromSeconds(s) : null;

        Task<bool> refresh = Refresh();

        Assert.False(refresh.IsCompleted);
        Assert.Empty(_applied);
        if (_lockAge is null)
        {
            Assert.Empty(_presented);
            return;
        }
        ChargeChangeView shown = Assert.Single(_presented);
        bool notAnswered = _lockAge >= ChargeChangeTracker.Timeout;
        Assert.Equal(notAnswered, shown.NotAnswered);
        Assert.Equal(!notAnswered, shown.Busy);
    }

    /// <summary>Red before the fix: every refresh started its own read, so a laptop whose reads hang tied up one pool thread per request.</summary>
    [Fact]
    public async Task One_read_at_a_time_and_requests_meanwhile_make_exactly_one_more()
    {
        Task<bool> first = Refresh();
        Task<bool> second = Refresh();
        Task<bool> third = Refresh();
        Assert.Single(_reads);

        Answer(0);
        await Until(() => ReadCount >= 2);
        Assert.Equal(2, ReadCount);
        // Nothing wrote during the first read, so it is applied; the requests that came meanwhile read once more.
        Assert.Equal(0, Assert.Single(_applied).Reads);

        Answer(1);
        await first.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(new[] { 0, 1 }, _applied.Select(a => a.Reads));
        Assert.Equal(2, ReadCount);
        Assert.True(second.IsCompleted && third.IsCompleted);
    }

    /// <summary>
    /// Red before the fix: with reads of 2 s and a request every second, every read that came back was thrown away because
    /// a newer request was waiting, so the page never showed a reading.
    /// </summary>
    [Fact]
    public async Task With_slow_reads_and_a_request_every_second_each_read_is_applied()
    {
        Task<bool> first = Refresh();               // t = 0 s: read 0 starts
        for (int i = 0; i < 5; i++)
        {
            _time.Now += TimeSpan.FromSeconds(1);
            _ = Refresh();                          // t = 1 s: a request while read i runs
            _time.Now += TimeSpan.FromSeconds(1);
            Answer(i);                              // t = 2 s: read i comes back
            await Until(() => ReadCount >= i + 2);
            Assert.Equal(i + 2, ReadCount);         // the request made exactly one more read
            Assert.Equal(i + 1, AppliedCount);      // and read i was applied
        }
        Answer(5);
        await first.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(Enumerable.Range(0, 6), _applied.Select(a => a.Reads));
    }

    /// <summary>
    /// Red before the fix (it applied a finished read whenever no request was waiting). Mutation red: compare nothing, or
    /// take the count from the delivered lock event instead of at once. A write that took the lock during the read, whether
    /// it let go before the read came back or still holds it, makes the read older than the write's end.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_read_during_which_a_write_took_the_lock_is_not_applied(bool writeEndsBeforeTheReadComesBack)
    {
        Task<bool> refresh = Refresh();
        _lockAge = TimeSpan.Zero;                   // a write from another surface takes the lock
        if (writeEndsBeforeTheReadComesBack) _lockAge = null;
        Answer(0);
        await refresh.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Empty(_applied);

        // The lock's release asks for a refresh (delivered on the page's thread): that read is applied.
        _lockAge = null;
        Task<bool> again = Refresh();
        Answer(1);
        await again.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(1, Assert.Single(_applied).Reads);
    }

    /// <summary>Guard: a write that starts after a read was applied shows "Changing" through the next evaluation.</summary>
    [Fact]
    public async Task A_write_after_the_apply_shows_busy_through_evaluate()
    {
        Task<bool> refresh = Refresh();
        Answer(0);
        await refresh.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(Assert.Single(_applied).View.Busy);

        _lockAge = TimeSpan.Zero;
        Assert.True(_sequence.Evaluate().Busy);
    }

    /// <summary>
    /// Red before the fix: a read that started while a second write held the lock ended "not answered" of the first write
    /// that hung, so once the second write let go the page offered its controls with a reading from during that write.
    /// Mutation red: call ReadCameBack for every applied read.
    /// </summary>
    [Fact]
    public async Task Only_a_read_that_started_with_the_lock_free_ends_not_answered()
    {
        _lockAge = ChargeChangeTracker.Timeout + TimeSpan.FromSeconds(1);
        Assert.True(_sequence.Evaluate().NotAnswered);
        _lockAge = null;                            // the hung write let go
        _lockAge = TimeSpan.Zero;                   // another write takes the lock at once

        Task<bool> refresh = Refresh();             // the read starts while that write holds the lock
        Answer(0);
        await refresh.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(Assert.Single(_applied).View.Busy);

        _lockAge = null;
        Assert.True(_sequence.Evaluate().NotAnswered);

        Task<bool> after = Refresh();
        Answer(1);
        await after.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(_applied[^1].View.NotAnswered);
        Assert.False(_sequence.Evaluate().NotAnswered);
    }

    /// <summary>Red before the fix: a refresh asked for while a read was being applied (the apply notifies a view) was lost. Mutation red: no check after the apply.</summary>
    [Fact]
    public async Task A_refresh_asked_for_during_the_apply_reads_once_more()
    {
        bool once = false;
        _onApply = () =>
        {
            if (once) return;
            once = true;
            _ = Refresh();
        };

        Task<bool> refresh = Refresh();
        Answer(0);
        await Until(() => ReadCount >= 2);
        Assert.Equal(2, ReadCount);
        Answer(1);
        await refresh.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(new[] { 0, 1 }, _applied.Select(a => a.Reads));
    }

    /// <summary>
    /// Red before the fix: when the hung write let go of the lock while the reads still hung, the page showed the reading
    /// from before the write as ready, with its controls on.
    /// </summary>
    [Fact]
    public async Task After_not_answered_the_page_stays_not_answered_until_one_read_has_come_back()
    {
        _lockAge = ChargeChangeTracker.Timeout + TimeSpan.FromSeconds(1);
        Task<bool> refresh = Refresh();
        Assert.True(Assert.Single(_presented).NotAnswered);

        _lockAge = null;   // the write let go; the reads still hang
        ChargeChangeView now = _sequence.Evaluate();
        Assert.True(now.NotAnswered);
        Assert.False(now.Busy);

        _ = Refresh();      // the lock's release asks for a refresh: it shows the same, before its (coalesced) read
        Assert.True(_presented[^1].NotAnswered);

        Answer(0);
        for (int i = 0; i < 50 && _reads.Count < 2; i++) await Task.Delay(10);
        Answer(1);
        await refresh.WaitAsync(TimeSpan.FromSeconds(5));

        ChargeChangeView applied = Assert.Single(_applied).View;
        Assert.False(applied.NotAnswered);
        Assert.False(_sequence.Evaluate().NotAnswered);
    }

    [Fact]
    public async Task A_read_that_came_back_while_the_lock_is_still_held_past_the_timeout_is_still_not_answered()
    {
        _lockAge = ChargeChangeTracker.Timeout + TimeSpan.FromSeconds(1);
        Task<bool> refresh = Refresh();
        Answer(0);
        await refresh.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(Assert.Single(_applied).View.NotAnswered);
    }

    /// <summary>Red before the fix: the tray tooltip started a new read for every battery change while the reads hung.</summary>
    [Fact]
    public async Task Single_flight_runs_one_at_a_time_and_one_more_for_all_requests_that_came_meanwhile()
    {
        var flight = new SingleFlight();
        var gates = new List<TaskCompletionSource>();
        Func<Task> work = () =>
        {
            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (gates) gates.Add(gate);
            return gate.Task;
        };

        Task first = flight.RunAsync(work);
        Task second = flight.RunAsync(work);
        Task third = flight.RunAsync(work);
        Assert.Single(gates);
        Assert.True(second.IsCompleted && third.IsCompleted);

        gates[0].SetResult();
        for (int i = 0; i < 50 && gates.Count < 2; i++) await Task.Delay(10);
        Assert.Equal(2, gates.Count);
        gates[1].SetResult();
        await first.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(2, gates.Count);

        // Idle again: the next request runs at once.
        Task fourth = flight.RunAsync(work);
        Assert.Equal(3, gates.Count);
        gates[2].SetResult();
        await fourth.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task Single_flight_runs_the_next_request_after_work_that_failed()
    {
        var flight = new SingleFlight();
        int runs = 0;
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task first = flight.RunAsync(async () => { runs++; await gate.Task; throw new IOException("read failed"); });
        _ = flight.RunAsync(() => { runs++; return Task.CompletedTask; });

        gate.SetResult();
        // The failed run was older than the request that came meanwhile; the newer one ran and succeeded.
        await first.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(2, runs);

        // Without a newer request, the failure comes out.
        await Assert.ThrowsAsync<IOException>(() => flight.RunAsync(() => throw new IOException("read failed")));
        Assert.True(flight.RunAsync(() => Task.CompletedTask).IsCompletedSuccessfully);
    }

    /// <summary>
    /// Red before the fix: showing a reading threw (a XAML call can throw a COMException) while a newer refresh waited, and
    /// that refresh was never run, so the page kept the old state.
    /// </summary>
    [Fact]
    public async Task A_refresh_asked_for_meanwhile_still_runs_when_showing_the_first_reading_throws()
    {
        _onApply = () =>
        {
            if (AppliedCount == 1) throw new System.Runtime.InteropServices.COMException("The first reading could not be shown.");
        };
        Task<bool> first = Refresh();
        Assert.False(await Refresh());

        Answer(0);
        await Until(() => ReadCount == 2);
        Assert.Equal(2, ReadCount);
        Answer(1);

        Assert.True(await first.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(new[] { 0, 1 }, _applied.Select(a => a.Reads));
    }

    /// <summary>With nothing waiting the error still reaches the caller (the page shows it), and the next refresh runs.</summary>
    [Fact]
    public async Task An_error_while_showing_the_only_reading_reaches_the_caller_and_the_next_refresh_runs()
    {
        _onApply = () =>
        {
            if (AppliedCount == 1) throw new System.Runtime.InteropServices.COMException("not shown");
        };
        Task<bool> first = Refresh();
        Answer(0);
        await Assert.ThrowsAsync<System.Runtime.InteropServices.COMException>(() => first.WaitAsync(TimeSpan.FromSeconds(5)));

        Task<bool> second = Refresh();
        Answer(1);
        Assert.True(await second.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(2, AppliedCount);
    }
}
