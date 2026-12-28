namespace Portal.Core.Battery;

/// <summary>
/// The device checks of the running app, one at a time (all on the same thread): the ones of the start, tried again with
/// growing pauses, and the ones the user asks for with "Check again". A check only reads. The start's own re-apply runs once,
/// after whichever check first finds a controller. When the start ends without it, the user is told once, with the cause.
/// </summary>
/// <param name="check">Reads the laptop and gives the controller for it; null when no limit can be changed.</param>
/// <param name="pending">What the saved intent still needs (<see cref="StartupRecovery.PendingOf"/>).</param>
/// <param name="wait">The pause before the next try of the start.</param>
/// <param name="stopping">The app quits.</param>
/// <param name="report">What the start's re-apply did.</param>
/// <param name="tell">The start's re-apply could not run: the cause, and the top-up it was for.</param>
/// <param name="unanswered">Ends when a check that has not finished counts as not answered. Null: never.</param>
public sealed class DeviceCheckFlow(Func<Task<ChargeLimitController?>> check, Func<PendingStart> pending, Func<TimeSpan, Task> wait, Func<bool> stopping,
    Action<ChargeActionResult> report, Action<ReapplyNotice, DateTimeOffset?> tell, Func<Task>? unanswered = null)
{
    private bool _checking;
    private bool _startEnded;
    private bool _told;
    /// <summary>What the re-apply of the newest check answered; null when that check found no controller or failed.</summary>
    private ChargeActionResult? _last;

    /// <summary>The user started a top-up in this run (<see cref="ChargeWriteLock.TopUpStarted"/>). Used for what is told only.</summary>
    public Func<bool> TopUpStartedThisRun { get; init; } = () => false;

    public StartupReapply Reapply { get; } = new();

    /// <summary>The check that runs now has not answered in time. Until it ends no other check can start, so "Check again" does nothing.</summary>
    public bool NotAnswered { get; private set; }

    /// <summary>Raised when <see cref="NotAnswered"/> changed.</summary>
    public event Action? AnswerChanged;

    /// <summary>Does nothing while another check runs.</summary>
    public async Task CheckAsync()
    {
        if (_checking) return;
        _checking = true;
        bool startOpen = !Reapply.Done;
        Task work = RunAsync();
        // The laptop, the wait for the write lock or the re-apply itself may hang: that must not stay without a word.
        if (unanswered is not null && await Task.WhenAny(work, unanswered()) != work && !work.IsCompleted)
        {
            SetNotAnswered(true);
            if (startOpen) TellOnce(ReapplyNotice.NotAnswered, pending());
        }
        await work;
    }

    private void SetNotAnswered(bool value)
    {
        if (NotAnswered == value) return;
        NotAnswered = value;
        // A page that fails to show it must not end the check.
        try { AnswerChanged?.Invoke(); }
        catch (Exception) { }
    }

    private async Task RunAsync()
    {
        try
        {
            _last = null;
            _last = await Reapply.AfterCheckAsync(await check());
            // One that could not run is no result: it is tried again, or told at the end.
            if (_last is not null && Reapply.Done) report(_last);
        }
        finally
        {
            _checking = false;
            SetNotAnswered(false);
            TellIfNotBack();
        }
    }

    /// <summary>
    /// The first device check. When the re-apply could not run after it (at logon the driver may not be ready yet, the saved
    /// file may be in use, a click may hold the laptop) and the saved intent has an unfinished top-up or a pending re-apply,
    /// the check is tried again with growing pauses, then stops. "Check again" can still finish it later.
    /// </summary>
    public async Task StartAsync()
    {
        if (await TryAsync()) return;
        foreach (TimeSpan delay in StartupRecovery.RetryDelays)
        {
            if (!pending().Any) break;
            await wait(delay);
            // Also when a "Check again" finished it during the pause.
            if (stopping() || Reapply.Done) return;
            if (await TryAsync()) return;
        }
        _startEnded = true;
        TellIfNotBack();
    }

    /// <summary>True when the start's re-apply ran; a try that only met a running check is none.</summary>
    private async Task<bool> TryAsync()
    {
        try { await CheckAsync(); }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"BatteryCarePortal: device check attempt failed: {ex.Message}"); }
        return Reapply.Done;
    }

    private void TellIfNotBack()
    {
        // A check that still runs may put the limit back; its own end comes here again.
        if (!_startEnded || Reapply.Done || _checking) return;
        PendingStart now = pending();
        TellOnce(now.Saved switch
        {
            IntentFileState.Unusable => ReapplyNotice.SavedChoiceUnusable,
            IntentFileState.Newer => ReapplyNotice.SavedChoiceNewer,
            IntentFileState.Locked => ReapplyNotice.SavedChoiceLocked,
            _ => _last?.Status switch
            {
                ChargeActionStatus.StateFileUnavailable => ReapplyNotice.SavedChoiceLocked,
                ChargeActionStatus.OriginalsUnavailable => ReapplyNotice.StateFileLocked,
                ChargeActionStatus.Busy => ReapplyNotice.ChangeRunning,
                _ => ReapplyNotice.CannotChange,
            },
        }, now);
    }

    private void TellOnce(ReapplyNotice cause, PendingStart now)
    {
        if (_told || !now.NeedsTelling || stopping()) return;
        // The user's own running top-up turned the limit off: that is no limit that is not back.
        if (now.OwnTopUpRunning(TopUpStartedThisRun())) return;
        _told = true;
        tell(cause, now.TopUp);
    }
}
