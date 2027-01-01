using Portal.Core.Battery;
using Portal.Core.Localization;
using Xunit;

namespace Portal.Core.Tests;

/// <summary>Something that could not be read, saved or opened is never shown as "nothing there", and never without a word.</summary>
public sealed class HonestReadErrorTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "bcp-read-errors-" + Guid.NewGuid().ToString("N"));
    private static readonly DateTimeOffset Now = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);

    public HonestReadErrorTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); } catch (Exception) { }
    }

    private BatteryHistoryLogger Logger() => new(_folder, new ManualTimeProvider(Now));

    private string DayFile(BatteryHistoryLogger logger, string day)
    {
        Directory.CreateDirectory(logger.Folder);
        return Path.Combine(logger.Folder, day + ".jsonl");
    }

    private static string Line(DateTimeOffset at) => $"{{\"t\":{at.ToUnixTimeSeconds()},\"p\":70}}\n";

    // ---- the recorded history ----

    [Fact]
    public void Nothing_recorded_is_not_a_read_error()
    {
        BatteryHistoryLogger logger = Logger();
        HistoryReading<BatteryHistoryEntry> samples = logger.ReadChecked(Now.AddDays(-7), Now);
        Assert.Empty(samples.Items);
        Assert.False(samples.Unread);
        Assert.False(logger.ReadHealthTrendChecked().Unread);
    }

    [Fact]
    public void A_day_file_in_use_is_told_and_the_other_days_are_still_read()
    {
        BatteryHistoryLogger logger = Logger();
        File.WriteAllText(DayFile(logger, "2026-12-19"), Line(Now.AddDays(-1)));
        string today = DayFile(logger, "2026-12-20");
        File.WriteAllText(today, Line(Now.AddHours(-1)));
        using (new FileStream(today, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            HistoryReading<BatteryHistoryEntry> read = logger.ReadChecked(Now.AddDays(-2), Now);
            Assert.Single(read.Items);
            Assert.True(read.Unread);
        }
        HistoryReading<BatteryHistoryEntry> after = logger.ReadChecked(Now.AddDays(-2), Now);
        Assert.Equal(2, after.Items.Count);
        Assert.False(after.Unread);
    }

    [Fact]
    public void One_corrupt_line_is_skipped_but_a_file_without_a_good_line_is_told()
    {
        BatteryHistoryLogger logger = Logger();
        string file = DayFile(logger, "2026-12-20");
        File.WriteAllText(file, "{\"t\":17\n" + Line(Now.AddHours(-1)));
        HistoryReading<BatteryHistoryEntry> read = logger.ReadChecked(Now.AddDays(-1), Now);
        Assert.Single(read.Items);
        Assert.False(read.Unread);

        File.WriteAllText(file, "\0\0\0\0\nnull\n");
        read = logger.ReadChecked(Now.AddDays(-1), Now);
        Assert.Empty(read.Items);
        Assert.True(read.Unread);

        File.WriteAllText(file, "\n");
        Assert.False(logger.ReadChecked(Now.AddDays(-1), Now).Unread);
    }

    /// <summary>A good line outside the asked time is a good line.</summary>
    [Fact]
    public void Samples_outside_the_asked_time_are_no_read_error()
    {
        BatteryHistoryLogger logger = Logger();
        File.WriteAllText(DayFile(logger, "2026-12-20"), Line(Now.AddHours(-10)));
        HistoryReading<BatteryHistoryEntry> read = logger.ReadChecked(Now.AddHours(-1), Now);
        Assert.Empty(read.Items);
        Assert.False(read.Unread);
    }

    [Theory]
    [InlineData("{not json")]
    [InlineData("null")]
    [InlineData("")]
    public void A_damaged_health_file_is_told_and_left_as_it_is(string content)
    {
        BatteryHistoryLogger logger = Logger();
        Directory.CreateDirectory(logger.Folder);
        string file = Path.Combine(logger.Folder, "health-trend.json");
        File.WriteAllText(file, content);
        HistoryReading<BatteryHealthPoint> read = logger.ReadHealthTrendChecked();
        Assert.Empty(read.Items);
        Assert.True(read.Unread);
        Assert.Equal(content, File.ReadAllText(file));
    }

    [Fact]
    public void A_health_file_in_use_is_told()
    {
        BatteryHistoryLogger logger = Logger();
        Directory.CreateDirectory(logger.Folder);
        string file = Path.Combine(logger.Folder, "health-trend.json");
        File.WriteAllText(file, "[]");
        Assert.False(logger.ReadHealthTrendChecked().Unread);
        using var held = new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.True(logger.ReadHealthTrendChecked().Unread);
    }

    // ---- the History page ----

    [Fact]
    public void A_card_without_a_value_says_nothing_recorded_only_when_all_was_read()
    {
        Assert.Equal("HistoryNoData", HistoryPageStateModel.SamplesEmptyKey(unread: false));
        Assert.Equal("HistoryStateReadError", HistoryPageStateModel.SamplesEmptyKey(unread: true));
    }


    [Fact]
    public void History_with_a_part_not_read_shows_the_rest_says_so_and_offers_try_again()
    {
        HistoryPageStateModel m = HistoryPageStateModel.Build(HistoryRange.Week, 3, isLoading: false, readFailed: false, isSimulatedEntries: false,
            isSimulatedHealth: false, levelHasData: true, wattsHasData: true, healthHasData: true, startedInsideWindow: true, firstSampleTime: Now, partUnread: true);
        Assert.Equal(HistoryPageState.PartUnread, m.State);
        Assert.Equal("HistoryStatePartUnread", m.StatusKey);
        Assert.Equal(HistoryPrimaryAction.RetryLoad, m.PrimaryAction);
        Assert.Equal("HistoryActionRetry", m.PrimaryActionLabelKey);
        Assert.True(m.ShowCards);
        Assert.True(m.CanChangeRange);
        Assert.True(m.CanToggleLevelTable && m.CanToggleWattsTable && m.CanToggleHealthTable);
    }

    [Fact]
    public void The_health_card_tells_not_recorded_from_not_readable()
    {
        Assert.Equal("HistoryNoHealth", HistoryPageStateModel.HealthEmptyKey(unread: false));
        Assert.Equal("HistoryHealthUnreadable", HistoryPageStateModel.HealthEmptyKey(unread: true));
    }

    // ---- today ----

    [Theory]
    [InlineData(0, false, TodayLogState.Quiet)]
    [InlineData(3, false, TodayLogState.Events)]
    [InlineData(0, true, TodayLogState.Unread)]
    [InlineData(3, true, TodayLogState.PartUnread)]
    public void Today_is_quiet_only_when_everything_was_read(int events, bool unread, TodayLogState state) =>
        Assert.Equal(state, TodayLog.StateOf(events, unread));

    // ---- Power Plan Manager ----

    [Fact]
    public void A_failed_check_for_power_plan_manager_is_not_shown_as_not_installed()
    {
        PowerPlanManagerLaunch unknown = PowerPlanManagerLink.Resolve(null);
        Assert.True(unknown.Unknown);
        Assert.False(PowerPlanManagerLink.Resolve(Array.Empty<string>()).Unknown);

        OverviewPageStateModel m = OverviewPageStateModel.Build(new BatterySnapshot { Present = true, Percent = 80 }, null, unknown);
        Assert.Equal(OverviewPpmState.Unknown, m.PpmState);
        Assert.Equal("OverviewPpmUnknown", m.PpmStatusKey);
        Assert.True(m.ShowPpmRetry);
        Assert.False(m.ShowPpmOpen || m.ShowPpmGet);
        Assert.False(OverviewPageStateModel.Build(new BatterySnapshot { Present = true }, null, null).ShowPpmRetry);
    }

    // ---- a charge change that ended in an error ----

    private static readonly ChargeLimitCapabilities Range = new() { Kind = ChargeLimitKind.ContinuousRange, MinLimit = 50, MaxLimit = 100 };

    [Fact]
    public async Task An_error_before_the_write_says_not_changed_and_one_during_it_says_may_have_changed()
    {
        var backend = new TestBackend(Range) { ReadThrows = new IOException("device gone") };
        var c = new ChargeLimitController(backend, new OriginalStateStore(_folder), new ChargeIntentStore(_folder), null, new ChargeWriteLock());
        IOException before = await Assert.ThrowsAsync<IOException>(() => c.SetLimitWithPreferredValueAsync(true, c.IssueChange()));
        Assert.Empty(backend.Applied);
        Assert.Equal(ChargeResultNotice.NotChanged, ChargeResultNotices.For(before));

        backend.ReadThrows = null;
        backend.WriteThrows = new IOException("write failed");
        IOException during = await Assert.ThrowsAsync<IOException>(() => c.SetLimitAsync(true, 80));
        Assert.Single(backend.Applied);
        Assert.Equal(ChargeResultNotice.MayHaveChanged, ChargeResultNotices.For(during));
    }

    [Fact]
    public async Task A_top_up_that_fails_on_a_read_says_not_changed()
    {
        var backend = new TestBackend(Range);
        var c = new ChargeLimitController(backend, new OriginalStateStore(_folder), new ChargeIntentStore(_folder), null, new ChargeWriteLock());
        Assert.True((await c.SetLimitAsync(true, 80)).Succeeded);
        backend.ReadThrows = new IOException("device gone");
        IOException error = await Assert.ThrowsAsync<IOException>(() => c.StartTopUpAsync(TimeSpan.FromHours(1)));
        Assert.Single(backend.Applied);
        Assert.Equal(ChargeResultNotice.NotChanged, ChargeResultNotices.For(error));
    }

    // ---- the pages use them ----

    private static string App(params string[] parts) =>
        File.ReadAllText(Path.Combine([ChargingPageRecoveryActionsTests.RepoRoot(), "src", "BatteryCarePortal.App", .. parts]));

    [Fact]
    public void Pages_do_not_drop_a_failed_refresh_or_save()
    {
        foreach (string page in new[] { "HeatProtectionPage", "PowerFlowPage", "OverviewPage" })
            Assert.DoesNotMatch(@"catch \(Exception\) \{ \}", App("Pages", page + ".xaml.cs"));
        string heat = App("Pages", "HeatProtectionPage.xaml.cs");
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(heat, @"ShowSaveError\(outcome\.Error\)").Count);
        Assert.Contains("ErrorCopy.Attach(ErrorInfo)", heat, StringComparison.Ordinal);
        Assert.Contains("ErrorCopy.Attach(ErrorInfo)", App("Pages", "PowerFlowPage.xaml.cs"), StringComparison.Ordinal);
        Assert.Matches(@"<InfoBar\s+[^>]*x:Name=""ErrorInfo""[^>]*AutomationProperties\.LiveSetting=""Assertive""", App("Pages", "HeatProtectionPage.xaml"));
        Assert.Matches(@"<InfoBar\s+[^>]*x:Name=""ErrorInfo""[^>]*AutomationProperties\.LiveSetting=""Assertive""", App("Pages", "PowerFlowPage.xaml"));
    }

    /// <summary>Windows answers false, without an error, when it can't open an address.</summary>
    [Theory]
    [InlineData("Pages", "SettingsPage.xaml.cs")]
    [InlineData("Pages", "OverviewPage.xaml.cs")]
    [InlineData("Pages", "ChargingPage.xaml.cs")]
    [InlineData("", "WelcomePanel.xaml.cs")]
    public void The_answer_of_every_opened_link_is_looked_at(string folder, string file) =>
        Assert.DoesNotMatch(@"(?m)(^|\{)\s*await Windows\.System\.Launcher\.LaunchUriAsync", App(folder, file));

    [Fact]
    public void The_language_sheet_knows_a_newer_settings_file_and_beta_says_why_it_was_not_saved()
    {
        var store = new BatterySettingsStore(_folder);
        string newerJson = $"{{\"Version\":{AtomicJsonFile.SupportedVersion + 1},\"Language\":\"en-US\"}}";
        File.WriteAllText(store.Path, newerJson);
        byte[] before = File.ReadAllBytes(store.Path);

        _ = store.Load(out CrashChoiceRead read);
        Assert.Equal(AtomicJsonFile.ReadStatus.Newer, read.File);

        LanguageSheetState sheet = LanguageSheetState.Evaluate(new LanguageSheetInput("en-US", "fr-FR", "en-US", read.File == AtomicJsonFile.ReadStatus.Newer));
        Assert.Equal(LanguageSheetKind.Blocked, sheet.Kind);
        Assert.False(sheet.ApplyEnabled);
        Assert.Equal("Language_Sheet_Blocked", sheet.StatusKey);

        StateFileProtectedException ex = Assert.Throws<StateFileProtectedException>(() => store.Update(s => s.Language = "fr-FR"));
        Assert.Equal(AtomicJsonFile.ReadStatus.Newer, ex.Status);
        Assert.Equal(before, File.ReadAllBytes(store.Path));

        SettingsPageStateModel blockedBeta = SettingsPageStateModel.Build(
            LimitChangeBlock.None, isBusy: false, isDefaultAppearance: true, betaOptIn: false, betaActive: false,
            hasSavedOriginals: false, loadError: null, saveError: null, checkNotAnswered: true);
        Assert.False(blockedBeta.CanToggleBeta);
        Assert.Equal("ChargeStatusCheckNotAnswered", blockedBeta.BetaDisabledReasonKey);
        Assert.Equal("ChargeStatusCheckNotAnswered", blockedBeta.StatusKey);

        SettingsPageStateModel saveErrorBeta = SettingsPageStateModel.Build(
            LimitChangeBlock.None, isBusy: false, isDefaultAppearance: true, betaOptIn: false, betaActive: false,
            hasSavedOriginals: false, loadError: null, saveError: "check unanswered", checkNotAnswered: true);
        Assert.False(saveErrorBeta.CanToggleBeta);
        Assert.Equal("ChargeStatusCheckNotAnswered", saveErrorBeta.BetaDisabledReasonKey);
        Assert.Equal("check unanswered", saveErrorBeta.ErrorDetail);
    }

    [Fact]
    public void The_settings_page_passes_on_a_newer_file_and_an_unanswered_check()
    {
        string settings = App("Pages", "SettingsPage.xaml.cs");
        Assert.DoesNotContain("userTag, false)", settings, StringComparison.Ordinal);
        Assert.Contains("_settingsNewer = read.File == AtomicJsonFile.ReadStatus.Newer;", settings, StringComparison.Ordinal);
        Assert.Contains("_saveError = Strings.Get(\"ChargeStatusCheckNotAnswered\");", settings, StringComparison.Ordinal);
    }
}
