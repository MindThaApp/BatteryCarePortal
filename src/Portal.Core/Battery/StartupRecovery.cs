namespace Portal.Core.Battery;

/// <summary>What a notification about a limit that was not put back says. Each one names its cause.</summary>
public enum ReapplyNotice
{
    None,
    /// <summary>The limit is off; the Charging page offers to put it back.</summary>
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
    /// <summary>The laptop could not be read this time, so nobody knows whether the limit is on; the page reads it again.</summary>
    LimitNotRead,
    /// <summary>No way to change the limit was found, or something holds it back; the page names it and offers what fixes it.</summary>
    CannotChange,
    /// <summary>The saved intent cannot be read, so nobody knows whether a limit has to be put back; the page checks again.</summary>
    SavedChoiceLocked,
    /// <summary>Another change held the laptop each time.</summary>
    ChangeRunning,
    /// <summary>The laptop has not answered for over a minute.</summary>
    NotAnswered,
}

/// <summary>What the saved intent still needs from the start of the app.</summary>
/// <param name="Any">The limit still has to be put back, or that cannot be known (<paramref name="Locked"/>).</param>
/// <param name="Locked">The file is in use, so what it says is not known.</param>
/// <param name="TopUp">The top-up it is for: its saved end time, which no other top-up has.</param>
public readonly record struct PendingStart(bool Any, bool Locked = false, DateTimeOffset? TopUp = null);

/// <summary>Shows each problem once: every wake finds the same one again, and only a different or new outcome is news.</summary>
public sealed class ReapplyNoticeGate
{
    private ReapplyNotice _shown;
    /// <summary>The top-ups told in this run: once each, whatever the cause, also when "told" could not be saved.</summary>
    private readonly HashSet<DateTimeOffset> _told = [];

    /// <summary>After an unattended re-apply at start or wake.</summary>
    public ReapplyNotice Next(ChargeActionResult result)
    {
        if (result.WillRetry) return ReapplyNotice.None;
        ReapplyNotice notice = StartupRecovery.NeedsUserNotice(result) ? StartupRecovery.CauseOf(result) : ReapplyNotice.None;
        ReapplyNotice before = _shown;
        _shown = notice;
        if (notice == ReapplyNotice.None) return notice;
        bool news = result.UnfinishedTopUp is { } topUp ? _told.Add(topUp) : notice != before;
        return news && !SavedAsTold(result) ? notice : ReapplyNotice.None;
    }

    /// <summary>The start ended and its re-apply could not run.</summary>
    public ReapplyNotice StartEnded(ReapplyNotice cause, DateTimeOffset? topUp)
    {
        if (topUp is { } id && !_told.Add(id)) return ReapplyNotice.None;
        return _shown = cause;
    }

    /// <summary>After the running app could not end a top-up: always news, because it happens once per top-up.</summary>
    public ReapplyNotice TopUpNotEnded(ChargeActionResult result)
    {
        _shown = StartupRecovery.CauseOf(result);
        bool news = result.UnfinishedTopUp is not { } topUp || _told.Add(topUp);
        return news && !SavedAsTold(result) ? _shown : ReapplyNotice.None;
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

    /// <summary>A controller was there before, so the user may have started a top-up of their own since.</summary>
    private bool _userCouldAct;

    /// <summary>Null when there was nothing to run.</summary>
    public async Task<ChargeActionResult?> AfterCheckAsync(ChargeLimitController? controller)
    {
        if (Done || controller is null) return null;
        Done = true;
        // A top-up that runs at the first try is a leftover of the last run and ends now. Later it may be the user's own: as
        // after a wake it keeps running, and the running app ends it in time. One that is over is ended either way.
        ReapplyReason reason = _userCouldAct ? ReapplyReason.Resume : ReapplyReason.Startup;
        _userCouldAct = true;
        ChargeActionResult result = await Task.Run(() => controller.ReapplyAsync(reason));
        if (CouldNotRun(result)) Done = false;
        return result;
    }

    /// <summary>Nothing was read or written, and the same call can work a moment later.</summary>
    private static bool CouldNotRun(ChargeActionResult result) =>
        result.Status == ChargeActionStatus.Busy || result is { Status: ChargeActionStatus.StateFileUnavailable, SavedState: IntentFileState.Locked };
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
    public static PendingStart PendingOf(ChargeIntentStore intents) => intents.Load(out ChargeIntent? intent) switch
    {
        AtomicJsonFile.ReadStatus.Locked => new(Any: true, Locked: true),
        AtomicJsonFile.ReadStatus.Ok when intent is { Managed: true, LimitOn: true, ReapplyFailed: false } && (intent.TopUpActive || intent.NeedsReapply) =>
            new(Any: true, TopUp: intent.TopUpActive ? intent.TopUpUntil : null),
        _ => default,
    };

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
        || result is { WillRetry: false, Status: ChargeActionStatus.WrittenNotKnown, State.Limit: 100 };

    public static ReapplyNotice CauseOf(ChargeActionResult result) => result.SavedState switch
    {
        IntentFileState.Unusable => ReapplyNotice.OriginalsUnusable,
        IntentFileState.Locked => ReapplyNotice.StateFileLocked,
        IntentFileState.Newer => ReapplyNotice.StateFileNewer,
        _ => result.TopUpUnfinished ? ReapplyNotice.TopUpUnfinished
            : result.Refusal == WriteRefusal.ReadRefused ? ReapplyNotice.ReadRefused
            : result.Refusal != WriteRefusal.None ? ReapplyNotice.CannotChange
            : result.Status == ChargeActionStatus.WrittenNotKnown ? ReapplyNotice.WrittenNotKnown
            // Nothing was written, and the laptop could not be read: on or off is not known.
            : result is { Status: ChargeActionStatus.Failed, NotAttempted: true, State: { Limit: null } } ? ReapplyNotice.LimitNotRead
            : ReapplyNotice.LimitOff,
    };
}
