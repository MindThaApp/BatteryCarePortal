using System.Text.RegularExpressions;
using Portal.Core.Battery;
using Portal.Core.Battery.Backends;
using Portal.Core.Services;
using Portal.Core.Tray;
using Xunit;

namespace Portal.Core.Tests;

/// <summary>
/// A Lenovo laptop whose driver starts to refuse: the app's own top-up that cannot be ended is told once per top-up,
/// "Check again" writes nothing once the start's own re-apply ran, and refused reads in a row lead to the maker's steps. Fake driver only.
/// </summary>
public sealed class DriverRefusedTests : IDisposable
{
    private readonly string _folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "bcp-refused-" + Guid.NewGuid().ToString("N"))).FullName;
    private readonly ManualTimeProvider _time = new(new DateTimeOffset(2026, 12, 23, 8, 0, 0, TimeSpan.Zero));
    private readonly FakeEnergyDriver _driver = new();

    public void Dispose() { try { Directory.Delete(_folder, recursive: true); } catch (IOException) { } }

    /// <summary>What a start of the app, or a new device check, builds: a new backend on the same laptop and the same saved files.</summary>
    private ChargeLimitController NewCheck()
    {
        var wmi = new FakeWmiReader();
        wmi.Add("Win32_ComputerSystem", new() { ["Manufacturer"] = "LENOVO", ["Model"] = "Test", ["SystemFamily"] = "IdeaPad 5" });
        var backend = new LenovoConservationBackend(wmi, new RecordingExecutor(), _driver, _time);
        Assert.True(backend.Detect());
        return new(backend, new OriginalStateStore(_folder), new ChargeIntentStore(_folder), _time, new ChargeWriteLock(_time));
    }

    private int Writes => _driver.Sent.Count(code => code != LenovoConservationBackend.QueryCode);

    /// <summary>The limit is on, a top-up turned it off, and from now on the driver refuses every write.</summary>
    private async Task StartTopUpThenRefuse()
    {
        _driver.FailWritesWith = null;
        ChargeLimitController c = NewCheck();
        Assert.True((await c.SetLimitAsync(true)).Succeeded);
        Assert.True((await c.StartTopUpAsync(TimeSpan.FromMinutes(1))).Succeeded);
        _driver.FailWritesWith = DeviceIoResult.ErrorAccessDenied;
        _time.Advance(TimeSpan.FromMinutes(2));
    }

    private async Task<(ReapplyReport Report, ChargeLimitController Controller)> StartApp()
    {
        ChargeLimitController c = NewCheck();
        ChargeActionResult? result = await new StartupReapply().AfterCheckAsync(c);
        return (new ReapplyReporter().Reapplied(result!), c);
    }

    private static LimitChangeBlock BlockOf(ChargeLimitController c) =>
        LimitChangeBlocks.Of(DeviceSupportState.Supported, c.EvaluateGate().Refusal, LimitChangeBlocks.TopUpIsUnfinished(c.LoadIntent(), c.ReadState().Limit));

    [Fact]
    public async Task An_unfinished_top_up_is_told_once_and_a_new_one_again()
    {
        await StartTopUpThenRefuse();
        (ReapplyReport first, ChargeLimitController c) = await StartApp();
        Assert.Equal((true, ReapplyNotice.TopUpUnfinished), (first.KeepForPage, first.Notice));
        Assert.Equal(LimitChangeBlock.TopUpUnfinished, BlockOf(c));

        // Not shown (no tray icon yet): it is still news at the next start. Shown: never again for this top-up.
        (ReapplyReport second, c) = await StartApp();
        Assert.Equal(ReapplyNotice.TopUpUnfinished, second.Notice);
        c.MarkTopUpNoticeShown();
        for (int start = 0; start < 3; start++)
        {
            (ReapplyReport later, c) = await StartApp();
            Assert.Equal((true, ReapplyNotice.None), (later.KeepForPage, later.Notice));
            Assert.Equal(LimitChangeBlock.TopUpUnfinished, BlockOf(c));
        }

        await StartTopUpThenRefuse();
        Assert.Equal(ReapplyNotice.TopUpUnfinished, (await StartApp()).Report.Notice);
    }

    [Fact]
    public async Task The_running_app_tells_the_unfinished_top_up_and_the_next_start_does_not()
    {
        await StartTopUpThenRefuse();
        ChargeLimitController c = NewCheck();
        var reporter = new ReapplyReporter();
        TopUpCheckResult? ended = await new TopUpMonitor(c, _time).CheckAsync(60);
        Assert.Equal(ReapplyNotice.TopUpUnfinished, reporter.TopUpEnded(ended!).Notice);
        c.MarkTopUpNoticeShown();
        // A wake of the same run finds it again.
        Assert.Equal(ReapplyNotice.None, reporter.Reapplied(await c.ReapplyAsync(ReapplyReason.Resume)).Notice);
        Assert.Equal(ReapplyNotice.None, (await StartApp()).Report.Notice);
    }

    [Fact]
    public async Task Once_the_limit_is_back_the_record_forgets_that_it_was_told()
    {
        await StartTopUpThenRefuse();
        (_, ChargeLimitController c) = await StartApp();
        c.MarkTopUpNoticeShown();
        Assert.True(c.LoadIntent()!.TopUpNoticeShown);
        _driver.FailWritesWith = null;
        (_, c) = await StartApp();
        Assert.True(c.LoadIntent() is { TopUpActive: false, NeedsReapply: false, TopUpNoticeShown: false });
    }

    [Theory]
    [InlineData(100, true, true)]
    [InlineData(80, true, false)]
    [InlineData(null, true, false)]
    [InlineData(100, false, false)]
    public void A_top_up_is_unfinished_only_while_the_laptop_reports_the_limit_off(int? limit, bool topUpActive, bool unfinished) =>
        Assert.Equal(unfinished, LimitChangeBlocks.TopUpIsUnfinished(new ChargeIntent { Managed = true, LimitOn = true, Limit = 80, TopUpActive = topUpActive }, limit));

    /// <summary>The flyout and the tray menu: Check again only where the driver refused, and in the menu not while something writes.</summary>
    [Theory]
    [InlineData(LimitChangeBlock.HelperOnly, true, true)]
    [InlineData(LimitChangeBlock.TopUpUnfinished, true, true)]
    [InlineData(LimitChangeBlock.ReadRefused, true, true)]
    [InlineData(LimitChangeBlock.NotReported, true, false)]
    [InlineData(LimitChangeBlock.HelperOnly, false, false)]
    [InlineData(LimitChangeBlock.None, true, false)]
    public void The_flyout_and_the_menu_show_check_again_only_where_it_can_help(LimitChangeBlock block, bool hasController, bool shown)
    {
        var device = new DeviceIdentity("LENOVO", "Test 14", "IdeaPad 5", "");
        DeviceSupport support = DeviceSupportService.Classify(new(true, device, DeviceSupportService.Gather([], device)), betaOptIn: true);
        TrayFlyoutStateModel flyout = TrayFlyoutStateModel.Build(Snap.At(60, onAc: true), support, hasController, 100, gateAllowed: false, canStartTopUp: false,
            canStopTopUp: false, heatSwitchOffered: false, isEditing: false, isBusy: false, turnOn: new(80, NeedsChoice: false), block: block);
        Assert.Equal(shown, flyout.ShowCheckAgain);

        var writeLock = new ChargeWriteLock(_time);
        var item = new TrayLimitItemState();
        item.Capabilities(hasController, limitAvailable: true, hasController ? LimitChangeBlock.None : block);
        if (hasController) item.StatusRead(writeLock.BeginRead(), savedStateUsable: true, firmwareLimit: 100, block: block);
        Assert.Equal((shown, shown), (item.OffersCheckAgain, item.CanCheckAgain));
        item.Writing(true);
        Assert.False(item.CanCheckAgain);
        item.Capabilities(hasController: false, limitAvailable: false);
        Assert.False(item.OffersCheckAgain);
    }

    [Fact]
    public async Task Marking_it_as_told_writes_no_laptop_and_no_other_record()
    {
        ChargeLimitController c = NewCheck();
        Assert.True((await c.SetLimitAsync(true)).Succeeded);
        int writes = Writes;
        c.MarkTopUpNoticeShown();
        Assert.Equal((writes, false), (Writes, c.LoadIntent()!.TopUpNoticeShown));
    }

    [Fact]
    public async Task Once_the_start_re_applied_check_again_never_writes_while_a_top_up_is_pending_and_the_next_start_puts_the_limit_back()
    {
        await StartTopUpThenRefuse();
        var startup = new StartupReapply();
        Assert.True((await startup.AfterCheckAsync(NewCheck()))!.TopUpUnfinished);
        Assert.True(startup.Done);

        // The laptop allows writes from now on; the user presses Check again, and the running app keeps checking.
        _driver.FailWritesWith = null;
        int before = Writes;
        ChargeLimitController c = NewCheck();
        Assert.Null(await startup.AfterCheckAsync(c));
        var monitor = new TopUpMonitor(c, _time);
        for (int i = 0; i < 5; i++)
        {
            Assert.Null(await monitor.CheckAsync(100));
            _time.Advance(TimeSpan.FromHours(1));
        }
        Assert.Equal((before, 100, true), (Writes, c.ReadState().Limit, c.EvaluateGate().Allowed));
        Assert.True(c.LoadIntent() is { TopUpActive: true, NeedsReapply: true });
        // The block is gone: the page has its cards again.
        Assert.Equal(LimitChangeBlock.None, BlockOf(c));

        // Its own rule still holds: the next start puts the proven limit back, once.
        (_, c) = await StartApp();
        Assert.Equal((before + 1, false), (Writes, c.LoadIntent()!.TopUpActive));
        Assert.NotEqual(100, c.ReadState().Limit);
    }

    [Fact]
    public async Task The_start_re_applies_once_and_only_with_a_controller()
    {
        await StartTopUpThenRefuse();
        _driver.FailWritesWith = null;
        var startup = new StartupReapply();
        int before = Writes;
        Assert.Null(await startup.AfterCheckAsync(null));
        Assert.False(startup.Done);
        Assert.NotNull(await startup.AfterCheckAsync(NewCheck()));
        Assert.Null(await startup.AfterCheckAsync(NewCheck()));
        Assert.Equal((before + 1, true), (Writes, startup.Done));
    }

    [Fact]
    public void Three_refused_reads_apart_lead_to_the_steps_and_one_good_read_ends_it()
    {
        ChargeLimitController c = NewCheck();
        _driver.FailAllWith = DeviceIoResult.ErrorAccessDenied;
        for (int i = 0; i < 20; i++) c.ReadState();
        Assert.Equal(LimitChangeBlock.None, BlockOf(c)); // one refresh, many reads
        _time.Advance(LenovoConservationBackend.RefusedReadSpacing);
        c.ReadState();
        Assert.Equal(LimitChangeBlock.None, BlockOf(c));
        _time.Advance(LenovoConservationBackend.RefusedReadSpacing);
        c.ReadState();
        Assert.Equal((WriteRefusal.ReadRefused, LimitChangeBlock.ReadRefused), (c.EvaluateGate().Refusal, BlockOf(c)));

        _driver.FailAllWith = null;
        c.ReadState();
        Assert.True(c.EvaluateGate().Allowed);
    }

    [Fact]
    public void Other_read_failures_never_count_as_refused()
    {
        ChargeLimitController c = NewCheck();
        _driver.FailAllWith = 21; // not ready, as after a wake
        for (int i = 0; i < 10; i++) { c.ReadState(); _time.Advance(TimeSpan.FromMinutes(1)); }
        Assert.Equal(LimitChangeBlock.None, BlockOf(c));
    }

    [Theory]
    [InlineData(WriteRefusal.HelperOnly, false, ChargingPageState.HelperOnly, LimitChangeBlock.HelperOnly)]
    [InlineData(WriteRefusal.HelperOnly, true, ChargingPageState.TopUpUnfinished, LimitChangeBlock.TopUpUnfinished)]
    [InlineData(WriteRefusal.ReadRefused, false, ChargingPageState.ReadRefused, LimitChangeBlock.ReadRefused)]
    public void The_page_the_flyout_and_the_menu_offer_the_steps_and_check_again(WriteRefusal refusal, bool unfinished, ChargingPageState state, LimitChangeBlock block)
    {
        var input = new ChargingPageStateInput
        {
            SupportChecked = true, Support = DeviceSupportState.Supported, HasController = true, Refusal = refusal, TopUpUnfinished = unfinished,
            LimitReadable = refusal != WriteRefusal.ReadRefused, LimitReportedOff = unfinished,
        };
        ChargingPageStateView page = ChargingPageStateModel.Resolve(input);
        Assert.Equal((state, LimitChangeBlocks.StatusKey(block)), (page.State, page.StatusKey));
        Assert.Equal((ChargingPrimaryAction.ShowMakerSteps, ChargingPrimaryAction.CheckAgain, true), (page.PrimaryAction, page.SecondaryAction, page.CanSecondaryAction));
        Assert.True(ChargingPageStateModel.IsOneSentence(page) && !page.ShowLimitCard && !page.ShowTopUpCard);

        ChargingPageStateView busy = ChargingPageStateModel.Resolve(input with { Busy = true });
        Assert.True(busy.SecondaryAction == ChargingPrimaryAction.None || (!busy.CanSecondaryAction && busy.SecondaryActionDisabledReasonKey is not null));

        Assert.True(LimitChangeBlocks.CanCheckAgain(block, hasController: true));
    }

    [Theory]
    [InlineData(DeviceSupportState.HelperOnly)]
    [InlineData(DeviceSupportState.NotReported)]
    public void A_block_the_device_check_found_has_only_the_steps(DeviceSupportState support)
    {
        ChargingPageStateView page = ChargingPageStateModel.Resolve(new ChargingPageStateInput { SupportChecked = true, Support = support, HasController = false });
        Assert.Equal((ChargingPrimaryAction.ShowMakerSteps, ChargingPrimaryAction.None), (page.PrimaryAction, page.SecondaryAction));
        Assert.False(LimitChangeBlocks.CanCheckAgain(LimitChangeBlocks.Of(support), hasController: false));
    }

    [Fact]
    public void The_texts_say_what_is_wrong_and_what_to_do()
    {
        string page = Resw("ChargeStatusTopUpUnfinished"), notice = Resw("NotifyTopUpUnfinishedTitle") + " " + Resw("NotifyTopUpUnfinishedText");
        foreach (string text in new[] { page, notice })
        {
            Assert.Contains("top-up", text, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("not finished", text, StringComparison.Ordinal);
            Assert.Contains("still off", text, StringComparison.Ordinal);
            Assert.Contains("How to set it", text, StringComparison.Ordinal);
            Assert.Contains("check again", text, StringComparison.OrdinalIgnoreCase);
        }
        Assert.Equal(("NotifyTopUpUnfinishedTitle", "NotifyTopUpUnfinishedText"),
            (LimitOffNoticeText.TitleKey(ReapplyNotice.TopUpUnfinished), LimitOffNoticeText.TextKey(ReapplyNotice.TopUpUnfinished)));
        // The welcome has neither button.
        Assert.DoesNotContain("again,", Resw(WelcomePanelStateModel.BlockTextKey(LimitChangeBlock.TopUpUnfinished)), StringComparison.Ordinal);
        Assert.DoesNotContain("check again", Resw(WelcomePanelStateModel.BlockTextKey(LimitChangeBlock.TopUpUnfinished)), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("How to set it", Resw(WelcomePanelStateModel.BlockTextKey(LimitChangeBlock.TopUpUnfinished)), StringComparison.Ordinal);
    }

    /// <summary>Exact menu paths and keys only with a source in docs\MAKER-STEPS.md; none is verified yet.</summary>
    [Theory]
    [InlineData("Dell", "MyDell")]
    [InlineData("Hp", "myHP")]
    [InlineData("Lenovo", "Lenovo Vantage")]
    [InlineData("Asus", "MyASUS")]
    [InlineData("Other", "laptop maker")]
    public void The_maker_steps_name_the_app_and_no_unverified_path(string maker, string app)
    {
        string text = Resw("MakerSteps" + maker);
        Assert.Contains(app, text, StringComparison.Ordinal);
        Assert.Contains("look for battery or charging settings", text, StringComparison.Ordinal);
        Assert.DoesNotMatch("F2|F10|BIOS|Setup|Conservation|Health Manager|Care Function| under |>", text);
    }

    /// <summary>
    /// Every button that starts a device check (also the beta switch in Settings) only starts that check. The one write that
    /// can follow it is the start's own re-apply, once per run, by the rule tested in <see cref="StartReapplyAfterCheckTests"/>.
    /// </summary>
    [Fact]
    public void Every_check_again_button_only_reads()
    {
        string Src(params string[] p) => File.ReadAllText(Path.Combine([Root, "src", "BatteryCarePortal.App", .. p]));
        foreach (string file in new[] { "ChargingPage", "OverviewPage", "HeatProtectionPage", "SettingsPage" })
        {
            Assert.Contains("await AppServices.CheckDeviceAsync();", Src("Pages", file + ".xaml.cs"), StringComparison.Ordinal);
            Assert.DoesNotContain("ReapplyAsync(", Src("Pages", file + ".xaml.cs"), StringComparison.Ordinal);
        }
        Assert.Contains("await AppServices.CheckDeviceAsync();", Src("App.xaml.cs"), StringComparison.Ordinal);
        Assert.Contains("public static Task CheckDeviceAsync() => Checks.CheckAsync();", Src("AppServices.cs"), StringComparison.Ordinal);
        Assert.Contains("App.Instance?.CheckAgain()", Src("TrayFlyoutPanel.xaml.cs"), StringComparison.Ordinal);
        Assert.Contains("Click=\"OnSecondaryAction\"", Src("Pages", "ChargingPage.xaml"), StringComparison.Ordinal);
        // The only unattended re-apply after a device check goes through the tested rule.
        Assert.DoesNotContain("ReapplyReason.Startup", Src("AppServices.cs"), StringComparison.Ordinal);
    }

    private static string Root => ChargingPageRecoveryActionsTests.RepoRoot();

    private static string Resw(string key)
    {
        string all = File.ReadAllText(Path.Combine(Root, "src", "BatteryCarePortal.App", "Strings", "en-US", "Resources.resw"));
        Match m = Regex.Match(all, "<data name=\"" + Regex.Escape(key) + "\"[^>]*><value>(.*?)</value>", RegexOptions.Singleline);
        Assert.True(m.Success, key);
        return System.Net.WebUtility.HtmlDecode(m.Groups[1].Value);
    }
}

/// <summary>A value the user did not choose is written exactly as named and never becomes their own limit.</summary>
public sealed class NamedValueIsNotOwnLimitTests : IDisposable
{
    private readonly string _folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "bcp-named-" + Guid.NewGuid().ToString("N"))).FullName;

    public void Dispose() { try { Directory.Delete(_folder, recursive: true); } catch (IOException) { } }

    private (ChargeLimitController C, TestBackend B) Laptop(ChargeLimitCapabilities? caps = null)
    {
        var b = new TestBackend(caps ?? new ChargeLimitCapabilities { Kind = ChargeLimitKind.ContinuousRange, MinLimit = 50, MaxLimit = 100 }) { Limit = 100 };
        return (new(b, new OriginalStateStore(_folder), new ChargeIntentStore(_folder), writeLock: new ChargeWriteLock()), b);
    }

    [Fact]
    public async Task Own_75_stays_when_the_welcome_turns_on_at_the_nearest_80()
    {
        (ChargeLimitController wide, _) = Laptop();
        Assert.True((await wide.SetLimitAsync(true, 75)).Succeeded);
        Assert.True((await wide.SetLimitAsync(false)).Succeeded);

        (ChargeLimitController c, TestBackend b) = Laptop(new ChargeLimitCapabilities { Kind = ChargeLimitKind.FixedValues, FixedValues = [60, 80, 100], MinLimit = 60, MaxLimit = 100 });
        (int? named, _) = WelcomePanelStateModel.LimitToOffer(c.Capabilities, c.ReadState(), c.LoadIntent());
        Assert.Equal((80, false), (named, WelcomePanelStateModel.IsSuggestion(c.Capabilities, c.ReadState(), c.LoadIntent())));
        Assert.True((await ChargeClicks.WelcomeTurnOn(c, c.IssueChange(), named)).Succeeded);
        Assert.Equal((80, 75), (b.Limit, c.LoadIntent()!.OwnLimit));
    }

    [Fact]
    public async Task Another_tools_65_is_written_and_never_becomes_the_own_limit()
    {
        (ChargeLimitController c, TestBackend b) = Laptop();
        b.Limit = 65;
        (int? named, _) = WelcomePanelStateModel.LimitToOffer(c.Capabilities, c.ReadState(), c.LoadIntent());
        Assert.Equal((65, false), (named, WelcomePanelStateModel.IsSuggestion(c.Capabilities, c.ReadState(), c.LoadIntent())));
        Assert.True((await ChargeClicks.WelcomeTurnOn(c, c.IssueChange(), named)).Succeeded);
        Assert.Equal((65, (int?)null), (b.Limit, c.LoadIntent()!.OwnLimit));
    }

    [Fact]
    public async Task The_pure_suggestion_is_the_users_choice_once_they_press_the_button_that_names_it()
    {
        (ChargeLimitController c, TestBackend b) = Laptop();
        Assert.True(WelcomePanelStateModel.IsSuggestion(c.Capabilities, c.ReadState(), c.LoadIntent()));
        Assert.True((await ChargeClicks.WelcomeTurnOn(c, c.IssueChange(), 80, suggested: true)).Succeeded);
        Assert.Equal((80, 80), (b.Limit, c.LoadIntent()!.OwnLimit));
    }

    private static ChargeValueEditModel PageOn(ChargeLimitCapabilities caps, int? hardware, int? saved)
    {
        var model = new ChargeValueEditModel();
        model.Refresh(caps, caps, hardware, saved);
        model.ChoicesBuilt();
        model.ShownOnButton();
        return model;
    }

    /// <summary>The Charging page's button: written exactly as named, and the own limit only for what the user set themselves.</summary>
    [Fact]
    public async Task The_page_button_keeps_the_own_limit_unless_the_user_set_the_value()
    {
        (ChargeLimitController c, TestBackend b) = Laptop();
        Assert.True((await c.SetLimitAsync(true, 75)).Succeeded);
        Assert.True((await c.SetLimitAsync(false)).Succeeded);
        var steps = new ChargeLimitCapabilities { Kind = ChargeLimitKind.FixedValues, FixedValues = [60, 80, 100], MinLimit = 60, MaxLimit = 100 };

        // Own 75 on a 60/80 laptop, and a limit another tool set.
        ChargeValueEditModel nearest = PageOn(steps, hardware: 100, saved: 75);
        Assert.Equal((80, false), (nearest.ButtonValue, nearest.ButtonValueIsOwnChoice));
        ChargeValueEditModel other = PageOn(c.Capabilities, hardware: 65, saved: null);
        Assert.Equal((65, false), (other.ButtonValue, other.ButtonValueIsOwnChoice));
        Assert.True((await c.SetLimitAsync(true, nearest.ButtonValue, change: c.IssueChange(), chosen: nearest.ButtonValueIsOwnChoice)).Succeeded);
        Assert.Equal((80, 75), (b.Limit, c.LoadIntent()!.OwnLimit));

        // Set on the page, or the named suggestion while no value is known at all.
        nearest.UserChose(60);
        nearest.ShownOnButton();
        Assert.Equal((60, true), (nearest.ButtonValue, nearest.ButtonValueIsOwnChoice));
        ChargeValueEditModel suggestion = PageOn(c.Capabilities, hardware: 100, saved: null);
        Assert.Equal((80, true), (suggestion.ButtonValue, suggestion.ButtonValueIsOwnChoice));
        Assert.True((await c.SetLimitAsync(true, nearest.ButtonValue, change: c.IssueChange(), chosen: nearest.ButtonValueIsOwnChoice)).Succeeded);
        Assert.Equal((60, 60), (b.Limit, c.LoadIntent()!.OwnLimit));
    }

    [Fact]
    public void The_page_button_passes_on_whether_the_user_chose_the_value()
    {
        string page = File.ReadAllText(Path.Combine(ChargingPageRecoveryActionsTests.RepoRoot(), "src", "BatteryCarePortal.App", "Pages", "ChargingPage.xaml.cs"));
        Assert.Contains("bool chosen = _valueEdit.ButtonValueIsOwnChoice;", page, StringComparison.Ordinal);
        Assert.DoesNotContain("SetLimitAsync(true, value, change: n)", page, StringComparison.Ordinal);
    }
}

public sealed class ShowOnceReadyAndPageItemTests
{
    [Fact]
    public void A_window_without_content_shows_it_once_it_is_ready_and_only_once()
    {
        bool ready = false;
        int shown = 0;
        var once = new ShowOnceReady(() => ready, () => shown++);
        once.BecameReady();
        once.Request();
        once.Request();
        Assert.Equal((0, true), (shown, once.Waiting));
        ready = true;
        once.BecameReady();
        once.BecameReady();
        Assert.Equal((1, false), (shown, once.Waiting));
        once.Request();
        Assert.Equal(2, shown);
    }

    [Fact]
    public void The_steps_without_a_window_go_to_the_main_window()
    {
        string App(string f) => File.ReadAllText(Path.Combine(ChargingPageRecoveryActionsTests.RepoRoot(), "src", "BatteryCarePortal.App", f)).ReplaceLineEndings("\n");
        Assert.Matches(@"if \(root is null\)\n\s*\{\n[^}]*App\.Instance\?\.ShowMakerSteps\(\);", App("MakerStepsDialog.cs"));
        Assert.Contains("DispatcherQueue.TryEnqueue(_makerSteps.Request)", App("MainWindow.xaml.cs"), StringComparison.Ordinal);
        Assert.Contains("_makerSteps.BecameReady()", App("MainWindow.xaml.cs"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(9, 40, true, false)]
    [InlineData(9, 40, false, true)]
    [InlineData(4, 40, true, true)]
    [InlineData(10, 40, false, false)]
    public void A_page_with_one_sentence_and_one_button_needs_only_the_minimum(int items, double median, bool oneSentence, bool tooFew) =>
        Assert.Equal(tooFew, PageItemRule.TooFew(items, median, oneSentence));
}
