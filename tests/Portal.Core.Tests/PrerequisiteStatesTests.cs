using Portal.Core.Battery;
using Portal.Core.Tray;
using Xunit;

namespace Portal.Core.Tests;

/// <summary>
/// Cross-screen prerequisite-state invariants: every enum state across the app's prerequisite state models has a
/// non-empty honest status key, and every state that offers a fixing action supplies its label and help keys.
/// </summary>
public sealed class PrerequisiteStatesTests
{
    private static readonly BatterySnapshot PresentBattery = new() { Present = true, Percent = 80, HealthPercent = 95 };
    private static readonly BatterySnapshot AbsentBattery = new() { Present = false };
    private static readonly DeviceIdentity SampleDevice = new("Lenovo", "ThinkPad T14", "ThinkPad", "20W0");
    private static readonly PowerPlanManagerLaunch PpmInstalled = new("powerplanmanager:", "Family!PowerPlanTray", PowerPlanManagerLink.StoreUri);
    private static readonly PowerPlanManagerLaunch PpmMissing = new(null, null, PowerPlanManagerLink.StoreUri);
    private static readonly PowerPlanManagerLaunch PpmUnknown = new(null, null, PowerPlanManagerLink.StoreUri, Unknown: true);

    private static BackendProbe MakeProbe(bool verified, bool detected, bool probed, int? limit = 80, bool beta = false,
        LimitChangeBlock block = LimitChangeBlock.None, OneStepCause cause = OneStepCause.CheckIncomplete) =>
        new("test", "Test Backend", verified, detected, probed,
            new ChargeLimitCapabilities { Kind = ChargeLimitKind.ContinuousRange },
            limit, beta, block, cause);

    [Fact]
    public void Overview_CoversAllEnumStatesWithDistinctStatusKeysAndActionMetadata()
    {
        OverviewPageStateModel[] models =
        [
            OverviewPageStateModel.Build(AbsentBattery, support: null, ppm: PpmMissing),
            OverviewPageStateModel.Build(PresentBattery, support: null, ppm: null),
            OverviewPageStateModel.Build(PresentBattery, new DeviceSupport { State = DeviceSupportState.Supported, Device = SampleDevice, Backend = MakeProbe(true, true, true) }, PpmInstalled),
            OverviewPageStateModel.Build(PresentBattery, new DeviceSupport { State = DeviceSupportState.OnTestList, Device = SampleDevice, BetaOptIn = true, Backend = MakeProbe(false, true, true, beta: true) }, PpmInstalled),
            OverviewPageStateModel.Build(PresentBattery, new DeviceSupport { State = DeviceSupportState.OnTestList, Device = SampleDevice }, PpmMissing),
            OverviewPageStateModel.Build(PresentBattery, new DeviceSupport { State = DeviceSupportState.OneStepMissing, Device = SampleDevice, DriverCause = OneStepCause.DriverMissing }, PpmMissing),
            OverviewPageStateModel.Build(PresentBattery, new DeviceSupport { State = DeviceSupportState.MonitorMode, Device = SampleDevice }, PpmMissing),
            OverviewPageStateModel.Build(PresentBattery, new DeviceSupport { State = DeviceSupportState.HelperOnly, Device = SampleDevice, BlockedBy = MakeProbe(true, false, true, block: LimitChangeBlock.HelperOnly) }, PpmMissing),
            OverviewPageStateModel.Build(PresentBattery, new DeviceSupport { State = DeviceSupportState.Supported, Device = SampleDevice, Backend = MakeProbe(true, true, true) }, PpmUnknown, checkNotAnswered: true),
        ];

        Assert.Equal(Enum.GetValues<OverviewPageState>().Length, models.Select(m => m.State).Distinct().Count());
        Assert.Equal(models.Length, models.Select(m => m.StatusKey).Distinct(StringComparer.Ordinal).Count());

        foreach (OverviewPageStateModel model in models)
        {
            Assert.False(string.IsNullOrWhiteSpace(model.StatusKey));
            Assert.False(string.IsNullOrWhiteSpace(model.SentenceKey));
            if (model.PrimaryAction != OverviewPrimaryAction.None)
            {
                Assert.False(string.IsNullOrWhiteSpace(model.PrimaryActionLabelKey));
                Assert.False(string.IsNullOrWhiteSpace(model.PrimaryActionHelpKey));
            }
        }
    }

    [Fact]
    public void Overview_OneStepMissingCauses_HaveDistinctHonestTextAndOfferCheckAgain()
    {
        OverviewPageStateModel missing = OverviewPageStateModel.Build(
            PresentBattery,
            new DeviceSupport { State = DeviceSupportState.OneStepMissing, Device = SampleDevice, DriverCause = OneStepCause.DriverMissing },
            PpmMissing);
        OverviewPageStateModel notAnswering = OverviewPageStateModel.Build(
            PresentBattery,
            new DeviceSupport { State = DeviceSupportState.OneStepMissing, Device = SampleDevice, DriverCause = OneStepCause.DriverNotAnswering },
            PpmMissing);
        OverviewPageStateModel incomplete = OverviewPageStateModel.Build(
            PresentBattery,
            new DeviceSupport { State = DeviceSupportState.OneStepMissing, Device = SampleDevice, DriverCause = OneStepCause.CheckIncomplete },
            PpmMissing);

        Assert.Equal(3, new[] { missing.StatusKey, notAnswering.StatusKey, incomplete.StatusKey }.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(3, new[] { missing.SentenceKey, notAnswering.SentenceKey, incomplete.SentenceKey }.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(OverviewPrimaryAction.CheckAgain, missing.PrimaryAction);
        Assert.Equal(OverviewPrimaryAction.CheckAgain, notAnswering.PrimaryAction);
        Assert.Equal(OverviewPrimaryAction.CheckAgain, incomplete.PrimaryAction);
    }

    [Fact]
    public void Overview_CheckNotAnswered_OffersMakerStepsAndDisablesLaptopReads()
    {
        OverviewPageStateModel model = OverviewPageStateModel.Build(
            PresentBattery,
            new DeviceSupport { State = DeviceSupportState.Supported, Device = SampleDevice, Backend = MakeProbe(true, true, true) },
            PpmInstalled,
            checkNotAnswered: true);

        Assert.Equal(OverviewPageState.CheckNotAnswered, model.State);
        Assert.Equal("SupportStateCheckNotAnswered", model.StatusKey);
        Assert.Equal("ChargeStatusCheckNotAnswered", model.SentenceKey);
        Assert.Equal(OverviewPrimaryAction.ShowMakerSteps, model.PrimaryAction);
        Assert.True(model.CanRunPrimaryAction);
        Assert.False(model.CanCheckAgain);
        Assert.False(model.CanCopyReport);
        Assert.False(model.CanSaveReport);
        Assert.False(model.ShowLimitSentence);
    }

    [Fact]
    public void Overview_PpmUnknown_ShowsRetryOnlyWithHonestStatusKey()
    {
        OverviewPageStateModel unknown = OverviewPageStateModel.Build(PresentBattery, support: null, ppm: PpmUnknown);

        Assert.Equal(OverviewPpmState.Unknown, unknown.PpmState);
        Assert.Equal("OverviewPpmUnknown", unknown.PpmStatusKey);
        Assert.True(unknown.ShowPpmRetry);
        Assert.False(unknown.ShowPpmOpen);
        Assert.False(unknown.ShowPpmGet);
    }

    [Fact]
    public void Charging_CoversAllEnumStatesWithStatusKeysAndActionMetadata()
    {
        ChargingPageStateView[] views =
        [
            ChargingPageStateModel.Resolve(new ChargingPageStateInput { SupportChecked = false }),
            ChargingPageStateModel.Resolve(new ChargingPageStateInput { Support = DeviceSupportState.NoBattery }),
            ChargingPageStateModel.Resolve(new ChargingPageStateInput { Support = DeviceSupportState.MonitorMode }),
            ChargingPageStateModel.Resolve(new ChargingPageStateInput { Support = DeviceSupportState.OneStepMissing }),
            ChargingPageStateModel.Resolve(new ChargingPageStateInput { HasController = false }),
            ChargingPageStateModel.Resolve(new ChargingPageStateInput { Support = DeviceSupportState.OnTestList, HasController = false, BetaOptIn = false }),
            ChargingPageStateModel.Resolve(new ChargingPageStateInput { Support = DeviceSupportState.OnTestList, HasController = false, BetaOptIn = true }),
            ChargingPageStateModel.Resolve(new ChargingPageStateInput { HasController = true, Refusal = WriteRefusal.OtherOwner }),
            ChargingPageStateModel.Resolve(new ChargingPageStateInput { HasController = true, Refusal = WriteRefusal.OtherOwnerUnconfirmed }),
            ChargingPageStateModel.Resolve(new ChargingPageStateInput { HasController = true, IntentState = IntentFileState.Unusable }),
            ChargingPageStateModel.Resolve(new ChargingPageStateInput { HasController = true, IntentState = IntentFileState.Locked }),
            ChargingPageStateModel.Resolve(new ChargingPageStateInput { HasController = true, IntentState = IntentFileState.Newer }),
            ChargingPageStateModel.Resolve(new ChargingPageStateInput { HasController = true, OriginalsState = IntentFileState.Unusable, LimitIsOn = true }),
            ChargingPageStateModel.Resolve(new ChargingPageStateInput { HasController = true, Busy = true }),
            ChargingPageStateModel.Resolve(new ChargingPageStateInput { HasController = true, NotAnswered = true }),
            ChargingPageStateModel.Resolve(new ChargingPageStateInput { HasController = true, CheckNotAnswered = true }),
            ChargingPageStateModel.Resolve(new ChargingPageStateInput { Support = DeviceSupportState.HelperOnly }),
            ChargingPageStateModel.Resolve(new ChargingPageStateInput { Support = DeviceSupportState.NotReported }),
            ChargingPageStateModel.Resolve(new ChargingPageStateInput { HasController = true, Refusal = WriteRefusal.ReadRefused }),
            ChargingPageStateModel.Resolve(new ChargingPageStateInput { HasController = true, Refusal = WriteRefusal.HelperOnly, TopUpUnfinished = true }),
            ChargingPageStateModel.Resolve(new ChargingPageStateInput { HasController = true, LimitReadable = false }),
            ChargingPageStateModel.Resolve(new ChargingPageStateInput { HasController = false, LimitNotBack = true }),
            ChargingPageStateModel.Resolve(new ChargingPageStateInput { HasController = true, LimitIsOn = true }),
        ];

        Assert.Equal(Enum.GetValues<ChargingPageState>().Length, views.Select(v => v.State).Distinct().Count());
        Assert.Equal(views.Length, views.Select(v => v.StatusKey).Distinct(StringComparer.Ordinal).Count());

        foreach (ChargingPageStateView view in views)
        {
            Assert.False(string.IsNullOrWhiteSpace(view.StatusKey));
            if (view.PrimaryAction != ChargingPrimaryAction.None)
            {
                Assert.False(string.IsNullOrWhiteSpace(view.PrimaryActionLabelKey));
                Assert.False(string.IsNullOrWhiteSpace(view.PrimaryActionTooltipKey));
            }
            if (view.State is ChargingPageState.StateFileUnusable or ChargingPageState.StateFileLocked
                or ChargingPageState.StateFileNewer or ChargingPageState.OriginalsUnusable)
            {
                Assert.True(view.SavedStateBlocked);
            }
        }
    }

    [Fact]
    public void HeatProtection_CheckNotAnswered_OverridesStatusAndDisablesRefresh()
    {
        HeatProtectionPageStateModel noBattery = HeatProtectionPageStateModel.Build(
            AbsentBattery,
            new HeatProtectionSettings(),
            capabilities: null,
            supportCheckPending: false,
            checkNotAnswered: true);

        Assert.Equal("ChargeStatusCheckNotAnswered", noBattery.StatusKey);
        Assert.False(noBattery.CanRunPrimaryAction);
        Assert.Equal("ChargeStatusCheckNotAnswered", noBattery.PrimaryActionDisabledReasonKey);
    }

    [Fact]
    public void TrayFlyout_CheckNotAnswered_ShowsMakerStepsWithoutCheckAgain()
    {
        TrayFlyoutStateModel model = TrayFlyoutStateModel.Build(
            battery: PresentBattery,
            support: new DeviceSupport { State = DeviceSupportState.Supported, Device = SampleDevice },
            hasChargeControl: true,
            currentLimit: 80,
            gateAllowed: true,
            canStartTopUp: false,
            canStopTopUp: false,
            heatSwitchOffered: false,
            checkNotAnswered: true);

        Assert.Equal(TrayFlyoutState.CannotChange, model.State);
        Assert.Equal("ChargeStatusCheckNotAnswered", model.StatusKey);
        Assert.Equal(TrayFlyoutPrimaryAction.ShowMakerSteps, model.PrimaryAction);
        Assert.False(model.ShowLimitSwitch);
        Assert.False(model.CanToggleLimit);
        Assert.False(model.ShowCheckAgain);
    }

    [Fact]
    public void Settings_CheckNotAnsweredAndLimitChangeBlock_DisableBetaOptInWithReason()
    {
        SettingsPageStateModel hanging = SettingsPageStateModel.Build(
            block: LimitChangeBlock.None,
            isBusy: false,
            isDefaultAppearance: true,
            betaOptIn: false,
            betaActive: false,
            hasSavedOriginals: false,
            loadError: null,
            saveError: null,
            checkNotAnswered: true);

        Assert.True(hanging.ShowStatusBanner);
        Assert.Equal("ChargeStatusCheckNotAnswered", hanging.StatusKey);
        Assert.False(hanging.CanToggleBeta);
        Assert.Equal("ChargeStatusCheckNotAnswered", hanging.BetaDisabledReasonKey);

        SettingsPageStateModel blocked = SettingsPageStateModel.Build(
            block: LimitChangeBlock.HelperOnly,
            isBusy: false,
            isDefaultAppearance: true,
            betaOptIn: false,
            betaActive: false,
            hasSavedOriginals: false,
            loadError: null,
            saveError: null);

        Assert.False(blocked.CanToggleBeta);
        Assert.Equal(LimitChangeBlocks.StatusKey(LimitChangeBlock.HelperOnly), blocked.BetaDisabledReasonKey);

        SettingsPageStateModel canTurnOff = SettingsPageStateModel.Build(
            block: LimitChangeBlock.HelperOnly,
            isBusy: false,
            isDefaultAppearance: true,
            betaOptIn: true,
            betaActive: false,
            hasSavedOriginals: false,
            loadError: null,
            saveError: null);

        Assert.True(canTurnOff.CanToggleBeta);
        Assert.Null(canTurnOff.BetaDisabledReasonKey);
    }

    [Fact]
    public void Overview_ChargeReadBackErrorUsesPlainMessageWithoutExceptionText()
    {
        string dir = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(dir, "BatteryCarePortal.sln")))
        {
            dir = Directory.GetParent(dir)?.FullName ?? throw new DirectoryNotFoundException("Repository root not found.");
        }
        string source = File.ReadAllText(Path.Combine(dir, "src", "BatteryCarePortal.App", "Pages", "OverviewPage.xaml.cs"));
        Assert.Contains("PageErrors.WithoutDetail(\"ChargeReadBackUnknown\")", source, StringComparison.Ordinal);
        Assert.DoesNotContain("string.Format(Strings.Get(\"ChargeReadBackUnknown\"), ex.Message)", source, StringComparison.Ordinal);
    }
}
