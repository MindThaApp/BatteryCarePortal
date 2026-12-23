using System.Text.Json.Nodes;
using Portal.Core.Battery;
using Portal.Core.Battery.Backends;
using Xunit;

namespace Portal.Core.Tests;

/// <summary>
/// A limit that was asked for but never confirmed on the laptop is never written later by itself (not at the next start,
/// after wake or at exit); a limit that was written keeps being put back as before. The written mark is saved only after
/// the laptop reported the value. Every test counts the writes the simulated laptop got.
/// </summary>
public sealed class ChargeAskedNotWrittenTests : IDisposable
{
    private sealed class ManualTime : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 23, 9, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
        public override long GetTimestamp() => Now.UtcTicks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    }

    private const string NotKnown = "WrittenNotKnown";
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan ShortBudget = TimeSpan.FromMilliseconds(250);

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "bcp-asked-test-" + Guid.NewGuid().ToString("N"));
    private readonly ManualTime _time = new();
    private readonly FakeBattery _battery;
    private readonly ManualResetEventSlim _hangEnds = new(false);
    private int _writes;
    private int _reads;
    private int _hangAtRead = -1;

    public ChargeAskedNotWrittenTests()
    {
        _battery = new FakeBattery(_time);
        _battery.Backend.LimitWriteStarted += _ => Interlocked.Increment(ref _writes);
        _battery.Backend.StateReadStarted += () =>
        {
            if (Interlocked.Increment(ref _reads) == Volatile.Read(ref _hangAtRead)) _hangEnds.Wait(Wait);
        };
    }

    public void Dispose()
    {
        _hangEnds.Set();
        try { Directory.Delete(_folder, recursive: true); } catch { }
    }

    private string IntentPath => Path.Combine(_folder, ChargeIntentStore.FileName);

    /// <summary>A new process: its own write lock, nothing kept but the files and the laptop.</summary>
    private ChargeLimitController NewProcess() => new(_battery.Backend, new OriginalStateStore(_folder), new ChargeIntentStore(_folder), _time, new ChargeWriteLock(_time));

    private JsonObject Saved() => JsonNode.Parse(File.ReadAllText(IntentPath))!.AsObject();

    private bool SavedFlag(string name) => Saved()[name]?.GetValue<bool>() == true;

    private int SavedLimit => Saved()["Limit"]!.GetValue<int>();

    /// <summary>What the file says about the write: the value and the save it belongs to.</summary>
    private int? SavedWrittenLimit => Saved()["WrittenLimit"]?.GetValue<int>();

    /// <summary>What the simulated laptop reports from now on, without a write (null: it cannot be read).</summary>
    private void Laptop(int? limit)
    {
        Set(nameof(FakeBattery.LimitReadable), limit is not null);
        if (limit is int l) Set(nameof(FakeBattery.Limit), l);

        void Set(string name, object value) => typeof(FakeBattery).GetProperty(name)!.SetValue(_battery, value);
    }

    private void SaveOriginals() =>
        Assert.Equal(OriginalCaptureResult.Saved, new OriginalStateStore(_folder).SaveIfAbsent(
            new BackendOriginalState { BackendId = "fake", Values = new() { ["Limit"] = "100", ["Start"] = "" } }, _ => true));

    /// <summary>The intent file exactly as the versions before the written mark saved it.</summary>
    private void SaveOldFile(int limit, bool needsReapply = false, bool topUp = false, bool reapplyFailed = false)
    {
        Directory.CreateDirectory(_folder);
        if (!File.Exists(Path.Combine(_folder, OriginalStateStore.FileName))) SaveOriginals();
        File.WriteAllText(IntentPath, $$"""
            { "Version": 1, "BackendId": "fake", "Managed": true, "LimitOn": true, "Limit": {{limit}}, "TopUpActive": {{(topUp ? "true" : "false")}},
              "TopUpUntil": {{(topUp ? "\"2026-12-23T08:00:00+00:00\"" : "null")}}, "NeedsReapply": {{(needsReapply ? "true" : "false")}},
              "ReapplyFailed": {{(reapplyFailed ? "true" : "false")}}, "UpdatedUtc": "2026-12-22T20:00:00+00:00" }
            """);
    }

    private void ForgetCounts()
    {
        Interlocked.Exchange(ref _writes, 0);
        Interlocked.Exchange(ref _reads, 0);
        Volatile.Write(ref _hangAtRead, -1);
    }

    private static async Task WaitFor(Func<bool> condition)
    {
        DateTime end = DateTime.UtcNow + Wait;
        while (!condition() && DateTime.UtcNow < end) await Task.Delay(10);
        Assert.True(condition());
    }

    // ---- quit during a hung click or read ----

    /// <summary>
    /// Red before the fix: the click's limit was saved before the backend's own read; that read hung, the user quit (Busy +
    /// Exit marked "needs re-apply"), and the next start wrote the limit nobody had ever written, without a click.
    /// </summary>
    [Fact]
    public async Task Quit_during_a_hung_click_never_writes_that_click_at_the_next_start()
    {
        // The reads of one prompt click tell which one is the backend's own (the last before the write).
        ChargeLimitController app = NewProcess();
        int readsBeforeWrite = 0;
        _battery.Backend.LimitWriteStarted += _ => { if (readsBeforeWrite == 0) readsBeforeWrite = Volatile.Read(ref _reads); };
        Assert.True((await app.SetLimitAsync(true, 75)).Succeeded);
        Assert.True((await app.SetLimitAsync(false)).Succeeded);
        ForgetCounts();
        readsBeforeWrite = 0;
        Assert.True((await app.SetLimitAsync(true, 75)).Succeeded);
        Assert.True((await app.SetLimitAsync(false)).Succeeded);
        int last = readsBeforeWrite;
        ForgetCounts();
        Volatile.Write(ref _hangAtRead, last);

        long number = app.IssueChange();
        Task<ChargeActionResult> click = Task.Run(() => app.SetLimitAsync(true, 70, change: number));
        await WaitFor(() => Volatile.Read(ref _reads) == last);
        ChargeActionResult quit = app.ReapplyOnExit(ShortBudget);

        Assert.Equal(ChargeActionStatus.Busy, quit.Status);
        Assert.Equal(0, Volatile.Read(ref _writes));
        Assert.Equal(70, SavedLimit);
        Assert.False(SavedFlag("NeedsReapply"));
        Assert.Null(SavedWrittenLimit);
        string left = File.ReadAllText(IntentPath);

        // The old process is gone: its hung read ends without a write (the click is too old by then).
        _time.Now += TimeSpan.FromMinutes(1);
        _hangEnds.Set();
        await click.WaitAsync(Wait);
        File.WriteAllText(IntentPath, left);

        foreach (ReapplyReason reason in Enum.GetValues<ReapplyReason>())
        {
            ChargeActionResult start = await NewProcess().ReapplyAsync(reason);
            Assert.Equal(NotKnown, start.Status.ToString());
            Assert.True(start.NotAttempted);
        }
        Assert.Equal(0, Volatile.Read(ref _writes));
        Assert.Equal(100, _battery.Limit);

        // Only a new click writes it.
        ChargeLimitController next = NewProcess();
        Assert.True((await next.SetLimitAsync(true, 70, change: next.IssueChange())).Succeeded);
        Assert.Equal(1, Volatile.Read(ref _writes));
        Assert.Equal(70, _battery.Limit);
    }

    /// <summary>
    /// Red before the fix: a quit whose own read hung marked the written limit "needs re-apply", although no change of the
    /// app was pending. Whoever turned the limit off meanwhile (another tool, the BIOS, before or after the quit) had it
    /// turned on again at the next start, without a click. Now it is shown, and the user decides.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Quit_during_a_hung_read_never_turns_a_written_limit_on_again_at_the_next_start(bool offBeforeTheQuit)
    {
        Assert.True((await NewProcess().SetLimitAsync(true, 75)).Succeeded);
        if (offBeforeTheQuit) Laptop(100);
        ForgetCounts();
        Volatile.Write(ref _hangAtRead, 1);

        ChargeActionResult quit = NewProcess().ReapplyOnExit(ShortBudget);

        Assert.Equal(ChargeActionStatus.Failed, quit.Status);
        Assert.Equal(0, Volatile.Read(ref _writes));
        Assert.Equal(75, SavedLimit);
        Assert.False(SavedFlag("NeedsReapply"));

        string left = File.ReadAllText(IntentPath);
        _hangEnds.Set();
        await Task.Delay(100);
        File.WriteAllText(IntentPath, left);
        Laptop(100);
        foreach (ReapplyReason reason in Enum.GetValues<ReapplyReason>())
        {
            ChargeActionResult start = await NewProcess().ReapplyAsync(reason);
            // Shown on the Charging page with "use the app's setting" and "keep the laptop's setting".
            Assert.Equal(ChargeActionStatus.ChangedElsewhere, start.Status);
            Assert.Equal(ChargingNoticeKind.ChangedElsewhere, ChargingNoticeModel.KindOf(NewProcess().LoadIntent(), 100, start.Status));
        }
        Assert.Equal(0, Volatile.Read(ref _writes));
        Assert.Equal(100, _battery.Limit);
    }

    /// <summary>A top-up is the app's own unfinished change: a quit whose read hangs leaves it for the next start, which ends it once.</summary>
    [Fact]
    public async Task Quit_during_a_hung_read_with_a_top_up_running_is_finished_at_the_next_start()
    {
        Assert.True((await NewProcess().SetLimitAsync(true, 75)).Succeeded);
        Assert.True((await NewProcess().StartTopUpAsync(TimeSpan.FromHours(1))).Succeeded);
        ForgetCounts();
        Volatile.Write(ref _hangAtRead, 1);
        NewProcess().ReapplyOnExit(ShortBudget);
        Assert.True(SavedFlag("NeedsReapply"));
        string left = File.ReadAllText(IntentPath);
        _hangEnds.Set();
        // The old process finishes its own try, its last save included.
        await WaitFor(() => _battery.Limit == 75 && !SavedFlag("TopUpActive") && !SavedFlag("NeedsReapply"));
        File.WriteAllText(IntentPath, left);
        Laptop(100);
        ForgetCounts();
        Assert.Equal(ChargeActionStatus.Applied, (await NewProcess().ReapplyAsync(ReapplyReason.Startup)).Status);
        Assert.Equal(1, Volatile.Read(ref _writes));
    }

    /// <summary>Runs one action at the first clock read of the thread that marks the record: between its load and its save, if those were two steps.</summary>
    private sealed class HookedTime : TimeProvider
    {
        public Func<bool> Applies { get; set; } = () => false;
        public Action Hook { get; set; } = () => { };
        private int _done;
        public override DateTimeOffset GetUtcNow()
        {
            if (Applies() && Interlocked.Exchange(ref _done, 1) == 0) Hook();
            return new(2026, 12, 23, 9, 0, 0, TimeSpan.Zero);
        }
    }

    /// <summary>
    /// Red before the fix: the quit loaded the record (a top-up runs), the user's Off click saved "off", and the quit then
    /// saved its older copy over it ("on, needs re-apply"): the next start turned the limit on again against the click.
    /// </summary>
    [Fact]
    public async Task An_off_click_that_races_the_quit_keeps_its_off()
    {
        var time = new HookedTime();
        ChargeLimitController app = new(_battery.Backend, new OriginalStateStore(_folder), new ChargeIntentStore(_folder), time, new ChargeWriteLock(time));
        Assert.True((await app.SetLimitAsync(true, 75)).Succeeded);
        Assert.True((await app.StartTopUpAsync(TimeSpan.FromHours(1))).Succeeded);
        // The click holds the write lock and waits right before it saves.
        using var save = new ManualResetEventSlim(false);
        using var holds = new ManualResetEventSlim(false);
        var clickThread = 0;
        time.Applies = () => Environment.CurrentManagedThreadId == Volatile.Read(ref clickThread);
        time.Hook = () => { holds.Set(); save.Wait(Wait); };
        Task<ChargeActionResult> off = Task.Factory.StartNew(() =>
        {
            Volatile.Write(ref clickThread, Environment.CurrentManagedThreadId);
            return app.SetLimitAsync(false, change: null).GetAwaiter().GetResult();
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        Assert.True(holds.Wait(Wait));
        var quitTime = new HookedTime
        {
            Applies = () => true,
            Hook = () =>
            {
                // Between the quit's load and save: the click saves now, if it can.
                save.Set();
                DateTime end = DateTime.UtcNow + TimeSpan.FromSeconds(1);
                while (DateTime.UtcNow < end && !IsOff()) Thread.Sleep(10);
            },
        };
        ChargeLimitController quitting = new(_battery.Backend, new OriginalStateStore(_folder), new ChargeIntentStore(_folder), quitTime, WriteLockOf(app));
        Assert.Equal(ChargeActionStatus.Busy, quitting.ReapplyOnExit(TimeSpan.FromSeconds(5)).Status);
        save.Set();
        Assert.True((await off.WaitAsync(Wait)).Succeeded);

        Assert.True(IsOff(), "the user's off must survive the quit");
        Assert.False(SavedFlag("NeedsReapply"));
        ForgetCounts();
        await NewProcess().ReapplyAsync(ReapplyReason.Startup);
        Assert.Equal(0, Volatile.Read(ref _writes));
        Assert.Equal(100, _battery.Limit);

        bool IsOff()
        {
            try { return !SavedFlag("LimitOn"); }
            catch (Exception) { return false; }
        }
        static ChargeWriteLock WriteLockOf(ChargeLimitController c) =>
            (ChargeWriteLock)typeof(ChargeLimitController).GetField("_writeLock", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(c)!;
    }

    /// <summary>
    /// A write the helper made and read back itself, while the app cannot read the laptop (<see cref="ChargeActionStatus.AppliedNotConfirmed"/>),
    /// is marked written: the helper's read-back is the laptop's own confirmation.
    /// </summary>
    [Fact]
    public async Task A_change_only_the_helper_could_read_back_is_marked_written()
    {
        var backend = new TestBackend(new ChargeLimitCapabilities { Kind = ChargeLimitKind.ContinuousRange, MinLimit = 50, MaxLimit = 100 });
        ChargeLimitController app = new(backend, new OriginalStateStore(_folder), new ChargeIntentStore(_folder), _time, new ChargeWriteLock(_time));
        backend.AfterApply = () => backend.Limit = null;
        ChargeActionResult result = await app.SetLimitAsync(true, 75);
        Assert.Equal(ChargeActionStatus.AppliedNotConfirmed, result.Status);
        Assert.True(app.LoadIntent()!.IsWritten);
        Assert.Equal(75, SavedWrittenLimit);
    }

    /// <summary>Red before the fix: the hung read of the quit marked a limit nobody had confirmed as "needs re-apply".</summary>
    [Fact]
    public async Task Quit_during_a_hung_read_never_marks_a_limit_that_was_not_confirmed()
    {
        SaveOldFile(75);
        Volatile.Write(ref _hangAtRead, 1);

        NewProcess().ReapplyOnExit(ShortBudget);

        Assert.Equal(0, Volatile.Read(ref _writes));
        Assert.False(SavedFlag("NeedsReapply"));
        _hangEnds.Set();
        await Task.Delay(100);
        ChargeActionResult start = await NewProcess().ReapplyAsync(ReapplyReason.Startup);
        Assert.Equal(NotKnown, start.Status.ToString());
        Assert.Equal(0, Volatile.Read(ref _writes));
    }

    /// <summary>
    /// The Busy + Exit branch for a written limit: a top-up is being ended when the user quits and that write's read hangs.
    /// The limit was written before, so the next start puts it back, once. Mutation red: never mark on Busy + Exit.
    /// </summary>
    [Fact]
    public async Task Quit_while_a_top_up_is_being_ended_leaves_it_for_the_next_start()
    {
        ChargeLimitController app = NewProcess();
        Assert.True((await app.SetLimitAsync(true, 75)).Succeeded);
        Assert.True((await app.StartTopUpAsync(TimeSpan.FromHours(1))).Succeeded);
        ForgetCounts();
        Volatile.Write(ref _hangAtRead, 1);
        Task<ChargeActionResult> ending = Task.Run(() => app.EndTopUpAsync(change: app.IssueChange()));
        await WaitFor(() => Volatile.Read(ref _reads) >= 1);

        ChargeActionResult quit = app.ReapplyOnExit(ShortBudget);

        Assert.Equal(ChargeActionStatus.Busy, quit.Status);
        Assert.Equal(0, Volatile.Read(ref _writes));
        Assert.Equal(75, SavedLimit);
        Assert.True(SavedFlag("NeedsReapply"));
        string left = File.ReadAllText(IntentPath);

        _time.Now += TimeSpan.FromMinutes(1);
        _hangEnds.Set();
        await ending.WaitAsync(Wait);
        Assert.Equal(0, Volatile.Read(ref _writes));
        File.WriteAllText(IntentPath, left);

        Assert.Equal(ChargeActionStatus.Applied, (await NewProcess().ReapplyAsync(ReapplyReason.Startup)).Status);
        Assert.Equal(1, Volatile.Read(ref _writes));
        Assert.Equal(75, _battery.Limit);
    }

    // ---- files from older versions ----

    /// <summary>
    /// Red before the fix (NeedsReapply rows): the start wrote a limit the file cannot prove was ever written. Read first,
    /// never write; only the laptop's own report of the saved limit marks it written.
    /// </summary>
    [Theory]
    [InlineData(true, 100)]
    [InlineData(true, 60)]
    [InlineData(true, null)]
    [InlineData(false, 100)]
    [InlineData(false, 60)]
    [InlineData(false, null)]
    public async Task An_older_file_without_proof_writes_nothing_and_says_it_is_not_known(bool needsReapply, int? reports)
    {
        foreach (ReapplyReason reason in Enum.GetValues<ReapplyReason>())
        {
            SaveOldFile(80, needsReapply);
            Laptop(reports);

            ChargeActionResult result = await NewProcess().ReapplyAsync(reason);

            Assert.Equal(NotKnown, result.Status.ToString());
            Assert.True(result.NotAttempted);
            Assert.Equal(0, Volatile.Read(ref _writes));
            Assert.Equal(80, SavedLimit);
            Assert.Null(SavedWrittenLimit);
        }
    }

    /// <summary>People who update with a working limit: the first start reads it, marks it written, and everything goes on as before.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_older_file_whose_limit_the_laptop_reports_is_marked_written_and_put_back_as_before(bool needsReapply)
    {
        SaveOldFile(80, needsReapply);
        Laptop(80);

        Assert.Equal(ChargeActionStatus.AlreadySet, (await NewProcess().ReapplyAsync(ReapplyReason.Startup)).Status);
        Assert.Equal(0, Volatile.Read(ref _writes));
        Assert.False(SavedFlag("NeedsReapply"));
        Assert.Equal(80, SavedWrittenLimit);

        // From here on as today: a top-up that a crash cut off is ended by the next start.
        Assert.True((await NewProcess().StartTopUpAsync(TimeSpan.FromHours(1))).Succeeded);
        ForgetCounts();
        Assert.Equal(ChargeActionStatus.Applied, (await NewProcess().ReapplyAsync(ReapplyReason.Startup)).Status);
        Assert.Equal(1, Volatile.Read(ref _writes));
        Assert.Equal(80, _battery.Limit);
    }

    /// <summary>During a top-up the limit is off because of the app itself, so putting it back is the app's own unfinished change.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_older_file_with_a_top_up_is_still_put_back(bool needsReapply)
    {
        SaveOldFile(80, needsReapply, topUp: true);
        Laptop(100);

        Assert.Equal(ChargeActionStatus.Applied, (await NewProcess().ReapplyAsync(ReapplyReason.Startup)).Status);
        Assert.Equal(1, Volatile.Read(ref _writes));
        Assert.Equal(80, _battery.Limit);
        Assert.Equal(80, SavedWrittenLimit);
    }

    /// <summary>A click with another limit during a top-up is its own request: the top-up proves the old limit, not this one.</summary>
    [Fact]
    public async Task A_new_click_with_another_limit_during_a_top_up_is_not_proven_by_the_top_up()
    {
        ChargeLimitController app = NewProcess();
        Assert.True((await app.SetLimitAsync(true, 80)).Succeeded);
        Assert.True((await app.StartTopUpAsync(TimeSpan.FromHours(1))).Succeeded);
        ForgetCounts();
        string? atWrite = null;
        _battery.Backend.LimitWriteStarted += _ => atWrite = File.ReadAllText(IntentPath);

        Assert.True((await app.SetLimitAsync(true, 60, change: app.IssueChange())).Succeeded);

        // The file as it was right before the write is what a crash or a hang there would leave.
        File.WriteAllText(IntentPath, atWrite!);
        Laptop(100);
        ForgetCounts();
        Assert.Equal(60, SavedLimit);
        Assert.False(SavedFlag("TopUpActive"));
        Assert.Null(SavedWrittenLimit);
        foreach (ReapplyReason reason in Enum.GetValues<ReapplyReason>())
            Assert.Equal(NotKnown, (await NewProcess().ReapplyAsync(reason)).Status.ToString());
        Assert.Equal(0, Volatile.Read(ref _writes));
    }

    // ---- when the mark is saved ----

    /// <summary>Asked for before the write, written only after the laptop reported exactly that value.</summary>
    [Fact]
    public async Task The_mark_is_saved_after_the_write_with_the_exact_value()
    {
        var atWrite = new List<int?>();
        _battery.Backend.LimitWriteStarted += _ => atWrite.Add(SavedWrittenLimit);
        ChargeLimitController app = NewProcess();

        Assert.True((await app.SetLimitAsync(true, 75)).Succeeded);
        Assert.Equal(75, SavedWrittenLimit);
        Assert.True((await app.SetLimitAsync(true, 60)).Succeeded);
        Assert.Equal(60, SavedWrittenLimit);

        Assert.Equal(new int?[] { null, null }, atWrite);
        // The same value again (nothing to write) is confirmed by the read.
        Assert.Equal(ChargeActionStatus.AlreadySet, (await NewProcess().ReapplyAsync(ReapplyReason.Startup)).Status);
        Assert.Equal(60, SavedWrittenLimit);
    }

    /// <summary>The app dies between the write and the mark (or the mark cannot be saved): the click still counts as done, and the next start reads first.</summary>
    [Fact]
    public async Task When_the_mark_cannot_be_saved_the_click_is_done_and_the_next_start_reads_first()
    {
        ChargeLimitController app = NewProcess();
        FileStream? held = null;
        _battery.Backend.LimitWriteStarted += _ => held = new FileStream(IntentPath, FileMode.Open, FileAccess.Read, FileShare.Read);

        ChargeActionResult click = await app.SetLimitAsync(true, 75);

        held!.Dispose();
        Assert.True(click.Succeeded);
        Assert.Equal(75, _battery.Limit);
        Assert.Equal(75, SavedLimit);
        Assert.Null(SavedWrittenLimit);

        int writes = Volatile.Read(ref _writes);
        string unmarked = File.ReadAllText(IntentPath);
        Assert.Equal(ChargeActionStatus.AlreadySet, (await NewProcess().ReapplyAsync(ReapplyReason.Startup)).Status);
        Assert.Equal(75, SavedWrittenLimit);

        File.WriteAllText(IntentPath, unmarked);
        Laptop(100);
        Assert.Equal(NotKnown, (await NewProcess().ReapplyAsync(ReapplyReason.Startup)).Status.ToString());
        Assert.Equal(writes, Volatile.Read(ref _writes));
    }

    /// <summary>A limit written before and pending again (a refused re-apply) keeps its mark through every save of the flags.</summary>
    [Fact]
    public async Task A_written_limit_keeps_its_mark_when_the_flags_are_saved()
    {
        ChargeLimitController app = NewProcess();
        Assert.True((await app.SetLimitAsync(true, 75)).Succeeded);
        Assert.True((await app.StartTopUpAsync(TimeSpan.FromHours(1))).Succeeded);
        Assert.Equal(75, SavedWrittenLimit);
        _battery.Backend.SimulatedOtherOwner = new OtherOwnerClaim("Power Plan Manager");
        _time.Now += TimeSpan.FromMinutes(1);
        Assert.Equal(ChargeActionStatus.Refused, (await NewProcess().ReapplyAsync(ReapplyReason.Exit)).Status);
        Assert.True(SavedFlag("NeedsReapply"));
        Assert.Equal(75, SavedWrittenLimit);

        // Also without the top-up in the record.
        JsonObject file = Saved();
        file["TopUpActive"] = false;
        file["TopUpUntil"] = null;
        File.WriteAllText(IntentPath, file.ToJsonString());
        _battery.Backend.SimulatedOtherOwner = null;
        ForgetCounts();
        Assert.Equal(ChargeActionStatus.Applied, (await NewProcess().ReapplyAsync(ReapplyReason.Startup)).Status);
        Assert.Equal(1, Volatile.Read(ref _writes));
        Assert.Equal(75, _battery.Limit);
    }

    // ---- an older app version on the new file ----

    /// <summary>The intent record as every version before the mark knows it.</summary>
    private sealed record OlderIntent
    {
        public int Version { get; init; } = 1;
        public string BackendId { get; init; } = string.Empty;
        public bool Managed { get; init; }
        public bool LimitOn { get; init; }
        public int Limit { get; init; } = 100;
        public bool TopUpActive { get; init; }
        public DateTimeOffset? TopUpUntil { get; init; }
        public bool NeedsReapply { get; init; }
        public bool ReapplyFailed { get; init; }
        public DateTimeOffset UpdatedUtc { get; init; }
    }

    private AtomicJsonFile.ReadStatus ReadAsOlderVersion(out OlderIntent? intent) => AtomicJsonFile.TryRead(IntentPath, out intent);

    /// <summary>An older version reads the new file without an error and sees the same values; nothing in it asks that version for a write.</summary>
    [Fact]
    public async Task An_older_version_reads_the_new_file_and_finds_nothing_to_write()
    {
        Assert.True((await NewProcess().SetLimitAsync(true, 75)).Succeeded);
        Assert.Equal(AtomicJsonFile.ReadStatus.Ok, ReadAsOlderVersion(out OlderIntent? intent));
        Assert.True(intent is { Version: 1, Managed: true, LimitOn: true, Limit: 75, TopUpActive: false, NeedsReapply: false, ReapplyFailed: false });
    }

    /// <summary>
    /// An older version saves again. The latest ones keep the fields they do not know (so the old mark stays in the file next
    /// to a new, unconfirmed limit), earlier ones drop them. Either way the record is not proven: read first, no write.
    /// </summary>
    [Theory]
    [InlineData(true, 75)]
    [InlineData(true, 60)]
    [InlineData(false, 75)]
    [InlineData(false, 60)]
    public async Task After_an_older_version_saved_again_the_mark_no_longer_counts(bool keepsUnknownFields, int olderLimit)
    {
        Assert.True((await NewProcess().SetLimitAsync(true, 75)).Succeeded);
        ReadAsOlderVersion(out OlderIntent? older);
        OlderIntent saved = older! with { Limit = olderLimit, NeedsReapply = true, UpdatedUtc = _time.Now + TimeSpan.FromHours(1) };
        if (keepsUnknownFields)
        {
            AtomicJsonFile.Write(IntentPath, saved);
            Assert.Equal(75, SavedWrittenLimit);
        }
        else
        {
            File.WriteAllText(IntentPath, System.Text.Json.JsonSerializer.Serialize(saved));
        }
        Laptop(100);
        ForgetCounts();

        foreach (ReapplyReason reason in Enum.GetValues<ReapplyReason>())
            Assert.Equal(NotKnown, (await NewProcess().ReapplyAsync(reason)).Status.ToString());
        Assert.Equal(0, Volatile.Read(ref _writes));

        // A matching reading brings it back to normal.
        Laptop(olderLimit);
        Assert.Equal(ChargeActionStatus.AlreadySet, (await NewProcess().ReapplyAsync(ReapplyReason.Startup)).Status);
        Assert.Equal(olderLimit, SavedWrittenLimit);
        Assert.False(SavedFlag("NeedsReapply"));
        Assert.Equal(0, Volatile.Read(ref _writes));
    }
}
