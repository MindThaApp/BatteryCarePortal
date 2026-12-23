namespace Portal.Core.Battery;

/// <summary>What a notification about a limit that was not put back says. Each one names its cause.</summary>
public enum ReapplyNotice
{
    None,
    /// <summary>The laptop reports that the limit is off; the Charging page offers to put it back.</summary>
    LimitOff,
    /// <summary>The saved originals are missing or damaged; the Charging page offers the reset.</summary>
    OriginalsUnusable,
    /// <summary>A saved state file is locked; the Charging page offers to check again.</summary>
    StateFileLocked,
    /// <summary>A saved state file comes from a newer version; the Charging page offers the update.</summary>
    StateFileNewer,
    /// <summary>The limit is off and nothing proves that it was ever set; the Charging page offers to turn it on again.</summary>
    WrittenNotKnown,
    /// <summary>The app's own top-up cannot be ended here and the limit is still off; the Charging page says what helps.</summary>
    TopUpUnfinished,
    /// <summary>The laptop refuses read after read, so nobody knows whether the limit is on; the page offers the maker's steps and a new check.</summary>
    ReadRefused,
    /// <summary>The laptop could not be read this time and nothing was changed, so nobody knows whether the limit is on; the page reads it again.</summary>
    LimitNotRead,
    /// <summary>The change was tried, and the laptop did not report the limit after it: it may be on or not.</summary>
    LimitNotConfirmed,
    /// <summary>No way to change the limit was found, or something holds it back; the page names it and offers what fixes it.</summary>
    CannotChange,
    /// <summary>The saved intent cannot be read, so nobody knows whether a limit has to be put back; the page checks again.</summary>
    SavedChoiceLocked,
    /// <summary>As <see cref="SavedChoiceLocked"/>, because the file is damaged; the page offers what helps.</summary>
    SavedChoiceUnusable,
    /// <summary>As <see cref="SavedChoiceLocked"/>, because the file comes from a newer version; the page offers the update.</summary>
    SavedChoiceNewer,
    /// <summary>Another change held the laptop each time.</summary>
    ChangeRunning,
    /// <summary>The laptop has not answered for over a minute.</summary>
    NotAnswered,
}

/// <summary>What the saved intent still needs from the start of the app.</summary>
/// <param name="Any">The limit still has to be put back, or may have to: the file is in use, and trying again can help.</param>
/// <param name="Saved">Whether the file could be read. Anything but Ok: what it says is not known.</param>
/// <param name="TopUp">The top-up it is for: its saved end time, which no other top-up has.</param>
public readonly record struct PendingStart(bool Any, IntentFileState Saved = IntentFileState.Ok, DateTimeOffset? TopUp = null)
{
    public bool Locked => Saved == IntentFileState.Locked;

    /// <summary>The saved intent has a top-up that is running and not past its end: no re-apply is waiting for it.</summary>
    public bool TopUpRunning { get; init; }

    /// <summary>The user's own top-up of this run is running: it turned the limit off, so nothing has to be put back.</summary>
    /// <param name="topUpStartedThisRun"><see cref="ChargeWriteLock.TopUpStarted"/>.</param>
    public bool OwnTopUpRunning(bool topUpStartedThisRun) => TopUpRunning && topUpStartedThisRun;

    /// <summary>What the pages and the tooltip call a limit that is not back. For what is shown only, never for a retry.</summary>
    public bool LimitNotBack(bool topUpStartedThisRun) => Any && !OwnTopUpRunning(topUpStartedThisRun);

    /// <summary>The user is told when the start ends like this. A damaged or newer file is never tried again, but nobody knows what it holds.</summary>
    public bool NeedsTelling => Any || Saved != IntentFileState.Ok;
}

/// <summary>Shows each problem once: every wake finds the same one again, and only a different or new outcome is news.</summary>
public sealed class ReapplyNoticeGate
{
    private ReapplyNotice _shown;
    /// <summary>The top-ups told in this run: once each, whatever the cause, also when "told" could not be saved.</summary>
    private readonly HashSet<DateTimeOffset> _told = [];
    /// <summary>A limit that is not back was told and is not in order yet. A later cause without a top-up of its own is still the same story.</summary>
    private bool _open;
    /// <summary>Told while the saved file could not be read: it was about the top-up an earlier run left, if there is one.</summary>
    private bool _toldUnread;

    /// <summary>After an unattended re-apply at start or wake.</summary>
    public ReapplyNotice Next(ChargeActionResult result)
    {
        ReapplyNotice notice = StartupRecovery.NeedsUserNotice(result) ? StartupRecovery.CauseOf(result) : ReapplyNotice.None;
        // Nothing was found out, so what was told still stands.
        if (result.WillRetry || (notice == ReapplyNotice.None && StartupRecovery.CouldNotRun(result))) return ReapplyNotice.None;
        ReapplyNotice before = _shown;
        _shown = notice;
        if (notice == ReapplyNotice.None)
        {
            _open = false;
            return notice;
        }
        bool news = result.UnfinishedTopUp is { } topUp ? IsNews(topUp, result) : notice != before && !_open;
        return news && !SavedAsTold(result) ? notice : ReapplyNotice.None;
    }

    /// <summary>The start ended and its re-apply could not run.</summary>
    public ReapplyNotice StartEnded(ReapplyNotice cause, DateTimeOffset? topUp)
    {
        if (topUp is { } id ? !_told.Add(id) : _open) return ReapplyNotice.None;
        _open = true;
        _toldUnread |= topUp is null;
        return _shown = cause;
    }

    /// <summary>After the running app could not end a top-up: always news, because it happens once per top-up.</summary>
    public ReapplyNotice TopUpNotEnded(ChargeActionResult result)
    {
        _shown = StartupRecovery.CauseOf(result);
        bool news = result.UnfinishedTopUp is not { } topUp || IsNews(topUp, result);
        return news && !SavedAsTold(result) ? _shown : ReapplyNotice.None;
    }

    private bool IsNews(DateTimeOffset topUp, ChargeActionResult result)
    {
        _open = true;
        bool toldUnread = _toldUnread && result.LeftByEarlierRun;
        if (toldUnread) _toldUnread = false;
        return _told.Add(topUp) && !toldUnread;
    }

    /// <summary>Told once per top-up, also across restarts: the saved record says so, and a new top-up is news again.</summary>
    private static bool SavedAsTold(ChargeActionResult result) => result is { TopUpUnfinished: true, TopUpNoticeShown: true };
}

/// <summary>
/// The one unattended re-apply of a start, with the proof it asks for (<see cref="ChargeLimitController.ReapplyAsync"/>). It
/// belongs to the start, not to a check: it runs once, after the first device check that finds a controller, also when that is
/// one the user asked for ("Check again") after the start's own tries had ended. Every later check only reads.
/// </summary>
public sealed class StartupReapply
{
    /// <summary>The re-apply of this start ran. One that another change or a locked file kept from running does not count.</summary>
    public bool Done { get; private set; }

    /// <summary>Runs right now. Not the same as <see cref="Done"/>: it may still turn out that it could not run.</summary>
    private bool _running;

    /// <summary>Null when there was nothing to run.</summary>
    public async Task<ChargeActionResult?> AfterCheckAsync(ChargeLimitController? controller)
    {
        if (Done || _running || controller is null) return null;
        _running = true;
        // One that stopped with an error counts: it may have written.
        bool ran = true;
        try
        {
            // The same at every try: which top-up is a leftover and which one the user's own is decided under the write lock.
            ChargeActionResult result = await Task.Run(() => controller.ReapplyAsync(ReapplyReason.Startup));
            ran = !StartupRecovery.CouldNotRun(result);
            return result;
        }
        finally
        {
            _running = false;
            Done = ran;
        }
    }
}

/// <summary>
/// Crash and logon recovery rules. At logon the firmware interface or driver may not be ready for the first device
/// check; when the saved intent shows an unfinished top-up or a pending re-apply, the check is tried again a few times.
/// </summary>
public static class StartupRecovery
{
    public static IReadOnlyList<TimeSpan> RetryDelays { get; } =
        new[] { TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(5) };

    /// <summary>Whether the saved intent still needs the limit put back automatically; a locked file may, so it counts. Read-only.</summary>
    /// <param name="time">The clock a running top-up's end is compared with; null: the system's.</param>
    public static PendingStart PendingOf(ChargeIntentStore intents, TimeProvider? time = null) => intents.Load(out ChargeIntent? intent) switch
    {
        AtomicJsonFile.ReadStatus.Locked => new(Any: true, IntentFileState.Locked),
        AtomicJsonFile.ReadStatus.Damaged => new(Any: false, IntentFileState.Unusable),
        AtomicJsonFile.ReadStatus.Newer => new(Any: false, IntentFileState.Newer),
        AtomicJsonFile.ReadStatus.Ok when intent is { Managed: true, LimitOn: true, ReapplyFailed: false } && (intent.TopUpActive || intent.NeedsReapply) =>
            new(Any: true, TopUp: intent.TopUpActive ? intent.TopUpUntil : null)
            {
                TopUpRunning = intent is { TopUpActive: true, NeedsReapply: false } && intent.TopUpUntil > (time ?? TimeProvider.System).GetUtcNow(),
            },
        _ => default,
    };

    /// <summary>Another change or a file in use stopped it before any write, and the same call can work a moment later.</summary>
    public static bool CouldNotRun(ChargeActionResult result) => result.Status == ChargeActionStatus.Busy
        || result is { Status: ChargeActionStatus.StateFileUnavailable or ChargeActionStatus.OriginalsUnavailable, SavedState: IntentFileState.Locked };

    /// <summary>
    /// Unattended re-apply outcomes that leave the limit off until the user acts. The app tells the user with a
    /// notification that opens the Charging page; it never raises an administrator prompt by itself.
    /// </summary>
    public static bool NeedsUserNotice(ChargeActionResult result) =>
        !result.WillRetry && result.Status is ChargeActionStatus.NeedsElevation or ChargeActionStatus.Failed or ChargeActionStatus.ReadBackMismatch
            or ChargeActionStatus.OriginalsUnavailable
        // The driver refused: silent before, although the app's own top-up had turned the limit off.
        || result is { WillRetry: false, TopUpUnfinished: true } or { WillRetry: false, Refusal: WriteRefusal.ReadRefused }
        // Any other refusal, while a top-up still has to end.
        || result is { WillRetry: false, Refusal: not WriteRefusal.None, UnfinishedTopUp: not null }
        // Not known, and the laptop says it is off. A laptop that cannot be read is read again; the page shows it meanwhile.
        || result is { WillRetry: false, Status: ChargeActionStatus.WrittenNotKnown, State.Limit: 100 }
        // The saved choice stays unreadable until somebody acts, and a limit may be waiting in it. One in use is tried again.
        || result is { WillRetry: false, Status: ChargeActionStatus.StateFileUnavailable, SavedState: IntentFileState.Unusable or IntentFileState.Newer };

    /// <summary>"Off" only where the laptop reported it.</summary>
    public static ReapplyNotice CauseOf(ChargeActionResult result) => result.SavedState switch
    {
        IntentFileState.Unusable => result.Status == ChargeActionStatus.StateFileUnavailable ? ReapplyNotice.SavedChoiceUnusable : ReapplyNotice.OriginalsUnusable,
        IntentFileState.Locked => ReapplyNotice.StateFileLocked,
        IntentFileState.Newer => result.Status == ChargeActionStatus.StateFileUnavailable ? ReapplyNotice.SavedChoiceNewer : ReapplyNotice.StateFileNewer,
        _ => result.TopUpUnfinished ? ReapplyNotice.TopUpUnfinished
            : result.Refusal == WriteRefusal.ReadRefused ? ReapplyNotice.ReadRefused
            : result.Refusal != WriteRefusal.None ? ReapplyNotice.CannotChange
            : result.Status == ChargeActionStatus.WrittenNotKnown ? ReapplyNotice.WrittenNotKnown
            : result.State?.Limit == 100 ? ReapplyNotice.LimitOff
            : result.Status == ChargeActionStatus.NeedsElevation ? ReapplyNotice.CannotChange
            // Nothing was written, and the laptop could not be read: on or off is not known.
            : result.NotAttempted && result.State?.Limit is null ? ReapplyNotice.LimitNotRead
            : ReapplyNotice.LimitNotConfirmed,
    };
}
