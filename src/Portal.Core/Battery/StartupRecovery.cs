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
}

/// <summary>Shows each problem once: every wake finds the same one again, and only a different or new outcome is news.</summary>
public sealed class ReapplyNoticeGate
{
    private ReapplyNotice _shown;

    /// <summary>After an unattended re-apply at start or wake.</summary>
    public ReapplyNotice Next(ChargeActionResult result)
    {
        if (result.WillRetry) return ReapplyNotice.None;
        ReapplyNotice notice = StartupRecovery.NeedsUserNotice(result) ? StartupRecovery.CauseOf(result) : ReapplyNotice.None;
        if (notice == _shown) return ReapplyNotice.None;
        return _shown = notice;
    }

    /// <summary>After the running app could not end a top-up: always news, because it happens once per top-up.</summary>
    public ReapplyNotice TopUpNotEnded(ChargeActionResult result) => _shown = StartupRecovery.CauseOf(result);
}

/// <summary>
/// Crash and logon recovery rules. At logon the firmware interface or driver may not be ready for the first device
/// check; when the saved intent shows an unfinished top-up or a pending re-apply, the check is tried again a few times.
/// </summary>
public static class StartupRecovery
{
    public static IReadOnlyList<TimeSpan> RetryDelays { get; } =
        new[] { TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(5) };

    /// <summary>True when the saved intent still needs the limit put back automatically. Read-only.</summary>
    public static bool ShouldRetryCheck(ChargeIntentStore intents) =>
        intents.Load(out ChargeIntent? intent) == AtomicJsonFile.ReadStatus.Ok &&
        intent is { Managed: true, LimitOn: true, ReapplyFailed: false } &&
        (intent.TopUpActive || intent.NeedsReapply);

    /// <summary>
    /// Unattended re-apply outcomes that leave the limit off until the user acts. The app tells the user with a
    /// notification that opens the Charging page; it never raises an administrator prompt by itself.
    /// </summary>
    public static bool NeedsUserNotice(ChargeActionResult result) =>
        !result.WillRetry && result.Status is ChargeActionStatus.NeedsElevation or ChargeActionStatus.Failed or ChargeActionStatus.ReadBackMismatch
            or ChargeActionStatus.OriginalsUnavailable
        // Not known, and the laptop says it is off. A laptop that cannot be read is read again; the page shows it meanwhile.
        || result is { WillRetry: false, Status: ChargeActionStatus.WrittenNotKnown, State.Limit: 100 };

    public static ReapplyNotice CauseOf(ChargeActionResult result) => result.SavedState switch
    {
        IntentFileState.Unusable => ReapplyNotice.OriginalsUnusable,
        IntentFileState.Locked => ReapplyNotice.StateFileLocked,
        IntentFileState.Newer => ReapplyNotice.StateFileNewer,
        _ => result.Status == ChargeActionStatus.WrittenNotKnown ? ReapplyNotice.WrittenNotKnown : ReapplyNotice.LimitOff,
    };
}
