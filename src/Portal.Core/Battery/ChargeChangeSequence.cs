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
/// a refresh applies only when it is the newest one and reads the busy state when it applies; a change is finished before
/// anything is asked to read the laptop again; only the newest change touches the page's own state.
/// </summary>
public sealed class ChargeChangeSequence
{
    private readonly Func<TimeSpan?> _lockHeldFor;

    /// <param name="lockHeldFor">How long the laptop's write lock has been held, or null when free (<see cref="ChargeWriteLock.HeldFor"/>).</param>
    public ChargeChangeSequence(ChargeChangeTracker tracker, Func<TimeSpan?> lockHeldFor)
    {
        Tracker = tracker;
        _lockHeldFor = lockHeldFor;
    }

    public ChargeChangeTracker Tracker { get; }

    /// <summary>The state to show now, with the write lock read at this moment.</summary>
    public ChargeChangeView Evaluate() => Tracker.Evaluate(_lockHeldFor());

    /// <summary>
    /// Reads the laptop with <paramref name="read"/> (off the page's thread) and applies the reads with the change state
    /// read after them. Returns false when a newer refresh started meanwhile; then nothing is applied.
    /// <paramref name="presentFirst"/> (the recheck timer, Check again) gets the change state at once, before any read: the
    /// reads of a laptop that does not answer may hang too, and "not answered" must not wait for them.
    /// </summary>
    public async Task<bool> RefreshAsync<T>(Func<Task<T>> read, Action<T, ChargeChangeView> apply, Action<ChargeChangeView>? presentFirst = null)
    {
        int ticket = Tracker.BeginRefresh();
        presentFirst?.Invoke(Evaluate());
        T reads = await read();
        if (!Tracker.IsLatestRefresh(ticket)) return false;
        apply(reads, Evaluate());
        return true;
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
