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
    /// <summary>The change did not report back in time; the page shows what the laptop reads now.</summary>
    TimedOut,
}

/// <summary>
/// The state the page shows: <see cref="Busy"/> is the one "Changing the charge limit" state (status line, disabled
/// controls); an outcome is only ever given when not busy, so a result and "Changing" never show together.
/// </summary>
public sealed record ChargeChangeView(bool Busy, ChargeChangeOutcome Outcome, ChargeActionResult? Result = null, int Change = 0, string? Error = null);

/// <summary>
/// The Charging page's own charge-limit change and the order of its refreshes, without UI.
/// One change at a time. Busy ends on success, failure, an exception, and at <see cref="Timeout"/> even when the change
/// never reports back; while the laptop's write lock is held (any writer, also the tray) the page is busy, because that
/// is true. Refreshes read the laptop off the UI thread and can finish out of order: only the newest one is applied, and
/// the busy state is read when it is applied, never when its reads started.
/// </summary>
public sealed class ChargeChangeTracker
{
    /// <summary>How long the page waits for its own change before it stops waiting and shows what the laptop reports.</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);

    private enum Phase { Idle, Changing, Finished, TimedOut }

    private readonly TimeProvider _time;
    private Phase _phase;
    private DateTimeOffset _started;
    private ChargeActionResult? _result;
    private string? _error;
    private int _refresh;

    public ChargeChangeTracker(TimeProvider? time = null) => _time = time ?? TimeProvider.System;

    /// <summary>The page's own change is running and its timeout has not passed.</summary>
    public bool IsChanging => _phase == Phase.Changing && !Expired;

    /// <summary>The number of the change started last; a result for another number is ignored.</summary>
    public int CurrentChange { get; private set; }

    private bool Expired => _time.GetUtcNow() - _started >= Timeout;

    /// <summary>Starts a change, or returns false while one is running.</summary>
    public bool TryBegin()
    {
        if (IsChanging) return false;
        _phase = Phase.Changing;
        _started = _time.GetUtcNow();
        _result = null;
        _error = null;
        CurrentChange++;
        return true;
    }

    /// <summary>Ends the current change with its result (null with <paramref name="error"/> when it threw).</summary>
    public void Finish(ChargeActionResult? result) => Finish(CurrentChange, result, null);

    /// <summary>Ends change <paramref name="change"/>; a late result of an older change is ignored. Also after the timeout the real result is shown.</summary>
    public void Finish(int change, ChargeActionResult? result, string? error)
    {
        if (change != CurrentChange || _phase is Phase.Idle or Phase.Finished) return;
        _phase = Phase.Finished;
        _result = result;
        _error = result is null ? error ?? string.Empty : null;
    }

    /// <summary>The state to show now. <paramref name="controllerBusy"/> is the laptop's write lock, read at this moment.</summary>
    public ChargeChangeView Evaluate(bool controllerBusy)
    {
        if (_phase == Phase.Changing && Expired) _phase = Phase.TimedOut;
        bool busy = _phase == Phase.Changing || controllerBusy;
        if (busy) return new ChargeChangeView(true, ChargeChangeOutcome.None, Change: CurrentChange);
        return _phase switch
        {
            Phase.Finished when _result is not null => new ChargeChangeView(false, ChargeChangeOutcome.Result, _result, CurrentChange),
            Phase.Finished => new ChargeChangeView(false, ChargeChangeOutcome.Error, null, CurrentChange, _error),
            Phase.TimedOut => new ChargeChangeView(false, ChargeChangeOutcome.TimedOut, null, CurrentChange),
            _ => new ChargeChangeView(false, ChargeChangeOutcome.None, null, CurrentChange),
        };
    }

    /// <summary>Call when a refresh starts its reads; pass the ticket to <see cref="IsLatestRefresh"/> before applying them.</summary>
    public int BeginRefresh() => ++_refresh;

    /// <summary>False when a newer refresh started after this one: its reads are older and are not applied.</summary>
    public bool IsLatestRefresh(int ticket) => ticket == _refresh;
}
