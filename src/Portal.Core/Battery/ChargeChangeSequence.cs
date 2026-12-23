namespace Portal.Core.Battery;

/// <summary>What the Charging page does at each step of its own change. All calls come on the page's thread.</summary>
public interface IChargeChangeHost
{
    /// <summary>Shows the change state as it is now (<see cref="ChargeChangeSequence.Evaluate"/>), without reading the laptop.</summary>
    void Present();

    /// <summary>Only for the change that is still the newest: rollback of the switch, the last action, the value edit.</summary>
    void Completed(ChargeActionResult? result);

    /// <summary>Asks every view (this page included) to read the laptop again.</summary>
    void NotifyChanged();
}

/// <summary>
/// The order of the Charging page's change and refresh steps, without UI, so each step's place is tested:
/// a refresh shows the change state before its reads while the lock is held, runs one read at a time, applies a read only
/// when no write took or released the lock during it, and reads the busy state when it applies; a change is finished before
/// anything is asked to read the laptop again; only the newest change touches the page's own state.
/// </summary>
public sealed class ChargeChangeSequence
{
    private readonly Func<TimeSpan?> _lockHeldFor;
    private readonly Func<long> _lockChanges;
    private readonly Action<ChargeChangeView>? _present;
    private readonly Action<Exception>? _swallowed;

    /// <param name="lockHeldFor">How long the laptop's write lock has been held, or null when free (<see cref="ChargeWriteLock.HeldFor"/>).</param>
    /// <param name="lockChanges">The write lock's take and release count, read at once (<see cref="ChargeWriteLock.Changes"/>).</param>
    /// <param name="present">Shows the change state without reading the laptop.</param>
    /// <param name="swallowed">Logs an error that ends no refresh because a newer one follows; without it the error would be lost.</param>
    public ChargeChangeSequence(ChargeChangeTracker tracker, Func<TimeSpan?> lockHeldFor, Func<long> lockChanges, Action<ChargeChangeView>? present = null,
        Action<Exception>? swallowed = null)
    {
        Tracker = tracker;
        _lockHeldFor = lockHeldFor;
        _lockChanges = lockChanges;
        _present = present;
        _swallowed = swallowed;
    }

    public ChargeChangeTracker Tracker { get; }

    /// <summary>The state to show now, with the write lock read at this moment.</summary>
    public ChargeChangeView Evaluate() => Tracker.Evaluate(_lockHeldFor());

    private bool _reading;
    private Func<Task<Action>>? _next;

    /// <summary>
    /// Every refresh, whoever asked for it: while the write lock is held (or "not answered" waits for a read), the change
    /// state is shown at once, before any read, because the reads of a laptop that does not answer may hang too. Then it
    /// reads the laptop with <paramref name="read"/> (off the page's thread) and applies the reads with the change state
    /// read after them. One read runs at a time: a refresh asked for meanwhile is not started but makes the running one read
    /// once more when it comes back, so a hanging laptop ties up one thread, not one per request.
    /// A read that came back is applied unless a write took or released the write lock during it (counted at once, not by
    /// the delivered event), so what shows is never older than a write's end; the lock's take or release asks for the next
    /// refresh. Only a read that started with the lock free ends "not answered". Returns false for a refresh folded into
    /// the running one.
    /// </summary>
    public async Task<bool> RefreshAsync<T>(Func<Task<T>> read, Action<T, ChargeChangeView> apply)
    {
        ChargeChangeView now = Evaluate();
        if (now.Busy || now.NotAnswered) _present?.Invoke(now);

        Func<Task<Action>> step = async () =>
        {
            T reads = await read();
            return () => apply(reads, Evaluate());
        };
        if (_reading)
        {
            _next = step;
            return false;
        }

        _reading = true;
        try
        {
            while (true)
            {
                long changesAtStart = _lockChanges();
                bool freeAtStart = _lockHeldFor() is null;
                Action applyReads;
                try { applyReads = await step(); }
                catch (Exception ex) when (_next is not null)
                {
                    _swallowed?.Invoke(ex);
                    // A newer request came meanwhile: its read decides what shows.
                    step = TakeNext();
                    continue;
                }

                if (_lockChanges() == changesAtStart)
                {
                    if (freeAtStart && _lockHeldFor() is null) Tracker.ReadCameBack();
                    try { applyReads(); }
                    catch (Exception ex) when (_next is not null)
                    {
                        // The refresh asked for meanwhile still runs, and its read decides what shows.
                        _swallowed?.Invoke(ex);
                    }
                }
                // Also a refresh asked for during the apply (it may notify a view that asks at once).
                if (_next is null) return true;
                step = TakeNext();
            }
        }
        finally { _reading = false; }
    }

    private Func<Task<Action>> TakeNext()
    {
        Func<Task<Action>> next = _next!;
        _next = null;
        return next;
    }

    /// <summary>
    /// Runs one change: false (and nothing runs) while another change of this page is running. <paramref name="start"/> is
    /// called at once, on the page's thread, so it can number the change before it waits for anything.
    /// </summary>
    public async Task<bool> RunAsync(Func<Task<ChargeActionResult>> start, IChargeChangeHost host)
    {
        if (!Tracker.TryBegin()) return false;
        int change = Tracker.CurrentChange;
        ChargeActionResult? result = null;
        string? error = null;
        try
        {
            host.Present();
            result = await start();
        }
        catch (Exception ex)
        {
            error = ex.Message;
        }

        // Finished first: every refresh from here on, also one the lock's release queued earlier, sees it.
        Tracker.Finish(change, result, error);
        try
        {
            // A change that answered after its timeout, while a newer change runs, never touches the newer one's state.
            if (change == Tracker.CurrentChange) host.Completed(result);
        }
        finally
        {
            host.Present();
            host.NotifyChanged();
        }
        return true;
    }
}
