namespace Portal.Core.Battery;

/// <summary>What the Charging page shows about its own change once nothing is writing any more.</summary>
public enum ChargeChangeOutcome
{
    /// <summary>Nothing to show: no change yet, or something is still writing.</summary>
    None,
    /// <summary>The controller's result, which it got by reading the laptop back after the write.</summary>
    Result,
    /// <summary>The change ended with an exception; nothing is known about the write beyond what the laptop reads now.</summary>
    Error,
    /// <summary>The change did not report back in time and nothing writes any more; the page shows what the laptop reads now.</summary>
    TimedOut,
}

/// <summary>
/// The state the page shows: <see cref="Busy"/> is the one "Changing the charge limit" state (status line, disabled
/// controls); an outcome is only ever given when not busy, so a result and "Changing" never show together.
/// <see cref="NotAnswered"/>: a write has held the laptop's write lock longer than the timeout. The page stops saying
/// "Changing", says the laptop has not answered, shows the last reading as such, keeps every write off and offers only to
/// read the laptop again; it never claims a result. <see cref="RecheckIn"/>: when to evaluate again, while busy.
/// </summary>
public sealed record ChargeChangeView(bool Busy, ChargeChangeOutcome Outcome, ChargeActionResult? Result = null, int Change = 0, string? Error = null)
{
    public bool NotAnswered { get; init; }

    public TimeSpan? RecheckIn { get; init; }
}

/// <summary>
/// The Charging page's own charge-limit change and the order of its refreshes, without UI.
/// One change at a time. Busy ends on success, failure and an exception. At <see cref="Timeout"/> the page stops waiting
/// for its own change: when nothing writes any more it shows what the laptop reads; while the laptop's write lock is still
/// held for longer than the timeout since the write took it (by this change or any other writer, also the tray) it shows
/// <see cref="ChargeChangeView.NotAnswered"/> instead of
/// "Changing", which is the way out of a write that hangs. Time is measured with the monotonic clock, so sleep, resume or
/// a clock change never ends or stretches a wait. Refreshes read the laptop off the UI thread and can finish out of order:
/// only the newest one is applied, and the busy state is read when it is applied, never when its reads started.
/// </summary>
public sealed class ChargeChangeTracker
{
    /// <summary>How long the page waits for a write before it stops saying "Changing".</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);

    private enum Phase { Idle, Changing, Finished, TimedOut }

    private readonly TimeProvider _time;
    private Phase _phase;
    private long _started;
    private ChargeActionResult? _result;
    private string? _error;
    private int _refresh;

    public ChargeChangeTracker(TimeProvider? time = null) => _time = time ?? TimeProvider.System;

    /// <summary>The page's own change is running and its timeout has not passed.</summary>
    public bool IsChanging => _phase == Phase.Changing && !Expired(_started);

    /// <summary>The number of the change started last; a result for another number is ignored.</summary>
    public int CurrentChange { get; private set; }

    private bool Expired(long since) => _time.GetElapsedTime(since) >= Timeout;

    private TimeSpan Left(long since) => Timeout - _time.GetElapsedTime(since);

    /// <summary>Starts a change, or returns false while one is running.</summary>
    public bool TryBegin()
    {
        if (IsChanging) return false;
        _phase = Phase.Changing;
        _started = _time.GetTimestamp();
        _result = null;
        _error = null;
        CurrentChange++;
        return true;
    }

    /// <summary>Ends the current change with its result (null with an error when it threw).</summary>
    public void Finish(ChargeActionResult? result) => Finish(CurrentChange, result, null);

    /// <summary>Ends change <paramref name="change"/>; a late result of an older change is ignored. Also after the timeout the real result is shown.</summary>
    public void Finish(int change, ChargeActionResult? result, string? error)
    {
        if (change != CurrentChange || _phase is Phase.Idle or Phase.Finished) return;
        _phase = Phase.Finished;
        _result = result;
        _error = result is null ? error ?? string.Empty : null;
    }

    /// <summary>
    /// The state to show now. <paramref name="lockHeldFor"/> is how long the laptop's write lock has been held, read at this
    /// moment (<see cref="ChargeWriteLock.HeldFor"/>), or null when it is free.
    /// </summary>
    public ChargeChangeView Evaluate(TimeSpan? lockHeldFor)
    {
        if (_phase == Phase.Changing && Expired(_started)) _phase = Phase.TimedOut;
        bool controllerBusy = lockHeldFor is not null;

        // Measured from when the write took the lock, not from when this page first saw it: a page opened (or reopened)
        // late gets the write's real age, a short write by another surface right after this page's own timeout is
        // "Changing", and the next write starts from zero.
        if (lockHeldFor is TimeSpan age && age >= Timeout)
        {
            _awaitingRead = true;
            return new ChargeChangeView(false, ChargeChangeOutcome.None, Change: CurrentChange) { NotAnswered = true };
        }

        // The write that did not answer let go of the lock, but nothing has been read since: the last reading is from
        // before that write, so it must not offer the controls again. Stays until a read comes back (ReadCameBack).
        if (_awaitingRead && !controllerBusy)
            return new ChargeChangeView(false, ChargeChangeOutcome.None, Change: CurrentChange) { NotAnswered = true };

        if (_phase == Phase.Changing || controllerBusy)
        {
            TimeSpan left = Timeout;
            if (_phase == Phase.Changing) left = Left(_started);
            if (lockHeldFor is TimeSpan held && Timeout - held < left) left = Timeout - held;
            return new ChargeChangeView(true, ChargeChangeOutcome.None, Change: CurrentChange) { RecheckIn = left < TimeSpan.Zero ? TimeSpan.Zero : left };
        }

        return _phase switch
        {
            Phase.Finished when _result is not null => new ChargeChangeView(false, ChargeChangeOutcome.Result, _result, CurrentChange),
            Phase.Finished => new ChargeChangeView(false, ChargeChangeOutcome.Error, null, CurrentChange, _error),
            Phase.TimedOut => new ChargeChangeView(false, ChargeChangeOutcome.TimedOut, null, CurrentChange),
            _ => new ChargeChangeView(false, ChargeChangeOutcome.None, null, CurrentChange),
        };
    }

    private bool _awaitingRead;

    /// <summary>A read of the laptop came back and is about to be applied: "not answered" may end once the lock is free.</summary>
    public void ReadCameBack() => _awaitingRead = false;

    /// <summary>Call when a refresh starts its reads; pass the ticket to <see cref="IsLatestRefresh"/> before applying them.</summary>
    public int BeginRefresh() => ++_refresh;

    /// <summary>False when a newer refresh started after this one: its reads are older and are not applied.</summary>
    public bool IsLatestRefresh(int ticket) => ticket == _refresh;
}
