using Portal.Core.Battery;
using Xunit;

namespace Portal.Core.Tests;

/// <summary>
/// The Charging page's own change: "Changing the charge limit" and the result bar are never shown together, the busy
/// state ends on success, failure, an exception and a timeout, and a refresh that started before the change ended never
/// puts the busy state back.
/// </summary>
public sealed class ChargeChangeTrackerTests
{
    private sealed class ManualTime : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);
        /// <summary>A wall-clock jump (clock change, time sync, resume): moves the date only, not the monotonic clock.</summary>
        public TimeSpan WallClockJump { get; set; }
        public override DateTimeOffset GetUtcNow() => Now + WallClockJump;
        public override long GetTimestamp() => Now.UtcTicks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    }

    private static readonly ChargeActionResult Applied = new(ChargeActionStatus.Applied, "Applied (simulated).");
    private static readonly ChargeActionResult Failed = new(ChargeActionStatus.Failed, "The write failed.");

    [Fact]
    public void While_changing_the_page_is_busy_and_no_result_shows()
    {
        var tracker = new ChargeChangeTracker(new ManualTime());
        Assert.True(tracker.TryBegin());

        ChargeChangeView view = tracker.Evaluate(lockHeldFor: null);

        Assert.True(view.Busy);
        Assert.Equal(ChargeChangeOutcome.None, view.Outcome);
    }

    [Fact]
    public void Success_ends_busy_and_shows_done()
    {
        var tracker = new ChargeChangeTracker(new ManualTime());
        tracker.TryBegin();
        tracker.Finish(Applied);

        ChargeChangeView view = tracker.Evaluate(lockHeldFor: null);

        Assert.False(view.Busy);
        Assert.Equal(ChargeChangeOutcome.Result, view.Outcome);
        Assert.Same(Applied, view.Result);
    }

    [Fact]
    public void Done_is_never_shown_while_a_write_is_still_running()
    {
        var tracker = new ChargeChangeTracker(new ManualTime());
        tracker.TryBegin();
        tracker.Finish(Applied);

        // Another surface (the tray) started a write: the page says it is changing and hides the result.
        ChargeChangeView view = tracker.Evaluate(lockHeldFor: TimeSpan.Zero);

        Assert.True(view.Busy);
        Assert.Equal(ChargeChangeOutcome.None, view.Outcome);
    }

    [Fact]
    public void Failure_ends_busy()
    {
        var tracker = new ChargeChangeTracker(new ManualTime());
        tracker.TryBegin();
        tracker.Finish(Failed);

        ChargeChangeView view = tracker.Evaluate(lockHeldFor: null);

        Assert.False(view.Busy);
        Assert.Equal(ChargeChangeOutcome.Result, view.Outcome);
        Assert.False(view.Result!.Succeeded);
    }

    [Fact]
    public void An_exception_ends_busy_without_a_result()
    {
        var tracker = new ChargeChangeTracker(new ManualTime());
        tracker.TryBegin();
        tracker.Finish(null);

        ChargeChangeView view = tracker.Evaluate(lockHeldFor: null);

        Assert.False(view.Busy);
        Assert.Equal(ChargeChangeOutcome.Error, view.Outcome);
    }

    [Fact]
    public void A_change_that_never_reports_back_ends_busy_at_the_timeout_when_nothing_writes_any_more()
    {
        var time = new ManualTime();
        var tracker = new ChargeChangeTracker(time);
        tracker.TryBegin();

        time.Now += ChargeChangeTracker.Timeout - TimeSpan.FromSeconds(1);
        Assert.True(tracker.Evaluate(lockHeldFor: null).Busy);

        time.Now += TimeSpan.FromSeconds(2);
        ChargeChangeView view = tracker.Evaluate(lockHeldFor: null);

        Assert.False(view.Busy);
        Assert.Equal(ChargeChangeOutcome.TimedOut, view.Outcome);
        // A new change can start: the page does not stay locked.
        Assert.True(tracker.TryBegin());
    }

    [Fact]
    public void Right_after_the_timeout_a_write_that_took_the_lock_later_is_shown_as_running()
    {
        var time = new ManualTime();
        var tracker = new ChargeChangeTracker(time);
        tracker.TryBegin();
        time.Now += ChargeChangeTracker.Timeout + TimeSpan.FromSeconds(1);

        ChargeChangeView view = tracker.Evaluate(lockHeldFor: TimeSpan.FromSeconds(1));

        // The laptop's write lock was taken a second ago: honest "changing", never a result.
        Assert.True(view.Busy);
        Assert.Equal(ChargeChangeOutcome.None, view.Outcome);
    }

    [Fact]
    public void A_late_result_after_the_timeout_is_still_shown()
    {
        var time = new ManualTime();
        var tracker = new ChargeChangeTracker(time);
        tracker.TryBegin();
        time.Now += ChargeChangeTracker.Timeout + TimeSpan.FromSeconds(1);
        tracker.Evaluate(lockHeldFor: null);

        tracker.Finish(Applied);
        ChargeChangeView view = tracker.Evaluate(lockHeldFor: null);

        Assert.False(view.Busy);
        Assert.Equal(ChargeChangeOutcome.Result, view.Outcome);
    }

    [Fact]
    public void A_wall_clock_jump_neither_ends_nor_stretches_the_wait()
    {
        var time = new ManualTime();
        var tracker = new ChargeChangeTracker(time);
        tracker.TryBegin();

        time.WallClockJump = TimeSpan.FromHours(2);
        Assert.True(tracker.IsChanging);
        Assert.True(tracker.Evaluate(lockHeldFor: null).Busy);
        Assert.False(tracker.TryBegin());

        time.WallClockJump = TimeSpan.FromHours(-2);
        time.Now += ChargeChangeTracker.Timeout;
        Assert.False(tracker.Evaluate(lockHeldFor: null).Busy);
    }

    /// <summary>The way out of a write that hangs inside the lock: no "Changing" for ever, no result claimed, nothing written.</summary>
    [Fact]
    public void A_write_holding_the_lock_past_the_timeout_is_shown_as_not_answered_then_its_late_answer()
    {
        var time = new ManualTime();
        var tracker = new ChargeChangeTracker(time);
        tracker.TryBegin();
        Assert.True(tracker.Evaluate(lockHeldFor: TimeSpan.Zero).Busy);

        time.Now += ChargeChangeTracker.Timeout + TimeSpan.FromSeconds(1);
        ChargeChangeView waiting = tracker.Evaluate(lockHeldFor: ChargeChangeTracker.Timeout + TimeSpan.FromSeconds(1));

        Assert.False(waiting.Busy);
        Assert.True(waiting.NotAnswered);
        Assert.Equal(ChargeChangeOutcome.None, waiting.Outcome);
        Assert.Null(waiting.Result);

        tracker.Finish(Applied);
        // Not answered holds until a read of the laptop has come back after the write let go.
        Assert.True(tracker.Evaluate(lockHeldFor: null).NotAnswered);
        tracker.ReadCameBack();
        ChargeChangeView answered = tracker.Evaluate(lockHeldFor: null);
        Assert.False(answered.NotAnswered);
        Assert.Equal(ChargeChangeOutcome.Result, answered.Outcome);
    }

    [Fact]
    public void Another_writer_holding_the_lock_past_the_timeout_is_not_answered_too()
    {
        var time = new ManualTime();
        var tracker = new ChargeChangeTracker(time);
        ChargeChangeView first = tracker.Evaluate(lockHeldFor: TimeSpan.Zero);
        Assert.True(first.Busy);
        Assert.Equal(ChargeChangeTracker.Timeout, first.RecheckIn);

        time.Now += ChargeChangeTracker.Timeout;
        Assert.True(tracker.Evaluate(lockHeldFor: ChargeChangeTracker.Timeout).NotAnswered);
        Assert.True(tracker.Evaluate(lockHeldFor: null).NotAnswered);
        tracker.ReadCameBack();
        Assert.False(tracker.Evaluate(lockHeldFor: null).NotAnswered);
    }

    [Fact]
    public void Only_one_change_at_a_time()
    {
        var tracker = new ChargeChangeTracker(new ManualTime());
        Assert.True(tracker.TryBegin());
        Assert.False(tracker.TryBegin());
        tracker.Finish(Applied);
        Assert.True(tracker.TryBegin());
    }

    /// <summary>
    /// The walk's stuck state: the write lock's release starts a refresh while the page still waits for its own result;
    /// that refresh's reads finish after the final refresh. The older refresh must not be applied.
    /// </summary>
    [Fact]
    public void A_refresh_started_before_the_change_ended_is_not_applied_after_a_newer_one()
    {
        var tracker = new ChargeChangeTracker(new ManualTime());
        tracker.TryBegin();
        int startedWhileBusy = tracker.BeginRefresh();

        tracker.Finish(Applied);
        int startedAfter = tracker.BeginRefresh();

        Assert.True(tracker.IsLatestRefresh(startedAfter));
        Assert.False(tracker.IsLatestRefresh(startedWhileBusy));
    }

    [Fact]
    public void The_busy_state_is_read_when_a_refresh_is_applied_not_when_it_started()
    {
        var tracker = new ChargeChangeTracker(new ManualTime());
        tracker.TryBegin();
        int ticket = tracker.BeginRefresh();
        Assert.True(tracker.Evaluate(lockHeldFor: null).Busy);

        // The change ends while the refresh reads the laptop; the refresh is still the latest one.
        tracker.Finish(Applied);

        Assert.True(tracker.IsLatestRefresh(ticket));
        ChargeChangeView atApply = tracker.Evaluate(lockHeldFor: null);
        Assert.False(atApply.Busy);
        Assert.Equal(ChargeChangeOutcome.Result, atApply.Outcome);
    }

    [Fact]
    public void A_late_result_of_an_older_change_does_not_end_a_newer_change()
    {
        var time = new ManualTime();
        var tracker = new ChargeChangeTracker(time);
        tracker.TryBegin();
        int first = tracker.CurrentChange;
        time.Now += ChargeChangeTracker.Timeout + TimeSpan.FromSeconds(1);
        tracker.Evaluate(lockHeldFor: null);
        Assert.True(tracker.TryBegin());

        tracker.Finish(first, Applied, null);

        Assert.True(tracker.IsChanging);
        Assert.True(tracker.Evaluate(lockHeldFor: null).Busy);
    }

    [Fact]
    public void An_exception_keeps_its_message_for_the_error_bar()
    {
        var tracker = new ChargeChangeTracker(new ManualTime());
        tracker.TryBegin();
        tracker.Finish(tracker.CurrentChange, null, "The helper stopped.");

        ChargeChangeView view = tracker.Evaluate(lockHeldFor: null);

        Assert.Equal(ChargeChangeOutcome.Error, view.Outcome);
        Assert.Equal("The helper stopped.", view.Error);
    }

    [Fact]
    public void A_shown_result_is_cleared_when_a_new_change_starts()
    {
        var tracker = new ChargeChangeTracker(new ManualTime());
        tracker.TryBegin();
        tracker.Finish(Applied);
        tracker.TryBegin();

        ChargeChangeView view = tracker.Evaluate(lockHeldFor: null);

        Assert.True(view.Busy);
        Assert.Null(view.Result);
    }
}
