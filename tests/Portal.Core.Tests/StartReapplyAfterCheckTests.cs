using System.Runtime.ExceptionServices;
using System.Text.RegularExpressions;
using Portal.Core.Battery;
using Portal.Core.Battery.Backends;
using Xunit;

namespace Portal.Core.Tests;

/// <summary>
/// The start's own re-apply runs exactly once, after whichever device check first finds a controller, also one the user asked
/// for after the start's tries had ended. The check itself only reads. When the re-apply cannot run at all, the user is told once,
/// with the real cause, and the Charging page keeps the action that fixes it. Fake driver only.
/// </summary>
public sealed class StartReapplyAfterCheckTests : IDisposable
{
    private readonly string _folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "bcp-start-" + Guid.NewGuid().ToString("N"))).FullName;
    private readonly ManualTimeProvider _time = new(new DateTimeOffset(2026, 12, 23, 8, 0, 0, TimeSpan.Zero));
    private readonly FakeEnergyDriver _driver = new();
    private readonly List<ChargeActionResult> _reports = [];
    private readonly ReapplyReporter _reporter = new();
    private readonly List<ReapplyNotice> _notices = [];
    private readonly ChargeWriteLock _lock;
    private int _checks;
    /// <summary>How often the flow told the app something, before the app's own "once per top-up".</summary>
    private int _tells;

    public StartReapplyAfterCheckTests() => _lock = new ChargeWriteLock(_time);

    public void Dispose() { try { Directory.Delete(_folder, recursive: true); } catch (IOException) { } }

    private string IntentPath => Path.Combine(_folder, ChargeIntentStore.FileName);

    private ChargeIntentStore Saved => new(_folder);

    private int Writes => _driver.Sent.Count(code => code != LenovoConservationBackend.QueryCode);

    private LenovoConservationBackend NewBackend()
    {
        var wmi = new FakeWmiReader();
        wmi.Add("Win32_ComputerSystem", new() { ["Manufacturer"] = "LENOVO", ["Model"] = "Test", ["SystemFamily"] = "IdeaPad 5" });
        var backend = new LenovoConservationBackend(wmi, new RecordingExecutor(), _driver, _time);
        Assert.True(backend.Detect());
        return backend;
    }

    /// <param name="run">The write lock of another run of the app; each process has its own.</param>
    private ChargeLimitController NewController(IChargeLimitBackend? backend = null, ChargeWriteLock? run = null) =>
        new(backend ?? NewBackend(), new OriginalStateStore(_folder), new ChargeIntentStore(_folder), _time, run ?? _lock);

    /// <summary>The user presses Check again.</summary>
    private static Task Press(DeviceCheckFlow flow) => flow.CheckAsync();

    /// <summary>As the app: every notification it would show lands in <see cref="_notices"/>.</summary>
    private DeviceCheckFlow Flow(Func<int, Task<ChargeLimitController?>> check, Func<TimeSpan, Task>? wait = null, Func<bool>? stopping = null, Func<Task>? unanswered = null, Func<bool>? ownTopUp = null) =>
        new(() => check(++_checks), () => StartupRecovery.PendingOf(Saved, _time), wait ?? (_ => Task.CompletedTask), stopping ?? (() => false),
            result =>
            {
                _reports.Add(result);
                Show(_reporter.Reapplied(result).Notice);
            },
            (cause, topUp) =>
            {
                _tells++;
                Show(_reporter.StartEnded(cause, topUp));
            }, unanswered) { TopUpStartedThisRun = ownTopUp ?? (() => false) };

    private void Show(ReapplyNotice notice) { if (notice != ReapplyNotice.None) _notices.Add(notice); }

    private static Task<ChargeLimitController?> None => Task.FromResult<ChargeLimitController?>(null);

    private FileStream LockIntent() => new(IntentPath, FileMode.Open, FileAccess.Read, FileShare.None);

    private FileStream LockOriginals() => new(Path.Combine(_folder, OriginalStateStore.FileName), FileMode.Open, FileAccess.Read, FileShare.None);

    /// <summary>The last run crashed during its top-up, which still has an hour to go.</summary>
    private async Task<int> LeftoverTopUp()
    {
        ChargeLimitController crashed = NewController(run: new ChargeWriteLock(_time));
        Assert.True((await crashed.SetLimitAsync(true)).Succeeded);
        Assert.True((await crashed.StartTopUpAsync(TimeSpan.FromHours(1))).Succeeded);
        Assert.True(crashed.LoadIntent() is { TopUpActive: true, NeedsReapply: false });
        return Writes;
    }

    /// <summary>A top-up turned the limit off, its end was refused once (NeedsReapply), and the laptop allows writes again.</summary>
    private async Task<int> PendingTopUp()
    {
        ChargeLimitController c = NewController();
        Assert.True((await c.SetLimitAsync(true)).Succeeded);
        Assert.True((await c.StartTopUpAsync(TimeSpan.FromMinutes(1))).Succeeded);
        _driver.FailWritesWith = DeviceIoResult.ErrorAccessDenied;
        _time.Advance(TimeSpan.FromMinutes(2));
        await c.ReapplyAsync(ReapplyReason.Startup);
        _driver.FailWritesWith = null;
        Assert.True(c.LoadIntent() is { TopUpActive: true, NeedsReapply: true });
        return Writes;
    }

    private async Task AssertPutBackOnceAndNeverAgain(DeviceCheckFlow flow, int before)
    {
        Assert.Equal((before + 1, true), (Writes, flow.Reapply.Done));
        Assert.NotEqual(100, NewController().ReadState().Limit);
        await Press(flow);
        await Press(flow);
        Assert.Equal(before + 1, Writes);
        Assert.Single(_reports, r => r.Succeeded);
    }

    [Fact]
    public async Task No_controller_in_every_try_then_check_again_puts_the_limit_back_once()
    {
        int before = await PendingTopUp();
        bool ready = false;
        DeviceCheckFlow flow = Flow(_ => Task.FromResult(ready ? NewController() : null));
        await flow.StartAsync();
        Assert.Equal((1 + StartupRecovery.RetryDelays.Count, before, false), (_checks, Writes, flow.Reapply.Done));
        ready = true;
        await Press(flow);
        await AssertPutBackOnceAndNeverAgain(flow, before);
    }

    [Fact]
    public async Task A_locked_intent_file_ends_the_tries_and_check_again_puts_the_limit_back_once()
    {
        int before = await PendingTopUp();
        bool ready = false;
        DeviceCheckFlow flow = Flow(_ => Task.FromResult(ready ? NewController() : null));
        using (LockIntent()) await flow.StartAsync();
        Assert.Equal(before, Writes);
        ready = true;
        await Press(flow);
        await AssertPutBackOnceAndNeverAgain(flow, before);
    }

    [Fact]
    public async Task The_last_try_meets_a_running_check_again_and_the_limit_is_put_back_once()
    {
        int before = await PendingTopUp();
        var answer = new TaskCompletionSource<ChargeLimitController?>();
        Task? press = null;
        DeviceCheckFlow flow = null!;
        int waits = 0;
        flow = Flow(n => press is null && waits < StartupRecovery.RetryDelays.Count ? Task.FromResult<ChargeLimitController?>(null) : answer.Task,
            _ =>
            {
                if (++waits == StartupRecovery.RetryDelays.Count) press = Press(flow);
                return Task.CompletedTask;
            });
        await flow.StartAsync();
        Assert.Equal(before, Writes);
        answer.SetResult(NewController());
        await press!;
        await AssertPutBackOnceAndNeverAgain(flow, before);
    }

    [Fact]
    public async Task A_try_after_an_earlier_check_again_does_not_end_without_the_re_apply()
    {
        int before = await PendingTopUp();
        var answer = new TaskCompletionSource<ChargeLimitController?>();
        Task? second = null;
        DeviceCheckFlow flow = null!;
        flow = Flow(n => n == 1 ? Task.FromResult<ChargeLimitController?>(null) : n == 2 ? Task.FromResult<ChargeLimitController?>(NewController()) : answer.Task,
            async _ =>
            {
                if (second is not null) return;
                await Press(flow);
                second = Press(flow);
            });
        await flow.StartAsync();
        answer.SetResult(NewController());
        await second!;
        await AssertPutBackOnceAndNeverAgain(flow, before);
    }

    [Fact]
    public async Task A_click_at_that_moment_does_not_use_up_the_re_apply()
    {
        int before = await PendingTopUp();
        await _lock.EnterAsync();
        DeviceCheckFlow flow = Flow(_ => Task.FromResult<ChargeLimitController?>(NewController()),
            _ =>
            {
                if (_lock.IsHeld) _lock.Exit();
                return Task.CompletedTask;
            });
        await flow.StartAsync();
        // It is tried again, so nobody is told anything and the page gets no result.
        Assert.Empty(_notices);
        Assert.Single(_reports);
        await AssertPutBackOnceAndNeverAgain(flow, before);
    }

    /// <summary>The click that held the laptop started a top-up: the next try must leave it running, the running app ends it in time.</summary>
    [Fact]
    public async Task A_top_up_the_user_started_meanwhile_is_not_ended_by_the_next_try()
    {
        ChargeLimitController page = NewController();
        Assert.True((await page.SetLimitAsync(true)).Succeeded);
        await _lock.EnterAsync();
        int before = 0;
        DeviceCheckFlow flow = Flow(_ => Task.FromResult<ChargeLimitController?>(NewController()), async _ =>
        {
            if (!_lock.IsHeld) return;
            _lock.Exit();
            // Turned on again by the user, who then tops up.
            Assert.True((await page.SetLimitAsync(true)).Succeeded);
            Assert.True((await page.StartTopUpAsync(TimeSpan.FromHours(1))).Succeeded);
            before = Writes;
        });
        // Something is pending from the last run, so the start tries again.
        Assert.True(Saved.TrySave(page.LoadIntent()! with { NeedsReapply = true }));
        await flow.StartAsync();
        await Press(flow);
        Assert.NotEqual(0, before);
        Assert.Equal((before, 100, true), (Writes, page.ReadState().Limit, flow.Reapply.Done));
        Assert.True(page.LoadIntent() is { TopUpActive: true, NeedsReapply: false });
        Assert.Empty(_notices);
    }

    [Fact]
    public async Task A_top_up_left_by_a_crash_ends_at_the_start_also_before_its_time()
    {
        int before = await LeftoverTopUp();
        DeviceCheckFlow flow = Flow(_ => Task.FromResult<ChargeLimitController?>(NewController()));
        await flow.StartAsync();
        await AssertPutBackOnceAndNeverAgain(flow, before);
    }

    [Fact]
    public async Task Once_the_start_re_applied_check_again_writes_nothing_whatever_is_pending()
    {
        DeviceCheckFlow flow = Flow(_ => Task.FromResult<ChargeLimitController?>(NewController()));
        await flow.StartAsync();
        Assert.True(flow.Reapply.Done);
        int before = await PendingTopUp();
        for (int i = 0; i < 3; i++) await Press(flow);
        Assert.Equal((before, 100), (Writes, NewController().ReadState().Limit));
    }

    [Fact]
    public async Task A_try_that_only_meets_a_running_check_does_not_end_the_tries()
    {
        int before = await PendingTopUp();
        var answer = new TaskCompletionSource<ChargeLimitController?>();
        Task? running = null;
        int waits = 0;
        DeviceCheckFlow flow = null!;
        flow = Flow(n => n switch { 1 => None, 3 => answer.Task, _ => Task.FromResult<ChargeLimitController?>(NewController()) },
            async _ =>
            {
                switch (++waits)
                {
                    case 1: // Check again finds the laptop while a click holds it, and a second Check again is still running.
                        await _lock.EnterAsync();
                        await Press(flow);
                        running = Press(flow);
                        break;
                    case 2:
                        _lock.Exit();
                        answer.SetResult(null);
                        await running!;
                        break;
                }
            });
        await flow.StartAsync();
        Assert.Equal(2, waits);
        await AssertPutBackOnceAndNeverAgain(flow, before);
        Assert.Empty(_notices);
    }

    // ---- the start ended without the re-apply: told once, with the cause, and the page keeps the action that fixes it ----------

    private static ChargingPageStateView Page(DeviceSupportState support, bool betaOptIn = false, bool locked = false, bool silent = false) => ChargingPageStateModel.Resolve(new ChargingPageStateInput
    {
        Support = support, BetaOptIn = betaOptIn, HasController = false, LimitNotBack = true, IntentState = locked ? IntentFileState.Locked : IntentFileState.Ok,
        DriverCause = silent ? OneStepCause.DriverNotAnswering : OneStepCause.DriverMissing,
    });

    [Fact]
    public async Task No_controller_after_the_last_try_is_told_once()
    {
        int before = await PendingTopUp();
        bool ready = false;
        DeviceCheckFlow flow = Flow(_ => ready ? Task.FromResult<ChargeLimitController?>(NewController()) : None);
        await flow.StartAsync();
        Assert.Equal([ReapplyNotice.CannotChange], _notices);
        for (int i = 0; i < 3; i++) await Press(flow);
        Assert.Single(_notices);
        Assert.Equal(before, Writes);

        // The button the page keeps for it puts the limit back.
        ChargingPageStateView page = Page(DeviceSupportState.MonitorMode);
        Assert.Equal((ChargingPageState.LimitNotBack, ChargingPrimaryAction.CheckAgain, true), (page.State, page.PrimaryAction, page.CanPrimaryAction));
        ready = true;
        await Press(flow);
        await AssertPutBackOnceAndNeverAgain(flow, before);
        Assert.Single(_notices);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_saved_choice_that_stays_locked_is_told_once(bool controller)
    {
        int before = await PendingTopUp();
        bool ready = controller;
        DeviceCheckFlow flow = Flow(_ => ready ? Task.FromResult<ChargeLimitController?>(NewController()) : None);
        using (LockIntent())
        {
            await flow.StartAsync();
            await Press(flow);
            // A lock can pass, so every try is made.
            Assert.Equal(2 + StartupRecovery.RetryDelays.Count, _checks);
            Assert.Equal([ReapplyNotice.SavedChoiceLocked], _notices);
            Assert.Equal((before, false), (Writes, flow.Reapply.Done));
            ChargingPageStateView page = controller
                ? ChargingPageStateModel.Resolve(new ChargingPageStateInput { HasController = true, IntentState = NewController().IntentState })
                : Page(DeviceSupportState.MonitorMode, locked: true);
            Assert.Equal((ChargingPageState.StateFileLocked, "ChargeStatusStateFileLocked"), (page.State, page.StatusKey));
            Assert.Equal((controller ? ChargingPrimaryAction.ReadSavedStateAgain : ChargingPrimaryAction.CheckAgain, true), (page.PrimaryAction, page.CanPrimaryAction));
        }

        ready = true;
        await Press(flow);
        await AssertPutBackOnceAndNeverAgain(flow, before);
        Assert.Single(_notices);
    }

    [Fact]
    public async Task A_driver_that_refuses_is_told_once_and_check_again_does_not_try_again()
    {
        int before = await PendingTopUp();
        _driver.FailWritesWith = DeviceIoResult.ErrorAccessDenied;
        DeviceCheckFlow flow = Flow(_ => Task.FromResult<ChargeLimitController?>(NewController()));
        await flow.StartAsync();
        int after = Writes;
        for (int i = 0; i < 3; i++) await Press(flow);
        Assert.Equal([ReapplyNotice.TopUpUnfinished], _notices);
        Assert.Equal((before + 1, after, true), (after, Writes, flow.Reapply.Done));
        ChargingPageStateView page = ChargingPageStateModel.Resolve(new ChargingPageStateInput { HasController = true, Refusal = WriteRefusal.HelperOnly, TopUpUnfinished = true });
        Assert.Equal((ChargingPrimaryAction.ShowMakerSteps, ChargingPrimaryAction.CheckAgain, true), (page.PrimaryAction, page.SecondaryAction, page.CanSecondaryAction));
    }

    [Fact]
    public async Task Another_change_that_runs_until_the_end_is_told_once()
    {
        int before = await PendingTopUp();
        await _lock.EnterAsync();
        DeviceCheckFlow flow = Flow(_ => Task.FromResult<ChargeLimitController?>(NewController()));
        await flow.StartAsync();
        await Press(flow);
        Assert.Equal([ReapplyNotice.ChangeRunning], _notices);
        Assert.Equal((before, false), (Writes, flow.Reapply.Done));
        ChargingPageStateView page = ChargingPageStateModel.Resolve(new ChargingPageStateInput { HasController = true, NotAnswered = true });
        Assert.Equal((ChargingPageState.NotAnswered, ChargingPrimaryAction.CheckAgain, true), (page.State, page.PrimaryAction, page.CanPrimaryAction));
        _lock.Exit();
        await Press(flow);
        await AssertPutBackOnceAndNeverAgain(flow, before);
        Assert.Single(_notices);
    }

    [Fact]
    public async Task A_check_that_never_answers_is_told_once_and_its_late_answer_still_puts_the_limit_back()
    {
        int before = await PendingTopUp();
        var answer = new TaskCompletionSource<ChargeLimitController?>();
        DeviceCheckFlow flow = Flow(_ => answer.Task, unanswered: () => Task.CompletedTask);
        Task start = flow.StartAsync();
        Assert.Equal([ReapplyNotice.NotAnswered], _notices);
        answer.SetResult(NewController());
        await start;
        await AssertPutBackOnceAndNeverAgain(flow, before);
        Assert.Single(_notices);
    }

    [Fact]
    public async Task A_re_apply_that_hangs_is_told_once()
    {
        int before = await PendingTopUp();
        using var gate = new ManualResetEventSlim();
        _driver.BeforeWrite = () => gate.Wait(TimeSpan.FromSeconds(30));
        var minute = new TaskCompletionSource();
        DeviceCheckFlow flow = Flow(_ => Task.FromResult<ChargeLimitController?>(NewController()), unanswered: () => minute.Task);
        Task start = flow.StartAsync();
        Assert.Empty(_notices);
        minute.SetResult();
        Assert.True(SpinWait.SpinUntil(() => _notices.Count > 0, TimeSpan.FromSeconds(10)));
        gate.Set();
        await start;
        Assert.Equal([ReapplyNotice.NotAnswered], _notices);
        await AssertPutBackOnceAndNeverAgain(flow, before);
        Assert.Single(_notices);
    }

    [Fact]
    public async Task The_last_try_waits_for_a_running_check_again_before_anyone_is_told()
    {
        await PendingTopUp();
        var answer = new TaskCompletionSource<ChargeLimitController?>();
        Task? press = null;
        int waits = 0;
        DeviceCheckFlow flow = null!;
        flow = Flow(_ => waits < StartupRecovery.RetryDelays.Count ? None : answer.Task, _ =>
        {
            if (++waits == StartupRecovery.RetryDelays.Count) press = Press(flow);
            return Task.CompletedTask;
        });
        await flow.StartAsync();
        Assert.Empty(_notices);
        answer.SetResult(null);
        await press!;
        Assert.Equal([ReapplyNotice.CannotChange], _notices);
    }

    [Fact]
    public async Task A_check_that_fails_with_an_error_is_told_too()
    {
        await PendingTopUp();
        DeviceCheckFlow flow = Flow(_ => Task.FromException<ChargeLimitController?>(new InvalidOperationException("driver")));
        await flow.StartAsync();
        Assert.Equal([ReapplyNotice.CannotChange], _notices);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Press(flow));
        Assert.Single(_notices);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Nothing_to_put_back_or_an_app_that_quits_tells_nothing(bool quits)
    {
        if (quits) await PendingTopUp();
        DeviceCheckFlow flow = Flow(_ => None, stopping: () => quits, unanswered: quits ? null : () => Task.CompletedTask);
        await flow.StartAsync();
        await Press(flow);
        Assert.Empty(_notices);
    }

    [Fact]
    public async Task Once_the_re_apply_ran_a_slow_check_again_tells_nothing()
    {
        await PendingTopUp();
        _driver.FailWritesWith = DeviceIoResult.ErrorAccessDenied;
        var answer = new TaskCompletionSource<ChargeLimitController?>();
        bool slow = false;
        DeviceCheckFlow flow = Flow(_ => slow ? answer.Task : Task.FromResult<ChargeLimitController?>(NewController()), unanswered: () => slow ? Task.CompletedTask : answer.Task);
        await flow.StartAsync();
        slow = true;
        Task press = Press(flow);
        answer.SetResult(null);
        await press;
        Assert.Equal([ReapplyNotice.TopUpUnfinished], _notices);
        Assert.Equal(0, _tells);
    }

    /// <summary>Without a controller every page state keeps an action that can help while a limit still has to be put back, and page and status line agree.</summary>
    [Fact]
    public void Every_page_without_a_controller_keeps_the_action_that_helps()
    {
        foreach (DeviceSupportState support in Enum.GetValues<DeviceSupportState>())
        foreach (bool beta in new[] { false, true })
        foreach (bool locked in new[] { false, true })
        {
            ChargingPageStateView page = Page(support, beta, locked);
            ChargingPrimaryAction expected = support switch
            {
                DeviceSupportState.HelperOnly or DeviceSupportState.NotReported => ChargingPrimaryAction.ShowMakerSteps,
                DeviceSupportState.OnTestList when !beta => ChargingPrimaryAction.OpenSettings,
                _ => ChargingPrimaryAction.CheckAgain,
            };
            Assert.True((expected, true) == (page.PrimaryAction, page.CanPrimaryAction), $"{support} beta {beta} locked {locked}: {page.PrimaryAction}");
            Assert.False(string.IsNullOrEmpty(Resw(page.PrimaryActionLabelKey!)) || string.IsNullOrEmpty(Resw(page.PrimaryActionTooltipKey!)));
            ChargeStatusViewState line = ChargeStatusViewStateModel.Evaluate(new ChargeStatusViewInput
            {
                SupportState = support, BetaOptIn = beta, LimitNotBack = true, IntentState = locked ? IntentFileState.Locked : IntentFileState.Ok,
            });
            Assert.Equal(page.StatusKey, line.ResourceKey);
            Assert.NotEqual(string.Empty, Resw(page.StatusKey));
        }
    }

    [Fact]
    public void Every_new_notice_says_its_own_cause_and_claims_nothing_unknown()
    {
        var texts = new HashSet<string>();
        foreach (ReapplyNotice n in new[] { ReapplyNotice.ReadRefused, ReapplyNotice.LimitNotRead, ReapplyNotice.CannotChange, ReapplyNotice.SavedChoiceLocked, ReapplyNotice.ChangeRunning, ReapplyNotice.NotAnswered })
        {
            string title = Resw(LimitOffNoticeText.TitleKey(n)!), text = Resw(LimitOffNoticeText.TextKey(n)!);
            Assert.True(texts.Add(text), $"{n} reuses another notice's text");
            Assert.DoesNotMatch("(?i)limit is (still )?off|click to put", title + " " + text);
            Assert.Contains("Click to open the Charging page", text, StringComparison.Ordinal);
            // Only the state whose page always has both buttons names them.
            if (n != ReapplyNotice.ReadRefused) Assert.DoesNotMatch("(?i)check again|try again|how to set it", text);
        }
    }

    [Fact]
    public void A_refusal_with_a_top_up_that_still_has_to_end_is_never_silent()
    {
        foreach (WriteRefusal refusal in Enum.GetValues<WriteRefusal>().Where(r => r != WriteRefusal.None))
        {
            var refused = new ChargeActionResult(ChargeActionStatus.Refused, "refused", Refusal: refusal) { NotAttempted = true, UnfinishedTopUp = _time.GetUtcNow() };
            var reporter = new ReapplyReporter();
            Assert.Equal(refusal == WriteRefusal.ReadRefused ? ReapplyNotice.ReadRefused : ReapplyNotice.CannotChange, reporter.Reapplied(refused).Notice);
            Assert.Equal(ReapplyNotice.None, reporter.Reapplied(refused).Notice);
        }

        // Refused reads leave the limit unknown, also without a top-up.
        Assert.Equal(ReapplyNotice.ReadRefused, new ReapplyReporter().Reapplied(new(ChargeActionStatus.Refused, "refused", Refusal: WriteRefusal.ReadRefused)).Notice);
    }

    [Fact]
    public async Task Told_at_the_end_of_the_start_is_not_told_again_when_check_again_finds_a_driver_that_refuses()
    {
        await PendingTopUp();
        _driver.FailWritesWith = DeviceIoResult.ErrorAccessDenied;
        bool ready = false;
        DeviceCheckFlow flow = Flow(_ => ready ? Task.FromResult<ChargeLimitController?>(NewController()) : None);
        await flow.StartAsync();
        ready = true;
        await Press(flow);
        Assert.True(flow.Reapply.Done && _reports.Single().TopUpUnfinished);
        Assert.Equal([ReapplyNotice.CannotChange], _notices);

        // The other way round too: one the running app already told.
        var reporter = new ReapplyReporter();
        Assert.Equal(ReapplyNotice.TopUpUnfinished, reporter.Reapplied(_reports.Single()).Notice);
        Assert.Equal(ReapplyNotice.None, reporter.StartEnded(ReapplyNotice.CannotChange, _reports.Single().UnfinishedTopUp));
    }

    /// <summary>The file was locked for the last re-apply and is free a moment later: the lock is still what stopped it.</summary>
    [Fact]
    public async Task A_lock_that_ends_right_after_the_last_try_is_still_the_cause()
    {
        await PendingTopUp();
        FileStream? locked = LockIntent();
        int tries = 0;
        var told = new List<ReapplyNotice>();
        var flow = new DeviceCheckFlow(() => { tries++; return Task.FromResult<ChargeLimitController?>(NewController()); },
            () =>
            {
                if (tries > StartupRecovery.RetryDelays.Count) { locked?.Dispose(); locked = null; }
                return StartupRecovery.PendingOf(Saved);
            }, _ => Task.CompletedTask, () => false, _ => { }, (cause, _) => told.Add(cause));
        await flow.StartAsync();
        Assert.Null(locked);
        Assert.Equal([ReapplyNotice.SavedChoiceLocked], told);
    }

    [Fact]
    public async Task An_app_that_quits_during_a_hanging_check_tells_nothing()
    {
        await PendingTopUp();
        var answer = new TaskCompletionSource<ChargeLimitController?>();
        DeviceCheckFlow flow = Flow(_ => answer.Task, stopping: () => true, unanswered: () => Task.CompletedTask);
        Task start = flow.StartAsync();
        answer.SetResult(null);
        await start;
        Assert.Equal(0, _tells);
    }

    [Fact]
    public async Task One_failed_read_says_that_the_limit_could_not_be_read()
    {
        await PendingTopUp();
        ChargeLimitController c = NewController();
        _driver.FailAllWith = 21; // not ready
        Assert.Equal(ReapplyNotice.LimitNotRead, _reporter.Reapplied(await c.ReapplyAsync(ReapplyReason.Startup)).Notice);
        // The same top-up later, with another cause: told once per run.
        RefuseReads(c);
        Assert.Equal(ReapplyNotice.None, _reporter.Reapplied(await c.ReapplyAsync(ReapplyReason.Resume)).Notice);
        ChargingPageStateView page = ChargingPageStateModel.Resolve(new ChargingPageStateInput { HasController = true, LimitReadable = false });
        Assert.Equal(ChargingPrimaryAction.ReadLimitAgain, page.PrimaryAction);
    }

    [Fact]
    public void The_app_uses_the_tested_flow_and_shows_what_it_tells()
    {
        string app = App("AppServices.cs");
        Assert.Contains("new(ReadDeviceAsync, PendingStart, Task.Delay, () => Lifetime.Stopping, ReportReapply, TellStartEnded, () => Task.Delay(ChargeChangeTracker.Timeout))", app, StringComparison.Ordinal);
        Assert.Contains("Checks.AnswerChanged += () => ChargeStateChanged?.Invoke();", app, StringComparison.Ordinal);
        Assert.Contains("TopUpStartedThisRun = () => ChargeWriteLock.Process.TopUpStarted", app, StringComparison.Ordinal);
        string tell = AccentThemeResourcesTests.Method(app, "private static void TellStartEnded(");
        Assert.Contains("Reporter.StartEnded(cause, topUp)", tell, StringComparison.Ordinal);
        Assert.Contains("ReapplyNeedsUser?.Invoke(notice)", tell, StringComparison.Ordinal);
        Assert.Contains("CarryOver(Charge?.Backend)", AccentThemeResourcesTests.Method(app, "private static async Task<ChargeLimitController?> ReadDeviceAsync("), StringComparison.Ordinal);
        // The locked file with a controller: its button also finishes the start.
        string page = App("Pages", "ChargingPage.xaml.cs");
        Assert.Matches(@"case ChargingPrimaryAction\.ReadSavedStateAgain:[^:]*if \(AppServices\.StartReapplied\) AppServices\.NotifyChargeChanged\(\);\s*else await AppServices\.CheckDeviceAsync\(\);", page);
        Assert.DoesNotContain("Nothing is changed", Resw("ChargeActionCheckSavedStateTip"), StringComparison.Ordinal);
    }

    // ---- the start's one chance, and what it may end ------------------------------------------------------------------

    /// <summary>A try of the start lands in the middle of the re-apply of a Check again, which then finds the file in use.</summary>
    [Fact]
    public async Task A_try_during_a_re_apply_that_could_not_run_does_not_end_the_tries()
    {
        int before = await PendingTopUp();
        using var inside = new ManualResetEventSlim();
        using var go = new ManualResetEventSlim();
        bool hold = true;
        // Raised by the re-apply once it holds the laptop, before it reads the saved choice.
        _lock.HeldChanged += held =>
        {
            if (!held || !hold) return;
            hold = false;
            inside.Set();
            go.Wait(TimeSpan.FromSeconds(30));
        };
        FileStream? locked = null;
        Task? press = null;
        int waits = 0;
        DeviceCheckFlow flow = null!;
        flow = Flow(n => n == 1 ? None : Task.FromResult<ChargeLimitController?>(NewController()), async _ =>
        {
            switch (++waits)
            {
                case 1:
                    press = Press(flow);
                    Assert.True(inside.Wait(TimeSpan.FromSeconds(10)));
                    locked = LockIntent();
                    break;
                case 2:
                    go.Set();
                    await press!;
                    locked!.Dispose();
                    break;
            }
        });
        await flow.StartAsync();
        go.Set();
        await press!;
        locked!.Dispose();
        Assert.Equal(2, waits);
        await AssertPutBackOnceAndNeverAgain(flow, before);
        Assert.Empty(_notices);
    }

    /// <summary>The other program lets go of the file between the read that failed and any later look at it.</summary>
    [Fact]
    public async Task A_lock_that_ends_right_after_the_failed_read_does_not_use_up_the_re_apply()
    {
        int before = await PendingTopUp();
        FileStream locked = LockIntent();
        void LetGo(object? sender, FirstChanceExceptionEventArgs e)
        {
            if (e.Exception is IOException && e.Exception.Message.Contains(IntentPath, StringComparison.OrdinalIgnoreCase)) locked.Dispose();
        }
        AppDomain.CurrentDomain.FirstChanceException += LetGo;
        DeviceCheckFlow flow = Flow(_ => Task.FromResult<ChargeLimitController?>(NewController()));
        try { await flow.StartAsync(); }
        finally
        {
            AppDomain.CurrentDomain.FirstChanceException -= LetGo;
            locked.Dispose();
        }
        await AssertPutBackOnceAndNeverAgain(flow, before);
        Assert.Empty(_notices);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_first_try_that_could_not_run_still_ends_the_top_up_of_the_last_run(bool fileLocked)
    {
        int before = await LeftoverTopUp();
        FileStream? locked = fileLocked ? LockIntent() : null;
        if (!fileLocked) await _lock.EnterAsync();
        DeviceCheckFlow flow = Flow(_ => Task.FromResult<ChargeLimitController?>(NewController()), _ =>
        {
            locked?.Dispose();
            if (_lock.IsHeld) _lock.Exit();
            return Task.CompletedTask;
        });
        await flow.StartAsync();
        await AssertPutBackOnceAndNeverAgain(flow, before);
        Assert.Empty(_notices);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Originals_in_use_do_not_use_up_the_re_apply(bool stillInTime)
    {
        int before = stillInTime ? await LeftoverTopUp() : await PendingTopUp();
        FileStream locked = LockOriginals();
        DeviceCheckFlow flow = Flow(_ => Task.FromResult<ChargeLimitController?>(NewController()), _ =>
        {
            locked.Dispose();
            return Task.CompletedTask;
        });
        await flow.StartAsync();
        locked.Dispose();
        await AssertPutBackOnceAndNeverAgain(flow, before);
        Assert.Empty(_notices);
    }

    [Fact]
    public async Task Originals_in_use_to_the_end_are_told_once_and_check_again_still_finishes_the_start()
    {
        int before = await PendingTopUp();
        DeviceCheckFlow flow = Flow(_ => Task.FromResult<ChargeLimitController?>(NewController()));
        using (LockOriginals())
        {
            await flow.StartAsync();
            Assert.Equal([ReapplyNotice.StateFileLocked], _notices);
            Assert.Equal((before, false), (Writes, flow.Reapply.Done));
        }
        await Press(flow);
        await AssertPutBackOnceAndNeverAgain(flow, before);
        Assert.Single(_notices);
    }

    /// <summary>The first check failed after its controller was already in use, so the start never ran its re-apply.</summary>
    [Fact]
    public async Task A_top_up_started_before_the_first_re_apply_is_never_ended_by_it()
    {
        DeviceCheckFlow flow = Flow(n => n == 1 ? Task.FromException<ChargeLimitController?>(new InvalidOperationException("page")) : Task.FromResult<ChargeLimitController?>(NewController()));
        await flow.StartAsync();
        ChargeLimitController page = NewController();
        Assert.True((await page.SetLimitAsync(true)).Succeeded);
        Assert.True((await page.StartTopUpAsync(TimeSpan.FromHours(1))).Succeeded);
        int before = Writes;
        await Press(flow);
        await Press(flow);
        Assert.Equal((before, 100), (Writes, page.ReadState().Limit));
        Assert.True(page.LoadIntent() is { TopUpActive: true, NeedsReapply: false });
        Assert.Empty(_notices);
    }

    /// <summary>Same clock, same length: the saved record equals the one of the last run, and it still is the user's own.</summary>
    [Fact]
    public async Task A_new_top_up_that_looks_exactly_like_the_last_runs_one_keeps_running()
    {
        await LeftoverTopUp();
        ChargeIntent leftover = NewController().LoadIntent()!;
        await _lock.EnterAsync();
        int before = 0;
        DeviceCheckFlow flow = Flow(_ => Task.FromResult<ChargeLimitController?>(NewController()), async _ =>
        {
            if (!_lock.IsHeld) return;
            _lock.Exit();
            ChargeLimitController page = NewController();
            Assert.True((await page.EndTopUpAsync()).Succeeded);
            Assert.True((await page.StartTopUpAsync(TimeSpan.FromHours(1))).Succeeded);
            Assert.Equal(leftover, page.LoadIntent());
            before = Writes;
        });
        await flow.StartAsync();
        await Press(flow);
        Assert.NotEqual(0, before);
        Assert.Equal((before, 100, true), (Writes, NewController().ReadState().Limit, flow.Reapply.Done));
        Assert.True(NewController().LoadIntent() is { TopUpActive: true, NeedsReapply: false });
    }

    // ---- what the notification claims ---------------------------------------------------------------------------------

    /// <summary>The driver took the change and could not be read after it: nobody knows whether the limit is on.</summary>
    [Fact]
    public async Task A_change_that_could_not_be_read_back_never_says_off()
    {
        int before = await PendingTopUp();
        _driver.BeforeWrite = () => _driver.FailAllWith = 21;
        DeviceCheckFlow flow = Flow(_ => Task.FromResult<ChargeLimitController?>(NewController()));
        await flow.StartAsync();
        Assert.Equal((before + 1, true), (Writes, flow.Reapply.Done));
        ReapplyNotice notice = Assert.Single(_notices);
        string title = Resw(LimitOffNoticeText.TitleKey(notice)!), text = Resw(LimitOffNoticeText.TextKey(notice)!);
        Assert.DoesNotMatch("(?i)limit is (still )?off|click to put|did not change", title + " " + text);

        // A wake that can read it again, and finds it off, is the same top-up: not told a second time.
        _driver.BeforeWrite = null;
        _driver.FailAllWith = null;
        _driver.ModeWord = 0;
        Assert.Equal(ReapplyNotice.None, _reporter.Reapplied(await NewController().ReapplyAsync(ReapplyReason.Resume)).Notice);
        Assert.Equal(before + 1, Writes);
    }

    [Fact]
    public async Task A_change_the_laptop_reports_a_moment_later_is_in_place_and_tells_nothing()
    {
        int before = await PendingTopUp();
        _driver.BeforeWrite = () => _driver.FailNextReads = 1;
        DeviceCheckFlow flow = Flow(_ => Task.FromResult<ChargeLimitController?>(NewController()));
        await flow.StartAsync();
        Assert.Empty(_notices);
        Assert.True(NewController().LoadIntent() is { TopUpActive: false, NeedsReapply: false, ReapplyFailed: false, IsWritten: true });
        await AssertPutBackOnceAndNeverAgain(flow, before);
    }

    [Theory]
    [InlineData("{ broken", "damaged", true)]
    [InlineData("{ broken", "damaged", false)]
    [InlineData("{ \"Version\": 2 }", "newer version", true)]
    [InlineData("{ \"Version\": 2 }", "newer version", false)]
    public async Task A_saved_choice_that_cannot_be_used_is_told_once_with_its_cause(string content, string cause, bool controller)
    {
        int before = await PendingTopUp();
        File.WriteAllText(IntentPath, content);
        DeviceCheckFlow flow = Flow(_ => controller ? Task.FromResult<ChargeLimitController?>(NewController()) : None);
        await flow.StartAsync();
        ReapplyNotice notice = Assert.Single(_notices);
        string text = Resw(LimitOffNoticeText.TextKey(notice)!);
        Assert.Contains(cause, text, StringComparison.Ordinal);
        Assert.Contains("can't tell whether your charge limit still has to be put back", text, StringComparison.Ordinal);

        controller = true;
        for (int i = 0; i < 3; i++) await Press(flow);
        Assert.Single(_notices);
        Assert.Equal((before, content), (Writes, File.ReadAllText(IntentPath)));
    }

    [Fact]
    public async Task A_top_up_told_while_its_file_was_in_use_is_not_told_again_and_the_next_one_is_news()
    {
        await LeftoverTopUp();
        DeviceCheckFlow flow = Flow(_ => Task.FromResult<ChargeLimitController?>(NewController()));
        using (LockIntent()) await flow.StartAsync();
        Assert.Equal([ReapplyNotice.SavedChoiceLocked], _notices);
        _driver.FailWritesWith = DeviceIoResult.ErrorAccessDenied;
        await Press(flow);
        Assert.True(flow.Reapply.Done && _reports[^1].TopUpUnfinished);
        Assert.Single(_notices);

        // The user turns the limit on again and tops up: that one was never told.
        _driver.FailWritesWith = null;
        ChargeLimitController page = NewController();
        Assert.True((await page.SetLimitAsync(true)).Succeeded);
        Assert.True((await page.StartTopUpAsync(TimeSpan.FromMinutes(5))).Succeeded);
        _driver.FailWritesWith = DeviceIoResult.ErrorAccessDenied;
        _time.Advance(TimeSpan.FromMinutes(6));
        Assert.Equal(ReapplyNotice.TopUpUnfinished, _reporter.TopUpEnded((await new TopUpMonitor(page, _time).CheckAsync(60))!).Notice);
    }

    [Fact]
    public async Task A_top_up_told_as_not_answered_is_not_told_again_when_its_late_write_fails()
    {
        int before = await PendingTopUp();
        using var gate = new ManualResetEventSlim();
        _driver.IgnoreWrites = true;
        _driver.BeforeWrite = () => gate.Wait(TimeSpan.FromSeconds(30));
        var minute = new TaskCompletionSource();
        DeviceCheckFlow flow = Flow(_ => Task.FromResult<ChargeLimitController?>(NewController()), unanswered: () => minute.Task);
        Task start = flow.StartAsync();
        minute.SetResult();
        Assert.True(SpinWait.SpinUntil(() => _notices.Count > 0, TimeSpan.FromSeconds(10)));
        gate.Set();
        await start;
        Assert.Equal((before + 1, ChargeActionStatus.ReadBackMismatch), (Writes, _reports.Single().Status));
        Assert.Equal([ReapplyNotice.NotAnswered], _notices);
        // Every wake finds the same failed re-apply.
        Assert.Equal(ReapplyNotice.None, _reporter.Reapplied(await NewController().ReapplyAsync(ReapplyReason.Resume)).Notice);
    }

    /// <summary>A driver to install does not hide that a limit is still waiting.</summary>
    [Fact]
    public void A_missing_driver_and_a_waiting_limit_are_both_said()
    {
        string text = Resw(Page(DeviceSupportState.OneStepMissing).StatusKey);
        Assert.Contains("not installed", text, StringComparison.Ordinal);
        Assert.Contains("still has to be put back", text, StringComparison.Ordinal);
        // In use: what the file says is not known, so nothing is claimed about a limit.
        Assert.DoesNotContain("put back", Resw(Page(DeviceSupportState.OneStepMissing, locked: true).StatusKey), StringComparison.Ordinal);
    }

    /// <summary>The driver is there and did not answer: nobody is asked to install it, and the waiting limit is named.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_driver_that_does_not_answer_is_the_cause_the_page_names(bool waiting)
    {
        ChargingPageStateView page = waiting ? Page(DeviceSupportState.OneStepMissing, silent: true)
            : ChargingPageStateModel.Resolve(new ChargingPageStateInput { Support = DeviceSupportState.OneStepMissing, DriverCause = OneStepCause.DriverNotAnswering });
        string text = Resw(page.StatusKey);
        Assert.Contains("did not answer", text, StringComparison.Ordinal);
        Assert.DoesNotContain("nstall", text, StringComparison.Ordinal);
        Assert.Equal(waiting, text.Contains("still has to be put back", StringComparison.Ordinal));
        Assert.Equal((ChargingPrimaryAction.CheckAgain, true), (page.PrimaryAction, page.CanPrimaryAction));
        Assert.Equal(page.StatusKey, ChargeStatusViewStateModel.Evaluate(new ChargeStatusViewInput
        {
            SupportState = DeviceSupportState.OneStepMissing, DriverCause = OneStepCause.DriverNotAnswering, LimitNotBack = waiting,
        }).ResourceKey);
    }

    /// <summary>No controller and a saved file that cannot be used: the page names that too, with an action that needs no controller.</summary>
    [Theory]
    [InlineData("{ broken", "ChargeStatusSavedChoiceUnusable", ChargingPrimaryAction.CheckAgain)]
    [InlineData("{ \"Version\": 2 }", "ChargeStatusStateFileNewer", ChargingPrimaryAction.UpdateApp)]
    public void A_saved_choice_that_cannot_be_used_is_on_the_page_without_a_controller(string content, string key, ChargingPrimaryAction action)
    {
        File.WriteAllText(IntentPath, content);
        PendingStart pending = StartupRecovery.PendingOf(Saved);
        Assert.Equal((false, true), (pending.Any, pending.NeedsTelling));
        ChargingPageStateView page = ChargingPageStateModel.Resolve(new ChargingPageStateInput
        {
            Support = DeviceSupportState.MonitorMode, LimitNotBack = pending.Any, IntentState = pending.Saved,
        });
        Assert.Equal((key, action, true), (page.StatusKey, page.PrimaryAction, page.CanPrimaryAction));
        Assert.Equal(key, ChargeStatusViewStateModel.Evaluate(new ChargeStatusViewInput
        {
            SupportState = DeviceSupportState.MonitorMode, LimitNotBack = pending.Any, IntentState = pending.Saved,
        }).ResourceKey);
    }

    /// <summary>Also a check the user asked for after the start was done: the page has to know that it hangs, and when it ends.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_check_that_hangs_is_known_until_it_ends(bool atStart)
    {
        var answer = new TaskCompletionSource<ChargeLimitController?>();
        DeviceCheckFlow flow = Flow(n => n == 1 && !atStart ? Task.FromResult<ChargeLimitController?>(NewController()) : answer.Task,
            unanswered: () => atStart || _checks > 1 ? Task.CompletedTask : new TaskCompletionSource().Task);
        var seen = new List<bool>();
        flow.AnswerChanged += () => seen.Add(flow.NotAnswered);
        if (!atStart) await flow.StartAsync();
        Assert.False(flow.NotAnswered);
        Task running = atStart ? flow.StartAsync() : Press(flow);
        Assert.True(flow.NotAnswered);
        answer.SetResult(null);
        await running;
        Assert.False(flow.NotAnswered);
        Assert.Equal([true, false], seen);
        // Nothing was waiting for the start.
        Assert.Empty(_notices);
    }

    // ---- the user's own top-up is no limit that is not back ------------------------------------------------------------

    private async Task OwnTopUp()
    {
        ChargeLimitController c = NewController();
        Assert.True((await c.SetLimitAsync(true)).Succeeded);
        Assert.True((await c.StartTopUpAsync(TimeSpan.FromHours(1))).Succeeded);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_top_up_the_user_started_in_this_run_is_not_told_as_a_limit_that_is_not_back(bool hangs)
    {
        await OwnTopUp();
        var answer = new TaskCompletionSource<ChargeLimitController?>();
        DeviceCheckFlow flow = Flow(_ => hangs ? answer.Task : None, unanswered: hangs ? () => Task.CompletedTask : null,
            ownTopUp: () => _lock.TopUpStarted);
        int before = Writes;
        Task start = flow.StartAsync();
        answer.SetResult(null);
        await start;
        Assert.Equal((0, before), (_tells, Writes));
    }

    /// <summary>The same lock has seen a top-up, but the limit still waits to be put back: that is told.</summary>
    [Fact]
    public async Task A_limit_that_waits_to_be_put_back_is_told_also_after_a_top_up_of_this_run()
    {
        await PendingTopUp();
        Assert.True(_lock.TopUpStarted);
        DeviceCheckFlow flow = Flow(_ => None, ownTopUp: () => _lock.TopUpStarted);
        await flow.StartAsync();
        Assert.Equal([ReapplyNotice.CannotChange], _notices);
    }

    [Fact]
    public async Task The_users_own_running_top_up_is_no_limit_that_is_not_back_on_any_page()
    {
        await OwnTopUp();
        PendingStart pending = StartupRecovery.PendingOf(Saved, _time);
        Assert.False(pending.LimitNotBack(topUpStartedThisRun: true));
        // Left by an earlier run, it still has to be put back.
        Assert.True(pending.LimitNotBack(topUpStartedThisRun: false));
        const string rule = "LimitNotBack = pending.LimitNotBack(ChargeWriteLock.Process.TopUpStarted)";
        Assert.Contains(rule, App("ChargeStatusView.cs"), StringComparison.Ordinal);
        Assert.Contains(rule, App("Pages", "ChargingPage.xaml.cs"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_limit_that_waits_to_be_put_back_is_not_back_also_after_a_top_up_of_this_run()
    {
        await PendingTopUp();
        Assert.True(StartupRecovery.PendingOf(Saved, _time).LimitNotBack(topUpStartedThisRun: true));
    }

    [Fact]
    public async Task A_top_up_past_its_end_is_not_running_and_is_told_at_the_next_check()
    {
        await OwnTopUp();
        PendingStart running = StartupRecovery.PendingOf(Saved, _time);
        Assert.True(running.TopUpRunning);
        _time.Advance(TimeSpan.FromHours(1));
        PendingStart expired = StartupRecovery.PendingOf(Saved, _time);
        Assert.False(expired.TopUpRunning);
        // What the retries go by is unchanged.
        Assert.Equal((running.Any, running.TopUp), (expired.Any, expired.TopUp));

        DeviceCheckFlow flow = Flow(_ => None, ownTopUp: () => _lock.TopUpStarted);
        await flow.StartAsync();
        Assert.Equal(1, _tells);
    }

    // ---- refused reads ------------------------------------------------------------------------------------------------

    private void RefuseReads(ChargeLimitController c)
    {
        _driver.FailAllWith = DeviceIoResult.ErrorAccessDenied;
        for (int i = 0; i < LenovoConservationBackend.RefusedReadsToGiveUp; i++) { c.ReadState(); _time.Advance(LenovoConservationBackend.RefusedReadSpacing); }
        Assert.Equal(WriteRefusal.ReadRefused, c.EvaluateGate().Refusal);
    }

    [Fact]
    public async Task A_pending_top_up_on_a_laptop_that_refuses_reads_says_that_the_limit_is_not_known()
    {
        await PendingTopUp();
        ChargeLimitController c = NewController();
        RefuseReads(c);
        var reporter = new ReapplyReporter();
        ReapplyNotice notice = reporter.Reapplied(await c.ReapplyAsync(ReapplyReason.Resume)).Notice;
        Assert.Equal(ReapplyNotice.ReadRefused, notice);
        Assert.Equal(ReapplyNotice.None, reporter.Reapplied(await c.ReapplyAsync(ReapplyReason.Resume)).Notice);

        string title = Resw(LimitOffNoticeText.TitleKey(notice)!), text = Resw(LimitOffNoticeText.TextKey(notice)!);
        Assert.Contains("can't read", title + text, StringComparison.Ordinal);
        Assert.Contains("not known", text, StringComparison.Ordinal);
        Assert.DoesNotMatch("(?i)limit is (still )?off|put it back|put back", title + " " + text);
        // Exactly the two buttons the page has in this state.
        Assert.Contains(Resw(LimitChangeBlocks.ActionLabelKey), text, StringComparison.Ordinal);
        Assert.Contains(Resw("ChargeActionCheckAgain"), text, StringComparison.Ordinal);
    }

    [Fact]
    public void Check_again_keeps_the_steps_until_a_read_works()
    {
        ChargeLimitController old = NewController();
        RefuseReads(old);
        LenovoConservationBackend again = NewBackend();
        again.CarryOver(old.Backend);
        Assert.Equal(WriteRefusal.ReadRefused, NewController(again).EvaluateGate().Refusal);

        // The new check could read, or the old one had not given up: nothing is carried over.
        _driver.FailAllWith = null;
        LenovoConservationBackend readable = NewBackend();
        readable.CarryOver(old.Backend);
        Assert.False(readable.ReadRefused);
        _driver.FailAllWith = DeviceIoResult.ErrorAccessDenied;
        LenovoConservationBackend fresh = NewBackend();
        fresh.CarryOver(NewBackend());
        fresh.CarryOver(null);
        Assert.False(fresh.ReadRefused);

        _driver.FailAllWith = null;
        again.GetState();
        Assert.False(again.ReadRefused);
    }

    // ---- told once ----------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_run_that_cannot_save_told_still_tells_each_top_up_only_once()
    {
        var reporter = new ReapplyReporter();
        for (int topUp = 0; topUp < 2; topUp++)
        {
            _driver.FailWritesWith = null;
            ChargeLimitController c = NewController();
            Assert.True((await c.SetLimitAsync(true)).Succeeded);
            Assert.True((await c.StartTopUpAsync(TimeSpan.FromMinutes(1))).Succeeded);
            _driver.FailWritesWith = DeviceIoResult.ErrorAccessDenied;
            _time.Advance(TimeSpan.FromMinutes(2));
            // Never saved as told: every wake finds the same record.
            Assert.Equal(ReapplyNotice.TopUpUnfinished, reporter.Reapplied(await c.ReapplyAsync(ReapplyReason.Resume)).Notice);
            for (int wake = 0; wake < 3; wake++)
                Assert.Equal(ReapplyNotice.None, reporter.Reapplied(await c.ReapplyAsync(ReapplyReason.Resume)).Notice);
            Assert.False(c.LoadIntent()!.TopUpNoticeShown);
        }
    }

    [Fact]
    public async Task The_end_of_a_top_up_and_a_later_wake_tell_it_once_together()
    {
        ChargeLimitController c = NewController();
        Assert.True((await c.SetLimitAsync(true)).Succeeded);
        Assert.True((await c.StartTopUpAsync(TimeSpan.FromMinutes(1))).Succeeded);
        _driver.FailWritesWith = DeviceIoResult.ErrorAccessDenied;
        _time.Advance(TimeSpan.FromMinutes(2));
        TopUpCheckResult ended = (await new TopUpMonitor(c, _time).CheckAsync(60))!;
        var reporter = new ReapplyReporter();
        Assert.Equal(ReapplyNotice.TopUpUnfinished, reporter.TopUpEnded(ended).Notice);
        Assert.Equal(ReapplyNotice.None, reporter.TopUpEnded(ended).Notice);
        Assert.Equal(ReapplyNotice.None, reporter.Reapplied(await c.ReapplyAsync(ReapplyReason.Resume)).Notice);
    }

    /// <summary>An older version keeps fields it does not know when it saves its own top-up; that one was never told.</summary>
    [Fact]
    public void Told_counts_only_for_the_save_it_was_made_with()
    {
        DateTimeOffset at = _time.GetUtcNow();
        var told = new ChargeIntent { Managed = true, LimitOn = true, Limit = 60, TopUpActive = true, TopUpNoticeShown = true, UpdatedUtc = at, MarkedUtc = at };
        Assert.True(told.WithoutStaleMarks().TopUpNoticeShown);
        Assert.False((told with { UpdatedUtc = at.AddHours(1) }).WithoutStaleMarks().TopUpNoticeShown);
    }

    [Fact]
    public void The_app_saves_told_right_after_the_notification_was_shown()
    {
        string show = AccentThemeResourcesTests.Method(App("App.xaml.cs"), "private void ShowLimitOffNotification(");
        int shown = show.IndexOf("_trayIcon.ShowNotification(", StringComparison.Ordinal);
        int saved = show.IndexOf("if (notice == ReapplyNotice.TopUpUnfinished) AppServices.TopUpNoticeWasShown();", StringComparison.Ordinal);
        Assert.True(shown >= 0 && saved > shown);
        Assert.Contains("controller.MarkTopUpNoticeShown();", AccentThemeResourcesTests.Method(App("AppServices.cs"), "public static void TopUpNoticeWasShown("), StringComparison.Ordinal);
    }

    private static string Root => ChargingPageRecoveryActionsTests.RepoRoot();

    private static string App(params string[] p) => File.ReadAllText(Path.Combine([Root, "src", "BatteryCarePortal.App", .. p]));

    private static string Resw(string key)
    {
        Match m = Regex.Match(App("Strings", "en-US", "Resources.resw"), "<data name=\"" + Regex.Escape(key) + "\"[^>]*><value>(.*?)</value>", RegexOptions.Singleline);
        Assert.True(m.Success, key);
        return System.Net.WebUtility.HtmlDecode(m.Groups[1].Value);
    }
}
