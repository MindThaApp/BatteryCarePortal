using Portal.Core.Battery;
using Portal.Core.Tray;
using Xunit;

namespace Portal.Core.Tests;

/// <summary>
/// The app never writes a limit value of its own: when the laptop cannot be read, or nobody chose a value, a click that
/// names none writes nothing and asks. What cannot be read is shown as not known, with its cause and "Try again" (a read).
/// A limit that was only asked for is named as such on every surface.
/// </summary>
public sealed class ChargeValueNotKnownTests : IDisposable
{
    private static readonly ChargeLimitCapabilities Range = new() { Kind = ChargeLimitKind.ContinuousRange, MinLimit = 50, MaxLimit = 100 };
    private static readonly ChargeLimitCapabilities Fixed = new() { Kind = ChargeLimitKind.FixedValues, FixedValues = new[] { 60, 80, 100 } };
    private static readonly ChargeLimitCapabilities OnOff = new() { Kind = ChargeLimitKind.OnOffConservation, ConservationPercent = 60 };
    private static readonly DateTimeOffset At = new(2026, 12, 23, 9, 0, 0, TimeSpan.Zero);

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "bcp-value-test-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); } catch { }
    }

    private ChargeLimitController Controller(TestBackend backend) =>
        new(backend, new OriginalStateStore(_folder), new ChargeIntentStore(_folder), null, new ChargeWriteLock());

    public enum Click { Switch, Menu, PageWithoutValue, Preferred }

    private static Task<ChargeActionResult> TurnOn(ChargeLimitController c, Click click) => click switch
    {
        Click.Switch => ChargeClicks.TraySwitch(c, c.IssueChange(), on: true),
        Click.Menu => ChargeClicks.TrayMenu(c, c.IssueChange(), sawOn: false),
        Click.PageWithoutValue => c.SetLimitAsync(true, null, change: c.IssueChange()),
        _ => c.SetLimitWithPreferredValueAsync(true, c.IssueChange()),
    };

    // ---- the controller ----

    /// <summary>
    /// Red before the fix: a failed read (or a laptop without a limit) and no saved limit ended in 80, written over whatever
    /// the maker's app or the user had set.
    /// </summary>
    [Theory]
    [InlineData(Click.Switch, null)]
    [InlineData(Click.Menu, null)]
    [InlineData(Click.PageWithoutValue, null)]
    [InlineData(Click.Preferred, null)]
    [InlineData(Click.Switch, 100)]
    [InlineData(Click.Menu, 100)]
    [InlineData(Click.PageWithoutValue, 100)]
    [InlineData(Click.PageWithoutValue, 60)]
    public async Task Without_a_known_value_turning_on_writes_nothing_and_saves_nothing(Click click, int? reports)
    {
        foreach (ChargeLimitCapabilities caps in new[] { Range, Fixed })
        {
            var backend = new TestBackend(caps) { Limit = reports };
            ChargeLimitController c = Controller(backend);

            ChargeActionResult result = await TurnOn(c, click);

            Assert.Equal(ChargeActionStatus.ValueNotKnown, result.Status);
            Assert.True(result.NotAttempted);
            Assert.Equal(ChargeResultNotice.ValueNotKnown, ChargeResultNotices.For(result));
            Assert.Empty(backend.Applied);
            Assert.Null(c.LoadIntent());
        }
    }

    [Fact]
    public async Task A_read_that_throws_with_no_saved_limit_writes_nothing()
    {
        var backend = new TestBackend(Range) { ReadThrows = new IOException("device gone") };
        ChargeLimitController c = Controller(backend);
        await Assert.ThrowsAsync<IOException>(() => TurnOn(c, Click.Switch));
        Assert.Empty(backend.Applied);
        Assert.Null(c.LoadIntent());
    }

    /// <summary>The limit someone set outside the app is the known value; the app's own saved one comes first, also while the laptop cannot be read.</summary>
    [Fact]
    public async Task A_known_value_is_used_as_before()
    {
        var backend = new TestBackend(Range) { Limit = 65 };
        ChargeLimitController c = Controller(backend);
        Assert.True((await TurnOn(c, Click.Switch)).Succeeded);
        Assert.Equal(65, c.LoadIntent()!.Limit);
        Assert.True((await c.SetLimitAsync(true, 75)).Succeeded);
        backend.Limit = null;
        await TurnOn(c, Click.Menu);
        Assert.Equal(75, backend.Applied[^1].Limit);
    }

    [Fact]
    public async Task A_laptop_whose_limit_has_no_value_to_choose_still_turns_on()
    {
        var backend = new TestBackend(OnOff) { Limit = 100 };
        Assert.True((await TurnOn(Controller(backend), Click.Switch)).Succeeded);
        Assert.Equal(60, backend.Applied.Single().Limit);
    }

    // ---- the tray flyout ----

    private static readonly BatterySnapshot Battery = new() { Present = true, Percent = 80, HealthPercent = 94 };
    private static readonly DeviceSupport Supported = new() { State = DeviceSupportState.Supported, Device = new DeviceIdentity("Dell", "X", "X", "X") };

    private static TrayFlyoutStateModel Flyout(int? limit, bool gate = true, bool stop = false, bool editing = false, bool busy = false, bool usable = true) =>
        TrayFlyoutStateModel.Build(Battery, Supported, hasChargeControl: true, limit, gate, canStartTopUp: false, canStopTopUp: stop,
            heatSwitchOffered: false, editing, busy, usable);

    /// <summary>Red before the fix: a failed read was shown as "off" with a switch that could be clicked.</summary>
    [Fact]
    public void A_failed_read_shows_not_known_with_its_cause_no_switch_and_only_try_again()
    {
        TrayFlyoutStateModel m = Flyout(null);
        Assert.Equal(TrayFlyoutState.LimitUnreadable, m.State);
        Assert.Equal("ChargeStatusUnreadable", m.StatusKey);
        Assert.Equal(TrayFlyoutPrimaryAction.ReadAgain, m.PrimaryAction);
        Assert.Equal("TrayReadAgain", m.PrimaryActionLabelKey);
        Assert.True(m.ShowLimitTile);
        Assert.True(m.ShowReadAgain);
        Assert.False(m.ShowLimitSwitch);
        Assert.False(m.CanToggleLimit);
        Assert.Equal("ChargeStatusUnreadable", m.LimitDisabledReasonKey);
        Assert.False(m.ShowTopUpTile || m.CanStartTopUp || m.CanStopTopUp);
    }

    [Theory]
    [InlineData(true, false, false, false, true)]
    [InlineData(true, true, false, false, true)]
    [InlineData(true, false, true, false, true)]
    [InlineData(true, false, false, true, true)]
    [InlineData(false, false, false, false, true)]
    [InlineData(true, false, false, false, false)]
    public void No_state_offers_a_switch_while_the_limit_is_not_known(bool gate, bool stop, bool editing, bool busy, bool usable)
    {
        TrayFlyoutStateModel m = Flyout(null, gate, stop, editing, busy, usable);
        Assert.False(m.CanToggleLimit);
        Assert.False(m.ShowLimitSwitch);
        Assert.NotNull(m.LimitDisabledReasonKey);
        Assert.True(Flyout(80, gate, stop, editing, busy, usable).ShowLimitSwitch);
        Assert.False(Flyout(80, gate, stop, editing, busy, usable).ShowReadAgain);
    }

    [Fact]
    public void The_flyout_shows_the_not_known_state_and_try_again_only_reads()
    {
        string panel = App("TrayFlyoutPanel.xaml.cs");
        Assert.Contains("_readAgainButton.Click += (_, _) => AppServices.NotifyChargeChanged();", panel, StringComparison.Ordinal);
        Assert.Contains("limit is null ? Strings.Get(\"TrayValueNotKnown\")", panel, StringComparison.Ordinal);
        Assert.Contains("model.ShowLimitSwitch ? Visibility.Visible : Visibility.Collapsed", panel, StringComparison.Ordinal);
    }

    private static string App(params string[] parts) =>
        File.ReadAllText(Path.Combine([ChargingPageRecoveryActionsTests.RepoRoot(), "src", "BatteryCarePortal.App", .. parts]));

    // ---- the Charging page's value ----

    /// <summary>
    /// Red before the fix: the capabilities were stored before the page had rebuilt its list, so a rebuild that failed was
    /// never asked for again. It is asked for at every refresh until the page reports that it is done.
    /// </summary>
    [Fact]
    public void A_rebuild_counts_as_done_only_after_the_page_says_so()
    {
        var model = new ChargeValueEditModel();
        object controller = new();
        for (int i = 0; i < 3; i++) Assert.True(model.Refresh(controller, Fixed, 80, 80).RebuildChoices);
        model.ChoicesBuilt();
        Assert.False(model.Refresh(controller, Fixed, 80, 80).RebuildChoices);
        Assert.True(model.Refresh(controller, Range, 80, 80).RebuildChoices);
        model.UserChose(70);
        // The choice stays, and the control is set to it once the rebuild works.
        ChargeValueEditView again = model.Refresh(controller, Range, 80, 80);
        Assert.True(again.RebuildChoices && again.PushDisplayValue);
        Assert.Equal(70, again.DisplayValue);
    }

    /// <summary>Red before the fix: with an empty list the page had no value, and the click wrote 80 instead of the saved limit.</summary>
    [Fact]
    public void The_value_a_click_writes_never_depends_on_the_control_and_is_never_the_suggestion()
    {
        var model = new ChargeValueEditModel();
        object controller = new();
        Assert.Null(model.ValueToWrite);
        model.Refresh(controller, Fixed, 60, 60);       // the list was never built
        Assert.Equal(60, model.ValueToWrite);
        model.Refresh(controller, Range, 65, null);
        Assert.Equal(65, model.ValueToWrite);
        foreach (int? reports in new int?[] { 100, null })
        {
            Assert.Equal(80, model.Refresh(controller, Range, reports, null).DisplayValue);
            Assert.Null(model.ValueToWrite);
        }
        model.UserChose(70);
        Assert.Equal(70, model.ValueToWrite);
    }

    [Fact]
    public void The_page_writes_the_models_value_and_reports_a_rebuild_only_at_its_end()
    {
        string page = App("Pages", "ChargingPage.xaml.cs");
        Assert.Contains("private int? CurrentValue() => _valueEdit.ValueToWrite;", page, StringComparison.Ordinal);
        string configure = AccentThemeResourcesTests.Method(page, "private void ConfigureCapabilities(");
        int built = configure.IndexOf("_valueEdit.ChoicesBuilt()", StringComparison.Ordinal);
        Assert.True(built > configure.LastIndexOf("ValueCombo.", StringComparison.Ordinal));
        Assert.True(built > configure.LastIndexOf("ValueSlider.", StringComparison.Ordinal));
        Assert.True(built < configure.IndexOf("finally", StringComparison.Ordinal), "a failed rebuild must not be reported as done");
        Assert.Contains("StartNotes.Add(note);", page, StringComparison.Ordinal);
        Assert.Contains("ShowChangeBeforeReads, LogRefreshError)", page, StringComparison.Ordinal);
    }

    /// <summary>Red before the fix: an error while showing a reading was lost when another refresh followed.</summary>
    [Fact]
    public async Task An_error_that_a_newer_refresh_hides_is_logged()
    {
        var logged = new List<string>();
        var sequence = new ChargeChangeSequence(new ChargeChangeTracker(), () => null, () => 0, null, ex => logged.Add(ex.Message));
        var shown = new List<int>();
        await sequence.RefreshAsync(() => Task.FromResult(1), (_, _) =>
        {
            _ = sequence.RefreshAsync(() => Task.FromResult(2), (n, _) => shown.Add(n));
            throw new InvalidOperationException("apply");
        });
        var hang = new TaskCompletionSource<int>();
        Task first = sequence.RefreshAsync(() => hang.Task, (n, _) => shown.Add(n));
        _ = sequence.RefreshAsync(() => Task.FromResult(3), (n, _) => shown.Add(n));
        hang.SetException(new InvalidOperationException("read"));
        await first;
        Assert.Equal(new[] { "apply", "read" }, logged);
        Assert.Equal(new[] { 2, 3 }, shown);
    }

    // ---- the welcome ----

    [Fact]
    public void The_welcome_offers_a_known_value_or_a_named_suggestion_and_nothing_while_the_limit_is_not_known()
    {
        Assert.Equal((65, false), WelcomePanelStateModel.LimitToOffer(Range, new ChargeLimitState { Limit = 65 }, null));
        Assert.Equal((80, false), WelcomePanelStateModel.LimitToOffer(Range, new ChargeLimitState { Limit = 100 }, null));
        Assert.Equal((null, true), WelcomePanelStateModel.LimitToOffer(Range, new ChargeLimitState(), null));
        Assert.Equal((null, false), WelcomePanelStateModel.LimitToOffer(OnOff, new ChargeLimitState(), null));
        Assert.Equal((75, false), WelcomePanelStateModel.LimitToOffer(Range, new ChargeLimitState(), Intent(75, written: true)));

        WelcomeLimitSectionState section = WelcomePanelStateModel.Evaluate(new WelcomePanelInput(
            FirstRunLogic.For(DeviceSupportState.Supported, PowerPlanManagerStatus.None), 1, false, false, null,
            WelcomeStartupState.Disabled, HasChargeController: true, LimitUnreadable: true)).LimitSection;
        Assert.Equal(WelcomeLimitMode.LimitUnreadable, section.Mode);
        Assert.True(section.ShowUnavailablePanel);
        Assert.False(section.ShowLimitPanel || section.ShowActionButton || section.ActionButtonEnabled);
    }

    // ---- asked for, not known if written ----

    private static ChargeIntent Intent(int limit, bool written, bool needsReapply = false, bool failed = false, bool topUp = false) => new()
    {
        BackendId = "test", Managed = true, LimitOn = true, Limit = limit, NeedsReapply = needsReapply, ReapplyFailed = failed, TopUpActive = topUp,
        UpdatedUtc = At, WrittenLimit = written ? limit : null, MarkedUtc = written ? At : null,
    };

    private static ChargeStatusViewState Status(ChargeIntent intent, int? limit, ChargeActionStatus? lastReapply = null) =>
        ChargeStatusViewStateModel.Evaluate(new ChargeStatusViewInput
        {
            HasController = true, GateAllowed = true, Intent = intent, FirmwareLimit = limit, LastReapplyStatus = lastReapply,
        });

    [Theory]
    [InlineData(100)]
    [InlineData(60)]
    [InlineData(null)]
    public void A_limit_that_was_only_asked_for_is_named_as_not_known_with_one_action(int? reports)
    {
        foreach (bool needsReapply in new[] { false, true })
        {
            ChargeIntent asked = Intent(80, written: false, needsReapply);
            ChargeStatusViewState s = Status(asked, reports, ChargeActionStatus.ChangedElsewhere);
            Assert.Equal(ChargeStatusKind.WrittenNotKnown, s.Kind);
            Assert.Equal(80, s.DisplayLimit);
            Assert.Equal(ChargingNoticeKind.WrittenNotKnown, ChargingNoticeModel.KindOf(asked, reports, ChargeActionStatus.WrittenNotKnown));
        }
        Assert.Equal(ChargeStatusKind.Unreadable, TrayLimitItemState.TooltipKind(ChargeStatusKind.WrittenNotKnown, null));
        Assert.Equal(ChargeStatusKind.WrittenNotKnown, TrayLimitItemState.TooltipKind(ChargeStatusKind.WrittenNotKnown, 100));
    }

    [Fact]
    public void Every_other_cause_stays_as_before()
    {
        Assert.Equal(ChargeStatusKind.On, Status(Intent(80, written: false), 80).Kind);
        Assert.Equal(ChargingNoticeKind.None, ChargingNoticeModel.KindOf(Intent(80, written: false), 80, null));
        Assert.Equal(ChargeStatusKind.NeedsReapply, Status(Intent(80, written: true, needsReapply: true), 100).Kind);
        Assert.Equal(ChargingNoticeKind.NeedsReapply, ChargingNoticeModel.KindOf(Intent(80, written: true, needsReapply: true), 100, null));
        Assert.Equal(ChargeStatusKind.ReapplyFailed, Status(Intent(80, written: false, failed: true), 100).Kind);
        Assert.Equal(ChargingNoticeKind.ReapplyFailed, ChargingNoticeModel.KindOf(Intent(80, written: false, failed: true), 100, null));
        Assert.Equal(ChargeStatusKind.TopUp, Status(Intent(80, written: false, topUp: true), 100).Kind);
        Assert.Equal(ChargeStatusKind.Off, Status(Intent(80, written: true), 100).Kind);
        Assert.Equal(ChargingNoticeKind.ChangedElsewhere, ChargingNoticeModel.KindOf(Intent(80, written: true), 60, ChargeActionStatus.ChangedElsewhere));
        Assert.Equal(ChargingNoticeKind.None, ChargingNoticeModel.KindOf(null, 60, ChargeActionStatus.ChangedElsewhere));
    }

    /// <summary>One notification, only when the laptop says the limit is off; a laptop that cannot be read is read again instead.</summary>
    [Fact]
    public void The_user_is_told_once_when_the_limit_is_off_and_not_known_to_have_been_set()
    {
        ChargeActionResult off = new(ChargeActionStatus.WrittenNotKnown, "x", new ChargeLimitState { Limit = 100 }) { NotAttempted = true };
        Assert.True(StartupRecovery.NeedsUserNotice(off));
        Assert.False(StartupRecovery.NeedsUserNotice(off with { State = new ChargeLimitState() }));
        Assert.False(StartupRecovery.NeedsUserNotice(off with { State = new ChargeLimitState { Limit = 60 } }));
        var gate = new ReapplyNoticeGate();
        Assert.Equal(ReapplyNotice.WrittenNotKnown, gate.Next(off));
        Assert.Equal(ReapplyNotice.None, gate.Next(off));
        Assert.NotNull(LimitOffNoticeText.TitleKey(ReapplyNotice.WrittenNotKnown));
        Assert.Equal("NotifyLimitNotKnownText", LimitOffNoticeText.TextKey(ReapplyNotice.WrittenNotKnown));
    }

    /// <summary>A later reading of the tray: the matching one marks the limit written; no reading ever writes the laptop.</summary>
    [Fact]
    public async Task A_later_reading_marks_only_a_matching_limit_and_never_writes()
    {
        var backend = new TestBackend(Range) { Limit = 100 };
        var store = new ChargeIntentStore(_folder);
        ChargeLimitController c = Controller(backend);
        Assert.True((await c.SetLimitAsync(true, 80)).Succeeded);
        ChargeIntent Unproven() => c.LoadIntent()! with { WrittenLimit = null, MarkedUtc = null };
        Assert.True(store.TrySave(Unproven()));
        backend.Applied.Clear();
        ChargeIntent asked = c.LoadIntent()!;

        Assert.False(c.ConfirmFromReading(asked, 100, c.BeginRead()));
        Assert.False(c.ConfirmFromReading(asked, 60, c.BeginRead()));
        Assert.False(c.ConfirmFromReading(asked, null, c.BeginRead()));
        Assert.False(c.LoadIntent()!.IsWritten);

        // A write during the reading, or another intent saved meanwhile: the reading says nothing about it.
        ChargeReadWindow old = c.BeginRead();
        Assert.True((await c.SetLimitAsync(true, 70)).Succeeded);
        Assert.False(c.ConfirmFromReading(asked, 80, old));
        Assert.False(c.ConfirmFromReading(asked, 80, c.BeginRead()));
        Assert.Equal(70, c.LoadIntent()!.Limit);

        backend.Applied.Clear();
        Assert.True(store.TrySave(Unproven()));
        Assert.True(c.ConfirmFromReading(c.LoadIntent(), 70, c.BeginRead()));
        Assert.True(c.LoadIntent()!.IsWritten);
        Assert.Empty(backend.Applied);
    }
}
