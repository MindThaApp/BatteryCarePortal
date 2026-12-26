using System.Text.RegularExpressions;
using System.Xml.Linq;
using Portal.Core.Battery;
using Portal.Core.Services;
using Portal.Core.Tray;
using Xunit;

namespace Portal.Core.Tests;

/// <summary>
/// A check run never changes the real Start with Windows entry, the tray's Charge limit item comes back after the saved
/// state recovers, and status texts say "damaged" only for broken content and "in use" only for a locked file.
/// </summary>
public sealed class CheckRunSurfaceStateTests
{
    private static string Root => ChargingPageRecoveryActionsTests.RepoRoot();

    internal static string ReadApp(params string[] parts) => File.ReadAllText(Path.Combine([Root, "src", "BatteryCarePortal.App", .. parts]));

    // ---- (b) Start with Windows in a check run --------------------------------------------------------------------

    private static WelcomePanelState Welcome(bool checkRun, WelcomeStartupState startup = WelcomeStartupState.Disabled) =>
        WelcomePanelStateModel.Evaluate(new WelcomePanelInput(
            FirstRunLogic.For(DeviceSupportState.Supported, PowerPlanManagerStatus.None),
            StepIndex: 2, IsBusy: false, LimitApplied: false, PreferredLimit: 80,
            StartupState: startup, HasChargeController: true, CheckRun: checkRun));

    [Fact]
    public void A_check_run_disables_the_start_with_windows_switch_and_says_why()
    {
        WelcomeStartupSectionState startup = Welcome(checkRun: true).StartupSection;
        Assert.False(startup.StartupSwitchEnabled);
        Assert.True(startup.ShowStartupBlockedDetail);
        Assert.Equal("FirstRunStartupCheckRun", startup.StartupDetailResourceKey);
    }

    [Fact]
    public void A_normal_start_keeps_the_switch()
    {
        WelcomeStartupSectionState startup = Welcome(checkRun: false).StartupSection;
        Assert.True(startup.StartupSwitchEnabled);
        Assert.Null(startup.StartupDetailResourceKey);
    }

    [Fact]
    public void A_check_run_never_turns_the_startup_entry_on()
    {
        Assert.False(WelcomePanelStateModel.CanToggleStartupOn(false, true, true, WelcomeStartupState.Disabled, checkRun: true));
        Assert.True(WelcomePanelStateModel.CanToggleStartupOn(false, true, true, WelcomeStartupState.Disabled, checkRun: false));
    }

    [Fact]
    public void The_welcome_panel_never_reaches_the_startup_task_in_a_check_run()
    {
        string source = ReadApp("WelcomePanel.xaml.cs");
        foreach (Match m in Regex.Matches(source, @"StartupTask\.GetAsync\("))
        {
            int method = source.LastIndexOf("\n    private ", m.Index, StringComparison.Ordinal);
            Assert.True(method >= 0);
            Assert.Contains("AppComposition.IsCheckRun", source[method..m.Index], StringComparison.Ordinal);
        }
        Assert.Contains("CheckRun: AppComposition.IsCheckRun", source, StringComparison.Ordinal);
    }

    // ---- the tray flyout of a check run --------------------------------------------------------------------------------

    private static LaunchOptions Launch(params string[] args) => LaunchGuard.Parse(args, _ => null);

    [Fact]
    public void Only_a_check_run_on_the_simulated_battery_opens_the_tray_flyout_by_itself()
    {
        LaunchOptions check = Launch("--check-run", @"--data-root=D:\checks\run", "--open-tray-flyout");
        Assert.True(TrayFlyoutCheckMode.Opens(check, simulatedBattery: true));
        Assert.False(TrayFlyoutCheckMode.Opens(check, simulatedBattery: false));

        // A normal start, also one whose options were filled in some other way.
        Assert.False(TrayFlyoutCheckMode.Opens(Launch(), simulatedBattery: true));
        Assert.False(TrayFlyoutCheckMode.Opens(new LaunchOptions { OpenTrayFlyout = true, DataRoot = @"D:\checks\run" }, simulatedBattery: true));
        // The switch without --check-run or without its own data root.
        Assert.False(TrayFlyoutCheckMode.Opens(Launch(@"--data-root=D:\checks\run", "--open-tray-flyout"), simulatedBattery: true));
        Assert.False(TrayFlyoutCheckMode.Opens(Launch("--check-run", "--open-tray-flyout"), simulatedBattery: true));
        // Not asked for, or from a link.
        Assert.False(TrayFlyoutCheckMode.Opens(Launch("--check-run", @"--data-root=D:\checks\run"), simulatedBattery: true));
        Assert.False(TrayFlyoutCheckMode.Opens(Launch("battery-care-portal:x", "--check-run", @"--data-root=D:\checks\run", "--open-tray-flyout"), simulatedBattery: true));
    }

    [Fact]
    public void The_flyout_switch_is_a_check_run_switch_that_needs_a_data_root()
    {
        Assert.Contains("--open-tray-flyout", LaunchGuard.TestSwitches);
        LaunchOptions alone = Launch("--open-tray-flyout");
        Assert.True(alone.CheckRun);
        Assert.NotNull(LaunchGuard.Refusal(alone, packaged: true, null, @"C:\Users\someone\AppData\Local"));
    }

    [Fact]
    public void The_app_opens_the_flyout_only_through_that_rule_and_the_docs_name_it()
    {
        string app = ReadApp("App.xaml.cs");
        string open = AccentThemeResourcesTests.Method(app, "private void OpenFlyoutForCheck(");
        int rule = open.IndexOf("!TrayFlyoutCheckMode.Opens(", StringComparison.Ordinal);
        Assert.True(rule >= 0 && rule < open.IndexOf("_flyout.Toggle()", StringComparison.Ordinal));
        // The only other place is the click on the tray icon.
        Assert.Single(Regex.Matches(app, @"_flyout\.Toggle\(\)"));
        Assert.Single(Regex.Matches(app, @"_flyout\?\.Toggle\(\)"));
        Assert.Contains("--open-tray-flyout", File.ReadAllText(Path.Combine(Root, "docs", "CHECK-RUNS.md")), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("ChargeStatusWrittenNotKnown")]
    [InlineData("ChargeStatusOffNotConfirmed")]
    [InlineData("ChargeNoticeOffNotConfirmedTitle")]
    [InlineData("ChargeNoticeOffNotConfirmedText")]
    [InlineData("ChargeNoticeTurnOffNow")]
    [InlineData("ChargeNoticeTurnOffNowTip")]
    [InlineData("ChargeNoticeTurnOffNowHelp")]
    [InlineData("ChargeNoticeNotKnownTitle")]
    [InlineData("ChargeNoticeNotKnownText")]
    [InlineData("ChargeNoticeTurnOnAgain")]
    [InlineData("ChargeNoticeTurnOnAgainTip")]
    [InlineData("ChargeNoticeTurnOnAgainHelp")]
    [InlineData("NotifyLimitNotKnownText")]
    [InlineData("ChargeResultValueNotKnown")]
    [InlineData("ChargeResultHelperExpired")]
    [InlineData("ChargeStatusHelperOnly")]
    [InlineData("ChargeStatusNotReported")]
    [InlineData("ChargeStatusReadRefused")]
    [InlineData("ChargeStatusTopUpUnfinished")]
    [InlineData("WelcomeTopUpUnfinished")]
    [InlineData("NotifyTopUpUnfinishedTitle")]
    [InlineData("NotifyTopUpUnfinishedText")]
    [InlineData("ChargeActionMakerSteps")]
    [InlineData("ChargeActionMakerStepsTip")]
    [InlineData("TrayMenuMakerSteps")]
    [InlineData("MakerStepsTitle")]
    [InlineData("MakerStepsClose")]
    [InlineData("MakerStepsDell")]
    [InlineData("MakerStepsHp")]
    [InlineData("MakerStepsLenovo")]
    [InlineData("MakerStepsAsus")]
    [InlineData("MakerStepsOther")]
    [InlineData("SupportStateHelperOnly")]
    [InlineData("SupportStateNotReported")]
    [InlineData("FirstRunActionUseMakerApp")]
    [InlineData("FirstRunActionLimitNotReported")]
    [InlineData("TrayReadAgain")]
    [InlineData("TrayValueNotKnown")]
    [InlineData("FirstRunLimitTurnOnAt")]
    [InlineData("WelcomeLimitUnreadable")]
    [InlineData("ChargeActionReadAgainTip")]
    public void Not_known_texts_exist(string key) => Assert.NotEmpty(Resw(key));

    // ---- (c) tray Charge limit item ---------------------------------------------------------------------------------

    [Fact]
    public void Tray_limit_item_is_enabled_again_when_the_saved_state_recovers()
    {
        var writeLock = new ChargeWriteLock();
        var item = new TrayLimitItemState();
        item.Capabilities(hasController: true, limitAvailable: true);
        Assert.False(item.StatusRead(writeLock.BeginRead(), savedStateUsable: false, firmwareLimit: 80));
        // Recovery alone (no battery or support change) enables it again.
        Assert.True(item.StatusRead(writeLock.BeginRead(), savedStateUsable: true, firmwareLimit: 80));
    }

    [Theory]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    public void Tray_limit_item_stays_disabled_while_any_cause_remains(bool usable, bool hasController, bool available)
    {
        var item = new TrayLimitItemState();
        item.Capabilities(hasController, available);
        Assert.False(item.StatusRead(new ChargeWriteLock().BeginRead(), usable, firmwareLimit: 80));
        Assert.False(item.IsEnabled);
    }

    [Fact]
    public void The_tray_sets_the_item_from_the_state_after_every_read()
    {
        string source = ReadApp("App.xaml.cs");
        Assert.DoesNotContain("_limitItem.IsEnabled = false", source, StringComparison.Ordinal);
        Assert.Contains("_limitItemState.StatusRead(", source, StringComparison.Ordinal);
        Assert.Contains("_limitItemState.Capabilities(", source, StringComparison.Ordinal);
    }

    // ---- (B) damaged versus in use -----------------------------------------------------------------------------------

    private static string Resw(string key)
    {
        string path = Path.Combine(Root, "src", "BatteryCarePortal.App", "Strings", "en-US", "Resources.resw");
        string? value = XDocument.Load(path).Root!.Elements("data").FirstOrDefault(d => (string?)d.Attribute("name") == key)?.Element("value")?.Value;
        Assert.False(string.IsNullOrWhiteSpace(value), $"Missing resource {key}");
        return value!;
    }

    [Theory]
    [InlineData("ChargeStatusStateFileUnusable")]
    [InlineData("ChargeResetText.Text")]
    public void Damaged_content_says_damaged_never_cannot_be_read(string key)
    {
        string text = Resw(key);
        Assert.Contains("damaged", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("can't be read", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("cannot be read", text, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("ChargeStatusStateFileLocked")]
    [InlineData("NotifyStateFileLockedText")]
    public void A_locked_file_says_in_use_never_damaged(string key)
    {
        string text = Resw(key);
        Assert.Contains("using", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("damaged", text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Check_run_docs_and_the_status_text_agree_on_damaged()
    {
        string doc = File.ReadAllText(Path.Combine(Root, "docs", "CHECK-RUNS.md"));
        Assert.Contains("damaged", doc, StringComparison.Ordinal);
        Assert.Contains("damaged", Resw("ChargeStatusStateFileUnusable"), StringComparison.Ordinal);
    }

    [Fact]
    public void New_status_keys_exist()
    {
        Assert.Contains("Restore", Resw("ChargeStatusStateFileNewerRestore"), StringComparison.Ordinal);
        Assert.Contains("check run", Resw("FirstRunStartupCheckRun"), StringComparison.OrdinalIgnoreCase);
    }

}
