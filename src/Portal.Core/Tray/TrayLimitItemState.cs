using Portal.Core.Battery;

namespace Portal.Core.Tray;

/// <summary>Which form the tray menu's Charge limit item has.</summary>
public enum TrayLimitItemKind
{
    /// <summary>Checked: the click turns the limit off.</summary>
    On,
    /// <summary>Not checked: the click turns the limit on at the value the item names.</summary>
    Off,
    /// <summary>The limit is off and the user never chose one: the click opens the Charging page and writes nothing.</summary>
    Choose,
    /// <summary>This version cannot change this laptop's limit: the click shows the maker's steps and writes nothing.</summary>
    MakerSteps,
}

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
    private ChargeTurnOn _turnOn;
    private bool _deviceBlocked;
    private bool _gateBlocked;
    private bool _checkAgainHelps;

    /// <summary>The menu has "Check again" below the maker's steps: the driver refused, and a device check asks it afresh without writing.</summary>
    public bool OffersCheckAgain => Kind == TrayLimitItemKind.MakerSteps && _checkAgainHelps;

    /// <summary>Not while something writes, or while a check that would block it has not answered.</summary>
    public bool CanCheckAgain => OffersCheckAgain && !_lockHeld && !_checkNotAnswered;

    private bool _checkNotAnswered;

    /// <summary>The status line that replaces the read one while a device check has not answered; otherwise null.</summary>
    public string? StatusKey => _checkNotAnswered ? "ChargeStatusCheckNotAnswered" : null;

    /// <summary>The device check that runs now has, or no longer has, gone unanswered (<see cref="DeviceCheckFlow.NotAnswered"/>).</summary>
    public bool CheckAnswer(bool notAnswered)
    {
        _checkNotAnswered = notAnswered;
        return IsEnabled;
    }

    /// <summary>The item's form for the last status read that counted.</summary>
    public TrayLimitItemKind Kind => _deviceBlocked || _gateBlocked ? TrayLimitItemKind.MakerSteps : ShownOn ? TrayLimitItemKind.On
        : _shownLimit is not null && _turnOn.NeedsChoice && _hasController && _limitAvailable ? TrayLimitItemKind.Choose : TrayLimitItemKind.Off;

    /// <summary>The value the unchecked item names and turns the limit on at; null when there is none to name.</summary>
    public int? TurnsOnAt => Kind == TrayLimitItemKind.Off && _shownLimit is not null ? _turnOn.Percent : null;

    /// <summary>
    /// Off until the first status read came back, while a write holds the laptop and, after it let go, until a read came
    /// back: until then the check mark shows a reading from before the write. Also off while the last read failed.
    /// </summary>
    public bool IsEnabled => Kind != TrayLimitItemKind.MakerSteps && _savedStateUsable && _hasController && _limitAvailable && !_lockHeld && _readSinceWrite && !_clickRunning && !_checkNotAnswered;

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

    /// <summary>The check mark: the laptop's limit was on in the last status read that worked and ran while nothing wrote.</summary>
    public bool ShownOn => _shownLimit is int limit && limit < 100;

    /// <summary>The limit that read found, for the tray glyph's tick; null before the first such read.</summary>
    public int? ShownLimit => _shownLimit;

    /// <summary>The device check or the controller changed.</summary>
    public bool Capabilities(bool hasController, bool limitAvailable, LimitChangeBlock block = LimitChangeBlock.None)
    {
        _deviceBlocked = block != LimitChangeBlock.None;
        if (!hasController) _gateBlocked = _checkAgainHelps = false;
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
    /// A status read of the controller came back with the laptop's limit (<paramref name="firmwareLimit"/>; 100 when off,
    /// null when it could not be read). <paramref name="read"/> is the window taken right before the read. Only a read that
    /// worked and ran while nothing wrote sets the check mark and turns the item on again; any other read turns it off until
    /// the next one and leaves the last known check mark: a limit that could not be read is not known, never off.
    /// </summary>
    public bool StatusRead(ChargeReadWindow read, bool savedStateUsable, int? firmwareLimit, ChargeTurnOn turnOn = default,
        LimitChangeBlock block = LimitChangeBlock.None)
    {
        // Not a reading of the limit but of the write gate, so it counts whatever wrote meanwhile.
        _gateBlocked = block != LimitChangeBlock.None;
        _checkAgainHelps = LimitChangeBlocks.CanCheckAgain(block, _hasController);
        _savedStateUsable = savedStateUsable;
        if (!_clickRunning && firmwareLimit is int limit && read.RanWhileNothingWrote())
        {
            _shownLimit = limit;
            _turnOn = turnOn;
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

    /// <summary>
    /// What the tray tooltip says for the status of a read: when the laptop's limit could not be read
    /// (<paramref name="firmwareLimit"/> null), that is why the item is off, so it comes before what happened to the limit
    /// earlier. A cause that stops every change by itself (saved state, write gate, a running write) stays.
    /// </summary>
    public static ChargeStatusKind TooltipKind(ChargeStatusKind status, int? firmwareLimit) =>
        firmwareLimit is null && status is ChargeStatusKind.ChangedElsewhere or ChargeStatusKind.ReapplyFailed or ChargeStatusKind.NeedsReapply
            or ChargeStatusKind.WrittenNotKnown
            ? ChargeStatusKind.Unreadable
            : status;
}
