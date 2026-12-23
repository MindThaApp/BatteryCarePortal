namespace Portal.Core.Tray;

/// <summary>
/// When the tray reads the laptop again by itself after a read of the limit failed: soon at first, then less often, so a
/// laptop that cannot be read for hours is not asked every 30 seconds. Reads only. The caller owns the one timer; this says
/// whether to start it and for how long. All calls come on the tray's thread.
/// </summary>
public sealed class ReadAgainSchedule
{
    /// <summary>The pause after the first, second, third and every later failed read in a row.</summary>
    public static IReadOnlyList<TimeSpan> Delays { get; } =
        new[] { TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(60), TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(5) };

    private int _next;
    private bool _waiting;
    private bool _closed;

    /// <summary>
    /// A read failed. The pause to start the timer with, or null to leave it alone: it already waits (a battery change may
    /// read in between; that neither postpones the timer nor makes the pauses longer), or the app is closing.
    /// </summary>
    public TimeSpan? ReadFailed()
    {
        if (_closed || _waiting) return null;
        _waiting = true;
        TimeSpan pause = Delays[_next];
        _next = Math.Min(_next + 1, Delays.Count - 1);
        return pause;
    }

    /// <summary>A read worked: stop the timer; the next failure starts with the short pause again.</summary>
    public void ReadWorked()
    {
        _next = 0;
        _waiting = false;
    }

    /// <summary>The timer fired. True: read again now.</summary>
    public bool Fired()
    {
        _waiting = false;
        return !_closed;
    }

    /// <summary>The app closes: stop the timer; nothing is scheduled or read any more.</summary>
    public void Close()
    {
        _closed = true;
        _waiting = false;
    }
}
