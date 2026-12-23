using System.Collections.Concurrent;
using Portal.Core.Battery;
using Portal.Core.Services;
using Xunit;

namespace Portal.Core.Tests;

/// <summary>
/// The crash report choice while the settings file is locked: nothing is sent, the file is read again, then the stored
/// choice counts, and a click made meanwhile always wins. No clock and no file: the pauses and the reads are made up.
/// </summary>
public sealed class CrashLockRetryTests
{
    private static readonly CrashChoiceRead Locked = new(StoredCrashChoice.Unreadable, AtomicJsonFile.ReadStatus.Locked);
    private static readonly CrashChoiceRead On = new(StoredCrashChoice.On, AtomicJsonFile.ReadStatus.Ok);
    private static readonly CrashChoiceRead Off = new(StoredCrashChoice.Off, AtomicJsonFile.ReadStatus.Ok);
    private static readonly CrashChoiceRead Gone = new(StoredCrashChoice.NeverChosen, AtomicJsonFile.ReadStatus.Missing);
    private static readonly CrashChoiceRead Damaged = new(StoredCrashChoice.Unreadable, AtomicJsonFile.ReadStatus.Damaged);

    private readonly ConcurrentQueue<string> _steps = new();
    private readonly ConcurrentQueue<TimeSpan> _pauses = new();
    private readonly SemaphoreSlim _pauseOver = new(0);
    private readonly CrashReportChoice _choice;
    private volatile Func<CrashChoiceRead> _read = () => Locked;
    private volatile Exception? _saveFails;

    public CrashLockRetryTests() => _choice = new CrashReportChoice(
        () => _steps.Enqueue("block"),
        on => _steps.Enqueue(on ? "start" : "stop"),
        on =>
        {
            _steps.Enqueue(on ? "save on" : "save off");
            if (_saveFails is { } ex) throw ex;
        },
        () => _read(),
        pause =>
        {
            _pauses.Enqueue(pause);
            return _pauseOver.WaitAsync();
        });

    private string Steps => string.Join(", ", _steps);

    private void StartLocked()
    {
        _choice.Start(() => Locked);
        Assert.Equal(CrashChoiceProblem.Locked, _choice.View.Problem);
        Assert.False(_choice.IsOn);
    }

    private Task TriesOver()
    {
        _pauseOver.Release(10);
        return _choice.Retrying.WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task A_stored_on_counts_once_the_lock_has_passed()
    {
        StartLocked();
        Assert.DoesNotContain("start", _steps);
        _read = () => On;

        await TriesOver();

        Assert.True(_choice.IsOn);
        Assert.False(_choice.Unreadable);
        Assert.Equal("block, stop, start", Steps);
    }

    [Fact]
    public async Task A_stored_off_stays_off_and_nothing_is_saved()
    {
        StartLocked();
        _read = () => Off;

        await TriesOver();

        Assert.False(_choice.IsOn);
        Assert.False(_choice.Unreadable);
        Assert.DoesNotContain("start", _steps);
        Assert.DoesNotContain(_steps, step => step.StartsWith("save", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_lock_that_stays_is_tried_a_few_times_within_two_seconds_and_keeps_reports_off()
    {
        int reads = 0;
        _read = () => { Interlocked.Increment(ref reads); return Locked; };
        StartLocked();

        await TriesOver();

        Assert.Equal(CrashReportChoice.RetryPauses.ToArray(), _pauses.ToArray());
        Assert.InRange(CrashReportChoice.RetryPauses.Count, 2, 5);
        Assert.True(CrashReportChoice.RetryPauses.Aggregate(TimeSpan.Zero, (sum, p) => sum + p) <= TimeSpan.FromSeconds(2));
        Assert.Equal(CrashReportChoice.RetryPauses.Count, reads);
        Assert.False(_choice.IsOn);
        Assert.Equal(CrashChoiceProblem.Locked, _choice.View.Problem);
        Assert.DoesNotContain("start", _steps);
    }

    // Settings opens long after the tries: one read, no new tries.
    [Fact]
    public async Task Opening_settings_reads_once_more()
    {
        StartLocked();
        await TriesOver();
        Task tries = _choice.Retrying;

        _choice.Refresh();
        Assert.Same(tries, _choice.Retrying);
        Assert.False(_choice.IsOn);

        _read = () => On;
        _choice.Refresh();
        Assert.True(_choice.IsOn);
        Assert.Equal("start", _steps.Last());
    }

    [Fact]
    public async Task A_later_read_of_the_file_makes_the_stored_choice_count()
    {
        StartLocked();
        await TriesOver();
        _read = () => On;
        var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _choice.Changed += () => changed.TrySetResult();

        _choice.FileWasRead();

        await changed.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(_choice.IsOn);
    }

    [Fact]
    public void A_later_read_without_a_lock_before_asks_for_nothing()
    {
        int reads = 0;
        _read = () => { Interlocked.Increment(ref reads); return On; };
        _choice.Start(() => Off);

        _choice.FileWasRead();

        Assert.Equal(0, reads);
        Assert.False(_choice.IsOn);
    }

    [Fact]
    public async Task A_file_seen_locked_and_then_missing_stays_off()
    {
        StartLocked();
        _read = () => Gone;

        await TriesOver();
        _read = () => On;
        _choice.Refresh();

        Assert.Equal(CrashChoiceProblem.Damaged, _choice.View.Problem);
        Assert.False(_choice.IsOn);
        Assert.DoesNotContain("start", _steps);
    }

    [Fact]
    public void Without_a_lock_a_missing_file_counts_as_on()
    {
        _choice.Start(() => Gone);

        Assert.True(_choice.IsOn);
        Assert.Equal("start", Steps);
    }

    [Fact]
    public void A_damaged_file_is_not_tried_again_and_stays_off_for_the_run()
    {
        _choice.Start(() => Damaged);
        Assert.True(_choice.Retrying.IsCompleted);
        _read = () => On;

        _choice.Refresh();
        _choice.FileWasRead();
        Assert.Equal(CrashChoiceProblem.Damaged, _choice.View.Problem);

        // Locked for a while, too: still off afterwards.
        _read = () => Locked;
        _choice.Refresh();
        Assert.Equal(CrashChoiceProblem.Locked, _choice.View.Problem);
        _read = () => On;
        _choice.Refresh();

        Assert.Equal(CrashChoiceProblem.Damaged, _choice.View.Problem);
        Assert.False(_choice.IsOn);
        Assert.Empty(_pauses);
        Assert.DoesNotContain("start", _steps);
    }

    [Fact]
    public async Task A_lock_that_ends_in_damage_stays_off()
    {
        StartLocked();
        _read = () => Damaged;
        await TriesOver();
        _read = () => On;
        _choice.Refresh();

        Assert.False(_choice.IsOn);
        Assert.DoesNotContain("start", _steps);
    }

    [Fact]
    public async Task A_lock_in_the_middle_of_a_run_stops_reports_until_the_file_can_be_read()
    {
        _choice.Start(() => On);

        _choice.Refresh();
        Assert.False(_choice.IsOn);
        Assert.Equal("start, block, stop", Steps);

        _read = () => On;
        await TriesOver();
        Assert.True(_choice.IsOn);
        Assert.Equal("start, block, stop, start", Steps);
    }

    [Fact]
    public async Task A_stored_on_never_overrides_an_off_clicked_meanwhile()
    {
        StartLocked();
        _choice.Set(false);
        _read = () => On;

        await TriesOver();
        _choice.Refresh();

        Assert.False(_choice.IsOn);
        Assert.DoesNotContain("start", _steps);
    }

    [Fact]
    public async Task A_stored_on_never_overrides_an_off_that_could_not_be_saved()
    {
        StartLocked();
        _saveFails = new IOException("The file is in use.");
        _choice.Set(false);
        _read = () => On;

        await TriesOver();
        _choice.Refresh();
        _choice.FileWasRead();

        Assert.Equal(CrashChoiceState.OffNotSaved, _choice.State);
        Assert.False(_choice.IsOn);
        Assert.DoesNotContain("start", _steps);
    }

    // The read has the stored "on" in hand when the click comes: the click is newer.
    [Fact]
    public async Task A_read_under_way_during_the_click_is_dropped()
    {
        StartLocked();
        using var reading = new ManualResetEventSlim();
        using var clicked = new ManualResetEventSlim();
        _read = () =>
        {
            reading.Set();
            Assert.True(clicked.Wait(TimeSpan.FromSeconds(10)));
            return On;
        };
        Task tries = TriesOver();
        Assert.True(reading.Wait(TimeSpan.FromSeconds(10)));

        _choice.Set(false);
        clicked.Set();
        await tries;

        Assert.False(_choice.IsOn);
        Assert.DoesNotContain("start", _steps);
    }

    [Fact]
    public async Task A_switch_on_that_could_not_be_saved_starts_only_with_a_stored_on()
    {
        StartLocked();
        _saveFails = new IOException("The file is in use.");
        _choice.Set(true);
        Assert.Equal(CrashChoiceState.OnNotSaved, _choice.State);
        Assert.DoesNotContain("start", _steps);

        _read = () => Off;
        _choice.Refresh();
        Assert.False(_choice.IsOn);
        Assert.Equal(CrashChoiceState.OnNotSaved, _choice.State);
        Assert.DoesNotContain("start", _steps);
        await TriesOver();
    }

    private volatile bool _fileLocked;
    private volatile bool _stored = true;
    private volatile bool _running;

    // Whatever the order: after an off, nothing that was read brings reports back, and the view says what runs.
    [Fact]
    public async Task Clicks_and_reads_from_many_threads_end_with_the_last_click()
    {
        var choice = new CrashReportChoice(
            () => { },
            on => _running = on,
            on =>
            {
                if (_fileLocked) throw new IOException("The file is in use.");
                _stored = on;
            },
            () => _fileLocked ? Locked : _stored ? On : Off,
            _ => Task.Delay(1));
        for (int round = 0; round < 200; round++)
        {
            _fileLocked = round % 3 == 0;
            await Task.WhenAll(
                Task.Run(choice.Refresh),
                Task.Run(() => choice.Set(true)),
                Task.Run(choice.FileWasRead),
                Task.Run(choice.Refresh));

            choice.Set(false);

            Assert.False(choice.IsOn);
            Assert.False(_running);
        }
        _fileLocked = false;
        choice.Set(false);
        await choice.Retrying.WaitAsync(TimeSpan.FromSeconds(10));
        choice.Refresh();
        Assert.False(choice.IsOn);
        Assert.False(_running);
        Assert.False(_stored);
        Assert.Equal(CrashChoiceState.AsStored, choice.State);
    }
}
