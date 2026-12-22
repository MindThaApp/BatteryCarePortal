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

    public bool IsEnabled => _savedStateUsable && _hasController && _limitAvailable;

    /// <summary>The device check or the controller changed.</summary>
    public bool Capabilities(bool hasController, bool limitAvailable)
    {
        _hasController = hasController;
        _limitAvailable = limitAvailable;
        return IsEnabled;
    }

    /// <summary>The last status read: false while the saved charge settings stop every change.</summary>
    public bool SavedState(bool usable)
    {
        _savedStateUsable = usable;
        return IsEnabled;
    }
}
