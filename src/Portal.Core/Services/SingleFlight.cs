namespace Portal.Core.Services;

/// <summary>
/// Runs work that reads the laptop one at a time: a request while the work runs is not started but makes one more run when
/// it is done (with the newest request's work; all requests that came meanwhile together), so reads that hang tie up one
/// thread, not one per request. A failure of a run that a newer request followed is dropped; the newer run decides.
/// Safe to call from any thread.
/// </summary>
public sealed class SingleFlight
{
    private readonly object _gate = new();
    private bool _running;
    private Func<Task>? _next;

    /// <summary>Completes at once for a request folded into the running work; otherwise when the work (and its reruns) is done.</summary>
    public async Task RunAsync(Func<Task> work)
    {
        lock (_gate)
        {
            if (_running)
            {
                _next = work;
                return;
            }
            _running = true;
        }

        while (true)
        {
            Exception? failure = null;
            try { await work().ConfigureAwait(true); }
            catch (Exception ex) { failure = ex; }

            lock (_gate)
            {
                if (_next is { } next)
                {
                    _next = null;
                    work = next;
                    continue;
                }
                _running = false;
            }
            if (failure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(failure);
            return;
        }
    }
}
