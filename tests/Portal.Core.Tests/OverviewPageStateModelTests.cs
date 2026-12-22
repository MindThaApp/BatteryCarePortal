using Portal.Core.Battery;
using Xunit;

namespace Portal.Core.Tests;

public sealed class OverviewPageStateModelTests
{
    private static readonly BatterySnapshot PresentBattery = new() { Present = true, Percent = 80 };
    private static readonly BatterySnapshot AbsentBattery = new() { Present = false };
    private static readonly DeviceIdentity SampleDevice = new("Lenovo", "ThinkPad T14", "ThinkPad", "20W0");
    private static readonly PowerPlanManagerLaunch PpmInstalled = new("powerplanmanager:", "Family!PowerPlanTray", PowerPlanManagerLink.StoreUri);
    private static readonly PowerPlanManagerLaunch PpmMissing = new(null, null, PowerPlanManagerLink.StoreUri);

    private static BackendProbe MakeProbe(bool verified, bool detected, bool probed, int? limit = 80, bool beta = false) =>
        new("test", "Test Backend", verified, detected, probed, new ChargeLimitCapabilities { Kind = ChargeLimitKind.ContinuousRange }, limit, beta);

    [Fact]
    public void NoBattery_HidesBatteryCardAndOffersCheckAgain()
    {
        OverviewPageStateModel model = OverviewPageStateModel.Build(AbsentBattery, support: null, ppm: PpmMissing);

        Assert.Equal(OverviewPageState.NoBattery, model.State);
        Assert.Equal("SupportStateNoBattery", model.StatusKey);
        Assert.Equal("SupportTextNoBattery", model.SentenceKey);
        Assert.False(model.ShowBatteryCard);
        Assert.False(model.ShowLimitText);
        Assert.Equal(OverviewPrimaryAction.CheckAgain, model.PrimaryAction);
        Assert.True(model.CanRunPrimaryAction);
        Assert.True(model.CanCheckAgain);
        Assert.True(model.CanCopyReport);
        Assert.True(model.CanSaveReport);
    }

    [Fact]
    public void CheckingSupport_DisablesSupportButtonsWithCheckingReason()
    {
        OverviewPageStateModel model = OverviewPageStateModel.Build(PresentBattery, support: null, ppm: null);

        Assert.Equal(OverviewPageState.CheckingSupport, model.State);
        Assert.Equal("SupportChecking", model.StatusKey);
        Assert.Equal("SupportCheckingNote", model.SentenceKey);
        Assert.True(model.ShowBatteryCard);
        Assert.False(model.ShowLimitText);
        Assert.Equal(OverviewPrimaryAction.None, model.PrimaryAction);
        Assert.False(model.CanRunPrimaryAction);
        Assert.False(model.CanCheckAgain);
        Assert.Equal("OverviewDisabledChecking", model.CheckAgainDisabledReasonKey);
        Assert.False(model.CanCopyReport);
        Assert.Equal("OverviewDisabledChecking", model.CopyReportDisabledReasonKey);
        Assert.False(model.CanSaveReport);
        Assert.Equal("OverviewDisabledChecking", model.SaveReportDisabledReasonKey);
    }

    [Fact]
    public void Supported_OffersOpenChargingAndShowsLimitWhenAvailable()
    {
        var support = new DeviceSupport
        {
            State = DeviceSupportState.Supported,
            Device = SampleDevice,
            Backend = MakeProbe(verified: true, detected: true, probed: true, limit: 80),
        };

        OverviewPageStateModel model = OverviewPageStateModel.Build(PresentBattery, support, PpmInstalled);

        Assert.Equal(OverviewPageState.Supported, model.State);
        Assert.Equal("SupportStateSupported", model.StatusKey);
        Assert.Equal("SupportTextSupported", model.SentenceKey);
        Assert.True(model.ShowBatteryCard);
        Assert.True(model.ShowLimitText);
        Assert.Equal(OverviewPrimaryAction.OpenCharging, model.PrimaryAction);
        Assert.Equal("OverviewActionOpenCharging", model.PrimaryActionLabelKey);
        Assert.True(model.CanRunPrimaryAction);
    }

    [Fact]
    public void BetaActive_UsesDistinctStatusKeyAndOffersOpenCharging()
    {
        var support = new DeviceSupport
        {
            State = DeviceSupportState.OnTestList,
            Device = SampleDevice,
            BetaOptIn = true,
            Backend = MakeProbe(verified: false, detected: true, probed: true, limit: 85, beta: true),
        };

        OverviewPageStateModel model = OverviewPageStateModel.Build(PresentBattery, support, PpmInstalled);

        Assert.Equal(OverviewPageState.BetaActive, model.State);
        Assert.Equal("OverviewStateBetaActive", model.StatusKey);
        Assert.Equal("SupportTextOnTestListBeta", model.SentenceKey);
        Assert.True(model.ShowLimitText);
        Assert.Equal(OverviewPrimaryAction.OpenCharging, model.PrimaryAction);
    }

    [Fact]
    public void OnTestListWithoutBeta_OffersOpenSettings()
    {
        var support = new DeviceSupport
        {
            State = DeviceSupportState.OnTestList,
            Device = SampleDevice,
            BetaOptIn = false,
            Backend = null,
        };

        OverviewPageStateModel model = OverviewPageStateModel.Build(PresentBattery, support, PpmMissing);

        Assert.Equal(OverviewPageState.OnTestList, model.State);
        Assert.Equal("SupportStateOnTestList", model.StatusKey);
        Assert.Equal("SupportTextOnTestList", model.SentenceKey);
        Assert.False(model.ShowLimitText);
        Assert.Equal(OverviewPrimaryAction.OpenSettings, model.PrimaryAction);
        Assert.Equal("OverviewActionEnableBeta", model.PrimaryActionLabelKey);
    }

    [Fact]
    public void OneStepMissing_OffersCheckAgain()
    {
        var support = new DeviceSupport
        {
            State = DeviceSupportState.OneStepMissing,
            Device = SampleDevice,
        };

        OverviewPageStateModel model = OverviewPageStateModel.Build(PresentBattery, support, PpmMissing);

        Assert.Equal(OverviewPageState.OneStepMissing, model.State);
        Assert.Equal("SupportStateOneStepMissing", model.StatusKey);
        Assert.Equal("SupportTextOneStepMissing", model.SentenceKey);
        Assert.Equal(OverviewPrimaryAction.CheckAgain, model.PrimaryAction);
    }

    [Fact]
    public void MonitorMode_OffersCopyReport()
    {
        var support = new DeviceSupport
        {
            State = DeviceSupportState.MonitorMode,
            Device = SampleDevice,
        };

        OverviewPageStateModel model = OverviewPageStateModel.Build(PresentBattery, support, PpmMissing);

        Assert.Equal(OverviewPageState.MonitorMode, model.State);
        Assert.Equal("SupportStateMonitorMode", model.StatusKey);
        Assert.Equal("SupportTextMonitorMode", model.SentenceKey);
        Assert.Equal(OverviewPrimaryAction.CopyReport, model.PrimaryAction);
    }

    [Fact]
    public void Busy_DisablesSupportButtonsWithBusyReason()
    {
        var support = new DeviceSupport
        {
            State = DeviceSupportState.MonitorMode,
            Device = SampleDevice,
        };

        OverviewPageStateModel model = OverviewPageStateModel.Build(PresentBattery, support, PpmMissing, isBusy: true);

        Assert.False(model.CanRunPrimaryAction);
        Assert.Equal("OverviewDisabledBusy", model.PrimaryActionDisabledReasonKey);
        Assert.False(model.CanCheckAgain);
        Assert.Equal("OverviewDisabledBusy", model.CheckAgainDisabledReasonKey);
        Assert.False(model.CanCopyReport);
        Assert.Equal("OverviewDisabledBusy", model.CopyReportDisabledReasonKey);
        Assert.False(model.CanSaveReport);
        Assert.Equal("OverviewDisabledBusy", model.SaveReportDisabledReasonKey);
    }

    [Fact]
    public void PowerPlanManagerStates_AreMutuallyExclusiveWithDistinctStatusKeys()
    {
        OverviewPageStateModel checking = OverviewPageStateModel.Build(PresentBattery, null, null);
        OverviewPageStateModel installed = OverviewPageStateModel.Build(PresentBattery, null, PpmInstalled);
        OverviewPageStateModel missing = OverviewPageStateModel.Build(PresentBattery, null, PpmMissing);

        Assert.Equal(OverviewPpmState.Checking, checking.PpmState);
        Assert.False(checking.ShowPpmOpen);
        Assert.False(checking.ShowPpmGet);

        Assert.Equal(OverviewPpmState.Installed, installed.PpmState);
        Assert.True(installed.ShowPpmOpen);
        Assert.False(installed.ShowPpmGet);

        Assert.Equal(OverviewPpmState.NotInstalled, missing.PpmState);
        Assert.False(missing.ShowPpmOpen);
        Assert.True(missing.ShowPpmGet);

        Assert.Equal(3, new[] { checking.PpmStatusKey, installed.PpmStatusKey, missing.PpmStatusKey }.Distinct().Count());
    }

    [Fact]
    public void EveryOverviewPageState_HasDistinctStatusKey()
    {
        OverviewPageStateModel[] models =
        [
            OverviewPageStateModel.Build(AbsentBattery, null, null),
            OverviewPageStateModel.Build(PresentBattery, null, null),
            OverviewPageStateModel.Build(PresentBattery, new DeviceSupport { State = DeviceSupportState.Supported, Device = SampleDevice, Backend = MakeProbe(true, true, true) }, null),
            OverviewPageStateModel.Build(PresentBattery, new DeviceSupport { State = DeviceSupportState.OnTestList, Device = SampleDevice, BetaOptIn = true, Backend = MakeProbe(false, true, true, beta: true) }, null),
            OverviewPageStateModel.Build(PresentBattery, new DeviceSupport { State = DeviceSupportState.OnTestList, Device = SampleDevice }, null),
            OverviewPageStateModel.Build(PresentBattery, new DeviceSupport { State = DeviceSupportState.OneStepMissing, Device = SampleDevice }, null),
            OverviewPageStateModel.Build(PresentBattery, new DeviceSupport { State = DeviceSupportState.MonitorMode, Device = SampleDevice }, null),
        ];

        Assert.Equal(models.Length, models.Select(m => m.State).Distinct().Count());
        Assert.Equal(models.Length, models.Select(m => m.StatusKey).Distinct().Count());
    }
}
