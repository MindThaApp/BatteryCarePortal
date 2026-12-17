namespace Portal.Core.Battery;

/// <summary>Explicit state for the History page.</summary>
public enum HistoryPageState
{
    Loading,
    ReadError,
    SimulatedPreview,
    NoData,
    HealthOnly,
    PartialWindow,
    Ready,
}

/// <summary>Single primary action offered by the History page for the current state.</summary>
public enum HistoryPrimaryAction
{
    None,
    RefreshHistory,
    RetryLoad,
}

/// <summary>
/// Unit-tested state model for the History page.
/// Every state has one honest status key naming the real cause, at most one primary action,
/// and explicit visibility/enabled flags with disabled-reason keys for every control.
/// </summary>
public sealed record HistoryPageStateModel(
    HistoryPageState State,
    HistoryRange SelectedRange,
    string StatusKey,
    DateTimeOffset? FirstSampleTime,
    HistoryPrimaryAction PrimaryAction,
    string? PrimaryActionLabelKey,
    string? PrimaryActionHelpKey,
    bool ShowSimulatedBadge,
    bool ShowRangeSelector,
    bool CanChangeRange,
    string? RangeDisabledReasonKey,
    bool CanRefresh,
    string? RefreshDisabledReasonKey,
    bool ShowCards,
    bool CanToggleLevelTable,
    bool CanToggleWattsTable,
    bool CanToggleHealthTable,
    bool ShowWattsNoSensorNote)
{
    public static HistoryPageStateModel Build(
        HistoryRange selectedRange,
        int availableRangeCount,
        bool isLoading,
        bool readFailed,
        bool isSimulatedEntries,
        bool isSimulatedHealth,
        bool levelHasData,
        bool wattsHasData,
        bool healthHasData,
        bool startedInsideWindow = false,
        DateTimeOffset? firstSampleTime = null)
    {
        bool showRangeSelector = availableRangeCount > 1;
        string? singleRangeReason = showRangeSelector ? null : "HistoryDisabledSingleRange";

        if (isLoading)
        {
            return new HistoryPageStateModel(
                State: HistoryPageState.Loading,
                SelectedRange: selectedRange,
                StatusKey: "HistoryStateLoading",
                FirstSampleTime: null,
                PrimaryAction: HistoryPrimaryAction.None,
                PrimaryActionLabelKey: null,
                PrimaryActionHelpKey: null,
                ShowSimulatedBadge: false,
                ShowRangeSelector: showRangeSelector,
                CanChangeRange: false,
                RangeDisabledReasonKey: "HistoryDisabledLoading",
                CanRefresh: false,
                RefreshDisabledReasonKey: "HistoryDisabledLoading",
                ShowCards: false,
                CanToggleLevelTable: false,
                CanToggleWattsTable: false,
                CanToggleHealthTable: false,
                ShowWattsNoSensorNote: false);
        }

        if (readFailed)
        {
            return new HistoryPageStateModel(
                State: HistoryPageState.ReadError,
                SelectedRange: selectedRange,
                StatusKey: "HistoryStateReadError",
                FirstSampleTime: null,
                PrimaryAction: HistoryPrimaryAction.RetryLoad,
                PrimaryActionLabelKey: "HistoryActionRetry",
                PrimaryActionHelpKey: "HistoryActionRetryHelp",
                ShowSimulatedBadge: false,
                ShowRangeSelector: showRangeSelector,
                CanChangeRange: false,
                RangeDisabledReasonKey: "HistoryDisabledReadError",
                CanRefresh: true,
                RefreshDisabledReasonKey: null,
                ShowCards: false,
                CanToggleLevelTable: false,
                CanToggleWattsTable: false,
                CanToggleHealthTable: false,
                ShowWattsNoSensorNote: false);
        }

        bool isSimulated = isSimulatedEntries || isSimulatedHealth;
        if (isSimulated)
        {
            return new HistoryPageStateModel(
                State: HistoryPageState.SimulatedPreview,
                SelectedRange: selectedRange,
                StatusKey: "HistoryStateSimulated",
                FirstSampleTime: firstSampleTime,
                PrimaryAction: HistoryPrimaryAction.None,
                PrimaryActionLabelKey: null,
                PrimaryActionHelpKey: null,
                ShowSimulatedBadge: true,
                ShowRangeSelector: showRangeSelector,
                CanChangeRange: showRangeSelector,
                RangeDisabledReasonKey: singleRangeReason,
                CanRefresh: true,
                RefreshDisabledReasonKey: null,
                ShowCards: true,
                CanToggleLevelTable: levelHasData,
                CanToggleWattsTable: wattsHasData,
                CanToggleHealthTable: healthHasData,
                ShowWattsNoSensorNote: levelHasData && !wattsHasData);
        }

        if (!levelHasData && !wattsHasData && !healthHasData)
        {
            return new HistoryPageStateModel(
                State: HistoryPageState.NoData,
                SelectedRange: selectedRange,
                StatusKey: "HistoryStateNoData",
                FirstSampleTime: null,
                PrimaryAction: HistoryPrimaryAction.RefreshHistory,
                PrimaryActionLabelKey: "HistoryActionRefresh",
                PrimaryActionHelpKey: "HistoryActionRefreshHelp",
                ShowSimulatedBadge: false,
                ShowRangeSelector: showRangeSelector,
                CanChangeRange: showRangeSelector,
                RangeDisabledReasonKey: singleRangeReason,
                CanRefresh: true,
                RefreshDisabledReasonKey: null,
                ShowCards: true,
                CanToggleLevelTable: false,
                CanToggleWattsTable: false,
                CanToggleHealthTable: false,
                ShowWattsNoSensorNote: false);
        }

        if (!levelHasData && !wattsHasData && healthHasData)
        {
            return new HistoryPageStateModel(
                State: HistoryPageState.HealthOnly,
                SelectedRange: selectedRange,
                StatusKey: "HistoryStateHealthOnly",
                FirstSampleTime: null,
                PrimaryAction: HistoryPrimaryAction.RefreshHistory,
                PrimaryActionLabelKey: "HistoryActionRefresh",
                PrimaryActionHelpKey: "HistoryActionRefreshHelp",
                ShowSimulatedBadge: false,
                ShowRangeSelector: showRangeSelector,
                CanChangeRange: showRangeSelector,
                RangeDisabledReasonKey: singleRangeReason,
                CanRefresh: true,
                RefreshDisabledReasonKey: null,
                ShowCards: true,
                CanToggleLevelTable: false,
                CanToggleWattsTable: false,
                CanToggleHealthTable: true,
                ShowWattsNoSensorNote: false);
        }

        if (startedInsideWindow)
        {
            return new HistoryPageStateModel(
                State: HistoryPageState.PartialWindow,
                SelectedRange: selectedRange,
                StatusKey: "HistoryStatePartialWindow",
                FirstSampleTime: firstSampleTime,
                PrimaryAction: HistoryPrimaryAction.None,
                PrimaryActionLabelKey: null,
                PrimaryActionHelpKey: null,
                ShowSimulatedBadge: false,
                ShowRangeSelector: showRangeSelector,
                CanChangeRange: showRangeSelector,
                RangeDisabledReasonKey: singleRangeReason,
                CanRefresh: true,
                RefreshDisabledReasonKey: null,
                ShowCards: true,
                CanToggleLevelTable: levelHasData,
                CanToggleWattsTable: wattsHasData,
                CanToggleHealthTable: healthHasData,
                ShowWattsNoSensorNote: levelHasData && !wattsHasData);
        }

        return new HistoryPageStateModel(
            State: HistoryPageState.Ready,
            SelectedRange: selectedRange,
            StatusKey: "HistoryStateReady",
            FirstSampleTime: firstSampleTime,
            PrimaryAction: HistoryPrimaryAction.None,
            PrimaryActionLabelKey: null,
            PrimaryActionHelpKey: null,
            ShowSimulatedBadge: false,
            ShowRangeSelector: showRangeSelector,
            CanChangeRange: showRangeSelector,
            RangeDisabledReasonKey: singleRangeReason,
            CanRefresh: true,
            RefreshDisabledReasonKey: null,
            ShowCards: true,
            CanToggleLevelTable: levelHasData,
            CanToggleWattsTable: wattsHasData,
            CanToggleHealthTable: healthHasData,
            ShowWattsNoSensorNote: levelHasData && !wattsHasData);
    }
}
