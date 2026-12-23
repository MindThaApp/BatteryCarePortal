namespace Portal.Core.Battery;

/// <summary>What the app shows for one unattended outcome.</summary>
/// <param name="KeepForPage">The Charging page and the status line may show this result.</param>
/// <param name="Notice">The Windows notification to raise, or None.</param>
public readonly record struct ReapplyReport(bool KeepForPage, ReapplyNotice Notice);

/// <summary>
/// Decides what the running app shows after an unattended re-apply (start, wake) or a top-up end. A result that is tried
/// again by itself shows nothing; a notification is raised only for news (see <see cref="ReapplyNoticeGate"/>).
/// </summary>
public sealed class ReapplyReporter
{
    private readonly ReapplyNoticeGate _gate = new();

    public ReapplyReport Reapplied(ChargeActionResult result) =>
        !ChargeResultDisplay.Shows(result) ? default : new ReapplyReport(true, _gate.Next(result));

    /// <summary>The start's re-apply could not run at all (<see cref="DeviceCheckFlow"/>).</summary>
    public ReapplyNotice StartEnded(ReapplyNotice cause, DateTimeOffset? topUp) => _gate.StartEnded(cause, topUp);

    /// <summary>Only a limit another tool set is kept for the page; a top-up that could not end is told every time.</summary>
    public ReapplyReport TopUpEnded(TopUpCheckResult ended)
    {
        if (!ChargeResultDisplay.Shows(ended.Result)) return default;
        bool keep = ended.Result.Status == ChargeActionStatus.ChangedElsewhere;
        return new ReapplyReport(keep, ended.NeedsUser ? _gate.TopUpNotEnded(ended.Result) : ReapplyNotice.None);
    }
}

public static class ChargeResultDisplay
{
    /// <summary>False for a result that will be tried again by itself: no info bar, notification or status text.</summary>
    public static bool Shows(ChargeActionResult result) => !result.WillRetry;
}

/// <summary>Resource keys for the Windows notification of each <see cref="ReapplyNotice"/>. The texts name the cause, never a button the page may not show, and claim "off" only where the laptop said so.</summary>
public static class LimitOffNoticeText
{
    public static string? TitleKey(ReapplyNotice notice) => notice switch
    {
        ReapplyNotice.None => null,
        ReapplyNotice.LimitOff => "NotifyLimitOffTitle",
        ReapplyNotice.TopUpUnfinished => "NotifyTopUpUnfinishedTitle",
        ReapplyNotice.ReadRefused or ReapplyNotice.LimitNotRead or ReapplyNotice.SavedChoiceLocked or ReapplyNotice.SavedChoiceUnusable
            or ReapplyNotice.SavedChoiceNewer or ReapplyNotice.NotAnswered => "NotifyLimitNotKnownTitle",
        ReapplyNotice.LimitNotConfirmed => "NotifyLimitNotConfirmedTitle",
        _ => "NotifyLimitNotPutBackTitle",
    };

    public static string? TextKey(ReapplyNotice notice) => notice switch
    {
        ReapplyNotice.LimitOff => "NotifyLimitOffText",
        ReapplyNotice.OriginalsUnusable => "NotifyOriginalsUnusableText",
        ReapplyNotice.StateFileLocked => "NotifyStateFileLockedText",
        ReapplyNotice.StateFileNewer => "NotifyStateFileNewerText",
        ReapplyNotice.WrittenNotKnown => "NotifyLimitNotKnownText",
        ReapplyNotice.TopUpUnfinished => "NotifyTopUpUnfinishedText",
        ReapplyNotice.ReadRefused => "NotifyReadRefusedText",
        ReapplyNotice.LimitNotRead => "NotifyLimitNotReadText",
        ReapplyNotice.LimitNotConfirmed => "NotifyLimitNotConfirmedText",
        ReapplyNotice.CannotChange => "NotifyCannotChangeText",
        ReapplyNotice.SavedChoiceLocked => "NotifySavedChoiceLockedText",
        ReapplyNotice.SavedChoiceUnusable => "NotifySavedChoiceUnusableText",
        ReapplyNotice.SavedChoiceNewer => "NotifySavedChoiceNewerText",
        ReapplyNotice.ChangeRunning => "NotifyChangeRunningText",
        ReapplyNotice.NotAnswered => "NotifyNotAnsweredText",
        _ => null,
    };
}
