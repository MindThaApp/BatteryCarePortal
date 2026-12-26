namespace Portal.Core.Services;

/// <summary>
/// Adds handlers to <c>Microsoft.Win32.SystemEvents</c> from a WinUI thread. SystemEvents calls a handler through the
/// synchronization context of the thread that added it, with Send. WinUI's context only throws there; SystemEvents hides the
/// error and removes the handler, so it never runs. Added through here, a handler runs on the thread of SystemEvents: it must
/// be quick and use the dispatcher queue for anything on the screen.
/// </summary>
public static class SystemEventsOffUi
{
    /// <summary>Runs <paramref name="add"/>, the <c>+=</c>, without the calling thread's context.</summary>
    public static void Add(Action add)
    {
        ArgumentNullException.ThrowIfNull(add);
        SynchronizationContext? ui = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(null);
        try
        {
            add();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(ui);
        }
    }
}
