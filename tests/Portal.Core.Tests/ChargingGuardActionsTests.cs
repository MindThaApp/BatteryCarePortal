using System.Text.RegularExpressions;
using Portal.Core.Battery;
using Xunit;

namespace Portal.Core.Tests;

/// <summary>
/// The Charging page's guard states: an explicit Turn off while the originals are lost (S1), status text that only names
/// controls shown in that state and notices that do not come back at every refresh (S6), and a reset that is offered only
/// when the controller can do it (S7).
/// </summary>
public sealed class ChargingGuardActionsTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "bcp-guard-actions-" + Guid.NewGuid().ToString("N"));
    private readonly FakeBattery _battery = new();

    public ChargingGuardActionsTests() => Directory.CreateDirectory(_root);

    private string Intent => Path.Combine(_root, ChargeIntentStore.FileName);
    private string Originals => Path.Combine(_root, OriginalStateStore.FileName);

    private ChargeLimitController New() => new(_battery.Backend, new OriginalStateStore(_root), new ChargeIntentStore(_root), writeLock: _lock);

    // Its own lock: with the process-wide one, a test of another class that writes at the same moment makes this one "Busy".
    private readonly ChargeWriteLock _lock = new();

    private static ChargingPageStateInput Guarded(IntentFileState intent, IntentFileState originals, bool limitOn, bool busy = false) => new()
    {
        HasController = true,
        IntentState = intent,
        OriginalsState = originals,
        LimitIsOn = limitOn,
        LimitReportedOff = !limitOn,
        Busy = busy,
        CanStartTopUp = true,
        CanStopTopUp = true,
    };

    private ChargingPageStateView PageFor(ChargeLimitController controller)
    {
        ChargeLimitState state = controller.ReadState();
        return ChargingPageStateModel.Resolve(new ChargingPageStateInput
        {
            HasController = true,
            IntentState = controller.IntentState,
            OriginalsState = controller.OriginalsState,
            LimitIsOn = state.Limit is int l && l < 100,
            LimitReportedOff = state.Limit == 100,
        });
    }

    // ---- S1: Turn off stays available while the originals are lost ----

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Lost_originals_with_a_limit_on_offer_turn_off_as_the_one_action(bool busy)
    {
        ChargingPageStateView page = ChargingPageStateModel.Resolve(Guarded(IntentFileState.Ok, IntentFileState.Unusable, limitOn: true, busy));

        Assert.Equal(ChargingPageState.OriginalsUnusable, page.State);
        Assert.Equal(ChargingPrimaryAction.TurnOffLimit, page.PrimaryAction);
        Assert.Equal("ChargeActionTurnOff", page.PrimaryActionLabelKey);
        Assert.Equal("ChargeActionTurnOffTip", page.PrimaryActionTooltipKey);
        Assert.Equal("ChargeStatusOriginalsUnusableLimitOn", page.StatusKey);
        Assert.Equal(!busy, page.CanPrimaryAction);
        Assert.Equal(busy ? "ChargeDisabledBusy" : null, page.PrimaryActionDisabledReasonKey);
        // Limit setting, value, top-up, restore and reset stay hidden.
        Assert.False(page.ShowLimitCard);
        Assert.False(page.ShowTopUpCard);
        Assert.False(page.ShowRestoreCard);
        Assert.False(page.ShowResetPanel);
        Assert.False(page.CanResetState);
        Assert.True(page.SavedStateBlocked);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Unknown_laptop_limit_with_lost_originals_offers_check_again_and_never_turn_off(bool busy)
    {
        ChargingPageStateView page = ChargingPageStateModel.Resolve(Guarded(IntentFileState.Ok, IntentFileState.Unusable, limitOn: false, busy) with { LimitReportedOff = false });

        Assert.Equal(ChargingPageState.OriginalsUnusable, page.State);
        Assert.Equal(ChargingPrimaryAction.CheckAgain, page.PrimaryAction);
        Assert.Equal("ChargeActionCheckAgain", page.PrimaryActionLabelKey);
        Assert.Equal("ChargeActionCheckAgainTip", page.PrimaryActionTooltipKey);
        Assert.Equal("ChargeStatusOriginalsUnusableLimitUnknown", page.StatusKey);
        Assert.Equal(!busy, page.CanPrimaryAction);
        Assert.Equal(busy ? "ChargeDisabledBusy" : null, page.PrimaryActionDisabledReasonKey);
        Assert.False(page.CanResetState);
        Assert.False(page.ShowLimitCard || page.ShowTopUpCard || page.ShowRestoreCard || page.ShowResetPanel);
        Assert.True(page.SavedStateBlocked);

        // Its own status line: it names the unread limit and only the action shown.
        string text = Resw(page.StatusKey);
        Assert.NotEqual(Resw("ChargeStatusOriginalsUnusableLimitOn"), text);
        Assert.NotEqual(Resw("ChargeStatusOriginalsUnusableLimitOff"), text);
        Assert.DoesNotContain("Turn off", text, StringComparison.Ordinal);
        Assert.DoesNotContain("reset", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Check again", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_laptop_limit_that_cannot_be_read_never_offers_turn_off_on_the_real_controller()
    {
        await _battery.Backend.SetLimitAsync(80);
        File.WriteAllText(Intent, CheckRunStateFilesTests.ManagedIntentWithoutOriginals);
        ChargeLimitController c = New();
        Assert.Equal(ChargingPrimaryAction.TurnOffLimit, PageFor(c).PrimaryAction);

        ChargingPageStateView unknown = ChargingPageStateModel.Resolve(new ChargingPageStateInput
        {
            HasController = true,
            IntentState = c.IntentState,
            OriginalsState = c.OriginalsState,
            LimitIsOn = false,
            LimitReportedOff = false,
        });
        Assert.Equal(ChargingPrimaryAction.CheckAgain, unknown.PrimaryAction);
    }

    [Fact]
    public void Lost_originals_with_the_limit_off_offer_the_reset()
    {
        ChargingPageStateView page = ChargingPageStateModel.Resolve(Guarded(IntentFileState.Ok, IntentFileState.Unusable, limitOn: false));
        Assert.Equal(ChargingPrimaryAction.ResetAppState, page.PrimaryAction);
        Assert.Equal("ChargeStatusOriginalsUnusableLimitOff", page.StatusKey);
        Assert.True(page.CanPrimaryAction);
        Assert.True(page.CanResetState);
    }

    [Theory]
    [InlineData(IntentFileState.Locked, IntentFileState.Unusable)]
    [InlineData(IntentFileState.Newer, IntentFileState.Unusable)]
    [InlineData(IntentFileState.Unusable, IntentFileState.Locked)]
    [InlineData(IntentFileState.Ok, IntentFileState.Newer)]
    public void Locked_or_newer_files_never_offer_turn_off(IntentFileState intent, IntentFileState originals)
    {
        ChargingPageStateView page = ChargingPageStateModel.Resolve(Guarded(intent, originals, limitOn: true));
        Assert.NotEqual(ChargingPrimaryAction.TurnOffLimit, page.PrimaryAction);
        Assert.False(page.CanResetState);
    }

    [Fact]
    public async Task Turn_off_with_lost_originals_sets_100_and_never_captures_new_originals()
    {
        await _battery.Backend.SetLimitAsync(80);
        File.WriteAllText(Intent, CheckRunStateFilesTests.ManagedIntentWithoutOriginals);
        ChargeLimitController c = New();
        Assert.Equal(ChargingPrimaryAction.TurnOffLimit, PageFor(c).PrimaryAction);

        ChargeActionResult result = await c.TurnOffWithoutOriginalsAsync();

        Assert.True(result.Succeeded, result.Message);
        Assert.Equal(100, _battery.Backend.GetState().Limit);
        Assert.False(File.Exists(Originals));
        Assert.Equal(ChargingPageState.Ready, PageFor(New()).State);
    }

    /// <summary>The file's bytes, once nothing else (a virus scanner on a new file) has it open any more.</summary>
    private static byte[] ReadableBytes(string path)
    {
        for (int i = 0; ; i++)
        {
            try { return File.ReadAllBytes(path); }
            catch (IOException) when (i < 20) { Thread.Sleep(50); }
        }
    }

    [Fact]
    public async Task Turn_off_with_damaged_originals_keeps_the_damaged_file_and_then_offers_the_reset()
    {
        await _battery.Backend.SetLimitAsync(80);
        File.WriteAllText(Originals, CheckRunStateFilesTests.DamagedText);
        byte[] damaged = ReadableBytes(Originals);

        ChargeActionResult result = await New().TurnOffWithoutOriginalsAsync();

        Assert.True(result.Succeeded, result.Message);
        Assert.Equal(100, _battery.Backend.GetState().Limit);
        Assert.Equal(damaged, ReadableBytes(Originals));
        Assert.Equal(ChargingPrimaryAction.ResetAppState, PageFor(New()).PrimaryAction);
    }

    [Fact]
    public async Task Turn_off_with_a_damaged_intent_never_writes_over_it()
    {
        await _battery.Backend.SetLimitAsync(80);
        File.WriteAllText(Intent, CheckRunStateFilesTests.DamagedText);

        ChargeActionResult result = await New().TurnOffWithoutOriginalsAsync();

        Assert.True(result.Succeeded, result.Message);
        Assert.Equal(100, _battery.Backend.GetState().Limit);
        Assert.Equal(CheckRunStateFilesTests.DamagedText, File.ReadAllText(Intent));
    }

    [Fact]
    public async Task Turn_off_never_writes_while_the_intent_file_is_locked()
    {
        await _battery.Backend.SetLimitAsync(80);
        File.WriteAllText(Originals, CheckRunStateFilesTests.DamagedText);
        File.WriteAllText(Intent, CheckRunStateFilesTests.ValidIntent);
        ChargeActionResult result;
        using (new FileStream(Intent, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            result = await New().TurnOffWithoutOriginalsAsync();
        }

        Assert.False(result.Succeeded);
        Assert.True(result.NotAttempted);
        Assert.Equal(80, _battery.Backend.GetState().Limit);
        Assert.Equal(CheckRunStateFilesTests.ValidIntent, File.ReadAllText(Intent));
    }

    [Fact]
    public async Task Turn_off_never_writes_while_the_intent_file_is_newer()
    {
        await _battery.Backend.SetLimitAsync(80);
        File.WriteAllText(Originals, CheckRunStateFilesTests.DamagedText);
        File.WriteAllText(Intent, CheckRunStateFilesTests.NewerIntent);

        ChargeActionResult result = await New().TurnOffWithoutOriginalsAsync();

        Assert.False(result.Succeeded);
        Assert.True(result.NotAttempted);
        Assert.Equal(80, _battery.Backend.GetState().Limit);
        Assert.Equal(CheckRunStateFilesTests.NewerIntent, File.ReadAllText(Intent));
    }

    [Fact]
    public async Task Turn_off_without_lost_originals_does_nothing()
    {
        await _battery.Backend.SetLimitAsync(80);
        ChargeActionResult result = await New().TurnOffWithoutOriginalsAsync();
        Assert.True(result.NotAttempted);
        Assert.Equal(80, _battery.Backend.GetState().Limit);
    }

    // ---- S6: status text names only controls shown; notices once per cause ----

    public static TheoryData<IntentFileState, IntentFileState, bool> GuardCases()
    {
        var data = new TheoryData<IntentFileState, IntentFileState, bool>();
        IntentFileState[] states = [IntentFileState.Ok, IntentFileState.Unusable, IntentFileState.Locked, IntentFileState.Newer];
        foreach (IntentFileState i in states)
            foreach (IntentFileState o in states)
                foreach (bool on in new[] { true, false })
                    data.Add(i, o, on);
        return data;
    }

    [Theory]
    [MemberData(nameof(GuardCases))]
    public void Status_text_points_only_to_the_action_shown(IntentFileState intent, IntentFileState originals, bool limitOn)
    {
        ChargingPageStateView page = ChargingPageStateModel.Resolve(Guarded(intent, originals, limitOn));
        string text = Resw(page.StatusKey);

        if (text.Contains("Turn off", StringComparison.Ordinal)) Assert.Equal(ChargingPrimaryAction.TurnOffLimit, page.PrimaryAction);
        if (text.Contains("reset", StringComparison.OrdinalIgnoreCase))
        {
            Assert.Equal(ChargingPrimaryAction.ResetAppState, page.PrimaryAction);
            Assert.True(page.CanPrimaryAction && page.CanResetState);
        }
        if (text.Contains("Check again", StringComparison.OrdinalIgnoreCase))
            Assert.Contains(page.PrimaryAction, new[] { ChargingPrimaryAction.ReadSavedStateAgain, ChargingPrimaryAction.CheckAgain });
        if (text.Contains("Update the app", StringComparison.OrdinalIgnoreCase)) Assert.Equal(ChargingPrimaryAction.UpdateApp, page.PrimaryAction);
        // The app offers its own Turn off now: it never sends the user to another app for it.
        Assert.DoesNotContain("laptop maker's app", text, StringComparison.OrdinalIgnoreCase);

        if (page.PrimaryActionLabelKey is { } label) Assert.False(string.IsNullOrWhiteSpace(Resw(label)));
        if (page.PrimaryActionTooltipKey is { } tip) Assert.False(string.IsNullOrWhiteSpace(Resw(tip)));
        if (page.PrimaryActionDisabledReasonKey is { } reason)
            Assert.DoesNotContain("laptop maker's app", Resw(reason), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Turn_off_text_says_the_factory_setting_cannot_be_restored_exactly()
    {
        string status = Resw("ChargeStatusOriginalsUnusableLimitOn");
        string tip = Resw("ChargeActionTurnOffTip");
        Assert.Contains("100", tip);
        Assert.Contains("exact factory setting", status + " " + tip, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("Turn off", Resw("ChargeActionTurnOff"));
    }

    [Fact]
    public void A_notice_shows_once_per_cause_across_repeated_refreshes()
    {
        var notices = new ChargingNoticeModel();

        ChargingNoticeView first = notices.Update(ChargingNoticeKind.NeedsReapply, "2026-12-01T10:00");
        Assert.True(first.IsOpen);
        Assert.True(first.IsNew);

        // Still open while the cause stands, but never announced again.
        for (int i = 0; i < 5; i++)
        {
            ChargingNoticeView again = notices.Update(ChargingNoticeKind.NeedsReapply, "2026-12-01T10:00");
            Assert.True(again.IsOpen);
            Assert.False(again.IsNew);
        }

        notices.Dismissed();
        for (int i = 0; i < 5; i++) Assert.False(notices.Update(ChargingNoticeKind.NeedsReapply, "2026-12-01T10:00").IsOpen);

        // A new cause shows again.
        ChargingNoticeView changed = notices.Update(ChargingNoticeKind.ReapplyFailed, "2026-12-01T10:00");
        Assert.True(changed.IsOpen);
        Assert.True(changed.IsNew);
    }

    [Fact]
    public void A_changed_elsewhere_notice_comes_back_only_for_a_new_message()
    {
        var notices = new ChargingNoticeModel();
        Assert.True(notices.Update(ChargingNoticeKind.ChangedElsewhere, "set to 60").IsOpen);
        notices.Dismissed();
        Assert.False(notices.Update(ChargingNoticeKind.ChangedElsewhere, "set to 60").IsOpen);
        Assert.False(notices.Update(ChargingNoticeKind.ChangedElsewhere, "set to 60").IsOpen);
        Assert.True(notices.Update(ChargingNoticeKind.ChangedElsewhere, "set to 70").IsOpen);
    }

    [Fact]
    public void No_cause_closes_the_notice_and_a_returning_cause_shows_again()
    {
        var notices = new ChargingNoticeModel();
        notices.Update(ChargingNoticeKind.NeedsReapply, "a");
        notices.Dismissed();
        Assert.False(notices.Update(ChargingNoticeKind.None).IsOpen);
        Assert.True(notices.Update(ChargingNoticeKind.NeedsReapply, "a").IsOpen);
    }

    // ---- S7: reset only when the controller can do it ----

    [Fact]
    public void Ready_and_busy_never_offer_the_reset_the_controller_refuses()
    {
        Assert.False(ChargingPageStateModel.Resolve(new ChargingPageStateInput { HasController = true, LimitIsOn = true }).CanResetState);
        Assert.False(ChargingPageStateModel.Resolve(new ChargingPageStateInput { HasController = true, LimitIsOn = false }).CanResetState);
        Assert.False(ChargingPageStateModel.Resolve(new ChargingPageStateInput { HasController = true, Busy = true }).CanResetState);
        Assert.Equal(ChargeActionStatus.NothingToDo, New().ResetAppState().Status);
    }

    [Theory]
    [MemberData(nameof(GuardCases))]
    public void Reset_is_offered_exactly_when_it_can_succeed(IntentFileState intent, IntentFileState originals, bool limitOn)
    {
        ChargingPageStateView page = ChargingPageStateModel.Resolve(Guarded(intent, originals, limitOn));
        bool lockedOrNewer = intent is IntentFileState.Locked or IntentFileState.Newer || originals is IntentFileState.Locked or IntentFileState.Newer;
        bool anyUnusable = intent == IntentFileState.Unusable || originals == IntentFileState.Unusable;
        bool expected = !lockedOrNewer && anyUnusable && (originals != IntentFileState.Unusable || !limitOn);

        Assert.Equal(expected, page.CanResetState);
        Assert.Equal(expected, page.PrimaryAction == ChargingPrimaryAction.ResetAppState);
    }

    [Fact]
    public void Damaged_originals_with_the_limit_off_reset_for_real()
    {
        File.WriteAllText(Originals, CheckRunStateFilesTests.DamagedText);
        ChargeLimitController c = New();
        Assert.True(PageFor(c).CanResetState);
        Assert.Equal(ChargeActionStatus.StateReset, c.ResetAppState().Status);
    }

    private static string Resw(string key)
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "BatteryCarePortal.sln"))) dir = Path.GetDirectoryName(dir);
        string path = Path.Combine(dir ?? throw new FileNotFoundException("solution root"), "src", "BatteryCarePortal.App", "Strings", "en-US", "Resources.resw");
        Match m = Regex.Match(File.ReadAllText(path), "<data name=\"" + Regex.Escape(key) + "\"[^>]*>\\s*<value>(.*?)</value>", RegexOptions.Singleline);
        Assert.True(m.Success, $"Missing resource {key}");
        return m.Groups[1].Value;
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
