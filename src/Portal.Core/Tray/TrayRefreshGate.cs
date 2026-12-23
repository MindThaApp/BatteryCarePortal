namespace Portal.Core.Tray;

/// <summary>
/// Which refresh of the tray flyout may start, may show its result and has to run again. One refresh reads the laptop at a
/// time, so a laptop whose reads hang ties up one thread. While a device check has not answered a refresh reads nothing, so
/// it runs beside a stuck read; what that read brings back later is older and is dropped. All calls come on one thread.
/// </summary>
public sealed class TrayRefreshGate
{
    /// <param name="Number">Newer refreshes have higher numbers.</param>
    /// <param name="CheckHangs">The check had not answered when it started.</param>
    public readonly record struct Ticket(long Number, bool CheckHangs)
    {
        /// <summary>Only such a refresh may count as a read after a write.</summary>
        public bool ReadsLaptop => !CheckHangs;
    }

    private long _issued;
    private long _applied;
    private bool _reading;
    private bool _again;

    /// <summary>Null while a read is out: that one's end asks to run again.</summary>
    public Ticket? Start(bool checkHangs)
    {
        if (!checkHangs)
        {
            if (_reading)
            {
                _again = true;
                return null;
            }
            _reading = true;
        }
        return new Ticket(++_issued, checkHangs);
    }

    /// <summary>False when a newer refresh was shown, or the check stopped or started answering meanwhile.</summary>
    public bool TryApply(Ticket ticket, bool checkHangsNow)
    {
        if (ticket.CheckHangs != checkHangsNow || ticket.Number < _applied) return false;
        _applied = ticket.Number;
        return true;
    }

    /// <summary>Every started refresh ends here, also a failed or dropped one. True when another one has to run.</summary>
    /// <param name="askAgain">Something changed during the reads.</param>
    public bool End(Ticket ticket, bool checkHangsNow, bool askAgain)
    {
        bool again = askAgain || ticket.CheckHangs != checkHangsNow;
        if (ticket.ReadsLaptop)
        {
            _reading = false;
            again |= _again;
            _again = false;
        }
        return again;
    }
}
