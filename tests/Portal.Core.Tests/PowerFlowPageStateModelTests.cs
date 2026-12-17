using Portal.Core.Battery;
using Xunit;

namespace Portal.Core.Tests;

public sealed class PowerFlowPageStateModelTests
{
    private static BatterySnapshot ChargingSnapshot(int? chargeRateMw = 25_000, bool simulated = false) => new()
    {
        Present = true,
        IsOnAc = true,
        IsCharging = true,
        Percent = 64,
        ChargeRateMw = chargeRateMw,
        IsSimulated = simulated,
    };

    private static BatterySnapshot PluggedInSnapshot(bool simulated = false) => new()
    {
        Present = true,
        IsOnAc = true,
        IsCharging = false,
        Percent = 80,
        IsSimulated = simulated,
    };

    private static BatterySnapshot OnBatterySnapshot(int? dischargeRateMw = 14_000, TimeSpan? remaining = null, bool simulated = false) => new()
    {
        Present = true,
        IsOnAc = false,
        IsCharging = false,
        Percent = 52,
        DischargeRateMw = dischargeRateMw,
        TimeRemaining = remaining,
        IsSimulated = simulated,
    };

    [Fact]
    public void NoBattery_HidesDiagramAndOffersRefresh()
    {
        PowerFlowPageStateModel state = PowerFlowPageStateModel.Build(BatterySnapshot.NotPresent);

        Assert.Equal(PowerFlowPageState.NoBattery, state.State);
        Assert.Equal("PFStateNoBattery", state.StatusKey);
        Assert.Equal("PFLineNoBattery", state.SummaryKey);
        Assert.False(state.ShowFlowDiagram);
        Assert.False(state.ShowLegend);
        Assert.False(state.ShowSimulatedBadge);
        Assert.False(state.ShowPartialTelemetryNote);
        Assert.Equal(PowerFlowPrimaryAction.RefreshReading, state.PrimaryAction);
        Assert.Equal("PFActionRefresh", state.PrimaryActionLabelKey);
        Assert.Equal("PFActionRefreshHelp", state.PrimaryActionHelpKey);
        Assert.True(state.CanRunPrimaryAction);
        Assert.Null(state.PrimaryActionDisabledReasonKey);
        Assert.True(state.CanRefresh);
        Assert.Null(state.RefreshDisabledReasonKey);
    }

    [Fact]
    public void Simulated_ShowsBadgeAndOffersOpenSettings()
    {
        PowerFlowPageStateModel state = PowerFlowPageStateModel.Build(ChargingSnapshot(simulated: true));

        Assert.Equal(PowerFlowPageState.Simulated, state.State);
        Assert.Equal("PFStateSimulated", state.StatusKey);
        Assert.Equal("PFLineSimulated", state.SummaryKey);
        Assert.True(state.ShowFlowDiagram);
        Assert.True(state.ShowLegend);
        Assert.True(state.ShowSimulatedBadge);
        Assert.False(state.ShowPartialTelemetryNote);
        Assert.Equal(PowerFlowPrimaryAction.OpenSettings, state.PrimaryAction);
        Assert.Equal("PFActionOpenSettings", state.PrimaryActionLabelKey);
        Assert.Equal("PFActionOpenSettingsHelp", state.PrimaryActionHelpKey);
        Assert.True(state.CanRunPrimaryAction);
    }

    [Fact]
    public void TelemetryUnavailable_WhenNeitherBatteryNorSystemReported()
    {
        PowerFlowPageStateModel state = PowerFlowPageStateModel.Build(ChargingSnapshot(chargeRateMw: null));

        Assert.Equal(PowerFlowPageState.TelemetryUnavailable, state.State);
        Assert.Equal("PFStateTelemetryUnavailable", state.StatusKey);
        Assert.Equal("PFLineTelemetryUnavailable", state.SummaryKey);
        Assert.True(state.ShowFlowDiagram);
        Assert.False(state.ShowSimulatedBadge);
        Assert.False(state.ShowPartialTelemetryNote);
        Assert.Equal(PowerFlowPrimaryAction.RefreshReading, state.PrimaryAction);
        Assert.True(state.CanRunPrimaryAction);
    }

    [Fact]
    public void Charging_WithBatteryRateOnly_MarksPartialTelemetryAndOffersOpenCharging()
    {
        PowerFlowPageStateModel state = PowerFlowPageStateModel.Build(ChargingSnapshot(chargeRateMw: 28_000));

        Assert.Equal(PowerFlowPageState.Charging, state.State);
        Assert.Equal("PFStateCharging", state.StatusKey);
        Assert.Equal("PFLineCharging", state.SummaryKey);
        Assert.True(state.ShowFlowDiagram);
        Assert.True(state.ShowLegend);
        Assert.False(state.ShowSimulatedBadge);
        Assert.True(state.ShowPartialTelemetryNote);
        Assert.Equal(PowerFlowPrimaryAction.OpenCharging, state.PrimaryAction);
        Assert.Equal("PFActionOpenCharging", state.PrimaryActionLabelKey);
        Assert.Equal("PFActionOpenChargingHelp", state.PrimaryActionHelpKey);
        Assert.True(state.CanRunPrimaryAction);
    }

    [Fact]
    public void Charging_WithBatteryRateAndMeter_ClearsPartialTelemetryNote()
    {
        var meter = new EnergyMeterSample(Array.Empty<EmiChannelPower>(), SystemW: 18.5);
        PowerFlowPageStateModel state = PowerFlowPageStateModel.Build(ChargingSnapshot(chargeRateMw: 28_000), meter);

        Assert.Equal(PowerFlowPageState.Charging, state.State);
        Assert.False(state.ShowPartialTelemetryNote);
        Assert.False(state.Model.BatteryNotReported);
        Assert.False(state.Model.SystemNotReported);
    }

    [Fact]
    public void PluggedIn_WithSystemMeter_OffersOpenCharging()
    {
        var meter = new EnergyMeterSample(Array.Empty<EmiChannelPower>(), SystemW: 12.0);
        PowerFlowPageStateModel state = PowerFlowPageStateModel.Build(PluggedInSnapshot(), meter);

        Assert.Equal(PowerFlowPageState.PluggedIn, state.State);
        Assert.Equal("PFStatePluggedIn", state.StatusKey);
        Assert.Equal("PFLinePluggedIn", state.SummaryKey);
        Assert.True(state.ShowFlowDiagram);
        Assert.False(state.ShowSimulatedBadge);
        Assert.Equal(PowerFlowPrimaryAction.OpenCharging, state.PrimaryAction);
        Assert.True(state.CanRunPrimaryAction);
    }

    [Fact]
    public void OnBattery_WithDischargeRate_OffersOpenHistory()
    {
        PowerFlowPageStateModel state = PowerFlowPageStateModel.Build(
            OnBatterySnapshot(dischargeRateMw: 15_000, remaining: TimeSpan.FromHours(3)));

        Assert.Equal(PowerFlowPageState.OnBattery, state.State);
        Assert.Equal("PFStateOnBattery", state.StatusKey);
        Assert.Equal("PFLineOnBattery", state.SummaryKey);
        Assert.True(state.ShowFlowDiagram);
        Assert.False(state.ShowSimulatedBadge);
        Assert.False(state.ShowPartialTelemetryNote);
        Assert.Equal(PowerFlowPrimaryAction.OpenHistory, state.PrimaryAction);
        Assert.Equal("PFActionOpenHistory", state.PrimaryActionLabelKey);
        Assert.Equal("PFActionOpenHistoryHelp", state.PrimaryActionHelpKey);
        Assert.True(state.CanRunPrimaryAction);
        Assert.Equal(TimeSpan.FromHours(3), state.Model.TimeRemaining);
    }

    [Fact]
    public void Busy_DisablesPrimaryActionAndRefreshWithReason()
    {
        PowerFlowPageStateModel state = PowerFlowPageStateModel.Build(ChargingSnapshot(), isBusy: true);

        Assert.False(state.CanRunPrimaryAction);
        Assert.Equal("PFDisabledBusy", state.PrimaryActionDisabledReasonKey);
        Assert.False(state.CanRefresh);
        Assert.Equal("PFDisabledBusy", state.RefreshDisabledReasonKey);
    }

    [Fact]
    public void EveryState_HasDistinctStatusAndSummaryKeys()
    {
        var meter = new EnergyMeterSample(Array.Empty<EmiChannelPower>(), SystemW: 15.0);
        PowerFlowPageStateModel[] models =
        [
            PowerFlowPageStateModel.Build(BatterySnapshot.NotPresent),
            PowerFlowPageStateModel.Build(ChargingSnapshot(simulated: true)),
            PowerFlowPageStateModel.Build(ChargingSnapshot(chargeRateMw: null)),
            PowerFlowPageStateModel.Build(ChargingSnapshot(chargeRateMw: 20_000), meter),
            PowerFlowPageStateModel.Build(PluggedInSnapshot(), meter),
            PowerFlowPageStateModel.Build(OnBatterySnapshot(dischargeRateMw: 12_000)),
        ];

        Assert.Equal(Enum.GetValues<PowerFlowPageState>().Length, models.Select(m => m.State).Distinct().Count());
        Assert.Equal(models.Length, models.Select(m => m.StatusKey).Distinct().Count());
        Assert.Equal(models.Length, models.Select(m => m.SummaryKey).Distinct().Count());
    }
}
