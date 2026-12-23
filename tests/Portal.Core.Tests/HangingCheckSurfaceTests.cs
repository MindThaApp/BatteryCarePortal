using Portal.Core.Battery;
using Portal.Core.Services;
using Portal.Core.Tray;
using Xunit;

namespace Portal.Core.Tests;

/// <summary>
/// While a device check has not answered, no other check can start: every surface says so, keeps no "Check again" that does
/// nothing, and is as before once the check ends.
/// </summary>
public class HangingCheckSurfaceTests
{
    private const string Hangs = "ChargeStatusCheckNotAnswered";

    private static readonly DeviceSupport?[] Supports =
        [null, .. Enum.GetValues<DeviceSupportState>().Select(s => new DeviceSupport { State = s })];

    [Fact]
    public void Overview_names_the_hanging_check_and_check_again_is_off_with_that_reason()
    {
        foreach (DeviceSupport? support in Supports)
        foreach (bool busy in new[] { false, true })
        {
            OverviewPageStateModel model = OverviewPageStateModel.Build(Snap.At(60, onAc: true), support, null, busy, checkNotAnswered: true);
            Assert.Equal((OverviewPageState.CheckNotAnswered, Hangs), (model.State, model.SentenceKey));
            Assert.NotEqual("SupportChecking", model.StatusKey);
            Assert.Equal((false, Hangs), (model.CanCheckAgain, model.CheckAgainDisabledReasonKey));
            Assert.Equal((OverviewPrimaryAction.ShowMakerSteps, true), (model.PrimaryAction, model.CanRunPrimaryAction));
            Assert.False(model.ShowLimitText || model.ShowLimitSentence);
        }
        DeviceSupport supported = new() { State = DeviceSupportState.Supported };
        Assert.Equal(OverviewPageState.Supported, OverviewPageStateModel.Build(Snap.At(60, onAc: true), supported, null).State);
    }

    /// <summary>The report reads the laptop too, which may hang like the check.</summary>
    [Fact]
    public void Overview_offers_no_report_while_the_check_hangs()
    {
        foreach (DeviceSupport? support in Supports)
        foreach (bool busy in new[] { false, true })
        {
            OverviewPageStateModel model = OverviewPageStateModel.Build(Snap.At(60, onAc: true), support, null, busy, checkNotAnswered: true);
            Assert.Equal((false, Hangs, false, Hangs),
                (model.CanCopyReport, model.CopyReportDisabledReasonKey, model.CanSaveReport, model.SaveReportDisabledReasonKey));
        }
    }

    [Fact]
    public void Overview_keeps_the_no_battery_state_while_the_check_hangs()
    {
        BatterySnapshot none = Snap.At(60, onAc: true) with { Present = false };
        foreach (DeviceSupport? support in new DeviceSupport?[] { null, new DeviceSupport { State = DeviceSupportState.NoBattery } })
        {
            OverviewPageStateModel model = OverviewPageStateModel.Build(none, support, null, false, checkNotAnswered: true);
            Assert.Equal((OverviewPageState.NoBattery, "SupportStateNoBattery"), (model.State, model.StatusKey));
            // Nothing that would do nothing, or hang, is on; each says why.
            Assert.Equal((false, Hangs), (model.CanRunPrimaryAction, model.PrimaryActionDisabledReasonKey));
            Assert.Equal((false, Hangs), (model.CanCheckAgain, model.CheckAgainDisabledReasonKey));
            Assert.Equal((false, false), (model.CanCopyReport, model.CanSaveReport));
        }
    }

    [Fact]
    public void Heat_protection_keeps_no_check_again_that_does_nothing()
    {
        var heat = new HeatProtectionSettings();
        BatterySnapshot none = Snap.At(60, onAc: true) with { Present = false };
        HeatProtectionPageStateModel model = HeatProtectionPageStateModel.Build(none, heat, null, false, checkNotAnswered: true);
        Assert.Equal((Hangs, false, Hangs), (model.StatusKey, model.CanRunPrimaryAction, model.PrimaryActionDisabledReasonKey));

        HeatProtectionPageStateModel pending = HeatProtectionPageStateModel.Build(Snap.At(60, onAc: true) with { TemperatureC = 30 }, heat, null, true, checkNotAnswered: true);
        Assert.Equal((Hangs, Hangs), (pending.StatusKey, pending.EndTopUpDisabledReasonKey));

        Assert.True(HeatProtectionPageStateModel.Build(none, heat, null).CanRunPrimaryAction);
    }

    [Fact]
    public void Settings_keeps_the_beta_switch_off_until_the_check_ends()
    {
        foreach (bool busy in new[] { false, true })
        foreach (bool optIn in new[] { false, true })
        {
            SettingsPageStateModel model = SettingsPageStateModel.Build(LimitChangeBlock.None, busy, true, optIn, false, false, null, null, checkNotAnswered: true);
            Assert.Equal((false, Hangs), (model.CanToggleBeta, model.BetaDisabledReasonKey));
            Assert.Equal((Hangs, true), (model.StatusKey, model.ShowStatusBanner));
            // Nothing else on the page needs the laptop.
            Assert.True(model.CanEditAppearance && model.CanEditNotifications && model.CanEditCrashReporting);
        }
        Assert.True(SettingsPageStateModel.Build(LimitChangeBlock.None, false, true, false, false, false, null, null).CanToggleBeta);
    }

    [Theory]
    [InlineData(CrashNoticeKind.OffNotSaved, CrashNoticeAction.TryAgain)]
    [InlineData(CrashNoticeKind.Damaged, CrashNoticeAction.KeepOff)]
    [InlineData(CrashNoticeKind.Locked, CrashNoticeAction.None)]
    public void A_crash_report_notice_keeps_its_line_and_button_while_the_check_hangs(CrashNoticeKind kind, CrashNoticeAction action)
    {
        var notice = new CrashChoiceNotice(kind, "Notice", action);
        SettingsPageStateModel alone = SettingsPageStateModel.Build(LimitChangeBlock.None, false, true, false, false, false, null, null, crash: notice);
        SettingsPageStateModel model = SettingsPageStateModel.Build(LimitChangeBlock.None, false, true, false, false, false, null, null, checkNotAnswered: true, crash: notice);

        Assert.True(model.IsCrashNotice);
        Assert.Equal(("Notice", alone.PrimaryAction, alone.CanRunPrimaryAction), (model.StatusKey, model.PrimaryAction, model.CanRunPrimaryAction));
        Assert.Equal((false, Hangs), (model.CanToggleBeta, model.BetaDisabledReasonKey));
    }

    [Fact]
    public void The_tray_menu_turns_check_again_and_the_limit_item_off_until_the_check_ends()
    {
        var item = new TrayLimitItemState();
        item.Capabilities(hasController: true, limitAvailable: true);
        ChargeReadWindow read = new ChargeWriteLock().BeginRead();
        Assert.True(item.StatusRead(read, savedStateUsable: true, firmwareLimit: 80));
        Assert.False(item.CheckAnswer(notAnswered: true));
        Assert.Equal(Hangs, item.StatusKey);
        Assert.True(item.CheckAnswer(notAnswered: false));
        Assert.Null(item.StatusKey);

        item.StatusRead(read, true, 80, block: LimitChangeBlock.ReadRefused);
        Assert.True(item.CanCheckAgain);
        item.CheckAnswer(true);
        Assert.Equal((true, false), (item.OffersCheckAgain, item.CanCheckAgain));
    }

    [Fact]
    public void The_flyout_names_the_hanging_check_and_offers_only_the_makers_steps()
    {
        foreach (DeviceSupport? support in Supports)
        {
            TrayFlyoutStateModel model = TrayFlyoutStateModel.Build(Snap.At(60, onAc: true), support, false, null, false, false, false, false, checkNotAnswered: true);
            Assert.Equal((Hangs, TrayFlyoutPrimaryAction.ShowMakerSteps), (model.StatusKey, model.PrimaryAction));
            Assert.Equal((true, false, false, false), (model.ShowLimitTile, model.ShowLimitSwitch, model.ShowCheckAgain, model.CanStartTopUp));
            Assert.Equal(Hangs, model.LimitDisabledReasonKey);
        }
    }

    [Theory]
    [InlineData("SupportCheckAgain.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.HelpText")]
    [InlineData("OverviewActionCheckAgainHelp")]
    [InlineData("ChargeActionCheckAgainTip")]
    public void Check_again_is_not_called_read_only(string key)
    {
        string path = Path.Combine(ChargingPageRecoveryActionsTests.RepoRoot(), "src", "BatteryCarePortal.App", "Strings", "en-US", "Resources.resw");
        string value = System.Xml.Linq.XDocument.Load(path).Root!.Elements("data").Single(d => (string?)d.Attribute("name") == key).Element("value")!.Value;
        Assert.DoesNotContain("read-only", value, StringComparison.OrdinalIgnoreCase);
    }
}
