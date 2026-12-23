using Portal.Core.Battery;
using Portal.Core.Tray;
using Xunit;

namespace Portal.Core.Tests;

public sealed class TrayFlyoutStateModelTests
{
    private static readonly BatterySnapshot PresentBattery = new() { Present = true, Percent = 80, HealthPercent = 94 };
    private static readonly BatterySnapshot PresentBatteryNoHealth = new() { Present = true, Percent = 65, HealthPercent = null };
    private static readonly BatterySnapshot AbsentBattery = new() { Present = false };
    private static readonly DeviceIdentity SampleDevice = new("Lenovo", "ThinkPad T14", "ThinkPad", "20W0");

    private static DeviceSupport SupportedDevice => new()
    {
        State = DeviceSupportState.Supported,
        Device = SampleDevice,
    };

    private static DeviceSupport MonitorOnlyDevice => new()
    {
        State = DeviceSupportState.MonitorMode,
        Device = SampleDevice,
    };

    [Fact]
    public void NoBattery_HidesAllTilesAndOffersOpenApp()
    {
        TrayFlyoutStateModel model = TrayFlyoutStateModel.Build(
            battery: AbsentBattery,
            support: null,
            hasChargeControl: false,
            currentLimit: null,
            gateAllowed: false,
            canStartTopUp: false,
            canStopTopUp: false,
            heatSwitchOffered: false);

        Assert.Equal(TrayFlyoutState.NoBattery, model.State);
        Assert.Equal("TrayFlyoutStatusNoBattery", model.StatusKey);
        Assert.Equal(TrayFlyoutPrimaryAction.OpenApp, model.PrimaryAction);
        Assert.Equal("TrayOpenApp", model.PrimaryActionLabelKey);
        Assert.False(model.ShowBatteryTile);
        Assert.False(model.ShowLimitTile);
        Assert.False(model.ShowTopUpTile);
        Assert.False(model.ShowHeatTile);
        Assert.False(model.ShowHealthTile);
        Assert.False(model.CanToggleLimit);
        Assert.Equal("TrayFlyoutDisabledNoBattery", model.LimitDisabledReasonKey);
        Assert.False(model.CanEditWidgets);
        Assert.Equal("TrayFlyoutDisabledNoBattery", model.EditWidgetsDisabledReasonKey);
        Assert.True(model.CanOpenApp);
        Assert.False(model.ShowBusyIndicator);
    }

    [Fact]
    public void CheckingSupport_ShowsBatteryAndHealthAndDisablesChargeControls()
    {
        TrayFlyoutStateModel model = TrayFlyoutStateModel.Build(
            battery: PresentBattery,
            support: null,
            hasChargeControl: false,
            currentLimit: null,
            gateAllowed: false,
            canStartTopUp: false,
            canStopTopUp: false,
            heatSwitchOffered: true);

        Assert.Equal(TrayFlyoutState.CheckingSupport, model.State);
        Assert.Equal("TrayFlyoutStatusChecking", model.StatusKey);
        Assert.Equal(TrayFlyoutPrimaryAction.None, model.PrimaryAction);
        Assert.Null(model.PrimaryActionLabelKey);
        Assert.True(model.ShowBatteryTile);
        Assert.False(model.ShowLimitTile);
        Assert.False(model.ShowTopUpTile);
        Assert.True(model.ShowHeatTile);
        Assert.True(model.ShowHealthTile);
        Assert.False(model.CanToggleLimit);
        Assert.Equal("TrayFlyoutDisabledChecking", model.LimitDisabledReasonKey);
        Assert.True(model.CanEditWidgets);
        Assert.True(model.CanOpenApp);
    }

    [Fact]
    public void EditingWidgets_OffersDoneEditingAndDisablesChargeControls()
    {
        TrayFlyoutStateModel model = TrayFlyoutStateModel.Build(
            battery: PresentBattery,
            support: SupportedDevice,
            hasChargeControl: true,
            currentLimit: 80,
            gateAllowed: true,
            canStartTopUp: true,
            canStopTopUp: false,
            heatSwitchOffered: true,
            isEditing: true);

        Assert.Equal(TrayFlyoutState.EditingWidgets, model.State);
        Assert.Equal("TrayFlyoutStatusEditing", model.StatusKey);
        Assert.Equal(TrayFlyoutPrimaryAction.DoneEditing, model.PrimaryAction);
        Assert.Equal("TrayDoneEditing", model.PrimaryActionLabelKey);
        Assert.True(model.ShowBatteryTile);
        Assert.True(model.ShowLimitTile);
        Assert.True(model.ShowTopUpTile);
        Assert.False(model.CanToggleLimit);
        Assert.Equal("TrayFlyoutDisabledEditing", model.LimitDisabledReasonKey);
        Assert.False(model.CanStartTopUp);
        Assert.Equal("TrayFlyoutDisabledEditing", model.StartTopUpDisabledReasonKey);
        Assert.True(model.CanEditWidgets);
        Assert.True(model.CanOpenApp);
    }

    [Fact]
    public void Busy_ShowsBusyIndicatorAndDisablesInteractiveControls()
    {
        TrayFlyoutStateModel model = TrayFlyoutStateModel.Build(
            battery: PresentBattery,
            support: SupportedDevice,
            hasChargeControl: true,
            currentLimit: 80,
            gateAllowed: true,
            canStartTopUp: true,
            canStopTopUp: false,
            heatSwitchOffered: false,
            isBusy: true);

        Assert.Equal(TrayFlyoutState.Busy, model.State);
        Assert.Equal("TrayFlyoutStatusBusy", model.StatusKey);
        Assert.Equal(TrayFlyoutPrimaryAction.None, model.PrimaryAction);
        Assert.True(model.ShowBusyIndicator);
        Assert.False(model.CanToggleLimit);
        Assert.Equal("TrayFlyoutDisabledBusy", model.LimitDisabledReasonKey);
        Assert.False(model.CanStartTopUp);
        Assert.Equal("TrayFlyoutDisabledBusy", model.StartTopUpDisabledReasonKey);
        Assert.False(model.CanStopTopUp);
        Assert.Equal("TrayFlyoutDisabledBusy", model.StopTopUpDisabledReasonKey);
        Assert.False(model.CanEditWidgets);
        Assert.Equal("TrayFlyoutDisabledBusy", model.EditWidgetsDisabledReasonKey);
        Assert.True(model.CanOpenApp);
    }

    [Fact]
    public void MonitorOnly_HidesLimitAndTopUpTilesAndOffersOpenApp()
    {
        TrayFlyoutStateModel model = TrayFlyoutStateModel.Build(
            battery: PresentBatteryNoHealth,
            support: MonitorOnlyDevice,
            hasChargeControl: false,
            currentLimit: null,
            gateAllowed: false,
            canStartTopUp: false,
            canStopTopUp: false,
            heatSwitchOffered: false);

        Assert.Equal(TrayFlyoutState.MonitorOnly, model.State);
        Assert.Equal("TrayFlyoutStatusMonitorOnly", model.StatusKey);
        Assert.Equal(TrayFlyoutPrimaryAction.OpenApp, model.PrimaryAction);
        Assert.True(model.ShowBatteryTile);
        Assert.False(model.ShowLimitTile);
        Assert.False(model.ShowTopUpTile);
        Assert.False(model.ShowHeatTile);
        Assert.False(model.ShowHealthTile);
        Assert.False(model.CanToggleLimit);
        Assert.Equal("TrayFlyoutDisabledMonitorOnly", model.LimitDisabledReasonKey);
        Assert.True(model.CanEditWidgets);
    }

    [Fact]
    public void WriteGated_ShowsLimitTileDisabledWithWriteGatedReason()
    {
        TrayFlyoutStateModel model = TrayFlyoutStateModel.Build(
            battery: PresentBattery,
            support: SupportedDevice,
            hasChargeControl: true,
            currentLimit: 80,
            gateAllowed: false,
            canStartTopUp: true,
            canStopTopUp: false,
            heatSwitchOffered: false);

        Assert.Equal(TrayFlyoutState.WriteGated, model.State);
        Assert.Equal("TrayFlyoutStatusWriteGated", model.StatusKey);
        Assert.Equal(TrayFlyoutPrimaryAction.OpenApp, model.PrimaryAction);
        Assert.True(model.ShowLimitTile);
        Assert.True(model.ShowTopUpTile);
        Assert.True(model.ShowTopUpButton);
        Assert.False(model.ShowStopTopUpButton);
        Assert.False(model.CanToggleLimit);
        Assert.Equal("TrayFlyoutDisabledWriteGated", model.LimitDisabledReasonKey);
        Assert.False(model.CanStartTopUp);
        Assert.Equal("TrayFlyoutDisabledWriteGated", model.StartTopUpDisabledReasonKey);
        Assert.True(model.CanEditWidgets);
    }

    [Fact]
    public void TopUpRunning_AllowsStopTopUpEvenWhenWriteGated()
    {
        TrayFlyoutStateModel model = TrayFlyoutStateModel.Build(
            battery: PresentBattery,
            support: SupportedDevice,
            hasChargeControl: true,
            currentLimit: 80,
            gateAllowed: false,
            canStartTopUp: false,
            canStopTopUp: true,
            heatSwitchOffered: false);

        Assert.Equal(TrayFlyoutState.TopUpRunning, model.State);
        Assert.Equal("TrayFlyoutStatusTopUpRunning", model.StatusKey);
        Assert.Equal(TrayFlyoutPrimaryAction.StopTopUp, model.PrimaryAction);
        Assert.Equal("FlyoutStopTopUp", model.PrimaryActionLabelKey);
        Assert.True(model.ShowStopTopUpButton);
        Assert.True(model.CanStopTopUp);
        Assert.Null(model.StopTopUpDisabledReasonKey);
        Assert.False(model.CanToggleLimit);
        Assert.Equal("TrayFlyoutDisabledWriteGated", model.LimitDisabledReasonKey);
    }

    [Fact]
    public void LimitOn_EnablesLimitAndTopUpControls()
    {
        TrayFlyoutStateModel model = TrayFlyoutStateModel.Build(
            battery: PresentBattery,
            support: SupportedDevice,
            hasChargeControl: true,
            currentLimit: 80,
            gateAllowed: true,
            canStartTopUp: true,
            canStopTopUp: false,
            heatSwitchOffered: true);

        Assert.Equal(TrayFlyoutState.LimitOn, model.State);
        Assert.Equal("TrayFlyoutStatusLimitOn", model.StatusKey);
        Assert.Equal(TrayFlyoutPrimaryAction.ToggleLimit, model.PrimaryAction);
        Assert.True(model.ShowLimitTile);
        Assert.True(model.ShowTopUpTile);
        Assert.True(model.ShowTopUpButton);
        Assert.False(model.ShowStopTopUpButton);
        Assert.True(model.CanToggleLimit);
        Assert.Null(model.LimitDisabledReasonKey);
        Assert.True(model.CanStartTopUp);
        Assert.Null(model.StartTopUpDisabledReasonKey);
        Assert.True(model.CanEditWidgets);
    }

    [Fact]
    public void LimitOff_DistinguishesStatusFromLimitOn()
    {
        TrayFlyoutStateModel model = TrayFlyoutStateModel.Build(
            battery: PresentBattery,
            support: SupportedDevice,
            hasChargeControl: true,
            currentLimit: 100,
            gateAllowed: true,
            canStartTopUp: false,
            canStopTopUp: false,
            heatSwitchOffered: false);

        Assert.Equal(TrayFlyoutState.LimitOff, model.State);
        Assert.Equal("TrayFlyoutStatusLimitOff", model.StatusKey);
        Assert.Equal(TrayFlyoutPrimaryAction.ToggleLimit, model.PrimaryAction);
        Assert.True(model.CanToggleLimit);
        Assert.False(model.ShowTopUpTile);
    }

    [Fact]
    public void EveryStateHasDistinctHonestStatusKey()
    {
        TrayFlyoutStateModel[] models =
        [
            TrayFlyoutStateModel.Build(AbsentBattery, null, false, null, false, false, false, false),
            TrayFlyoutStateModel.Build(PresentBattery, null, false, null, false, false, false, false),
            TrayFlyoutStateModel.Build(PresentBattery, SupportedDevice, true, 80, true, true, false, false, isEditing: true),
            TrayFlyoutStateModel.Build(PresentBattery, SupportedDevice, true, 80, true, true, false, false, isBusy: true),
            TrayFlyoutStateModel.Build(PresentBattery, MonitorOnlyDevice, false, null, false, false, false, false),
            TrayFlyoutStateModel.Build(PresentBattery, SupportedDevice, true, 80, false, true, false, false),
            TrayFlyoutStateModel.Build(PresentBattery, SupportedDevice, true, 80, true, false, true, false),
            TrayFlyoutStateModel.Build(PresentBattery, SupportedDevice, true, 80, true, true, false, false),
            TrayFlyoutStateModel.Build(PresentBattery, SupportedDevice, true, 100, true, false, false, false),
            TrayFlyoutStateModel.Build(PresentBattery, SupportedDevice, true, 80, true, true, false, false, savedStateUsable: false),
            TrayFlyoutStateModel.Build(PresentBattery, SupportedDevice, true, null, true, false, false, false),
            TrayFlyoutStateModel.Build(PresentBattery, SupportedDevice, true, 100, true, false, false, false, turnOn: new(null, NeedsChoice: true)),
            TrayFlyoutStateModel.Build(PresentBattery, MonitorOnlyDevice, false, null, false, false, false, false, block: LimitChangeBlock.HelperOnly),
        ];

        Assert.Equal(Enum.GetValues<TrayFlyoutState>().Length, models.Select(m => m.State).Distinct().Count());
        Assert.Equal(models.Length, models.Select(m => m.StatusKey).Distinct().Count());
    }
}
