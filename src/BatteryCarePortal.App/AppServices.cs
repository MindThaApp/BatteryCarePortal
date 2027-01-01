using Microsoft.UI.Dispatching;
using Microsoft.Win32;
using Portal.Core.Battery;
using Portal.Core.Battery.Backends;
using Portal.Core.Services;

namespace BatteryCarePortal;

/// <summary>
/// The battery reader, the device check and the charge-limit controller, shared by the window, the tray and the flyout.
/// Every firmware write goes through <see cref="Charge"/>.
/// </summary>
internal static class AppServices
{
    // Composed once in Program.Main (the single composition point): simulated in a check run, else as the switches say.
    private static BatteryProviders Providers => AppComposition.Providers;
    private static PowerPlanManagerProbe? Ppm => Providers.PowerPlanManager;
    private static DispatcherQueue? _dispatcher;
    private static readonly AppLifetime Lifetime = new();
    private static readonly DeviceCheckFlow Checks =
        new(ReadDeviceAsync, PendingStart, Task.Delay, () => Lifetime.Stopping, ReportReapply, TellStartEnded, () => Task.Delay(ChargeChangeTracker.Timeout))
            { TopUpStartedThisRun = () => ChargeWriteLock.Process.TopUpStarted };
    private static TopUpMonitor? _topUpMonitor;
    private static readonly BatteryToastPlanner Toasts = new();

    /// <summary>How often the running app checks for a finished top-up.</summary>
    private static readonly TimeSpan CareInterval = TimeSpan.FromSeconds(30);

    public static BatteryInfoService Battery { get; } = new(Providers.SnapshotSource);

    public static string StateFolder => AppDataPaths.Current.StateFolder(BatteryEnvironment.IsFakeBatteryEnabled);

    /// <summary>Samples go into the state folder (the simulated one in fake mode), kept for the history window of the tier.</summary>
    public static BatteryHistoryLogger History { get; } = new(StateFolder, retentionDays: FeatureTiers.HistoryRetentionDays(hasPro: false));

    public static BatterySettingsStore Settings { get; } = new(StateFolder);

    /// <summary>The crash report switch for this run, shared by Settings and the welcome panel.</summary>
    public static CrashReportChoice CrashChoice { get; } =
        new(CrashReporting.Block, CrashReporting.Apply, on => Settings.Update(s => s.SendCrashReports = on), Settings.ReadCrash);

    /// <summary>Beta opt-in from the settings file; another owner from the Power Plan Manager check (never in test mode).</summary>
    public static WriteGateContext Gate { get; } = new()
    {
        BetaOptIn = () => Settings.Load().BetaOtherBrandsOptIn,
        OtherOwner = () => BatteryEnvironment.IsFakeBatteryEnabled ? null : Ppm?.OtherOwner(),
    };

    /// <summary>Null until the first device check has finished.</summary>
    public static DeviceSupport? Support { get; private set; }

    /// <summary>Null when no backend can write on this laptop.</summary>
    public static ChargeLimitController? Charge { get; private set; }

    /// <summary>The last unattended re-apply (start, wake), for the Charging page.</summary>
    public static ChargeActionResult? LastReapply { get; private set; }

    /// <summary>Raised on the UI thread when a device check finishes.</summary>
    public static event Action? SupportChanged;

    /// <summary>Raised on the UI thread after an unattended re-apply.</summary>
    public static event Action? ChargeStateChanged;

    /// <summary>
    /// Raised on the UI thread when an unattended re-apply or top-up end left the limit off (or not known) and the user is needed. Once per
    /// cause: the same problem found again at the next wake is not raised again.
    /// </summary>
    public static event Action<ReapplyNotice>? ReapplyNeedsUser;

    private static readonly ReapplyReporter Reporter = new();

    /// <summary>Raised on the UI thread when a battery notification is due (already rate-limited and allowed by the settings).</summary>
    public static event Action<BatteryToast>? ToastDue;

    /// <summary>Raised on the UI thread when a charge-limit write starts or ends, whoever started it; read <see cref="ChargeLimitController.IsBusy"/>.</summary>
    public static event Action? ChargeWriteChanged;

    public static PowerPlanManagerStatus CheckPowerPlanManager() =>
        BatteryEnvironment.IsFakeBatteryEnabled || Ppm is not { } ppm ? PowerPlanManagerStatus.None : ppm.Check();

    /// <summary>Read-only: how to open Power Plan Manager (or its Store page when it is not installed).</summary>
    public static PowerPlanManagerLaunch ResolvePowerPlanManager() =>
        PowerPlanManagerLink.Resolve(BatteryEnvironment.IsFakeBatteryEnabled || Ppm is not { } ppm ? Array.Empty<string>() : ppm.InstalledFamilies());

    public static void Start()
    {
        _dispatcher = DispatcherQueue.GetForCurrentThread();
        Settings.FileWasRead += CrashChoice.FileWasRead;
        ChargeWriteLock.Process.HeldChanged += _ => _dispatcher?.TryEnqueue(() => ChargeWriteChanged?.Invoke());
        Battery.SnapshotChanged += OnSnapshotForHistory;
        Battery.Start();
        SubscribeSystemEvents();
        Checks.AnswerChanged += () => ChargeStateChanged?.Invoke();
        _ = Checks.StartAsync();
        _ = CareLoopAsync();
    }

    /// <summary>On the UI thread; each check runs off it. Ends when the app quits.</summary>
    private static async Task CareLoopAsync()
    {
        using var timer = new PeriodicTimer(CareInterval);
        while (!Lifetime.Stopping && await timer.WaitForNextTickAsync())
        {
            if (Lifetime.Stopping) return;
            try { await CareTickAsync(); }
            catch (Exception ex) { AppComposition.Log($"care loop tick failed: {StartNotes.Describe(ex)}"); }
        }
    }

    private static async Task CareTickAsync()
    {
        ChargeLimitController? controller = Charge;
        DeviceSupport? support = Support;
        BatterySnapshot snapshot = Battery.Current;
        if (controller is not null && _topUpMonitor?.Controller != controller) _topUpMonitor = new TopUpMonitor(controller);
        TopUpMonitor? monitor = controller is null ? null : _topUpMonitor;

        (TopUpCheckResult? ended, BatteryToastInput? input, BatterySettings settings) = await Task.Run(async () =>
        {
            BatterySettings loaded = Settings.LoadLastGood();
            double? hotAbove = loaded.HeatProtection.EndTopUpWhenHot ? loaded.HeatProtection.MaxTempC : null;
            TopUpCheckResult? result = monitor is null ? null : await monitor.CheckAsync(snapshot.Percent, snapshot.TemperatureC, hotAbove);
            return (result, ToastInputFor(snapshot, support, controller, loaded), loaded);
        });
        if (Lifetime.Stopping) return;

        DateTimeOffset now = DateTimeOffset.UtcNow;
        if (ended is not null && ChargeResultDisplay.Shows(ended.Result))
        {
            ReportTopUpEnded(ended);
            if (Toasts.TopUpEnded(ended, snapshot.Percent, settings, now) is { } finished) ToastDue?.Invoke(finished);
        }
        if (input is not null)
            foreach (BatteryToast toast in Toasts.Evaluate(input, settings, now)) ToastDue?.Invoke(toast);
    }

    /// <summary>Off the UI thread. Read-only; null when there is nothing to remind about.</summary>
    private static BatteryToastInput? ToastInputFor(BatterySnapshot s, DeviceSupport? support, ChargeLimitController? controller, BatterySettings settings)
    {
        if (!s.Present || s.Percent is null || support is null || support.State == DeviceSupportState.NoBattery) return null;
        try
        {
            int? hold = null, unplugAt = null;
            if (controller is not null)
            {
                if (settings.NotifyWhenLimitReached && controller.LoadIntent() is not { TopUpActive: true } &&
                    controller.ReadState().Limit is int limit && limit < 100)
                    hold = limit;
            }
            else if (support.CurrentLimit is int set && set < 100) hold = set;
            else unplugAt = settings.Limit;
            return new BatteryToastInput { Percent = s.Percent, OnAc = s.IsOnAc, Charging = s.IsCharging, HoldLimit = hold, UnplugAt = unplugAt };
        }
        catch (Exception) { return null; }
    }

    /// <summary>
    /// On the UI thread. A limit that could not be put back without a prompt is left to the user, like a failed re-apply;
    /// a limit another tool set during the top-up is shown on the Charging page like one found at start or wake. A result
    /// that is tried again by itself shows nothing.
    /// </summary>
    private static void ReportTopUpEnded(TopUpCheckResult ended)
    {
        if (!ChargeResultDisplay.Shows(ended.Result)) return;
        ReapplyReport report = Reporter.TopUpEnded(ended);
        if (report.KeepForPage) LastReapply = ended.Result;
        ChargeStateChanged?.Invoke();
        if (report.Notice != ReapplyNotice.None) ReapplyNeedsUser?.Invoke(report.Notice);
    }

    /// <summary>What the saved intent still needs from this start. Read-only.</summary>
    public static PendingStart PendingStart()
    {
        try { return StartupRecovery.PendingOf(new ChargeIntentStore(StateFolder)); }
        catch (Exception) { return default; }
    }

    /// <summary>The re-apply of this start ran, so a device check only reads from now on.</summary>
    public static bool StartReapplied => Checks.Reapply.Done;

    /// <summary>The device check that runs now has not answered in time; until it ends, a new one does nothing.</summary>
    public static bool CheckNotAnswered => Checks.NotAnswered;

    /// <summary>
    /// A new device check. The check only reads. When the start's own re-apply has not run yet (no check found a controller
    /// before), it runs once after it, with its own proof (<see cref="StartupReapply"/>).
    /// </summary>
    public static Task CheckDeviceAsync() => Checks.CheckAsync();

    /// <summary>Reads the laptop, swaps <see cref="Support"/> and <see cref="Charge"/>, and gives the new controller.</summary>
    private static async Task<ChargeLimitController?> ReadDeviceAsync()
    {
        (DeviceSupport result, ChargeLimitController? controller) = await Task.Run(() =>
        {
            DeviceSupport support = Providers.CheckDevice(Battery.Refresh(), Gate, out IChargeLimitBackend? backend);
            return (support, backend is null ? null
                : new ChargeLimitController(backend, new OriginalStateStore(StateFolder), new ChargeIntentStore(StateFolder)));
        });

        // Every controller shares the process write lock; holding it here means the swap never happens mid-write.
        await ChargeWriteLock.Process.EnterAsync();
        try
        {
            if (controller?.Backend is ChargeLimitBackendBase next) next.CarryOver(Charge?.Backend);
            Support = result;
            Charge = controller;
        }
        finally { ChargeWriteLock.Process.Exit(); }
        // A page that fails to show the result must not end the check: the start's re-apply still comes after it.
        foreach (Delegate shown in SupportChanged?.GetInvocationList() ?? Array.Empty<Delegate>())
        {
            try { ((Action)shown)(); }
            catch (Exception ex) { AppComposition.Log($"showing the device check failed: {StartNotes.Describe(ex)}"); }
        }
        if (AppComposition.VerifyProviders("device check") is int refused) Environment.Exit(refused);
        return controller;
    }

    /// <summary>On the UI thread. The start's re-apply could not run: told once, and the Charging page keeps what fixes it.</summary>
    private static void TellStartEnded(ReapplyNotice cause, DateTimeOffset? topUp)
    {
        ReapplyNotice notice = Reporter.StartEnded(cause, topUp);
        ChargeStateChanged?.Invoke();
        if (notice != ReapplyNotice.None) ReapplyNeedsUser?.Invoke(notice);
    }

    // The logger throttles itself (on change, otherwise once a minute); the file write stays off the event thread.
    private static void OnSnapshotForHistory(object? sender, BatterySnapshot snapshot)
    {
        if (Lifetime.Stopping) return;
        _ = Task.Run(() =>
        {
            try { History.Record(snapshot); }
            catch (Exception ex) { AppComposition.Log($"history record failed: {StartNotes.Describe(ex)}"); }
        });
    }

    /// <summary>Tells the open pages and the flyout that the charge state changed (call on the UI thread).</summary>
    public static void NotifyChargeChanged() => ChargeStateChanged?.Invoke();

    public static void ClearReapplyNotice() => LastReapply = null;

    /// <summary>The notification about the unfinished top-up was shown: saved, so the next start does not show it again.</summary>
    public static void TopUpNoticeWasShown()
    {
        if (Charge is not { } controller) return;
        _ = Task.Run(() =>
        {
            try { controller.MarkTopUpNoticeShown(); }
            catch (Exception ex) { AppComposition.Log($"saving that the top-up notice was shown failed: {StartNotes.Describe(ex)}"); }
        });
    }

    public static void SetBetaOptIn(bool on)
    {
        Settings.Update(s =>
        {
            if (on) s.ConfirmBetaOptIn(DateTimeOffset.UtcNow);
            else s.TurnOffBetaOptIn();
        });
    }

    /// <summary>
    /// On the UI thread. A result that is tried again by itself (a passing lock during a top-up) shows nothing: it is not kept
    /// for the page and raises no notification. Otherwise a notification only when the cause is new.
    /// </summary>
    private static void ReportReapply(ChargeActionResult result)
    {
        ReapplyReport report = Reporter.Reapplied(result);
        if (!report.KeepForPage) return;
        LastReapply = result;
        ChargeStateChanged?.Invoke();
        if (report.Notice != ReapplyNotice.None) ReapplyNeedsUser?.Invoke(report.Notice);
    }

    private static void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode != PowerModes.Resume || Charge is not { } controller) return;
        _ = Task.Run(async () =>
        {
            // Give the firmware and drivers a moment after wake before reading.
            await Task.Delay(TimeSpan.FromSeconds(3));
            ChargeActionResult result;
            try { result = await controller.ReapplyAsync(ReapplyReason.Resume); }
            catch (Exception ex) { result = new ChargeActionResult(ChargeActionStatus.Failed, ex.Message); }
            _dispatcher?.TryEnqueue(() => ReportReapply(result));
        });
    }

    /// <summary>Runs once on quit, on the UI thread. Bounded: never holds up the exit for longer than the budget.</summary>
    public static void OnExit()
    {
        bool first = Lifetime.BeginQuit();
        try { SystemEvents.PowerModeChanged -= OnPowerModeChanged; } catch (Exception) { }
        try { SystemEvents.SessionEnding -= OnSessionEnding; } catch (Exception) { }
        if (!first) return;
        try { Charge?.ReapplyOnExit(ChargeLimitController.DefaultExitBudget); } catch (Exception) { }
    }

    private static void SubscribeSystemEvents()
    {
        try { SystemEvents.PowerModeChanged -= OnPowerModeChanged; SystemEvents.PowerModeChanged += OnPowerModeChanged; } catch (Exception) { }
        try { SystemEvents.SessionEnding -= OnSessionEnding; SystemEvents.SessionEnding += OnSessionEnding; } catch (Exception) { }
    }

    /// <summary>Restores what <see cref="OnExit"/> stopped when a language restart fails to launch.</summary>
    public static void ResumeAfterCancelledExit()
    {
        Lifetime.CancelQuit();
        SubscribeSystemEvents();
    }

    // Sign-out or shutdown: bounded, in-process only (no administrator helper), never prompts. The user can still cancel
    // it, so the care loop, the history and a later quit re-apply all carry on.
    private static void OnSessionEnding(object? sender, SessionEndingEventArgs e)
    {
        if (!Lifetime.BeginSessionEnd()) return;
        try { Charge?.ReapplyOnSessionEnd(ChargeLimitController.DefaultExitBudget); } catch (Exception) { }
        finally { Lifetime.EndSessionEnd(); }
    }
}
