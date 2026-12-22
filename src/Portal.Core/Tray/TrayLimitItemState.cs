using Portal.Core.Battery;

namespace Portal.Core.Tray;

/// <summary>
/// The tray menu's Charge limit item: whether it works right now and what its check mark shows. Set from the device check,
/// the write lock's events and the tray's own status reads of the controller, and the item takes the result each time, so
/// it is enabled again as soon as every cause has gone, without waiting for a battery change.
/// The check mark comes only from a status read that ran while nothing wrote (never from the device check), so after a
/// write from any surface (the menu, the flyout, the Charging page, a top-up) it shows the laptop again, and a click aims at
/// the opposite of what it shows.
/// </summary>
public sealed class TrayLimitItemState
{
    private bool _savedStateUsable = true;
    private bool _hasController;
    private bool _limitAvailable;
    private bool _lockHeld;
    private bool _readSinceWrite;
    private int? _shownLimit;

    /// <summary>
    /// Off until the first status read came back, while a write holds the laptop and, after it let go, until a read came
    /// back: until then the check mark shows a reading from before the write.
    /// </summary>
    public bool IsEnabled => _savedStateUsable && _hasController && _limitAvailable && !_lockHeld && _readSinceWrite && !_clickRunning;

    private bool _clickRunning;

    /// <summary>
    /// The item was clicked: off until the click's action has ended and a read after it came back, also before its write
    /// takes the lock (a read that comes back in that gap is older than the write).
    /// </summary>
    public bool Clicked()
    {
        _clickRunning = true;
        _readSinceWrite = false;
        return IsEnabled;
    }

    /// <summary>The click's action ended (written, refused or dropped); the next status read decides.</summary>
    public bool ClickEnded()
    {
        _clickRunning = false;
        return IsEnabled;
    }

    /// <summary>The check mark: the laptop's limit was on in the last status read that ran while nothing wrote.</summary>
    public bool ShownOn => _shownLimit is int limit && limit < 100;

    /// <summary>The limit that read found, for the tray glyph's tick; null before the first such read.</summary>
    public int? ShownLimit => _shownLimit;

    /// <summary>The device check or the controller changed.</summary>
    public bool Capabilities(bool hasController, bool limitAvailable)
    {
        _hasController = hasController;
        _limitAvailable = limitAvailable;
        return IsEnabled;
    }

    /// <summary>A write took or let go of the laptop's write lock (also one that has not answered). Delivered late is fine.</summary>
    public bool Writing(bool lockHeld)
    {
        if (lockHeld) _readSinceWrite = false;
        _lockHeld = lockHeld;
        return IsEnabled;
    }

    /// <summary>
    /// A status read of the controller came back with the laptop's limit (<paramref name="firmwareLimit"/>; 100 or null
    /// when off). <paramref name="read"/> is the window taken right before the read. Only a read that ran while nothing
    /// wrote sets the check mark and turns the item on again; any other read turns it off until the next one, which the
    /// lock's release asks for.
    /// </summary>
    public bool StatusRead(ChargeReadWindow read, bool savedStateUsable, int? firmwareLimit)
    {
        _savedStateUsable = savedStateUsable;
        if (!_clickRunning && read.RanWhileNothingWrote())
        {
            _shownLimit = firmwareLimit;
            _lockHeld = false;
            _readSinceWrite = true;
        }
        else
        {
            _lockHeld = read.HeldNow;
            _readSinceWrite = false;
        }
        return IsEnabled;
    }
}
