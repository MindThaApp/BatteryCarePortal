namespace Portal.Core.Tray;

/// <summary>
/// Whether the tray menu's Charge limit item works right now. Set from two places that change at different times (the
/// device check and the last status read), and the item takes the result each time, so it is enabled again as soon as
/// every cause has gone, without waiting for a battery change.
/// </summary>
public sealed class TrayLimitItemState
{
    private bool _savedStateUsable = true;
    private bool _hasController;
    private bool _limitAvailable;
    private bool _lockHeld;
    private bool _readSinceWrite = true;

    /// <summary>
    /// Also off while a write holds the laptop and, after it let go, until a read came back: until then the item shows a
    /// reading from before the write.
    /// </summary>
    public bool IsEnabled => _savedStateUsable && _hasController && _limitAvailable && !_lockHeld && _readSinceWrite;

    /// <summary>The device check or the controller changed.</summary>
    public bool Capabilities(bool hasController, bool limitAvailable)
    {
        _hasController = hasController;
        _limitAvailable = limitAvailable;
        return IsEnabled;
    }

    /// <summary>A write took or let go of the laptop's write lock (also one that has not answered).</summary>
    public bool Writing(bool lockHeld)
    {
        if (lockHeld) _readSinceWrite = false;
        _lockHeld = lockHeld;
        return IsEnabled;
    }

    /// <summary>A status read came back while nothing wrote: the item may follow the laptop again.</summary>
    public bool ReadCameBack(bool savedStateUsable)
    {
        _savedStateUsable = savedStateUsable;
        if (!_lockHeld) _readSinceWrite = true;
        return IsEnabled;
    }

    /// <summary>The last status read: false while the saved charge settings stop every change.</summary>
    public bool SavedState(bool usable)
    {
        _savedStateUsable = usable;
        return IsEnabled;
    }
}
