using Portal.Core.Battery;
using Xunit;

namespace Portal.Core.Tests;

public class HeatProtectionPageStateModelTests
{
    private static readonly ChargeLimitCapabilities OnOff = new()
    {
        Kind = ChargeLimitKind.OnOffConservation,
        ConservationPercent = 60,
    };

    private static readonly ChargeLimitCapabilities Pausing = new()
    {
        Kind = ChargeLimitKind.ContinuousRange,
        MinLimit = 50,
        MaxLimit = 100,
        CanPauseCharging = true,
    };

    [Fact]
    public void No_battery_hides_controls_and_offers_refresh_action()
    {
        HeatProtectionPageStateModel s = HeatProtectionPageStateModel.Build(
            BatterySnapshot.NotPresent, new HeatProtectionSettings(), Pausing);

        Assert.Equal(HeatProtectionPageState.NoBattery, s.State);
        Assert.Equal("HeatStateNoBattery", s.StatusKey);
        Assert.Equal(HeatProtectionPrimaryAction.RefreshReading, s.PrimaryAction);
        Assert.Equal("HeatActionCheckAgain", s.PrimaryActionLabelKey);
        Assert.False(s.ShowScale);
        Assert.False(s.ShowThresholdControls);
        Assert.False(s.ShowWhatCard);
        Assert.False(s.ShowEndTopUpSwitch);
        Assert.False(s.CanToggleEndTopUp);
        Assert.Equal("HeatDisabledNoBattery", s.EndTopUpDisabledReasonKey);
    }

    [Fact]
    public void No_temperature_sensor_has_distinct_status_from_no_battery()
    {
        HeatProtectionPageStateModel s = HeatProtectionPageStateModel.Build(
            Snap.At(60, onAc: true, tempC: null), new HeatProtectionSettings(), Pausing);

        Assert.Equal(HeatProtectionPageState.NoTemperatureSensor, s.State);
        Assert.Equal("HeatStateNoSensor", s.StatusKey);
        Assert.Equal(HeatProtectionPrimaryAction.RefreshReading, s.PrimaryAction);
        Assert.False(s.ShowScale);
        Assert.False(s.ShowThresholdControls);
        Assert.False(s.ShowWhatCard);
        Assert.False(s.ShowEndTopUpSwitch);
        Assert.Equal("HeatDisabledNoSensor", s.EndTopUpDisabledReasonKey);
    }

    [Fact]
    public void Checking_device_support_shows_scale_and_hides_topup_switch_until_known()
    {
        HeatProtectionPageStateModel s = HeatProtectionPageStateModel.Build(
            Snap.At(60, onAc: true, tempC: 35), new HeatProtectionSettings { MaxTempC = 42 }, null, supportCheckPending: true);

        Assert.Equal(HeatProtectionPageState.CheckingDeviceSupport, s.State);
        Assert.Equal("HeatStateCheckingSupport", s.StatusKey);
        Assert.Equal(HeatProtectionPrimaryAction.None, s.PrimaryAction);
        Assert.True(s.ShowScale);
        Assert.True(s.ShowThresholdControls);
        Assert.True(s.CanDecreaseThreshold);
        Assert.True(s.CanIncreaseThreshold);
        Assert.True(s.ShowWhatCard);
        Assert.False(s.ShowEndTopUpSwitch);
        Assert.False(s.CanToggleEndTopUp);
        Assert.Equal("HeatDisabledCheckingSupport", s.EndTopUpDisabledReasonKey);
    }

    [Fact]
    public void Monitor_only_offers_open_charging_and_hides_non_working_switch()
    {
        HeatProtectionPageStateModel s = HeatProtectionPageStateModel.Build(
            Snap.At(60, onAc: true, tempC: 35), new HeatProtectionSettings { MaxTempC = 42 }, ChargeLimitCapabilities.Unsupported);

        Assert.Equal(HeatProtectionPageState.MonitorOnly, s.State);
        Assert.Equal("HeatStateMonitorOnly", s.StatusKey);
        Assert.Equal(HeatProtectionPrimaryAction.OpenCharging, s.PrimaryAction);
        Assert.Equal("HeatActionOpenCharging", s.PrimaryActionLabelKey);
        Assert.True(s.ShowScale);
        Assert.True(s.ShowThresholdControls);
        Assert.True(s.ShowWhatCard);
        Assert.False(s.ShowEndTopUpSwitch);
        Assert.False(s.CanToggleEndTopUp);
        Assert.Equal("HeatDisabledMonitorOnly", s.EndTopUpDisabledReasonKey);
    }

    [Fact]
    public void Ready_normal_distinguishes_switch_on_and_off()
    {
        BatterySnapshot warm = Snap.At(60, onAc: true, tempC: 34);
        HeatProtectionPageStateModel on = HeatProtectionPageStateModel.Build(
            warm, new HeatProtectionSettings { MaxTempC = 42, EndTopUpWhenHot = true }, OnOff);
        HeatProtectionPageStateModel off = HeatProtectionPageStateModel.Build(
            warm, new HeatProtectionSettings { MaxTempC = 42, EndTopUpWhenHot = false }, OnOff);

        Assert.Equal(HeatProtectionPageState.ReadyNormal, on.State);
        Assert.Equal("HeatStateReadyOn", on.StatusKey);
        Assert.Equal(HeatProtectionPrimaryAction.None, on.PrimaryAction);
        Assert.True(on.ShowEndTopUpSwitch);
        Assert.True(on.CanToggleEndTopUp);
        Assert.Null(on.EndTopUpDisabledReasonKey);

        Assert.Equal(HeatProtectionPageState.ReadyNormal, off.State);
        Assert.Equal("HeatStateReadyOff", off.StatusKey);
        Assert.Equal(HeatProtectionPrimaryAction.None, off.PrimaryAction);
        Assert.True(off.ShowEndTopUpSwitch);
        Assert.True(off.CanToggleEndTopUp);
    }

    [Fact]
    public void Ready_hot_offers_enable_action_only_when_switch_is_off()
    {
        BatterySnapshot hot = Snap.At(60, onAc: true, tempC: 44);
        HeatProtectionPageStateModel off = HeatProtectionPageStateModel.Build(
            hot, new HeatProtectionSettings { MaxTempC = 42, EndTopUpWhenHot = false }, Pausing);
        HeatProtectionPageStateModel on = HeatProtectionPageStateModel.Build(
            hot, new HeatProtectionSettings { MaxTempC = 42, EndTopUpWhenHot = true }, Pausing);

        Assert.Equal(HeatProtectionPageState.ReadyHot, off.State);
        Assert.Equal("HeatStateHotSwitchOff", off.StatusKey);
        Assert.Equal(HeatProtectionPrimaryAction.EnableEndTopUp, off.PrimaryAction);
        Assert.Equal("HeatActionEnableEndTopUp", off.PrimaryActionLabelKey);

        Assert.Equal(HeatProtectionPageState.ReadyHot, on.State);
        Assert.Equal("HeatStateHotActive", on.StatusKey);
        Assert.Equal(HeatProtectionPrimaryAction.None, on.PrimaryAction);
    }

    [Fact]
    public void Threshold_bounds_disable_step_buttons_with_reason_keys()
    {
        BatterySnapshot warm = Snap.At(60, onAc: true, tempC: 34);
        HeatProtectionPageStateModel atMin = HeatProtectionPageStateModel.Build(
            warm, new HeatProtectionSettings { MaxTempC = HeatProtectionModel.MinThresholdC }, OnOff);
        HeatProtectionPageStateModel atMax = HeatProtectionPageStateModel.Build(
            warm, new HeatProtectionSettings { MaxTempC = HeatProtectionModel.MaxThresholdC }, OnOff);

        Assert.False(atMin.CanDecreaseThreshold);
        Assert.Equal("HeatThresholdAtMin", atMin.DecreaseDisabledReasonKey);
        Assert.True(atMin.CanIncreaseThreshold);
        Assert.Null(atMin.IncreaseDisabledReasonKey);

        Assert.True(atMax.CanDecreaseThreshold);
        Assert.Null(atMax.DecreaseDisabledReasonKey);
        Assert.False(atMax.CanIncreaseThreshold);
        Assert.Equal("HeatThresholdAtMax", atMax.IncreaseDisabledReasonKey);
    }
}
