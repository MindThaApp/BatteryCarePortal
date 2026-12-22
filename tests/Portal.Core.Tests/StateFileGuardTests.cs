using System.Text.Json.Nodes;
using Portal.Core.Battery;
using Xunit;

namespace Portal.Core.Tests;

/// <summary>
/// What the app does with a state file that is missing, locked, damaged or saved by a newer version. Simulated
/// backends and temp folders only.
/// </summary>
public sealed class StateFileGuardTests : IDisposable
{
    private static readonly DateTimeOffset Start = new(2026, 12, 22, 9, 0, 0, TimeSpan.Zero);

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "bcp-guard-test-" + Guid.NewGuid().ToString("N"));
    private readonly ManualTimeProvider _time = new(Start);
    private readonly ChargeWriteLock _lock = new();
    private readonly TestBackend _backend = new(new ChargeLimitCapabilities { Kind = ChargeLimitKind.ContinuousRange, MinLimit = 50, MaxLimit = 100 });

    public StateFileGuardTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private string Originals => Path.Combine(_folder, OriginalStateStore.FileName);
    private string Intents => Path.Combine(_folder, ChargeIntentStore.FileName);
    private string Settings => Path.Combine(_folder, BatterySettingsStore.FileName);

    private ChargeLimitController New() => new(_backend, new OriginalStateStore(_folder), new ChargeIntentStore(_folder), _time, _lock);

    private static JsonObject Json(string path) => JsonNode.Parse(File.ReadAllText(path))!.AsObject();

    private static void Edit(string path, Action<JsonObject> change)
    {
        JsonObject root = Json(path);
        change(root);
        File.WriteAllText(path, root.ToJsonString());
    }

    private string[] Backups(string path) => Directory.GetFiles(_folder, Path.GetFileName(path) + ".corrupt-*");

    /// <summary>The limit is on at 80 %, set by the app; the laptop had no limit before.</summary>
    private async Task<ChargeLimitController> LimitOnAsync()
    {
        ChargeLimitController controller = New();
        Assert.True((await controller.SetLimitAsync(true, 80)).Succeeded);
        _backend.Applied.Clear();
        return controller;
    }

    /// <summary>Every way the app could change the firmware, except the explicit turn-off without originals: none may write.</summary>
    private async Task AssertNothingWritesAsync(ChargeLimitController controller)
    {
        int? limit = _backend.Limit;
        Assert.False((await controller.SetLimitAsync(true, 70)).Succeeded);
        Assert.False((await controller.SetLimitAsync(false)).Succeeded);
        Assert.False((await controller.StartTopUpAsync(TimeSpan.FromHours(1))).Succeeded);
        Assert.False((await controller.RestoreDefaultsAsync()).Succeeded);
        Assert.Empty(_backend.Applied);
        Assert.Equal(limit, _backend.Limit);
    }

    public enum TopUpEnd { Monitor, User, Start, Wake, Quit, SignOut }

    [Theory]
    [EveryEnd]
    public async Task Originals_deleted_during_a_top_up_mean_no_write_however_it_ends(TopUpEnd end)
    {
        ChargeLimitController controller = await LimitOnAsync();
        Assert.True((await controller.StartTopUpAsync(TimeSpan.FromHours(1))).Succeeded);
        _backend.Applied.Clear();
        File.Delete(Originals);
        _time.Advance(TimeSpan.FromHours(2));

        ChargeActionResult result = end switch
        {
            TopUpEnd.Monitor => (await new TopUpMonitor(controller, _time).CheckAsync(90))!.Result,
            TopUpEnd.User => await controller.EndTopUpAsync(),
            TopUpEnd.Start => await New().ReapplyAsync(ReapplyReason.Startup),
            TopUpEnd.Wake => await controller.ReapplyAsync(ReapplyReason.Resume),
            TopUpEnd.Quit => controller.ReapplyOnExit(TimeSpan.FromSeconds(30)),
            _ => controller.ReapplyOnSessionEnd(TimeSpan.FromSeconds(30)),
        };
        Assert.Equal(ChargeActionStatus.OriginalsUnavailable, result.Status);
        Assert.Empty(_backend.Applied);
        Assert.Equal(100, _backend.Limit);
        Assert.False(File.Exists(Originals));

        // The limit stayed off, so the user is not stuck.
        Assert.Equal(ChargeActionStatus.StateReset, controller.ResetAppState().Status);
        Assert.True((await controller.SetLimitAsync(true, 80)).Succeeded);
    }

    private sealed class EveryEndAttribute : Xunit.Sdk.DataAttribute
    {
        public override IEnumerable<object[]> GetData(System.Reflection.MethodInfo testMethod) =>
            Enum.GetValues<TopUpEnd>().Select(e => new object[] { e });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Reset_keeps_this_laptops_own_intact_originals(bool badVersion)
    {
        _backend.Limit = 90; // what the laptop had before the app
        ChargeLimitController controller = await LimitOnAsync();
        Edit(Originals, root =>
        {
            if (badVersion) root["Version"] = "one";
            else root["Originals"]!.AsArray().Add(null);
        });
        _backend.Limit = 100;

        Assert.Equal(ChargeActionStatus.StateReset, controller.ResetAppState().Status);
        Assert.Single(Backups(Originals));
        Assert.Equal("90", new OriginalStateStore(_folder).Get(_backend.Id, out _)?.Values["Limit"]);
        Assert.True((await controller.SetLimitAsync(true, 80)).Succeeded);
        Assert.True((await controller.RestoreDefaultsAsync()).Succeeded);
        Assert.Equal(90, _backend.Limit);
    }

    [Fact]
    public async Task A_locked_or_newer_intent_never_counts_as_no_limit()
    {
        ChargeLimitController controller = await LimitOnAsync();
        File.Delete(Originals);
        using (new FileStream(Intents, FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.Equal(IntentFileState.Locked, controller.OriginalsState);
        File.WriteAllText(Intents, "{\"Version\":2}");
        Assert.Equal(IntentFileState.Newer, controller.OriginalsState);
        Assert.NotEqual(ChargeActionStatus.NothingToRestore, (await controller.RestoreDefaultsAsync()).Status);
    }

    [Fact]
    public async Task An_intent_locked_between_two_reads_never_leads_to_a_capture()
    {
        await LimitOnAsync();
        File.Delete(Originals);
        FileStream? held = null;
        // The intent has been read once when its limit is checked against the backend; from then on it is locked.
        var backend = new HookedBackend(_backend) { OnLimitRead = () => held ??= new FileStream(Intents, FileMode.Open, FileAccess.Read, FileShare.None) };
        var controller = new ChargeLimitController(backend, new OriginalStateStore(_folder), new ChargeIntentStore(_folder), _time, _lock);
        try { Assert.False((await controller.SetLimitAsync(true, 80)).Succeeded); }
        finally { held?.Dispose(); }
        Assert.NotNull(held);
        Assert.False(File.Exists(Originals));
        Assert.Empty(_backend.Applied);
    }

    /// <summary>Runs <see cref="OnLimitRead"/> when the controller has read a managed intent and checks it (the 4th use of the capabilities).</summary>
    private sealed class HookedBackend(TestBackend inner) : IChargeLimitBackend
    {
        private int _uses;
        public Action? OnLimitRead { get; init; }
        public string Id => inner.Id;
        public string Name => inner.Name;
        public BackendConfidence Confidence => inner.Confidence;
        public bool RequiresElevation => false;
        public ChargeLimitCapabilities Capabilities
        {
            get
            {
                if (++_uses == 4) OnLimitRead?.Invoke();
                return inner.Capabilities;
            }
        }

        public bool Detect() => true;
        public ChargeLimitState GetState() => inner.GetState();
        public BackendOriginalState CaptureOriginal() => inner.CaptureOriginal();
        public Task<BackendWriteResult> ApplyAsync(ChargeLimitRequest request, CancellationToken cancellationToken = default) => inner.ApplyAsync(request, cancellationToken);
        public Task<BackendWriteResult> RestoreAsync(BackendOriginalState original, CancellationToken cancellationToken = default) => inner.RestoreAsync(original, cancellationToken);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Missing_originals_are_lost_while_the_firmware_still_holds_the_apps_limit(bool managed)
    {
        ChargeLimitController controller = await LimitOnAsync();
        // Turning off (managed) or restoring (not managed) was saved, but the write never reached the firmware.
        Assert.True(new ChargeIntentStore(_folder).TrySave(new ChargeIntent { BackendId = _backend.Id, Managed = managed }));
        File.Delete(Originals);
        Assert.Equal(80, _backend.Limit);

        Assert.Equal(IntentFileState.Unusable, controller.OriginalsState);
        Assert.Equal(ChargeActionStatus.OriginalsUnavailable, (await controller.SetLimitAsync(true, 70)).Status);
        Assert.False(File.Exists(Originals));
        Assert.Empty(_backend.Applied);

        Assert.True((await controller.TurnOffWithoutOriginalsAsync()).Succeeded);
        Assert.Equal(IntentFileState.Ok, controller.OriginalsState);
        Assert.True((await controller.SetLimitAsync(true, 80)).Succeeded);
        Assert.Equal("100", new OriginalStateStore(_folder).Get(_backend.Id, out _)!.Values["Limit"]);
    }

    [Fact]
    public async Task A_turn_off_that_never_reached_the_firmware_does_not_make_the_apps_limit_the_original()
    {
        ChargeLimitController controller = await LimitOnAsync();
        File.Delete(Originals);
        _backend.WriteThrows = new IOException("stopped");
        await Assert.ThrowsAsync<IOException>(() => controller.TurnOffWithoutOriginalsAsync());
        _backend.WriteThrows = null;
        _backend.Applied.Clear();
        Assert.False(controller.LoadIntent()!.Managed);
        Assert.Equal(80, _backend.Limit);

        Assert.Equal(ChargeActionStatus.OriginalsUnavailable, (await controller.SetLimitAsync(true, 80)).Status);
        Assert.False(File.Exists(Originals));
        Assert.True((await controller.TurnOffWithoutOriginalsAsync()).Succeeded);
        Assert.Equal(100, _backend.Limit);
    }

    [Fact]
    public async Task A_turn_off_that_never_reached_the_firmware_is_not_forgotten_while_the_limit_cannot_be_read()
    {
        ChargeLimitController controller = await LimitOnAsync();
        File.Delete(Originals);
        _backend.WriteThrows = new IOException("stopped");
        await Assert.ThrowsAsync<IOException>(() => controller.TurnOffWithoutOriginalsAsync());
        _backend.WriteThrows = null;
        _backend.Applied.Clear();
        Assert.False(controller.LoadIntent()!.Managed);

        // The laptop's limit cannot be read for a moment: it may still be the app's own 80 %.
        _backend.ReadThrows = new IOException("busy");
        Assert.Equal(IntentFileState.Unusable, controller.OriginalsState);
        try { await controller.SetLimitAsync(true, 70); } catch (IOException) { }
        Assert.False(File.Exists(Originals));
        Assert.Empty(_backend.Applied);

        _backend.ReadThrows = null;
        Assert.Equal(IntentFileState.Unusable, controller.OriginalsState);
        Assert.Equal(80, _backend.Limit);
    }

    [Fact]
    public async Task A_limit_the_laptop_had_before_the_first_use_is_still_captured()
    {
        _backend.Limit = 85;
        await LimitOnAsync();
        Assert.Equal("85", new OriginalStateStore(_folder).Get(_backend.Id, out _)!.Values["Limit"]);
    }

    [Fact]
    public async Task A_passing_lock_when_a_top_up_ends_is_tried_again_without_bothering_the_user()
    {
        ChargeLimitController controller = await LimitOnAsync();
        Assert.True((await controller.StartTopUpAsync(TimeSpan.FromHours(1))).Succeeded);
        _time.Advance(TimeSpan.FromHours(2));
        var monitor = new TopUpMonitor(controller, _time);
        using (new FileStream(Originals, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.Null(await monitor.CheckAsync(90));
            Assert.Null(await monitor.CheckAsync(90));
        }
        Assert.Equal(100, _backend.Limit);

        TopUpCheckResult? ended = await monitor.CheckAsync(90);
        Assert.True(ended!.Result.Succeeded);
        Assert.Equal(80, _backend.Limit);
        Assert.False(controller.LoadIntent()!.TopUpActive);
    }

    [Fact]
    public async Task A_lock_that_passes_within_the_retries_does_not_stop_the_top_up_end()
    {
        ChargeLimitController controller = await LimitOnAsync();
        Assert.True((await controller.StartTopUpAsync(TimeSpan.FromHours(1))).Succeeded);
        var held = new FileStream(Originals, FileMode.Open, FileAccess.Read, FileShare.None);
        Task<ChargeActionResult> ending = controller.EndTopUpAsync(allowPrompt: false); // returns at its first wait
        held.Dispose();
        Assert.True((await ending).Succeeded);
        Assert.Equal(80, _backend.Limit);
    }

    [Fact]
    public async Task A_lock_that_stays_is_reported_once_after_the_cap()
    {
        ChargeLimitController controller = await LimitOnAsync();
        Assert.True((await controller.StartTopUpAsync(TimeSpan.FromHours(1))).Succeeded);
        _backend.Applied.Clear();
        _time.Advance(TimeSpan.FromHours(2));
        var monitor = new TopUpMonitor(controller, _time);
        using (new FileStream(Originals, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            for (int i = 1; i < TopUpMonitor.MaxLockedTries; i++) Assert.Null(await monitor.CheckAsync(90));
            TopUpCheckResult? told = await monitor.CheckAsync(90);
            Assert.True(told!.NeedsUser);
            Assert.Equal(IntentFileState.Locked, told.Result.SavedState);
            Assert.Null(await monitor.CheckAsync(90));
        }
        Assert.Empty(_backend.Applied);

        // The page offers to put the limit back, and the next wake does it by itself.
        Assert.True(controller.LoadIntent()!.NeedsReapply);
        Assert.True((await controller.ReapplyAsync(ReapplyReason.Resume)).Succeeded);
        Assert.Equal(80, _backend.Limit);
    }

    [Fact]
    public async Task Originals_state_names_the_cause()
    {
        ChargeLimitController controller = New();
        Assert.Equal(IntentFileState.Ok, controller.OriginalsState);
        Assert.False(controller.HasSavedOriginals);

        await LimitOnAsync();
        Assert.Equal(IntentFileState.Ok, controller.OriginalsState);
        Assert.True(controller.HasSavedOriginals);
        using (new FileStream(Originals, FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.Equal(IntentFileState.Locked, controller.OriginalsState);
        File.WriteAllText(Originals, NewerSameShape);
        Assert.Equal(IntentFileState.Newer, controller.OriginalsState);
        File.WriteAllText(Originals, "{ broken");
        Assert.Equal(IntentFileState.Unusable, controller.OriginalsState);
        Assert.True(controller.HasSavedOriginals);
        File.Delete(Originals);
        Assert.Equal(IntentFileState.Unusable, controller.OriginalsState);
    }

    private const string NewerOriginals = "{\"Version\":2,\"Backends\":{\"test\":{\"Limit\":\"100\"}}}";
    private const string NewerSameShape = "{\"Version\":2,\"Originals\":[]}";

    [Theory]
    [InlineData(NewerOriginals)]
    [InlineData(NewerSameShape)]
    [InlineData("{\"Version\":99999999999,\"Originals\":[]}")]
    public async Task Newer_originals_are_never_overwritten_and_block_every_write(string newer)
    {
        ChargeLimitController controller = await LimitOnAsync();
        File.WriteAllText(Originals, newer);

        await AssertNothingWritesAsync(controller);
        controller.ResetAppState();
        Assert.Equal(newer, File.ReadAllText(Originals));
        Assert.Empty(Backups(Originals));
    }

    [Theory]
    [InlineData("")]
    [InlineData("{ broken")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("{\"Version\":1,\"Originals\":null}")]
    [InlineData("{\"Version\":1,\"Originals\":[null]}")]
    [InlineData("{\"Version\":1,\"Originals\":[{\"BackendId\":\"test\",\"Values\":null}]}")]
    [InlineData("{\"Version\":1,\"Originals\":[{\"BackendId\":\"test\",\"Values\":{\"Limit\":\"what\"}}]}")]
    [InlineData("{\"Version\":\"one\",\"Originals\":[]}")]
    [InlineData("{\"Version\":0,\"Originals\":[]}")]
    [InlineData("{\"Version\":1,\"Version\":1,\"Originals\":[]}")]
    public async Task Damaged_originals_are_left_alone_and_block_every_write(string damaged)
    {
        ChargeLimitController controller = await LimitOnAsync();
        File.WriteAllText(Originals, damaged);

        await AssertNothingWritesAsync(controller);
        Assert.Equal(damaged, File.ReadAllText(Originals));
    }

    [Fact]
    public async Task Locked_originals_block_every_write_and_work_again_afterwards()
    {
        ChargeLimitController controller = await LimitOnAsync();
        byte[] before = File.ReadAllBytes(Originals);
        using (new FileStream(Originals, FileMode.Open, FileAccess.ReadWrite, FileShare.Delete))
        {
            await AssertNothingWritesAsync(controller);
            Assert.False(controller.ResetAppState().Status == ChargeActionStatus.StateReset);
        }
        Assert.Equal(before, File.ReadAllBytes(Originals));
        Assert.Empty(Backups(Originals));
        Assert.True((await controller.RestoreDefaultsAsync()).Succeeded);
        Assert.Equal(100, _backend.Limit);
    }

    [Theory]
    [InlineData("{ broken")]
    [InlineData(NewerSameShape)]
    public async Task Ending_a_top_up_writes_nothing_while_the_originals_are_untrusted(string content)
    {
        ChargeLimitController controller = await LimitOnAsync();
        Assert.True((await controller.StartTopUpAsync(TimeSpan.FromHours(1))).Succeeded);
        _backend.Applied.Clear();
        byte[] good = File.ReadAllBytes(Originals);
        File.WriteAllText(Originals, content);

        ChargeActionResult ended = await controller.EndTopUpAsync(allowPrompt: false);
        Assert.Equal(ChargeActionStatus.OriginalsUnavailable, ended.Status);
        Assert.True(StartupRecovery.NeedsUserNotice(ended));
        _time.Advance(TimeSpan.FromHours(2));
        foreach (ReapplyReason reason in Enum.GetValues<ReapplyReason>())
            Assert.Equal(ChargeActionStatus.OriginalsUnavailable, (await New().ReapplyAsync(reason)).Status);
        Assert.Empty(_backend.Applied);
        Assert.Equal(content, File.ReadAllText(Originals));
        Assert.True(controller.LoadIntent()!.NeedsReapply);

        // The file is readable again: the next start puts the limit back.
        File.WriteAllBytes(Originals, good);
        Assert.True((await New().ReapplyAsync(ReapplyReason.Startup)).Succeeded);
        Assert.Equal(80, _backend.Limit);
    }

    [Fact]
    public async Task A_lost_originals_file_never_makes_the_apps_own_limit_the_original()
    {
        ChargeLimitController controller = await LimitOnAsync();
        File.Delete(Originals);

        await AssertNothingWritesAsync(controller);
        Assert.False(File.Exists(Originals));
        Assert.Equal(ChargeActionStatus.OriginalsUnavailable, (await controller.RestoreDefaultsAsync()).Status);
    }

    [Fact]
    public async Task Reset_with_damaged_originals_is_refused_while_a_limit_is_on()
    {
        ChargeLimitController controller = await LimitOnAsync();
        File.WriteAllText(Originals, "{ broken");
        string intent = File.ReadAllText(Intents);

        ChargeActionResult reset = controller.ResetAppState();
        Assert.Equal(ChargeActionStatus.OriginalsUnavailable, reset.Status);
        Assert.True(reset.NotAttempted);
        Assert.Equal("{ broken", File.ReadAllText(Originals));
        Assert.Equal(intent, File.ReadAllText(Intents));
        Assert.Empty(Backups(Originals));

        _backend.Limit = null; // cannot be read
        Assert.Equal(ChargeActionStatus.OriginalsUnavailable, controller.ResetAppState().Status);
        Assert.Empty(_backend.Applied);
    }

    [Fact]
    public async Task Reset_with_damaged_originals_keeps_a_unique_copy_and_starts_clean_once_the_limit_is_off()
    {
        ChargeLimitController controller = await LimitOnAsync();
        File.WriteAllText(Originals, "{ broken");
        string taken = Originals + ".corrupt-20261222T090000Z";
        File.WriteAllText(taken, "older");
        _backend.Limit = 100; // turned off in the laptop maker's app

        Assert.Equal(ChargeActionStatus.StateReset, controller.ResetAppState().Status);
        Assert.Empty(_backend.Applied);
        Assert.Equal("older", File.ReadAllText(taken));
        Assert.Equal("{ broken", File.ReadAllText(taken + " (2)"));
        Assert.False(controller.LoadIntent()!.Managed);
        Assert.Equal(ChargeActionStatus.NothingToDo, controller.ResetAppState().Status);

        Assert.True((await controller.SetLimitAsync(true, 80)).Succeeded);
        Assert.Equal("100", new OriginalStateStore(_folder).Get(_backend.Id, out _)!.Values["Limit"]);
        Assert.True((await controller.RestoreDefaultsAsync()).Succeeded);
        Assert.Equal(100, _backend.Limit);
    }

    [Fact]
    public async Task Reset_keeps_the_good_originals_of_other_backends()
    {
        ChargeLimitController controller = await LimitOnAsync();
        Edit(Originals, root =>
        {
            root["Originals"]![0]!["Values"] = new JsonObject { ["Limit"] = "what" };
            root["Originals"]!.AsArray().Add(new JsonObject { ["BackendId"] = "other", ["Values"] = new JsonObject { ["Mode"] = "Adaptive" }, ["Extra"] = 7 });
        });
        _backend.Limit = 100;

        Assert.Equal(ChargeActionStatus.StateReset, controller.ResetAppState().Status);
        Assert.Single(Backups(Originals));
        JsonNode kept = Assert.Single(Json(Originals)["Originals"]!.AsArray())!;
        Assert.Equal("Adaptive", (string?)kept["Values"]!["Mode"]);
        Assert.Equal(7, (int?)kept["Extra"]);
    }

    [Fact]
    public async Task Newer_intent_is_never_overwritten_but_the_originals_can_still_be_restored()
    {
        ChargeLimitController controller = await LimitOnAsync();
        const string newer = "{\"Version\":2,\"BackendId\":\"test\",\"Managed\":true,\"LimitOn\":true,\"Limit\":80,\"TopUpActive\":true}";
        File.WriteAllText(Intents, newer);

        Assert.Equal(ChargeActionStatus.StateFileUnavailable, (await controller.SetLimitAsync(true, 70)).Status);
        Assert.Equal(ChargeActionStatus.StateFileUnavailable, (await controller.ReapplyAsync(ReapplyReason.Startup)).Status);
        Assert.NotEqual(ChargeActionStatus.StateReset, controller.ResetAppState().Status);
        Assert.False(new ChargeIntentStore(_folder).TrySave(new ChargeIntent { BackendId = _backend.Id }));
        Assert.Empty(_backend.Applied);

        Assert.True((await controller.RestoreDefaultsAsync()).Succeeded);
        Assert.Equal(100, _backend.Limit);
        Assert.Equal(newer, File.ReadAllText(Intents));
        Assert.Empty(Backups(Intents));
    }

    [Fact]
    public async Task Locked_intent_is_never_moved_or_overwritten()
    {
        ChargeLimitController controller = await LimitOnAsync();
        byte[] before = File.ReadAllBytes(Intents);
        using (new FileStream(Intents, FileMode.Open, FileAccess.ReadWrite, FileShare.Delete))
        {
            await AssertNothingWritesAsync(controller);
            Assert.NotEqual(ChargeActionStatus.StateReset, controller.ResetAppState().Status);
        }
        Assert.Equal(before, File.ReadAllBytes(Intents));
        Assert.Empty(Backups(Intents));
    }

    [Fact]
    public void Damaged_intent_is_not_overwritten_by_a_save()
    {
        File.WriteAllText(Intents, "nope");
        Assert.False(new ChargeIntentStore(_folder).TrySave(new ChargeIntent { BackendId = _backend.Id }));
        Assert.Equal("nope", File.ReadAllText(Intents));
    }

    [Fact]
    public void Newer_settings_are_read_but_never_written()
    {
        const string newer = "{\"Version\":2,\"NotifyPlugIn\":false,\"SendCrashReports\":false,\"BetaOtherBrandsOptIn\":true,\"BetaOptInConfirmedUtc\":\"2026-12-01T00:00:00+00:00\"}";
        File.WriteAllText(Settings, newer);
        var store = new BatterySettingsStore(_folder, _time, _ => { });

        Assert.ThrowsAny<IOException>(() => store.Update(s => s.NotifyPlugIn = true));
        Assert.ThrowsAny<IOException>(() => store.Save(new BatterySettings()));
        Assert.Equal(newer, File.ReadAllText(Settings));
        Assert.Single(Directory.GetFiles(_folder));
        foreach (BatterySettings loaded in new[] { store.Load(), store.LoadLastGood() })
        {
            Assert.False(loaded.NotifyPlugIn);
            Assert.False(loaded.SendCrashReports);
            Assert.False(loaded.BetaOtherBrandsOptIn);
        }
    }

    [Fact]
    public void Newer_settings_this_version_cannot_read_stay_quiet_and_untouched()
    {
        const string newer = "{\"Version\":2,\"Limit\":{\"Day\":80}}";
        File.WriteAllText(Settings, newer);
        var store = new BatterySettingsStore(_folder, _time, _ => { });
        Assert.False(store.LoadLastGood().NotifyPlugIn);
        Assert.False(store.LoadLastGood().SendCrashReports);
        Assert.Equal(80, store.Load().Limit);
        Assert.ThrowsAny<IOException>(() => store.Update(s => s.Limit = 70));
        Assert.Equal(newer, File.ReadAllText(Settings));
    }

    [Fact]
    public void Locked_settings_are_never_moved_or_replaced()
    {
        var store = new BatterySettingsStore(_folder, _time, _ => { });
        store.Update(s => s.NotifyPlugIn = false);
        byte[] before = File.ReadAllBytes(Settings);
        // Reading is refused while renaming would work.
        using (new FileStream(Settings, FileMode.Open, FileAccess.ReadWrite, FileShare.Delete))
            Assert.ThrowsAny<IOException>(() => store.Update(s => s.NotifyPlugIn = true));
        Assert.Equal(before, File.ReadAllBytes(Settings));
        Assert.Single(Directory.GetFiles(_folder));
    }

    [Fact]
    public async Task Unknown_fields_survive_a_save_in_every_file()
    {
        ChargeLimitController controller = await LimitOnAsync();
        var settings = new BatterySettingsStore(_folder);
        settings.Update(s => s.NotifyPlugIn = false);
        Edit(Intents, r => r["Later"] = new JsonObject { ["A"] = 1 });
        Edit(Settings, r => { r["Later"] = "kept"; r["HeatProtection"]!["Curve"] = 3; });
        Edit(Originals, r =>
        {
            r["Later"] = true;
            r["Originals"]![0]!["BackendId"] = "other";
            r["Originals"]![0]!["Note"] = "n";
        });
        new ChargeIntentStore(_folder).TrySave(new ChargeIntent { BackendId = _backend.Id });
        _backend.Limit = 100;

        Assert.True((await controller.SetLimitAsync(true, 70)).Succeeded);
        settings.Update(s => s.HeatProtection.MaxTempC = 45);

        Assert.Equal(1, (int?)Json(Intents)["Later"]!["A"]);
        Assert.Equal(70, (int?)Json(Intents)["Limit"]);
        Assert.Equal("kept", (string?)Json(Settings)["Later"]);
        Assert.Equal(3, (int?)Json(Settings)["HeatProtection"]!["Curve"]);
        Assert.Equal(45.0, (double?)Json(Settings)["HeatProtection"]!["MaxTempC"]);
        JsonObject originals = Json(Originals);
        Assert.True((bool?)originals["Later"]);
        Assert.Equal(2, originals["Originals"]!.AsArray().Count);
        Assert.Equal("n", (string?)originals["Originals"]![0]!["Note"]);
    }

    [Fact]
    public async Task Every_file_carries_its_version()
    {
        await LimitOnAsync();
        new BatterySettingsStore(_folder).Update(s => s.NotifyPlugIn = false);
        foreach (string path in new[] { Originals, Intents, Settings }) Assert.Equal(1, (int?)Json(path)["Version"]);
        Assert.Empty(Directory.GetFiles(_folder, "*.tmp"));
    }

    [Fact]
    public void Settings_from_before_the_version_field_still_load_and_save()
    {
        File.WriteAllText(Settings, "{\"NotifyPlugIn\":false}");
        BatterySettings saved = new BatterySettingsStore(_folder).Update(s => s.Limit = 70);
        Assert.False(saved.NotifyPlugIn);
        Assert.Empty(Backups(Settings));
    }
}
