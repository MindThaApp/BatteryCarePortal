using Portal.Core.Battery.Backends;

namespace Portal.Core.Battery;

public enum ChargeActionStatus
{
    Applied,
    AlreadySet,
    /// <summary>The write ran and the elevated helper verified it, but the app could not read the state itself.</summary>
    AppliedNotConfirmed,
    /// <summary>Another write is in flight; nothing was done.</summary>
    Busy,
    /// <summary>The write gate refused; see <see cref="ChargeActionResult.Refusal"/>.</summary>
    Refused,
    NeedsElevation,
    Cancelled,
    ReadBackMismatch,
    /// <summary>The original firmware values could not be read or saved, or the saved ones cannot be trusted, so nothing was written.</summary>
    OriginalsUnavailable,
    /// <summary>The app's intended-state file could not be read or written, so nothing was written.</summary>
    StateFileUnavailable,
    NothingToRestore,
    /// <summary>The firmware shows a value the app did not set; the user decides.</summary>
    ChangedElsewhere,
    NothingToDo,
    Failed,
    /// <summary>A newer change was asked for after this one, so this one wrote nothing.</summary>
    Superseded,
    /// <summary>The unusable intent file was renamed aside; the app starts from a clean state.</summary>
    StateReset,
    /// <summary>The write could not start within <see cref="ChargeWriteLock.ClickValidFor"/> of the click, so nothing was written.</summary>
    ClickExpired,
    /// <summary>
    /// The administrator helper came to its first write too late (the approval or its own checks took too long) and wrote
    /// nothing. Its own cause: these take minutes, not the seconds a click is good for.
    /// </summary>
    HelperExpired,
    /// <summary>
    /// The saved limit was asked for, but nothing proves that it was ever written, and the laptop does not report it. An
    /// unattended re-apply writes nothing then; the user turns it on again.
    /// </summary>
    WrittenNotKnown,
    /// <summary>
    /// The limit was asked to be on, but no value is known: none was given, none is saved, and the laptop reports none or
    /// cannot be read. Nothing was written; the user chooses a value.
    /// </summary>
    ValueNotKnown,
}

/// <summary>How a saved state file (the intent or the original firmware values) stands for this backend.</summary>
public enum IntentFileState
{
    Ok,
    /// <summary>The file is damaged, or its values do not make sense for this backend. For the originals also: the file is gone although the app's own limit is on.</summary>
    Unusable,
    /// <summary>The file cannot be read now (in use, or access refused).</summary>
    Locked,
    /// <summary>The file was saved by a newer version of the app. This version only reads around it and never changes it.</summary>
    Newer,
}

public enum ReapplyReason
{
    /// <summary>
    /// App start. Also the crash recovery: a pending re-apply, or a top-up an earlier run left, is put right here. One that
    /// was started in this run (<see cref="ChargeWriteLock.TopUpStarted"/>) keeps running, as after a wake.
    /// </summary>
    Startup,
    Resume,
    Exit,
}

public sealed record ChargeActionResult(ChargeActionStatus Status, string Message, ChargeLimitState? State = null,
    WriteRefusal Refusal = WriteRefusal.None)
{
    public bool Succeeded => Status is ChargeActionStatus.Applied or ChargeActionStatus.AlreadySet or ChargeActionStatus.AppliedNotConfirmed;

    /// <summary>The action stopped before any firmware write was attempted.</summary>
    public bool NotAttempted { get; init; }

    /// <summary>The state of the saved file that stopped the action, or Ok when no file did.</summary>
    public IntentFileState SavedState { get; init; } = IntentFileState.Ok;

    /// <summary>
    /// The app's own top-up could not be ended because this version cannot turn the limit on again here, and the laptop
    /// reports that the limit is still off.
    /// </summary>
    public bool TopUpUnfinished { get; init; }

    /// <summary>The user was already told about that top-up (<see cref="ChargeIntent.TopUpNoticeShown"/>).</summary>
    public bool TopUpNoticeShown { get; init; }

    /// <summary>The top-up this try did not put in order (also when the write failed for good): its saved end time, which no other top-up has.</summary>
    public DateTimeOffset? UnfinishedTopUp { get; init; }

    /// <summary><see cref="UnfinishedTopUp"/> was started by an earlier run of the app; there is at most one such top-up in a run.</summary>
    public bool LeftByEarlierRun { get; init; }

    /// <summary>A file was locked when a top-up ended. Nothing changed and <see cref="TopUpMonitor"/> tries again shortly.</summary>
    public bool WillRetry { get; init; }
}

/// <summary>
/// The app's single writer for the charge limit. Allows one write at a time, saves the original firmware values before
/// the first write, saves the intended state before every change, and checks every write by reading the state back itself.
/// Unattended re-applies (start, wake, quit) never prompt for elevation, never turn a limit off, never change a limit
/// another tool set, never retry a write that was attempted and failed and never write a limit that was only asked for (see
/// <see cref="ChargeIntent.IsProven"/>); they only put the app's own steady-state limit back after a top-up or an earlier
/// re-apply that could not run.
/// </summary>
public sealed class ChargeLimitController
{
    public static readonly TimeSpan DefaultExitBudget = TimeSpan.FromSeconds(3);

    /// <summary>How often, and how far apart, locked originals are read again before a top-up end gives up for now.</summary>
    public const int LockedRetries = 3;
    public static readonly TimeSpan LockedRetryDelay = TimeSpan.FromMilliseconds(150);

    private readonly ChargeWriteLock _writeLock;
    private readonly OriginalStateStore _originals;
    private readonly ChargeIntentStore _intents;
    private readonly TimeProvider _time;

    public ChargeLimitController(IChargeLimitBackend backend, OriginalStateStore originals, ChargeIntentStore intents, TimeProvider? time = null,
        ChargeWriteLock? writeLock = null)
    {
        Backend = backend;
        _writeLock = writeLock ?? ChargeWriteLock.Process;
        _originals = originals;
        _intents = intents;
        _time = time ?? TimeProvider.System;
    }

    public IChargeLimitBackend Backend { get; }

    public bool IsBusy => _writeLock.IsHeld;

    /// <summary>How long the current write has held the write lock (from when it took it), or null when nothing writes.</summary>
    public TimeSpan? WriteLockHeldFor => _writeLock.HeldFor;

    /// <summary>The write lock's take and release count (<see cref="ChargeWriteLock.Changes"/>).</summary>
    public long WriteLockChanges => _writeLock.Changes;

    /// <summary>Call right before a status read; the result says whether a write ran during it (<see cref="ChargeWriteLock.BeginRead"/>).</summary>
    public ChargeReadWindow BeginRead() => _writeLock.BeginRead();

    /// <summary>Numbers a user change on the click; pass the number to the action so an older change never writes after a newer one.</summary>
    public long IssueChange() => _writeLock.IssueChange();

    public ChargeLimitCapabilities Capabilities => Backend.Capabilities;

    /// <summary>Read-only.</summary>
    public ChargeLimitState ReadState() => Backend.GetState();

    /// <summary>The write gate as it stands now. Read-only. A backend outside the gated base class may write only when it is simulated.</summary>
    public WriteGateResult EvaluateGate() => Backend switch
    {
        ChargeLimitBackendBase b => b.EvaluateGate(),
        // Check runs only: the simulated laptop can say that Power Plan Manager manages charging.
        FakeChargeLimitBackend { SimulatedOtherOwner: { } owner } => WriteGate.RefuseForOtherOwner(owner.Name, owner.Confirmed),
        // And stand in for a laptop whose driver refused.
        FakeChargeLimitBackend { SimulatedRefusal: { } refused } =>
            WriteGate.RefuseForBlock(refused.Block == LimitChangeBlock.ReadRefused ? WriteRefusal.ReadRefused : WriteRefusal.HelperOnly),
        { Confidence: BackendConfidence.Simulated } => new WriteGateResult(WriteGateDecision.Simulated, WriteRefusal.None, "Simulated backend."),
        _ => new WriteGateResult(WriteGateDecision.Refused, WriteRefusal.NotDetected,
            "This charge-limit interface is not checked by the write gate, so nothing was changed."),
    };

    /// <summary>The app changed this laptop's charge settings before, or cannot rule it out because the saved originals cannot be used.</summary>
    public bool HasSavedOriginals => LoadOriginals(out BackendOriginalState? original) != IntentFileState.Ok || original is not null;

    /// <summary>Whether the saved original values can be trusted. Read-only. Anything but Ok means: no firmware write and no new capture.</summary>
    public IntentFileState OriginalsState => LoadOriginals(out _);

    /// <summary>The saved intent for this backend, or null (also when the file is unusable; see <see cref="IntentState"/>).</summary>
    public ChargeIntent? LoadIntent() => LoadChecked(out ChargeIntent? intent) == IntentFileState.Ok ? intent : null;

    /// <summary>Whether the intent file can be used. Read-only.</summary>
    public IntentFileState IntentState => LoadChecked(out _);

    /// <summary>
    /// A managed intent must say what it means: "on" is a limit below 100 that this backend supports, "off" is 100.
    /// Anything else (a damaged or hand-edited file) is never acted on.
    /// </summary>
    public bool IsConsistent(ChargeIntent intent) =>
        !intent.Managed || (intent.LimitOn
            ? intent.Limit < 100 && Capabilities.IsValidLimit(intent.Limit)
            : intent.Limit == 100);

    /// <summary>
    /// The limit a request for on/off and an optional value resolves to, or null when unsupported. Also null for "on" without
    /// a value on a laptop that takes one: the app never writes a value of its own.
    /// </summary>
    public int? TargetLimit(bool on, int? value)
    {
        if (!Capabilities.SupportsLimit) return null;
        if (!on) return 100;
        if (Capabilities.Kind == ChargeLimitKind.OnOffConservation) return Capabilities.ConservationPercent;
        return value is int wanted ? Capabilities.Snap(wanted) : null;
    }

    /// <summary>User action: turns the limit on (at <paramref name="value"/> where the backend supports a value) or off. May prompt for elevation.</summary>
    /// <param name="chosen">The user set this value, or pressed a button that names it: it becomes their own limit. False for any other value.</param>
    public Task<ChargeActionResult> SetLimitAsync(bool on, int? value = null, CancellationToken cancellationToken = default, long? change = null, bool chosen = true) =>
        SetLimitCoreAsync(on, value, preferredValue: false, chosen, cancellationToken, change);

    /// <summary>
    /// User action from a surface that named the value it turns the limit on at (<paramref name="shown"/>): writes exactly
    /// that, or nothing when there is no such value or the laptop does not offer it (never the nearest one). It came from the
    /// user's own limit, so it does not replace that one (it may only be the nearest this laptop offers).
    /// </summary>
    public Task<ChargeActionResult> TurnOnAtShownAsync(int? shown, long change, CancellationToken cancellationToken = default) =>
        TargetLimit(true, shown) is int target && (shown is null || target == shown)
            ? SetLimitCoreAsync(true, shown, preferredValue: false, chosen: false, cancellationToken, change)
            : Task.FromResult(ValueNotKnown());

    /// <summary>
    /// User action from a surface without a value control of its own (the tray switch and menu, the welcome): the value is
    /// chosen from what the laptop reports and the saved intent (<see cref="ChargeLimitChoice.PreferredValue"/>), read only
    /// while this call holds the write lock. So a click never waits on a read of a laptop that another write keeps busy
    /// (it is <see cref="ChargeActionStatus.Busy"/> at once), and a read that hangs ends in
    /// <see cref="ChargeActionStatus.ClickExpired"/>, never in a write long after the click.
    /// </summary>
    public Task<ChargeActionResult> SetLimitWithPreferredValueAsync(bool on, long change, CancellationToken cancellationToken = default) =>
        SetLimitCoreAsync(on, null, preferredValue: true, chosen: false, cancellationToken, change);

    private async Task<ChargeActionResult> SetLimitCoreAsync(bool on, int? value, bool preferredValue, bool chosen, CancellationToken cancellationToken, long? change)
    {
        if (!Capabilities.SupportsLimit)
            return new(ChargeActionStatus.Failed, "This laptop does not support a charge limit.") { NotAttempted = true };
        if (!preferredValue && TargetLimit(on, value) is null) return ValueNotKnown();
        if (!_writeLock.TryEnter()) return Busy();
        bool writeStarted = false;
        try
        {
            if (Stale(change) is { } stale) return stale;
            if (preferredValue && on) value = ChargeLimitChoice.PreferredValue(Capabilities, Backend.GetState(), LoadIntent());
            // The read may have hung: the click's age is the cause then, not a missing value.
            if (Stale(change) is { } old) return old;
            if (TargetLimit(on, value) is not int target) return ValueNotKnown();
            WriteGateResult gate = EvaluateGate();
            if (!gate.Allowed) return Refused(gate.Refusal, gate.Message);
            if (!TryLoadIntent(out ChargeIntent? previous, out IntentFileState read)) return StateFileUnavailable(read);
            if (EnsureOriginals() is { } failed) return failed;
            // Checked again before the intent is saved: the reads above may have hung. The backend's own reads follow; see MayStartWrite.
            if (Stale(change) is { } late) return late;

            DateTimeOffset now = _time.GetUtcNow();
            var next = new ChargeIntent
            {
                BackendId = Backend.Id, Managed = true, LimitOn = target < 100, Limit = target, UpdatedUtc = now,
                OffAskedUtc = target < 100 ? null : now,
                // Turning off keeps the user's own limit, and so does a click that only used it.
                OwnLimit = chosen && target < 100 && ChargeLimitChoice.Suggestion(Capabilities) is not null ? target : previous?.OwnLimit,
            };
            // Only asked for until the laptop confirms it: a quit, crash or hang from here on never turns it into a write later.
            if (!Save(next)) return StateFileUnavailable();

            writeStarted = true;
            ChargeActionResult result = await WriteLimitAsync(target, allowPrompt: true, change, cancellationToken).ConfigureAwait(false);
            if (!WriteMayHaveHappened(result)) RevertIntent(previous);
            else if (result.Succeeded) MarkWritten(next);
            return result;
        }
        catch (Exception ex) when (ChargeResultNotices.Mark(ex, writeStarted)) { throw; }
        finally { _writeLock.Exit(); }
    }

    /// <summary>
    /// User action only, never automatic: while the saved original firmware values are missing or damaged, sets the limit
    /// to 100 % so the battery charges fully again. Without the originals the exact factory setting cannot be restored, and
    /// no new originals are captured. Never writes while a state file is locked or from a newer version. A usable intent
    /// file is saved as "not managed" first (and put back if the write did not happen); a damaged one is left as it is.
    /// </summary>
    public async Task<ChargeActionResult> TurnOffWithoutOriginalsAsync(CancellationToken cancellationToken = default, long? change = null)
    {
        if (!Capabilities.SupportsLimit)
            return new(ChargeActionStatus.Failed, "This laptop does not support a charge limit.") { NotAttempted = true };
        if (!_writeLock.TryEnter()) return Busy();
        try
        {
            if (Stale(change) is { } stale) return stale;
            IntentFileState intentState = LoadChecked(out ChargeIntent? previous);
            if (intentState is IntentFileState.Locked or IntentFileState.Newer) return StateFileUnavailable(intentState);
            IntentFileState originalsState = LoadOriginals(out _);
            if (originalsState is IntentFileState.Locked or IntentFileState.Newer) return OriginalsUntrusted(originalsState);
            if (originalsState != IntentFileState.Unusable)
                return new(ChargeActionStatus.NothingToDo, "The laptop's original charge settings are saved, so nothing was changed.") { NotAttempted = true };

            WriteGateResult gate = EvaluateGate();
            if (!gate.Allowed) return Refused(gate.Refusal, gate.Message);
            if (Stale(change) is { } late) return late;

            bool intentUsable = intentState == IntentFileState.Ok;
            if (intentUsable && !Save(NotManaged(previous)))
                return StateFileUnavailable();

            ChargeActionResult result = await WriteLimitAsync(100, allowPrompt: true, change, cancellationToken).ConfigureAwait(false);
            if (intentUsable && !WriteMayHaveHappened(result)) RevertIntent(previous);
            return result;
        }
        finally { _writeLock.Exit(); }
    }

    /// <summary>
    /// True when the backend writes in-process without the administrator helper, so the running app can end a top-up by
    /// itself without a prompt. Top up is offered and started only then.
    /// </summary>
    public bool TopUpSupported => !Backend.RequiresElevation;

    /// <summary>
    /// Turns the limit off for a while. Only on a backend that writes without elevation, only while the app's own limit is
    /// on and in place with nothing pending, and never with a prompt. The intent (limit on, top-up active) is saved before
    /// the write, so a quit, crash or sleep during the top-up puts the limit back.
    /// </summary>
    public async Task<ChargeActionResult> StartTopUpAsync(TimeSpan duration, CancellationToken cancellationToken = default, long? change = null)
    {
        if (!TopUpSupported)
            return TopUpRefused("This laptop needs administrator approval to change the limit, so the app could not end a top-up by itself. Nothing was changed.");
        if (!_writeLock.TryEnter()) return Busy();
        bool writeStarted = false;
        try
        {
            if (Stale(change) is { } stale) return stale;
            if (!TryLoadIntent(out ChargeIntent? previous, out IntentFileState read)) return StateFileUnavailable(read);
            if (previous is not { Managed: true, LimitOn: true }) return TopUpRefused("The charge limit is not on, so there is nothing to top up.");
            if (previous.TopUpActive) return TopUpRefused("A top-up is already running.");
            if (previous.NeedsReapply || previous.ReapplyFailed)
                return TopUpRefused("The charge limit has to be put back first, so the top-up did not start.");
            WriteGateResult gate = EvaluateGate();
            if (!gate.Allowed) return Refused(gate.Refusal, gate.Message);
            ChargeLimitState state = Backend.GetState();
            if (state.Limit != previous.Limit)
                return TopUpRefused("The laptop does not report the app's charge limit right now, so the top-up did not start.") with { State = state };
            if (EnsureOriginals() is { } failed) return failed;
            if (Stale(change) is { } late) return late;

            DateTimeOffset now = _time.GetUtcNow();
            var next = new ChargeIntent
            {
                BackendId = Backend.Id, Managed = true, LimitOn = true, Limit = previous.Limit,
                TopUpActive = true, TopUpUntil = now + duration, UpdatedUtc = now,
                // The laptop reported it just now.
                WrittenLimit = previous.Limit,
                OwnLimit = previous.OwnLimit,
            };
            // Before the save: from here on a saved top-up is this run's own, so the start never ends it before its time.
            _writeLock.MarkTopUpStarted();
            if (!Save(next)) return StateFileUnavailable();

            // Never with a prompt: a write that needs the administrator helper now (Lenovo access denied) could not be undone unattended either.
            writeStarted = true;
            ChargeActionResult result = await WriteLimitAsync(100, allowPrompt: false, change, cancellationToken).ConfigureAwait(false);
            if (!WriteMayHaveHappened(result)) RevertIntent(previous);
            return result;
        }
        catch (Exception ex) when (ChargeResultNotices.Mark(ex, writeStarted)) { throw; }
        finally { _writeLock.Exit(); }
    }

    /// <summary>
    /// Ends a top-up by putting the steady-state limit back. Unattended (<paramref name="allowPrompt"/> false) it never
    /// replaces a limit another tool set during the top-up (<see cref="ChargeActionStatus.ChangedElsewhere"/>).
    /// </summary>
    public async Task<ChargeActionResult> EndTopUpAsync(bool allowPrompt = true, CancellationToken cancellationToken = default, long? change = null)
    {
        if (!_writeLock.TryEnter()) return Busy();
        try
        {
            if (Stale(change) is { } stale) return stale;
            if (!TryLoadIntent(out ChargeIntent? intent, out IntentFileState read)) return StateFileUnavailable(read);
            if (intent is not { Managed: true, LimitOn: true, TopUpActive: true })
                return new(ChargeActionStatus.NothingToDo, "No top-up is running.") { NotAttempted = true };
            return await PutSteadyLimitBackAsync(intent, allowPrompt, keepLimitSetElsewhere: !allowPrompt, cancellationToken, change).ConfigureAwait(false);
        }
        finally { _writeLock.Exit(); }
    }

    /// <summary>
    /// User action: puts the saved original firmware values back and reads them back. May prompt for elevation.
    /// A damaged intent file does not block it (the restore ends with the app not managing the limit, which is safe); that
    /// file is renamed aside first, never overwritten. One from a newer version stays as it is. A locked one does block it:
    /// its content is unknown and could put the app's limit back later.
    /// </summary>
    public async Task<ChargeActionResult> RestoreDefaultsAsync(CancellationToken cancellationToken = default, long? change = null)
    {
        if (!_writeLock.TryEnter()) return Busy();
        try
        {
            if (Stale(change) is { } stale) return stale;
            IntentFileState originalsState = LoadOriginals(out BackendOriginalState? original);
            if (originalsState != IntentFileState.Ok) return OriginalsUntrusted(originalsState);
            if (original is null)
                return new(ChargeActionStatus.NothingToRestore, "The app has not changed this laptop's charge settings, so there is nothing to restore.") { NotAttempted = true };
            if (Backend.ExpectedStateAfterRestore(original) is not { } expected)
                return new(ChargeActionStatus.OriginalsUnavailable, "The saved original values are incomplete, so nothing was changed.") { NotAttempted = true };

            WriteGateResult gate = EvaluateGate();
            if (!gate.Allowed) return Refused(gate.Refusal, gate.Message);
            if (Stale(change) is { } late) return late;

            IntentFileState intentState = LoadChecked(out ChargeIntent? previous);
            if (intentState == IntentFileState.Locked) return StateFileUnavailable(intentState);
            bool intentFileUsable = intentState != IntentFileState.Newer;
            if (intentState == IntentFileState.Unusable)
            {
                try { _intents.QuarantineIfUnusable(IsUsable, _time.GetUtcNow()); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { intentFileUsable = false; }
                previous = null;
            }

            // Saved first so a crash during the restore never re-applies the app's limit afterwards. When the unusable
            // file could not be renamed it is left as it is; it already stops every unattended re-apply.
            if (intentFileUsable && !Save(NotManaged(previous)))
                return StateFileUnavailable();

            ChargeActionResult? tooLate = null;
            BackendWriteResult write = await Backend.RestoreAsync(original, MayStartWrite(change, r => tooLate = r), cancellationToken).ConfigureAwait(false);
            ChargeActionResult result = tooLate ?? (write.CameTooLate ? HelperExpired() : Verify(write, state => ReadBackVerifier.CompareRestore(expected, state)));
            if (intentFileUsable && !WriteMayHaveHappened(result)) RevertIntent(previous);
            return result;
        }
        finally { _writeLock.Exit(); }
    }

    /// <summary>
    /// User action: sets damaged state files aside under a unique "&lt;name&gt;.corrupt-&lt;time&gt;" so the app can start
    /// clean. Never deletes or overwrites a file without that backup, never changes a locked or newer file and never touches
    /// the firmware. Damaged originals can be set aside only while the laptop reports no limit: a limit that is still on may
    /// be the app's own, and the next capture would save it as the original.
    /// </summary>
    public ChargeActionResult ResetAppState(long? change = null)
    {
        if (!_writeLock.TryEnter()) return Busy();
        try
        {
            if (Stale(change) is { } stale) return stale;
            IntentFileState intentState = LoadChecked(out ChargeIntent? intent);
            IntentFileState originalsState = LoadOriginals(out _);
            if (intentState is IntentFileState.Locked or IntentFileState.Newer) return StateFileUnavailable(intentState);
            if (originalsState is IntentFileState.Locked or IntentFileState.Newer) return OriginalsUntrusted(originalsState);
            if (intentState == IntentFileState.Ok && originalsState == IntentFileState.Ok)
                return new(ChargeActionStatus.NothingToDo, "The app's charge-limit state is fine, so nothing was changed.") { NotAttempted = true };

            bool originalsLost = originalsState == IntentFileState.Unusable;
            if (originalsLost && ReadLimitOrNull() != 100)
            {
                return new(ChargeActionStatus.OriginalsUnavailable,
                    "The laptop does not report that its charge limit is off, and the app cannot tell whether that limit is its own. " +
                    "Turn the limit off, then reset the app state again. Nothing was changed.") { NotAttempted = true, SavedState = originalsState };
            }
            if (Stale(change) is { } late) return late;

            string? movedIntent, movedOriginals = null;
            try
            {
                movedIntent = _intents.QuarantineIfUnusable(IsUsable, _time.GetUtcNow());
                if (originalsLost)
                {
                    // First, so a crash in between never leaves the app managing a limit without its originals.
                    if (intent is { Managed: true } && !Save(NotManaged(intent)))
                        return StateFileUnavailable();
                    movedOriginals = _originals.SetAsideIfUnusable(Backend.Id, IsRestorable, _time.GetUtcNow());
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return new(ChargeActionStatus.Failed, $"The app's state file could not be set aside ({ex.Message}), so your laptop's settings were not changed.") { NotAttempted = true };
            }

            string[] kept = new[] { movedIntent, movedOriginals }.OfType<string>().Select(f => Path.GetFileName(f)).ToArray();
            string message = kept.Length == 0 ? "The app starts clean."
                : $"The damaged state file was kept as {string.Join(" and ", kept)}.";
            message += " The app does not manage the charge limit until you turn it on again.";
            if (originalsLost)
            {
                message += LoadOriginalsFile(out BackendOriginalState? own) == IntentFileState.Ok && own is not null
                    ? " Your laptop's saved original settings were intact and are kept."
                    : " Restore laptop defaults will then put back the setting your laptop has at that moment.";
            }
            return new(ChargeActionStatus.StateReset, message) { NotAttempted = true };
        }
        finally { _writeLock.Exit(); }
    }

    /// <summary>
    /// Unattended: never prompts. Puts the app's steady-state limit back only after a top-up (quit, crash, expiry) or an
    /// earlier re-apply that could not run. Never turns a limit off, never overrides a limit another tool set or turned off
    /// (reports <see cref="ChargeActionStatus.ChangedElsewhere"/> instead) and never retries a re-apply that was attempted and failed.
    /// A limit that was only asked for (no proof that it was written; also every file of an older version without a top-up)
    /// is read first and never written: when the laptop reports it, it is marked written and handled as above from then on;
    /// otherwise the result is <see cref="ChargeActionStatus.WrittenNotKnown"/>.
    /// </summary>
    public async Task<ChargeActionResult> ReapplyAsync(ReapplyReason reason, CancellationToken cancellationToken = default)
    {
        if (!_writeLock.TryEnter())
        {
            if (reason == ReapplyReason.Exit) MarkNeedsReapply();
            return Busy();
        }
        bool onlyAskedFor = false;
        try
        {
            if (!TryLoadIntent(out ChargeIntent? intent, out IntentFileState read)) return StateFileUnavailable(read);
            if (intent is not { Managed: true }) return new(ChargeActionStatus.NothingToDo, "The app does not manage the charge limit.");
            if (!intent.LimitOn)
            {
                if (HasPendingFlags(intent)) Save(Settled(intent));
                return new(ChargeActionStatus.NothingToDo, "The charge limit is meant to be off.");
            }
            onlyAskedFor = intent is { IsProven: false, ReapplyFailed: false };

            // Pending means its end was already tried, so it is over even before the saved time.
            bool topUpRunning = intent is { TopUpActive: true, NeedsReapply: false } && intent.TopUpUntil is DateTimeOffset until && until > _time.GetUtcNow();
            // The start ends only what an earlier run left. Decided here, under the lock every new top-up needs too: the user's
            // own keeps running, and the running app ends it in time.
            bool endsRunning = reason == ReapplyReason.Exit || (reason == ReapplyReason.Startup && !_writeLock.TopUpStarted);
            if (topUpRunning && !endsRunning)
                return new(ChargeActionStatus.NothingToDo, "A top-up is still running.");

            bool mayWrite = (intent.TopUpActive || intent.NeedsReapply) && !intent.ReapplyFailed;
            ChargeLimitState state = Backend.GetState();
            if (state.Limit is int now)
            {
                if (now == intent.Limit)
                {
                    if (HasPendingFlags(intent) || !intent.IsWritten) Save(Confirmed(intent));
                    return new(ChargeActionStatus.AlreadySet, "The charge limit is in place.", state);
                }
                if (onlyAskedFor) return WrittenNotKnown(state);
                if (now < 100)
                {
                    if (HasPendingFlags(intent)) Save(Settled(intent));
                    return new(ChargeActionStatus.ChangedElsewhere, $"The laptop reports a charge limit of {now} %, which the app did not set.", state);
                }
            }
            if (onlyAskedFor) return WrittenNotKnown(state);
            if (!mayWrite)
            {
                if (intent.ReapplyFailed)
                {
                    return new(ChargeActionStatus.Failed,
                        "An earlier try to put the charge limit back did not work, so the app does not try again by itself.", state) { NotAttempted = true };
                }
                return state.Limit is null
                    ? new(ChargeActionStatus.NothingToDo, state.Message ?? "The current value could not be read.", state)
                    : new(ChargeActionStatus.ChangedElsewhere, "The charge limit is off, but the app had it on.", state);
            }

            return await PutSteadyLimitBackAsync(intent, allowPrompt: false, keepLimitSetElsewhere: false, cancellationToken, before: state).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // A read that failed on a limit that was only asked for: nothing was tried, so nothing failed.
            if (onlyAskedFor) return WrittenNotKnown(new ChargeLimitState { Message = ex.Message });
            MarkReapplyFailed();
            // The write has its own handler (see PutSteadyLimitBackAsync), so this stopped before it.
            return new(ChargeActionStatus.Failed, ex.Message) { NotAttempted = true };
        }
        finally { _writeLock.Exit(); }
    }

    /// <summary>
    /// A later status reading of the laptop (the tray repeats a failed one): when it shows the saved limit that was only asked
    /// for, or that a limit turned off here is off, that is marked as confirmed. Saves the mark at most, never writes the laptop and never starts a re-apply.
    /// </summary>
    /// <param name="saved">The intent loaded with the reading; nothing is saved when the file holds another one by now.</param>
    /// <param name="read">The window taken right before the reading: a write during it makes the reading worthless.</param>
    public bool ConfirmFromReading(ChargeIntent? saved, int? limit, ChargeReadWindow read)
    {
        if (saved is not { Managed: true, IsConfirmed: false } || limit != saved.Limit || !IsConsistent(saved)) return false;
        return _intents.TryUpdate(current =>
            current.WithoutStaleMarks() == saved && read.RanWhileNothingWrote() ? Stamped(Confirmed(saved)) : null);
    }

    /// <summary>
    /// For the quit path, on the UI thread: re-applies within <paramref name="budget"/> and never waits longer. When it
    /// cannot finish (timeout, elevation needed, refused) a top-up that still runs keeps "needs re-apply", so the next start
    /// ends it. Any other limit is left as it is: nothing says that a change of the app is pending, so a limit that is off at
    /// the next start is shown and the user decides.
    /// </summary>
    public ChargeActionResult ReapplyOnExit(TimeSpan budget)
    {
        using var cts = new CancellationTokenSource(budget);
        Task<ChargeActionResult> task = Task.Run(() => ReapplyAsync(ReapplyReason.Exit, cts.Token));
        try
        {
            if (task.Wait(budget)) return task.Result;
        }
        catch (AggregateException) { }
        MarkNeedsReapply();
        return new(ChargeActionStatus.Failed, "Checking the charge limit took too long. A top-up that was still running is ended at the next start.");
    }

    /// <summary>
    /// Windows is signing out or shutting down: the same bounded re-apply as quitting, but only for a backend that writes
    /// in-process without an administrator helper. Never prompts; anything else is left to the next start.
    /// </summary>
    public ChargeActionResult ReapplyOnSessionEnd(TimeSpan budget) =>
        Backend.RequiresElevation
            ? new(ChargeActionStatus.NothingToDo, "This laptop needs administrator approval to put the limit back, so the next start handles it.") { NotAttempted = true }
            : ReapplyOnExit(budget);

    /// <summary>User choice after <see cref="ChargeActionStatus.ChangedElsewhere"/>: keep what the firmware shows. No firmware write.</summary>
    public ChargeActionResult KeepFirmwareValue(long? change = null)
    {
        if (!_writeLock.TryEnter()) return Busy();
        try
        {
            if (Stale(change) is { } stale) return stale;
            if (!TryLoadIntent(out ChargeIntent? previous, out IntentFileState read)) return StateFileUnavailable(read);
            ChargeLimitState state = Backend.GetState();
            if (state.Limit is not int limit) return new(ChargeActionStatus.Failed, state.Message ?? "The current value could not be read.") { NotAttempted = true };
            var intent = new ChargeIntent
            {
                BackendId = Backend.Id, Managed = true, LimitOn = limit < 100, Limit = limit, UpdatedUtc = _time.GetUtcNow(),
                // The laptop reported it just now.
                WrittenLimit = limit,
                // Somebody else set this value: it is used while it is on, and the user's own limit stays what it was.
                OwnLimit = previous?.OwnLimit,
            };
            if (!IsConsistent(intent))
                return new(ChargeActionStatus.Failed, $"The laptop reports {limit} %, which the app cannot manage, so nothing was saved.", state) { NotAttempted = true };
            if (Stale(change) is { } late) return late;
            return Save(intent) ? new(ChargeActionStatus.Applied, "Kept the laptop's current value.", state) : StateFileUnavailable();
        }
        finally { _writeLock.Exit(); }
    }

    /// <summary>
    /// An exception before the write leaves "needs re-apply"; one after the write may have started leaves "re-apply failed",
    /// which is never retried unattended. Either way the result is a failure the user is told about.
    /// </summary>
    /// <param name="before">What the laptop reported under this lock, or null: it stands while nothing was written since.</param>
    private async Task<ChargeActionResult> PutSteadyLimitBackAsync(ChargeIntent intent, bool allowPrompt, bool keepLimitSetElsewhere,
        CancellationToken cancellationToken, long? change = null, ChargeLimitState? before = null)
    {
        // Last guard before the write: putting the limit back must turn a valid limit on, never off.
        if (!intent.LimitOn || intent.Limit >= 100 || !Capabilities.IsValidLimit(intent.Limit))
            return new(ChargeActionStatus.Failed, "The saved charge limit is not a limit this laptop supports, so nothing was changed.") { NotAttempted = true };
        // And without a click only a limit that is known to have been written.
        if (!allowPrompt && !intent.IsProven) return WrittenNotKnown(null);
        bool writeStarted = false;
        try
        {
            if (keepLimitSetElsewhere) before = Backend.GetState();
            if (keepLimitSetElsewhere && before is { Limit: int now } state && now < 100)
            {
                Save(now == intent.Limit ? Confirmed(intent) : Settled(intent));
                return now == intent.Limit
                    ? new(ChargeActionStatus.AlreadySet, "The charge limit is in place.", state)
                    : new(ChargeActionStatus.ChangedElsewhere, $"The laptop reports a charge limit of {now} %, which the app did not set.", state) { NotAttempted = true };
            }

            WriteGateResult gate = EvaluateGate();
            IntentFileState originalsState = gate.Allowed ? await OriginalsStateAfterRetriesAsync(cancellationToken).ConfigureAwait(false) : IntentFileState.Ok;
            // A passing lock during a top-up: the saved top-up stays as it is, so the running app or the next start ends it.
            if (originalsState == IntentFileState.Locked && intent is { TopUpActive: true, NeedsReapply: false, ReapplyFailed: false })
                return ForTopUp(OriginalsUntrusted(originalsState) with { WillRetry = !allowPrompt }, intent);
            // A user's click that could not start in time leaves everything as it is (unattended work has no number).
            if (Stale(change) is { } late) return late;
            ChargeActionResult result;
            if (!gate.Allowed) result = Refused(gate.Refusal, gate.Message);
            else if (originalsState != IntentFileState.Ok) result = OriginalsUntrusted(originalsState);
            else
            {
                writeStarted = true;
                result = await WriteLimitAsync(intent.Limit, allowPrompt, change, cancellationToken).ConfigureAwait(false);
                // As the check above: the click ran out during the backend's own reads, so everything stays as it is.
                if (result.Status is ChargeActionStatus.ClickExpired or ChargeActionStatus.HelperExpired or ChargeActionStatus.Superseded) return result;
                // The laptop has the last word: a change whose own read-back failed is in place when it reports the limit now.
                if (result is { Status: ChargeActionStatus.Failed or ChargeActionStatus.ReadBackMismatch, State.Limit: int reported } && reported == intent.Limit)
                    result = new(result.NotAttempted ? ChargeActionStatus.AlreadySet : ChargeActionStatus.Applied, "The charge limit is in place.", result.State);
            }
            if (result is { NotAttempted: true, State: null }) result = result with { State = before };

            DateTimeOffset time = _time.GetUtcNow();
            ChargeIntent next = result.Succeeded ? Confirmed(intent)
                : !WriteMayHaveHappened(result) ? WithProof(intent) with { NeedsReapply = true, UpdatedUtc = time }
                : WithProof(intent) with { TopUpActive = false, TopUpUntil = null, NeedsReapply = false, ReapplyFailed = true, UpdatedUtc = time };
            Save(next);
            result = ForTopUp(result, intent);
            return result.Refusal == WriteRefusal.HelperOnly && LimitChangeBlocks.TopUpIsUnfinished(intent, ReadLimitOrNull())
                ? result with { TopUpUnfinished = true, TopUpNoticeShown = intent.TopUpNoticeShown }
                : result;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (writeStarted) MarkReapplyFailed();
            else MarkNeedsReapply();
            return ForTopUp(new(ChargeActionStatus.Failed, $"Putting the charge limit back stopped with an error ({ex.Message}).", writeStarted ? null : before)
                { NotAttempted = !writeStarted }, intent);
        }
    }

    /// <summary>Names the top-up of <paramref name="intent"/> that a try did not put in order, so the user is told about it once, whatever the record says next.</summary>
    internal ChargeActionResult ForTopUp(ChargeActionResult result, ChargeIntent intent) => result.Succeeded || !intent.TopUpActive ? result
        : result with { UnfinishedTopUp = intent.TopUpUntil, LeftByEarlierRun = !_writeLock.TopUpStarted };

    private static bool HasPendingFlags(ChargeIntent intent) => intent.TopUpActive || intent.NeedsReapply || intent.ReapplyFailed;

    private ChargeIntent Settled(ChargeIntent intent) =>
        WithProof(intent) with { TopUpActive = false, TopUpUntil = null, NeedsReapply = false, ReapplyFailed = false, TopUpNoticeShown = false, UpdatedUtc = _time.GetUtcNow() };

    /// <summary>As <see cref="Settled"/>, for a limit the laptop just confirmed.</summary>
    private ChargeIntent Confirmed(ChargeIntent intent) => Settled(intent) with { WrittenLimit = intent.Limit };

    /// <summary>Takes over what is known about the write before the flags that prove it change (a top-up proves it, see <see cref="ChargeIntent.IsProven"/>).</summary>
    private static ChargeIntent WithProof(ChargeIntent intent) => intent.IsProven ? intent with { WrittenLimit = intent.Limit } : intent;

    private static ChargeIntent Stamped(ChargeIntent intent) => intent with { MarkedUtc = intent.UpdatedUtc };

    /// <summary>Every save of the intent goes through here, so its marks always belong to this save.</summary>
    private bool Save(ChargeIntent intent) => _intents.TrySave(Stamped(intent));

    /// <summary>
    /// After the laptop confirmed the write of <paramref name="asked"/>. When this cannot be saved (or the app dies before
    /// it), the click still counts as done and the record stays "asked for": the next start reads first and never writes it.
    /// </summary>
    private void MarkWritten(ChargeIntent asked)
    {
        _intents.TryUpdate(current => current.BackendId == asked.BackendId && current.LimitOn == asked.LimitOn && current.Limit == asked.Limit && current.UpdatedUtc == asked.UpdatedUtc
            ? Stamped(current with { WrittenLimit = asked.Limit })
            : null);
    }

    private static ChargeActionResult WrittenNotKnown(ChargeLimitState? state) => new(ChargeActionStatus.WrittenNotKnown,
        "The app has no confirmation that the saved charge limit was ever set, so it does not set it by itself.", state) { NotAttempted = true };

    private async Task<IntentFileState> OriginalsStateAfterRetriesAsync(CancellationToken cancellationToken)
    {
        IntentFileState state = LoadOriginals(out _);
        for (int i = 0; i < LockedRetries && state == IntentFileState.Locked; i++)
        {
            await Task.Delay(LockedRetryDelay, cancellationToken).ConfigureAwait(false);
            state = LoadOriginals(out _);
        }
        return state;
    }

    /// <summary>
    /// Only for a top-up: its limit is off because of the app itself, so putting it back is the app's own unfinished change.
    /// A limit that was written, or only asked for, never becomes a re-apply: when it is off, somebody else may have done that.
    /// May run while another thread holds the write lock (a quit during a click), so it changes the record in one step.
    /// </summary>
    internal void MarkNeedsReapply() => UpdateRecord(intent =>
        intent is { Managed: true, LimitOn: true, TopUpActive: true, NeedsReapply: false, ReapplyFailed: false }
            ? WithProof(intent) with { NeedsReapply = true, UpdatedUtc = _time.GetUtcNow() }
            : null);

    /// <summary>The user was told that the running top-up could not be ended: no second notification for it, also not after a restart. Never writes the laptop.</summary>
    public void MarkTopUpNoticeShown() => UpdateRecord(intent => intent is { Managed: true, LimitOn: true, TopUpActive: true, TopUpNoticeShown: false }
        ? intent with { TopUpNoticeShown = true }
        : null);

    private void MarkReapplyFailed() => UpdateRecord(intent => intent is { Managed: true, LimitOn: true }
        ? WithProof(intent) with { TopUpActive = false, TopUpUntil = null, NeedsReapply = false, ReapplyFailed = true, UpdatedUtc = _time.GetUtcNow() }
        : null);

    /// <summary>
    /// Changes the saved record in one step: what <paramref name="change"/> gets is what the file holds, and nothing can be
    /// saved in between, so a click saved meanwhile is never overwritten with an older copy.
    /// </summary>
    private void UpdateRecord(Func<ChargeIntent, ChargeIntent?> change) => _intents.TryUpdate(file =>
        file.WithoutStaleMarks() is var intent && intent.BackendId == Backend.Id && IsConsistent(intent) && change(intent) is { } next ? Stamped(next) : null);

    private async Task<ChargeActionResult> WriteLimitAsync(int limit, bool allowPrompt, long? change, CancellationToken cancellationToken)
    {
        ChargeActionResult? tooLate = null;
        var request = new ChargeLimitRequest { Limit = limit, AllowElevationPrompt = allowPrompt, MayStartWrite = MayStartWrite(change, r => tooLate = r) };
        BackendWriteResult result = await Backend.ApplyAsync(request, cancellationToken).ConfigureAwait(false);
        return tooLate ?? (result.CameTooLate ? HelperExpired() : Verify(result, state => ReadBackVerifier.Compare(request, state)));
    }

    /// <summary>
    /// What the backend asks after its last read, right before the write: the last check of <see cref="Stale"/>, because
    /// those reads may have hung as well. <paramref name="stopped"/> gets the reason when nothing may be written any more.
    /// Work without a click (<paramref name="change"/> null) may always write.
    /// </summary>
    private Func<bool> MayStartWrite(long? change, Action<ChargeActionResult> stopped) => () =>
    {
        if (Stale(change) is { } late)
        {
            stopped(late);
            return false;
        }
        // For a hardware session: the real time from the click to the write's start (every read included), checked
        // against ChargeWriteLock.ClickValidFor.
        if (_writeLock.SinceNewestClick is TimeSpan since)
            System.Diagnostics.Debug.WriteLine($"BatteryCarePortal: limit write starts {since.TotalMilliseconds:0} ms after the newest click (a click is good for {ChargeWriteLock.ClickValidFor.TotalSeconds:0} s)");
        return true;
    };

    /// <summary>False only for outcomes where the firmware certainly was not changed, so the previous intent can stand.</summary>
    private static bool WriteMayHaveHappened(ChargeActionResult result) => !result.NotAttempted && result.Status is not (
        ChargeActionStatus.Refused or ChargeActionStatus.NeedsElevation or ChargeActionStatus.Cancelled or ChargeActionStatus.Busy);

    private bool IsUsable(ChargeIntent intent) => intent.BackendId != Backend.Id || IsConsistent(intent);

    private bool IsRestorable(BackendOriginalState original) => Backend.ExpectedStateAfterRestore(original) is not null;

    private int? ReadLimitOrNull()
    {
        try { return Backend.GetState().Limit; }
        catch (Exception) { return null; }
    }

    private static IntentFileState StateOf(AtomicJsonFile.ReadStatus status) => status switch
    {
        AtomicJsonFile.ReadStatus.Damaged => IntentFileState.Unusable,
        AtomicJsonFile.ReadStatus.Locked => IntentFileState.Locked,
        AtomicJsonFile.ReadStatus.Newer => IntentFileState.Newer,
        _ => IntentFileState.Ok,
    };

    /// <summary>What the originals file itself says; a missing file or entry is Ok with no originals.</summary>
    private IntentFileState LoadOriginalsFile(out BackendOriginalState? original)
    {
        original = _originals.Get(Backend.Id, out AtomicJsonFile.ReadStatus status);
        if (original is null || IsRestorable(original)) return StateOf(status);
        original = null;
        return IntentFileState.Unusable;
    }

    /// <summary>
    /// As <see cref="LoadOriginalsFile"/>, and missing originals count as lost when the app's own limit may be on: the
    /// originals are always saved before the first intent, so an intent without them means they are gone, and capturing now
    /// could save the app's limit as the original. That holds while the app manages the limit, and also when it does not but
    /// the laptop still reports a limit or cannot be read (a turn-off or restore that never reached the firmware). An intent
    /// that cannot be read says nothing.
    /// </summary>
    private IntentFileState LoadOriginals(out BackendOriginalState? original)
    {
        IntentFileState state = LoadOriginalsFile(out original);
        if (state != IntentFileState.Ok || original is not null) return state;
        state = LoadChecked(out ChargeIntent? intent);
        if (state != IntentFileState.Ok || intent is null) return state;
        return intent.Managed || ReadLimitOrNull() is not 100 ? IntentFileState.Unusable : IntentFileState.Ok;
    }

    private IntentFileState LoadChecked(out ChargeIntent? intent)
    {
        IntentFileState state = StateOf(_intents.Load(out intent));
        if (state != IntentFileState.Ok)
        {
            intent = null;
            return state;
        }
        intent = intent?.WithoutStaleMarks();
        if (intent is not null && intent.BackendId != Backend.Id) intent = null;
        if (intent is not null && !IsConsistent(intent))
        {
            intent = null;
            return IntentFileState.Unusable;
        }
        return IntentFileState.Ok;
    }

    /// <param name="state">What this very read found: a second read to name the cause could find another one (a lock that ended meanwhile).</param>
    private bool TryLoadIntent(out ChargeIntent? intent, out IntentFileState state) => (state = LoadChecked(out intent)) == IntentFileState.Ok;

    private void RevertIntent(ChargeIntent? previous) =>
        Save(previous ?? NotManaged(null));

    /// <summary>The app does not manage the limit (any more); the limit the user chose last is kept for the next "on".</summary>
    private ChargeIntent NotManaged(ChargeIntent? previous) =>
        new() { BackendId = Backend.Id, Managed = false, UpdatedUtc = _time.GetUtcNow(), OwnLimit = previous?.OwnLimit };

    /// <summary>Captures the original values before the first write on this device. Null when it is safe to write.</summary>
    private ChargeActionResult? EnsureOriginals()
    {
        IntentFileState state = LoadOriginals(out BackendOriginalState? saved);
        if (state != IntentFileState.Ok) return OriginalsUntrusted(state);
        if (saved is not null) return null;

        BackendOriginalState captured;
        try { captured = Backend.CaptureOriginal(); }
        catch (Exception ex)
        {
            return new(ChargeActionStatus.OriginalsUnavailable, $"The current firmware values could not be read ({ex.Message}), so nothing was changed.") { NotAttempted = true };
        }

        return _originals.SaveIfAbsent(captured, IsRestorable) switch
        {
            OriginalCaptureResult.Saved or OriginalCaptureResult.AlreadyCaptured => null,
            OriginalCaptureResult.Incomplete => new(ChargeActionStatus.OriginalsUnavailable,
                "The current firmware values could not be read, so they could not be saved for Restore laptop defaults. Nothing was changed.") { NotAttempted = true },
            _ => new(ChargeActionStatus.OriginalsUnavailable, "The original values could not be saved, so nothing was changed.") { NotAttempted = true },
        };
    }

    /// <summary>Maps a backend result and re-reads the state in the app, whatever the backend reported.</summary>
    private ChargeActionResult Verify(BackendWriteResult result, Func<ChargeLimitState, ReadBackCheck> compare)
    {
        if (result.Refusal != WriteRefusal.None) return Refused(result.Refusal, result.Message);
        if (result.Cancelled) return new(ChargeActionStatus.Cancelled, result.Message) { NotAttempted = result.NotAttempted };
        if (result.NeedsElevation) return new(ChargeActionStatus.NeedsElevation, result.Message) { NotAttempted = true };

        ChargeLimitState state = Backend.GetState();
        if (!result.Success)
        {
            return result.ReadBackCheck == ReadBackCheck.Mismatch
                ? new(ChargeActionStatus.ReadBackMismatch, result.Message, state)
                : new(ChargeActionStatus.Failed, result.Message, state) { NotAttempted = result.NotAttempted };
        }

        return compare(state) switch
        {
            ReadBackCheck.Mismatch => new(ChargeActionStatus.ReadBackMismatch,
                $"The firmware reports a different value after the change (read back {state.RawValue ?? state.Limit?.ToString() ?? "nothing"}).", state),
            ReadBackCheck.Unreadable => new(ChargeActionStatus.AppliedNotConfirmed,
                "The change was made and checked by the administrator helper, but the app could not read it back itself.", result.ReadBack ?? state),
            _ => new(result.Message.StartsWith("Already", StringComparison.Ordinal) ? ChargeActionStatus.AlreadySet : ChargeActionStatus.Applied,
                result.Message, state),
        };
    }

    private static ChargeActionResult Busy() => new(ChargeActionStatus.Busy, "Another change is still running.") { NotAttempted = true };

    /// <summary>
    /// Checked while holding the write lock: first, before the intent is saved, and right before the write: a newer change was made
    /// after this one was asked for, or its click is older than <see cref="ChargeWriteLock.ClickValidFor"/>. Null when it may write.
    /// </summary>
    private ChargeActionResult? Stale(long? change) =>
        !_writeLock.IsNewest(change) ? Superseded()
        : _writeLock.IsExpired(change) ? ClickExpired()
        : null;

    private static ChargeActionResult ValueNotKnown() => new(ChargeActionStatus.ValueNotKnown,
        "Choose a charge limit first. The app does not know which one you want, so nothing was changed.") { NotAttempted = true };

    private static ChargeActionResult ClickExpired() => new(ChargeActionStatus.ClickExpired,
        $"The laptop was not ready within {ChargeWriteLock.ClickValidFor.TotalSeconds:0} seconds of the click, so nothing was changed.") { NotAttempted = true };

    private static ChargeActionResult HelperExpired() => new(ChargeActionStatus.HelperExpired,
        "The administrator approval or the checks after it took too long, so nothing was changed.") { NotAttempted = true };

    private static ChargeActionResult Superseded() => new(ChargeActionStatus.Superseded, "A newer change was made, so this older one was not written.") { NotAttempted = true };

    private static ChargeActionResult TopUpRefused(string message) => new(ChargeActionStatus.NothingToDo, message) { NotAttempted = true };

    /// <summary>After a save that failed: names what stands in its way now.</summary>
    private ChargeActionResult StateFileUnavailable() => StateFileUnavailable(IntentState);

    private static ChargeActionResult StateFileUnavailable(IntentFileState state) => new(ChargeActionStatus.StateFileUnavailable, state switch
    {
        IntentFileState.Locked => "The app's charge-limit state file is in use by another program, so nothing was changed. Try again.",
        IntentFileState.Newer => "The app's charge-limit state file comes from a newer version of this app, so nothing was changed. Update the app.",
        _ => "The app could not read or save its charge-limit state file, so nothing was changed.",
    }) { NotAttempted = true, SavedState = state };

    private static ChargeActionResult OriginalsUntrusted(IntentFileState state) => new(ChargeActionStatus.OriginalsUnavailable, state switch
    {
        IntentFileState.Locked => "The app's saved charge settings are in use by another program, so nothing was changed. Try again.",
        IntentFileState.Newer => "The app's saved charge settings come from a newer version of this app, so nothing was changed. Update the app.",
        _ => "The saved original charge settings of your laptop are missing or damaged, so nothing was changed.",
    }) { NotAttempted = true, SavedState = state };

    private static ChargeActionResult Refused(WriteRefusal refusal, string message) =>
        new(ChargeActionStatus.Refused, message, null, refusal) { NotAttempted = true };
}
