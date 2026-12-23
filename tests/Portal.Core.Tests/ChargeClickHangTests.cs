using Portal.Core.Battery;
using Xunit;

namespace Portal.Core.Tests;

/// <summary>
/// A laptop whose limit write hangs and whose reads hang with it: a click from any surface never waits on a read outside
/// the write lock and never writes once the hang ends, so the laptop gets exactly the one write that was running. A click
/// is good for <see cref="ChargeWriteLock.ClickValidFor"/>; a write that could not start by then is dropped. The tray menu
/// aims at the opposite of what the user saw on the click.
/// </summary>
public sealed class ChargeClickHangTests : IDisposable
{
    private sealed class ManualTime : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
        public override long GetTimestamp() => Now.UtcTicks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    }

    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "bcp-click-test-" + Guid.NewGuid().ToString("N"));
    private readonly ManualTime _time = new();
    private readonly ChargeWriteLock _lock;
    private readonly FakeBattery _battery = new();
    private readonly ChargeLimitController _controller;
    private int _writesStarted;

    public ChargeClickHangTests()
    {
        _lock = new ChargeWriteLock(_time);
        _controller = new ChargeLimitController(_battery.Backend, new OriginalStateStore(_folder), new ChargeIntentStore(_folder), _time, _lock);
        _battery.Backend.LimitWriteStarted += _ => Interlocked.Increment(ref _writesStarted);
    }

    public void Dispose()
    {
        // Nothing may stay waiting after a test.
        _battery.Backend.AnswerHungWrites();
        try { Directory.Delete(_folder, recursive: true); } catch { }
    }

    public enum Entry { TrayMenu, TraySwitch, Welcome, StartupReapply }

    private Task<ChargeActionResult> Click(Entry entry) => entry switch
    {
        Entry.TrayMenu => Task.Run(() => ChargeClicks.TrayMenu(_controller, _controller.IssueChange(), sawOn: false)),
        Entry.TraySwitch => Task.Run(() => ChargeClicks.TraySwitch(_controller, _controller.IssueChange(), on: true)),
        Entry.Welcome => Task.Run(() => ChargeClicks.WelcomeTurnOn(_controller, _controller.IssueChange(), 80)),
        _ => Task.Run(() => _controller.ReapplyAsync(ReapplyReason.Startup)),
    };

    /// <summary>The app's own limit is saved, but the laptop reports it off and a re-apply is pending (as after a top-up at quit).</summary>
    private async Task SeedPendingReapply()
    {
        Assert.True((await _controller.SetLimitAsync(true, 80)).Succeeded);
        await _battery.Backend.SetLimitAsync(100);
        var intents = new ChargeIntentStore(_folder);
        Assert.True(intents.TrySave(_controller.LoadIntent()! with { NeedsReapply = true }));
        Interlocked.Exchange(ref _writesStarted, 0);
    }

    private async Task WaitFor(Func<bool> condition)
    {
        DateTime end = DateTime.UtcNow + Wait;
        while (!condition() && DateTime.UtcNow < end) await Task.Delay(20);
        Assert.True(condition());
    }

    /// <summary>
    /// Red before the fix: the clicks made during the hang read the laptop outside the lock, wait on that read, and write
    /// their (by then minutes old) toggle when the hang ends: a second limit write.
    /// </summary>
    public static TheoryData<Entry, Entry> FirstAndDuring()
    {
        var data = new TheoryData<Entry, Entry>();
        foreach (Entry first in Enum.GetValues<Entry>())
            foreach (Entry during in new[] { Entry.TrayMenu, Entry.TraySwitch, Entry.Welcome })
                data.Add(first, during);
        return data;
    }

    [Theory]
    [MemberData(nameof(FirstAndDuring))]
    public async Task With_never_answering_writes_and_hanging_reads_the_laptop_gets_exactly_one_limit_write(Entry first, Entry during)
    {
        await SeedPendingReapply();
        _battery.Backend.SimulatedWriteAnswer = FakeWriteAnswer.NeverReadsHang;

        Task<ChargeActionResult> running = Click(first);
        await WaitFor(() => Volatile.Read(ref _writesStarted) == 1);

        // The user clicks another surface while the laptop does not answer.
        Task<ChargeActionResult> click = Click(during);
        // It has its answer while the write still hangs. A fixed short wait is not enough: on a loaded PC the click could
        // start only after the hang had ended, when it may write.
        await Task.WhenAny(click, Task.Delay(TimeSpan.FromSeconds(30)));
        Assert.True(click.IsCompleted, "The click waited for the hanging write.");
        Assert.False(running.IsCompleted);

        _battery.Backend.AnswerHungWrites();
        await running.WaitAsync(Wait);
        await Task.Delay(300);

        Assert.Equal(1, Volatile.Read(ref _writesStarted));
        Assert.True(click.IsCompletedSuccessfully);
        Assert.Equal(ChargeActionStatus.Busy, click.Result.Status);
    }

    /// <summary>Red before the fix: the tray read the laptop before it held the write lock.</summary>
    [Theory]
    [InlineData(Entry.TrayMenu)]
    [InlineData(Entry.TraySwitch)]
    [InlineData(Entry.Welcome)]
    [InlineData(Entry.StartupReapply)]
    public async Task Every_entry_point_reads_the_laptop_only_while_it_holds_the_write_lock(Entry entry)
    {
        await SeedPendingReapply();
        var heldAtRead = new List<bool>();
        _battery.Backend.StateReadStarted += () => { lock (heldAtRead) heldAtRead.Add(_lock.IsHeld); };

        await Click(entry).WaitAsync(Wait);

        Assert.NotEmpty(heldAtRead);
        Assert.All(heldAtRead, Assert.True);
    }

    /// <summary>Red before the fix: a read that took longer than a click is good for still ended in a write.</summary>
    [Theory]
    [InlineData(Entry.TrayMenu)]
    [InlineData(Entry.TraySwitch)]
    [InlineData(Entry.Welcome)]
    public async Task A_click_whose_write_could_not_start_in_time_is_dropped_and_writes_nothing(Entry entry)
    {
        // The app knows the user's value (80); without one the tray writes none at all.
        await SeedPendingReapply();
        ChargeIntent? before = _controller.LoadIntent();
        bool once = false;
        _battery.Backend.StateReadStarted += () =>
        {
            if (once) return;
            once = true;
            _time.Now += ChargeWriteLock.ClickValidFor + TimeSpan.FromSeconds(1);   // the read hung that long
        };

        ChargeActionResult result = await Click(entry).WaitAsync(Wait);

        Assert.Equal(ChargeActionStatus.ClickExpired, result.Status);
        Assert.True(result.NotAttempted);
        Assert.Equal(0, Volatile.Read(ref _writesStarted));
        Assert.Equal(100, _battery.Backend.GetState().Limit);
        Assert.Equal(before, _controller.LoadIntent());
    }

    /// <summary>
    /// Red before the fix (a click was good for 5 seconds): a cold first read of the laptop (WMI or ACPI) can take a few
    /// seconds, and the time counts from the click to the start of the write, so an honest click was dropped.
    /// </summary>
    [Theory]
    [InlineData(Entry.TrayMenu)]
    [InlineData(Entry.TraySwitch)]
    [InlineData(Entry.Welcome)]
    public async Task A_click_whose_first_read_takes_seven_seconds_still_writes(Entry entry)
    {
        Assert.Equal(TimeSpan.FromSeconds(10), ChargeWriteLock.ClickValidFor);
        await SeedPendingReapply();
        bool once = false;
        _battery.Backend.StateReadStarted += () =>
        {
            if (once) return;
            once = true;
            _time.Now += TimeSpan.FromSeconds(7);   // a cold first read
        };

        ChargeActionResult result = await Click(entry).WaitAsync(Wait);

        Assert.True(result.Succeeded, result.Message);
        Assert.Equal(1, Volatile.Read(ref _writesStarted));
    }

    [Fact]
    public async Task A_numbered_change_of_the_Charging_page_that_waited_too_long_is_dropped_too()
    {
        long change = _controller.IssueChange();
        _time.Now += ChargeWriteLock.ClickValidFor + TimeSpan.FromMilliseconds(1);

        ChargeActionResult result = await _controller.SetLimitAsync(true, 70, change: change);

        Assert.Equal(ChargeActionStatus.ClickExpired, result.Status);
        Assert.Equal(0, Volatile.Read(ref _writesStarted));
    }

    [Fact]
    public async Task A_click_within_its_time_writes_and_unattended_work_never_expires()
    {
        long change = _controller.IssueChange();
        _time.Now += ChargeWriteLock.ClickValidFor - TimeSpan.FromMilliseconds(1);
        Assert.True((await _controller.SetLimitAsync(true, 70, change: change)).Succeeded);

        _time.Now += TimeSpan.FromMinutes(10);
        Assert.True((await _controller.SetLimitAsync(true, 60)).Succeeded);
        Assert.Equal(60, _battery.Backend.GetState().Limit);
    }

    /// <summary>Red before the fix: the menu flipped what it read after the click, not what the user saw.</summary>
    [Fact]
    public async Task The_menu_aims_at_the_opposite_of_what_the_user_saw_on_the_click()
    {
        Assert.True((await _controller.SetLimitAsync(true, 80)).Succeeded);
        long change = _controller.IssueChange();
        // The user saw the limit on (checked item); before the click runs, the laptop reports it off.
        await _battery.Backend.SetLimitAsync(100);

        ChargeActionResult result = await ChargeClicks.TrayMenu(_controller, change, sawOn: true);

        Assert.True(result.Succeeded);
        Assert.Equal(100, _battery.Backend.GetState().Limit);
    }
}
