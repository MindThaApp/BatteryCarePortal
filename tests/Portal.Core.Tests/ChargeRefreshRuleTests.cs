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
    private TimeSpan? _lockAge;
    private readonly List<ChargeChangeView> _presented = new();
    private readonly List<(int Reads, ChargeChangeView View)> _applied = new();
    private readonly List<TaskCompletionSource<int>> _reads = new();
    private readonly ChargeChangeSequence _sequence;

    public ChargeRefreshRuleTests() =>
        _sequence = new ChargeChangeSequence(new ChargeChangeTracker(_time), () => _lockAge, _presented.Add);

    /// <summary>A refresh whose read waits until the test answers it; the number of the read is what it "reads".</summary>
    private Task<bool> Refresh() => _sequence.RefreshAsync(() =>
    {
        var read = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        _reads.Add(read);
        return read.Task;
    }, (reads, view) => _applied.Add((reads, view)));

    private void Answer(int index) => _reads[index].SetResult(index);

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
        for (int i = 0; i < 50 && _reads.Count < 2; i++) await Task.Delay(10);
        Assert.Equal(2, _reads.Count);
        Assert.Empty(_applied);   // the first reads are older than the requests that came meanwhile

        Answer(1);
        await first.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(1, Assert.Single(_applied).Reads);
        Assert.Equal(2, _reads.Count);
        Assert.True(second.IsCompleted && third.IsCompleted);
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
}
