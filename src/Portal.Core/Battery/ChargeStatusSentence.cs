namespace Portal.Core.Battery;

/// <summary>Every state the charge-limit area can be in. The resource key for its sentence is "ChargeStatus" + the name.</summary>
public enum ChargeStatusKind
{
    NoBattery,
    MonitorMode,
    OneStepMissing,
    /// <summary>As <see cref="OneStepMissing"/>, and the saved limit still has to be put back.</summary>
    OneStepMissingNotBack,
    /// <summary>The maker's driver is there but did not answer (<see cref="OneStepCause.DriverNotAnswering"/>).</summary>
    DriverNotAnswering,
    /// <summary>As <see cref="DriverNotAnswering"/>, and the saved limit still has to be put back.</summary>
    DriverNotAnsweringNotBack,
    /// <summary>See <see cref="OneStepCause.CheckIncomplete"/>.</summary>
    CheckIncomplete,
    /// <summary>As <see cref="CheckIncomplete"/>, and the saved limit still has to be put back.</summary>
    CheckIncompleteNotBack,
    NotDetected,
    StateFileUnusable,
    /// <summary>The saved original firmware values are damaged, or gone while the app's own limit is on.</summary>
    OriginalsUnusable,
    /// <summary>A saved state file cannot be read right now.</summary>
    StateFileLocked,
    /// <summary>A saved state file comes from a newer version of the app.</summary>
    StateFileNewer,
    Writing,
    NeedsElevation,
    Cancelled,
    ReadBackMismatch,
    PpmOwns,
    PpmUnconfirmed,
    /// <summary>See <see cref="LimitChangeBlock.HelperOnly"/>.</summary>
    HelperOnly,
    /// <summary>See <see cref="LimitChangeBlock.NotReported"/>.</summary>
    NotReported,
    /// <summary>See <see cref="LimitChangeBlock.ReadRefused"/>.</summary>
    ReadRefused,
    /// <summary>See <see cref="LimitChangeBlock.TopUpUnfinished"/>.</summary>
    TopUpUnfinished,
    /// <summary>No controller, and the saved limit still has to be put back (see <see cref="PendingStart"/>).</summary>
    LimitNotBack,
    /// <summary>No controller, and the saved file is damaged, so nobody knows whether a limit has to be put back.</summary>
    SavedChoiceUnusable,
    BetaOff,
    NotVerified,
    ChangedElsewhere,
    ReapplyFailed,
    NeedsReapply,
    /// <summary>The saved limit was asked for, nothing proves that it was ever written, and the laptop does not report it.</summary>
    WrittenNotKnown,
    /// <summary>The limit was turned off in this app, nothing shows that the laptop took it, and it still reports a limit.</summary>
    OffNotConfirmed,
    /// <summary>A top-up is running: the limit is off until the battery is full or the top-up ends.</summary>
    TopUp,
    Unreadable,
    On,
    Off,
}


/// <summary>What the status sentence is worked out from. Plain values only, so it can be tested without hardware.</summary>
public sealed record ChargeStatusInput
{
    public DeviceSupportState Support { get; init; } = DeviceSupportState.Supported;
    /// <summary>A controller exists, so the write gate has an answer.</summary>
    public bool HasController { get; init; }
    public bool BetaOptIn { get; init; }
    /// <summary>The saved limit still has to be put back; used without a controller only.</summary>
    public bool LimitNotBack { get; init; }
    /// <summary>See <see cref="DeviceSupport.DriverCause"/>.</summary>
    public OneStepCause DriverCause { get; init; }
    public bool Busy { get; init; }
    /// <summary>Outcome of the last change the user made on this page, if it matters still.</summary>
    public ChargeActionStatus? LastAction { get; init; }
    public WriteRefusal Refusal { get; init; } = WriteRefusal.None;
    public IntentFileState IntentState { get; init; } = IntentFileState.Ok;
    public IntentFileState OriginalsState { get; init; } = IntentFileState.Ok;
    /// <summary>The app manages the limit and wants it on.</summary>
    public bool ManagedLimitOn { get; init; }
    public bool NeedsReapply { get; init; }
    public bool ReapplyFailed { get; init; }
    /// <summary>Nothing proves that the saved limit was ever written (see <see cref="ChargeIntent.IsProven"/>), and the laptop does not report it.</summary>
    public bool WrittenNotKnown { get; init; }
    /// <summary>The app was told to turn the limit off and nothing confirmed it (see <see cref="ChargeIntent.OffNotConfirmed"/>).</summary>
    public bool OffNotConfirmed { get; init; }
    /// <summary>The saved intent has a top-up running.</summary>
    public bool TopUpActive { get; init; }
    public ChargeActionStatus? LastReapply { get; init; }
    /// <summary>Limit read back from the firmware (100 = none). Null when unreadable.</summary>
    public int? Limit { get; init; }
}

/// <summary>Which short text a compact surface (the tray flyout) shows after a change.</summary>
public enum ChargeResultNotice
{
    /// <summary>Done, or cancelled by the user: nothing to show.</summary>
    None,
    Busy,
    /// <summary>The write gate refused; show its reason.</summary>
    Refused,
    /// <summary>Nothing needed doing or the request did not apply; show the result's own message.</summary>
    Message,
    /// <summary>Stopped before any firmware write.</summary>
    NotChanged,
    /// <summary>A write was attempted and did not finish as expected; the limit may have changed.</summary>
    MayHaveChanged,
    /// <summary>The click was dropped: its write could not start in time (<see cref="ChargeActionStatus.ClickExpired"/>).</summary>
    ClickExpired,
    /// <summary>The administrator approval or the helper's checks took too long (<see cref="ChargeActionStatus.HelperExpired"/>).</summary>
    HelperExpired,
    /// <summary>No limit value is known, so none was written (<see cref="ChargeActionStatus.ValueNotKnown"/>); the user chooses one.</summary>
    ValueNotKnown,
}

public static class ChargeResultNotices
{
    private const string NothingWritten = "ChargeNothingWritten";

    /// <summary>
    /// For an exception filter: marks an error that came before the write was started and never catches it, so a surface can
    /// tell "not changed" from "may have changed".
    /// </summary>
    internal static bool Mark(Exception error, bool writeStarted)
    {
        if (writeStarted) error.Data.Remove(NothingWritten);
        else error.Data[NothingWritten] = true;
        return false;
    }

    /// <summary>What to show for a change that ended in an error.</summary>
    public static ChargeResultNotice For(Exception error) =>
        error.Data.Contains(NothingWritten) ? ChargeResultNotice.NotChanged : ChargeResultNotice.MayHaveChanged;

    public static ChargeResultNotice For(ChargeActionResult result)
    {
        if (result.Succeeded || result.Status == ChargeActionStatus.Cancelled) return ChargeResultNotice.None;
        return result.Status switch
        {
            ChargeActionStatus.Busy => ChargeResultNotice.Busy,
            ChargeActionStatus.Refused => ChargeResultNotice.Refused,
            ChargeActionStatus.NothingToDo => ChargeResultNotice.Message,
            ChargeActionStatus.ClickExpired => ChargeResultNotice.ClickExpired,
            ChargeActionStatus.HelperExpired => ChargeResultNotice.HelperExpired,
            ChargeActionStatus.ValueNotKnown => ChargeResultNotice.ValueNotKnown,
            _ => result.NotAttempted ? ChargeResultNotice.NotChanged : ChargeResultNotice.MayHaveChanged,
        };
    }
}

public static class ChargeStatusSentence
{
    public const string KeyPrefix = "ChargeStatus";

    public static string ResourceKey(ChargeStatusKind kind) => KeyPrefix + kind;


    /// <summary>
    /// Without a controller, while the saved limit still has to be put back or the saved file cannot be read: the cause to show,
    /// always with a way out. Null: nothing is waiting, or the support state already names the cause and what fixes it (the
    /// driver, see <see cref="OneStep"/>, the maker's steps, or beta testing).
    /// </summary>
    public static ChargeStatusKind? NotBack(DeviceSupportState support, bool betaOptIn, bool limitNotBack, IntentFileState intent)
    {
        if (support is DeviceSupportState.OneStepMissing or DeviceSupportState.HelperOnly or DeviceSupportState.NotReported ||
            (support == DeviceSupportState.OnTestList && !betaOptIn)) return null;
        return intent switch
        {
            IntentFileState.Locked => ChargeStatusKind.StateFileLocked,
            IntentFileState.Unusable => ChargeStatusKind.SavedChoiceUnusable,
            IntentFileState.Newer => ChargeStatusKind.StateFileNewer,
            _ => limitNotBack ? ChargeStatusKind.LimitNotBack : (ChargeStatusKind?)null,
        };
    }

    /// <summary>
    /// For <see cref="DeviceSupportState.OneStepMissing"/>: its cause, and that a limit is
    /// still waiting. That is said only when the saved file could be read.
    /// </summary>
    public static ChargeStatusKind OneStep(OneStepCause cause, bool limitNotBack, IntentFileState intent)
    {
        bool waiting = limitNotBack && intent == IntentFileState.Ok;
        return cause switch
        {
            OneStepCause.DriverNotAnswering => waiting ? ChargeStatusKind.DriverNotAnsweringNotBack : ChargeStatusKind.DriverNotAnswering,
            OneStepCause.CheckIncomplete => waiting ? ChargeStatusKind.CheckIncompleteNotBack : ChargeStatusKind.CheckIncomplete,
            _ => waiting ? ChargeStatusKind.OneStepMissingNotBack : ChargeStatusKind.OneStepMissing,
        };
    }

    public static ChargeStatusKind Resolve(ChargeStatusInput i)
    {
        if (!i.HasController && NotBack(i.Support, i.BetaOptIn, i.LimitNotBack, i.IntentState) is { } waiting) return waiting;
        switch (i.Support)
        {
            case DeviceSupportState.NoBattery: return ChargeStatusKind.NoBattery;
            case DeviceSupportState.MonitorMode: return ChargeStatusKind.MonitorMode;
            case DeviceSupportState.OneStepMissing: return OneStep(i.DriverCause, i.LimitNotBack, i.IntentState);
            case DeviceSupportState.HelperOnly: return ChargeStatusKind.HelperOnly;
            case DeviceSupportState.NotReported: return ChargeStatusKind.NotReported;
        }

        if (!i.HasController)
        {
            return i.Support == DeviceSupportState.OnTestList
                ? (i.BetaOptIn ? ChargeStatusKind.NotVerified : ChargeStatusKind.BetaOff)
                : ChargeStatusKind.NotDetected;
        }

        // A newer or locked file also stops the reset, so those come first.
        if (IntentFileState.Newer == i.IntentState || IntentFileState.Newer == i.OriginalsState) return ChargeStatusKind.StateFileNewer;
        if (IntentFileState.Locked == i.IntentState || IntentFileState.Locked == i.OriginalsState) return ChargeStatusKind.StateFileLocked;
        if (i.OriginalsState == IntentFileState.Unusable) return ChargeStatusKind.OriginalsUnusable;
        if (i.IntentState == IntentFileState.Unusable) return ChargeStatusKind.StateFileUnusable;
        if (i.Busy) return ChargeStatusKind.Writing;

        switch (i.LastAction)
        {
            case ChargeActionStatus.NeedsElevation: return ChargeStatusKind.NeedsElevation;
            case ChargeActionStatus.Cancelled: return ChargeStatusKind.Cancelled;
            case ChargeActionStatus.ReadBackMismatch: return ChargeStatusKind.ReadBackMismatch;
        }

        switch (i.Refusal)
        {
            case WriteRefusal.OtherOwner: return ChargeStatusKind.PpmOwns;
            case WriteRefusal.OtherOwnerUnconfirmed: return ChargeStatusKind.PpmUnconfirmed;
            case WriteRefusal.BetaOff: return ChargeStatusKind.BetaOff;
            case WriteRefusal.HelperOnly: return i.ManagedLimitOn && i.TopUpActive && i.Limit is >= 100 ? ChargeStatusKind.TopUpUnfinished : ChargeStatusKind.HelperOnly;
            case WriteRefusal.ReadRefused: return ChargeStatusKind.ReadRefused;
            case WriteRefusal.NoReadBack: return ChargeStatusKind.NotReported;
            case WriteRefusal.NotDetected: return ChargeStatusKind.NotDetected;
        }

        if (i.ManagedLimitOn && i.WrittenNotKnown && !i.ReapplyFailed) return ChargeStatusKind.WrittenNotKnown;
        if (i.OffNotConfirmed && i.Limit is < 100) return ChargeStatusKind.OffNotConfirmed;
        if (i.LastReapply == ChargeActionStatus.ChangedElsewhere) return ChargeStatusKind.ChangedElsewhere;
        if (i.ManagedLimitOn && i.ReapplyFailed) return ChargeStatusKind.ReapplyFailed;
        if (i.ManagedLimitOn && i.NeedsReapply) return ChargeStatusKind.NeedsReapply;
        if (i.ManagedLimitOn && i.TopUpActive && i.Limit is >= 100) return ChargeStatusKind.TopUp;

        return i.Limit switch
        {
            null => ChargeStatusKind.Unreadable,
            < 100 => ChargeStatusKind.On,
            _ => ChargeStatusKind.Off,
        };
    }
}
