namespace Portal.Core.Services;

/// <summary>What the pages have to say about crash reports, one per cause.</summary>
public enum CrashNoticeKind
{
    /// <summary>Switched off for this run; the save failed and can be tried again.</summary>
    OffNotSaved,

    /// <summary>As <see cref="OffNotSaved"/>, in the file of a newer version: trying again cannot work.</summary>
    OffNotSavedNewer,

    Locked,
    Damaged,
    Newer,
}

/// <summary>The one button beside the words. None when no button can work.</summary>
public enum CrashNoticeAction
{
    None,
    TryAgain,
    KeepOff,
}

/// <summary>
/// The words, the button and the switch for a crash report choice that is not simply as stored. Settings and the welcome
/// show the same. A switch on that could not be saved is not in here: the pages show it as any other failed save.
/// </summary>
/// <param name="TextKey">The string resource of the sentence.</param>
/// <param name="Detail">The technical reason, shown under the sentence.</param>
/// <param name="SwitchDisabledReasonKey">Why the switch cannot work now; null when it can.</param>
public sealed record CrashChoiceNotice(CrashNoticeKind Kind, string TextKey, CrashNoticeAction Action, string? Detail = null, string? SwitchDisabledReasonKey = null)
{
    public bool IsError => Kind is CrashNoticeKind.OffNotSaved or CrashNoticeKind.OffNotSavedNewer;

    public string? ActionLabelKey => Action switch
    {
        CrashNoticeAction.TryAgain => "CrashTryAgain",
        CrashNoticeAction.KeepOff => "CrashKeepOff",
        _ => null,
    };

    public string? ActionHelpKey => ActionLabelKey is { } label ? label + "Help" : null;

    /// <summary>Null when there is nothing to say.</summary>
    public static CrashChoiceNotice? For(CrashChoiceView view) => view switch
    {
        { State: CrashChoiceState.OffNotSaved, FileIsNewer: true } =>
            new(CrashNoticeKind.OffNotSavedNewer, "CrashOffNotSavedNewer", CrashNoticeAction.None, SwitchDisabledReasonKey: "CrashDisabledNewer"),
        { State: CrashChoiceState.OffNotSaved } =>
            new(CrashNoticeKind.OffNotSaved, "CrashOffNotSaved", CrashNoticeAction.TryAgain, view.Error),
        { Problem: CrashChoiceProblem.Locked } =>
            new(CrashNoticeKind.Locked, "CrashChoiceLocked", CrashNoticeAction.None, SwitchDisabledReasonKey: "CrashDisabledLocked"),
        { Problem: CrashChoiceProblem.Newer } =>
            new(CrashNoticeKind.Newer, "CrashChoiceNewer", CrashNoticeAction.None, SwitchDisabledReasonKey: "CrashDisabledNewer"),
        { Problem: CrashChoiceProblem.Damaged } =>
            new(CrashNoticeKind.Damaged, "CrashChoiceUnreadable", CrashNoticeAction.KeepOff),
        _ => null,
    };
}
