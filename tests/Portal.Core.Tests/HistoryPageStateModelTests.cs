using Portal.Core.Battery;
using Xunit;

namespace Portal.Core.Tests;

public sealed class HistoryPageStateModelTests
{
    private static readonly DateTimeOffset SampleTime = new(2026, 12, 17, 10, 30, 0, TimeSpan.Zero);

    [Fact]
    public void Loading_HidesCards_DisablesControlsWithReason()
    {
        HistoryPageStateModel m = HistoryPageStateModel.Build(
            selectedRange: HistoryRange.Day,
            availableRangeCount: 3,
            isLoading: true,
            readFailed: false,
            isSimulatedEntries: false,
            isSimulatedHealth: false,
            levelHasData: false,
            wattsHasData: false,
            healthHasData: false);

        Assert.Equal(HistoryPageState.Loading, m.State);
        Assert.Equal("HistoryStateLoading", m.StatusKey);
        Assert.Equal(HistoryPrimaryAction.None, m.PrimaryAction);
        Assert.Null(m.PrimaryActionLabelKey);
        Assert.Null(m.PrimaryActionHelpKey);
        Assert.False(m.ShowSimulatedBadge);
        Assert.True(m.ShowRangeSelector);
        Assert.False(m.CanChangeRange);
        Assert.Equal("HistoryDisabledLoading", m.RangeDisabledReasonKey);
        Assert.False(m.CanRefresh);
        Assert.Equal("HistoryDisabledLoading", m.RefreshDisabledReasonKey);
        Assert.False(m.ShowCards);
        Assert.False(m.CanToggleLevelTable);
        Assert.False(m.CanToggleWattsTable);
        Assert.False(m.CanToggleHealthTable);
        Assert.False(m.ShowWattsNoSensorNote);
    }

    [Fact]
    public void ReadError_OffersRetryAction_AndHidesCards()
    {
        HistoryPageStateModel m = HistoryPageStateModel.Build(
            selectedRange: HistoryRange.Week,
            availableRangeCount: 3,
            isLoading: false,
            readFailed: true,
            isSimulatedEntries: false,
            isSimulatedHealth: false,
            levelHasData: false,
            wattsHasData: false,
            healthHasData: false);

        Assert.Equal(HistoryPageState.ReadError, m.State);
        Assert.Equal("HistoryStateReadError", m.StatusKey);
        Assert.Equal(HistoryPrimaryAction.RetryLoad, m.PrimaryAction);
        Assert.Equal("HistoryActionRetry", m.PrimaryActionLabelKey);
        Assert.Equal("HistoryActionRetryHelp", m.PrimaryActionHelpKey);
        Assert.False(m.ShowSimulatedBadge);
        Assert.True(m.CanChangeRange); // another range may be readable
        Assert.Null(m.RangeDisabledReasonKey);
        Assert.True(m.CanRefresh);
        Assert.Null(m.RefreshDisabledReasonKey);
        Assert.False(m.ShowCards);
    }

    [Fact]
    public void SimulatedPreview_ShowsBadgeAndCards()
    {
        HistoryPageStateModel m = HistoryPageStateModel.Build(
            selectedRange: HistoryRange.Day,
            availableRangeCount: 2,
            isLoading: false,
            readFailed: false,
            isSimulatedEntries: true,
            isSimulatedHealth: false,
            levelHasData: true,
            wattsHasData: true,
            healthHasData: true,
            firstSampleTime: SampleTime);

        Assert.Equal(HistoryPageState.SimulatedPreview, m.State);
        Assert.Equal("HistoryStateSimulated", m.StatusKey);
        Assert.Equal(HistoryPrimaryAction.None, m.PrimaryAction);
        Assert.True(m.ShowSimulatedBadge);
        Assert.True(m.ShowRangeSelector);
        Assert.True(m.CanChangeRange);
        Assert.Null(m.RangeDisabledReasonKey);
        Assert.True(m.ShowCards);
        Assert.True(m.CanToggleLevelTable);
        Assert.True(m.CanToggleWattsTable);
        Assert.True(m.CanToggleHealthTable);
        Assert.False(m.ShowWattsNoSensorNote);
    }

    [Fact]
    public void SimulatedHealthOnly_StillEntersSimulatedPreview()
    {
        HistoryPageStateModel m = HistoryPageStateModel.Build(
            selectedRange: HistoryRange.Day,
            availableRangeCount: 1,
            isLoading: false,
            readFailed: false,
            isSimulatedEntries: false,
            isSimulatedHealth: true,
            levelHasData: false,
            wattsHasData: false,
            healthHasData: true);

        Assert.Equal(HistoryPageState.SimulatedPreview, m.State);
        Assert.True(m.ShowSimulatedBadge);
        Assert.False(m.ShowRangeSelector);
        Assert.False(m.CanChangeRange);
        Assert.Equal("HistoryDisabledSingleRange", m.RangeDisabledReasonKey);
        Assert.False(m.CanToggleLevelTable);
        Assert.False(m.CanToggleWattsTable);
        Assert.True(m.CanToggleHealthTable);
    }

    [Fact]
    public void NoData_OffersRefreshAction_AndDisablesTableToggles()
    {
        HistoryPageStateModel m = HistoryPageStateModel.Build(
            selectedRange: HistoryRange.Day,
            availableRangeCount: 3,
            isLoading: false,
            readFailed: false,
            isSimulatedEntries: false,
            isSimulatedHealth: false,
            levelHasData: false,
            wattsHasData: false,
            healthHasData: false);

        Assert.Equal(HistoryPageState.NoData, m.State);
        Assert.Equal("HistoryStateNoData", m.StatusKey);
        Assert.Equal(HistoryPrimaryAction.RefreshHistory, m.PrimaryAction);
        Assert.Equal("HistoryActionRefresh", m.PrimaryActionLabelKey);
        Assert.Equal("HistoryActionRefreshHelp", m.PrimaryActionHelpKey);
        Assert.False(m.ShowSimulatedBadge);
        Assert.True(m.ShowCards);
        Assert.False(m.CanToggleLevelTable);
        Assert.False(m.CanToggleWattsTable);
        Assert.False(m.CanToggleHealthTable);
    }

    [Fact]
    public void HealthOnly_OffersRefreshAction_AndEnablesOnlyHealthTable()
    {
        HistoryPageStateModel m = HistoryPageStateModel.Build(
            selectedRange: HistoryRange.Week,
            availableRangeCount: 3,
            isLoading: false,
            readFailed: false,
            isSimulatedEntries: false,
            isSimulatedHealth: false,
            levelHasData: false,
            wattsHasData: false,
            healthHasData: true);

        Assert.Equal(HistoryPageState.HealthOnly, m.State);
        Assert.Equal("HistoryStateHealthOnly", m.StatusKey);
        Assert.Equal(HistoryPrimaryAction.RefreshHistory, m.PrimaryAction);
        Assert.True(m.ShowCards);
        Assert.False(m.CanToggleLevelTable);
        Assert.False(m.CanToggleWattsTable);
        Assert.True(m.CanToggleHealthTable);
    }

    [Fact]
    public void PartialWindow_PreservesFirstSampleTime_AndFlagsMissingWattsSensor()
    {
        HistoryPageStateModel m = HistoryPageStateModel.Build(
            selectedRange: HistoryRange.Day,
            availableRangeCount: 2,
            isLoading: false,
            readFailed: false,
            isSimulatedEntries: false,
            isSimulatedHealth: false,
            levelHasData: true,
            wattsHasData: false,
            healthHasData: false,
            startedInsideWindow: true,
            firstSampleTime: SampleTime);

        Assert.Equal(HistoryPageState.PartialWindow, m.State);
        Assert.Equal("HistoryStatePartialWindow", m.StatusKey);
        Assert.Equal(SampleTime, m.FirstSampleTime);
        Assert.Equal(HistoryPrimaryAction.None, m.PrimaryAction);
        Assert.True(m.ShowCards);
        Assert.True(m.CanToggleLevelTable);
        Assert.False(m.CanToggleWattsTable);
        Assert.False(m.CanToggleHealthTable);
        Assert.True(m.ShowWattsNoSensorNote);
    }

    [Fact]
    public void Ready_EnablesAllAvailableControls()
    {
        HistoryPageStateModel m = HistoryPageStateModel.Build(
            selectedRange: HistoryRange.Month,
            availableRangeCount: 3,
            isLoading: false,
            readFailed: false,
            isSimulatedEntries: false,
            isSimulatedHealth: false,
            levelHasData: true,
            wattsHasData: true,
            healthHasData: true,
            startedInsideWindow: false,
            firstSampleTime: SampleTime);

        Assert.Equal(HistoryPageState.Ready, m.State);
        Assert.Equal(HistoryRange.Month, m.SelectedRange);
        Assert.Equal("HistoryStateReady", m.StatusKey);
        Assert.Equal(HistoryPrimaryAction.None, m.PrimaryAction);
        Assert.False(m.ShowSimulatedBadge);
        Assert.True(m.ShowRangeSelector);
        Assert.True(m.CanChangeRange);
        Assert.Null(m.RangeDisabledReasonKey);
        Assert.True(m.CanRefresh);
        Assert.Null(m.RefreshDisabledReasonKey);
        Assert.True(m.ShowCards);
        Assert.True(m.CanToggleLevelTable);
        Assert.True(m.CanToggleWattsTable);
        Assert.True(m.CanToggleHealthTable);
        Assert.False(m.ShowWattsNoSensorNote);
    }

    [Fact]
    public void EveryState_HasDistinctStatusKey_AndConsistentPrimaryAction()
    {
        HistoryPageStateModel[] models =
        [
            HistoryPageStateModel.Build(HistoryRange.Day, 3, isLoading: true, readFailed: false, false, false, false, false, false),
            HistoryPageStateModel.Build(HistoryRange.Day, 3, isLoading: false, readFailed: true, false, false, false, false, false),
            HistoryPageStateModel.Build(HistoryRange.Day, 3, isLoading: false, readFailed: false, true, false, true, true, true),
            HistoryPageStateModel.Build(HistoryRange.Day, 3, isLoading: false, readFailed: false, false, false, false, false, false),
            HistoryPageStateModel.Build(HistoryRange.Day, 3, isLoading: false, readFailed: false, false, false, false, false, true),
            HistoryPageStateModel.Build(HistoryRange.Day, 3, isLoading: false, readFailed: false, false, false, true, true, true, startedInsideWindow: true, SampleTime),
            HistoryPageStateModel.Build(HistoryRange.Day, 3, isLoading: false, readFailed: false, false, false, true, true, true, startedInsideWindow: false, SampleTime),
            HistoryPageStateModel.Build(HistoryRange.Day, 3, isLoading: false, readFailed: false, false, false, true, true, true, startedInsideWindow: false, SampleTime, partUnread: true),
        ];

        Assert.Equal(Enum.GetValues<HistoryPageState>().Length, models.Length);
        Assert.Equal(models.Length, models.Select(x => x.State).Distinct().Count());
        Assert.Equal(models.Length, models.Select(x => x.StatusKey).Distinct().Count());

        foreach (HistoryPageStateModel m in models)
        {
            Assert.False(string.IsNullOrWhiteSpace(m.StatusKey));
            if (m.PrimaryAction == HistoryPrimaryAction.None)
            {
                Assert.Null(m.PrimaryActionLabelKey);
                Assert.Null(m.PrimaryActionHelpKey);
            }
            else
            {
                Assert.False(string.IsNullOrWhiteSpace(m.PrimaryActionLabelKey));
                Assert.False(string.IsNullOrWhiteSpace(m.PrimaryActionHelpKey));
            }

            if (!m.CanChangeRange)
                Assert.False(string.IsNullOrWhiteSpace(m.RangeDisabledReasonKey));
            else
                Assert.Null(m.RangeDisabledReasonKey);
        }
    }
}
