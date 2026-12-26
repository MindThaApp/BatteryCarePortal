namespace Portal.Core.Battery;

/// <summary>Explicit Controls-rule state for the Overview page.</summary>
public enum OverviewPageState
{
    NoBattery,
    CheckingSupport,
    Supported,
    BetaActive,
    OnTestList,
    OneStepMissing,
    MonitorMode,
    /// <summary>This version cannot change this laptop's limit (<see cref="LimitChangeBlock"/>).</summary>
    CannotChange,
    /// <summary>A device check has not answered (<see cref="DeviceCheckFlow.NotAnswered"/>): no other check can start until it ends.</summary>
    CheckNotAnswered,
}

/// <summary>Single primary action offered by the Overview page for the current state.</summary>
public enum OverviewPrimaryAction
{
    None,
    OpenCharging,
    OpenSettings,
    CheckAgain,
    CopyReport,
    /// <summary>Show how to set the limit in the laptop maker's own app.</summary>
    ShowMakerSteps,
}

/// <summary>Explicit state for the Power Plan Manager card on the Overview page.</summary>
public enum OverviewPpmState
{
    Checking,
    /// <summary>The check failed, so it is not known whether it is installed.</summary>
    Unknown,
    Installed,
    NotInstalled,
}

/// <summary>
/// Unit-tested state model for the Overview page.
/// Every state has one honest status key naming the real cause, at most one primary action,
/// and explicit visibility/enabled flags with disabled-reason keys for every control.
/// </summary>
public sealed record OverviewPageStateModel(
    OverviewPageState State,
    string StatusKey,
    string SentenceKey,
    bool ShowBatteryCard,
    bool ShowLimitText,
    OverviewPrimaryAction PrimaryAction,
    string? PrimaryActionLabelKey,
    string? PrimaryActionHelpKey,
    bool CanRunPrimaryAction,
    string? PrimaryActionDisabledReasonKey,
    bool CanCheckAgain,
    string? CheckAgainDisabledReasonKey,
    bool CanCopyReport,
    string? CopyReportDisabledReasonKey,
    bool CanSaveReport,
    string? SaveReportDisabledReasonKey,
    OverviewPpmState PpmState,
    string PpmStatusKey,
    bool ShowPpmOpen,
    bool ShowPpmGet)
{
    /// <summary>"Try again" on the Power Plan Manager card.</summary>
    public bool ShowPpmRetry => PpmState == OverviewPpmState.Unknown;

    /// <summary>The charge status sentence may be shown: it reads the laptop, which a hanging check does not.</summary>
    public bool ShowLimitSentence => State is not (OverviewPageState.CheckingSupport or OverviewPageState.CheckNotAnswered);

    public static OverviewPageStateModel Build(
        BatterySnapshot battery,
        DeviceSupport? support,
        PowerPlanManagerLaunch? ppm,
        bool isBusy = false,
        bool checkNotAnswered = false)
    {
        (OverviewPpmState ppmState, string ppmStatusKey, bool showPpmOpen, bool showPpmGet) = BuildPpm(ppm);

        // Before every other state but "no battery": "Check again" would do nothing, the report reads the laptop and may hang
        // too, and what is shown may be out of date. The maker's steps need none of these.
        if (checkNotAnswered && battery.Present)
        {
            return Create(
                state: OverviewPageState.CheckNotAnswered,
                statusKey: "SupportStateCheckNotAnswered",
                sentenceKey: "ChargeStatusCheckNotAnswered",
                showBatteryCard: battery.Present,
                showLimitText: false,
                primaryAction: OverviewPrimaryAction.ShowMakerSteps,
                primaryActionLabelKey: LimitChangeBlocks.ActionLabelKey,
                primaryActionHelpKey: LimitChangeBlocks.ActionTooltipKey,
                canCheckAgain: false,
                canCopyReport: false,
                canSaveReport: false,
                disabledReasonKey: "ChargeStatusCheckNotAnswered",
                ppmState: ppmState,
                ppmStatusKey: ppmStatusKey,
                showPpmOpen: showPpmOpen,
                showPpmGet: showPpmGet);
        }

        if (!battery.Present || support?.State == DeviceSupportState.NoBattery)
        {
            return Create(
                state: OverviewPageState.NoBattery,
                statusKey: "SupportStateNoBattery",
                sentenceKey: "SupportTextNoBattery",
                showBatteryCard: false,
                showLimitText: false,
                primaryAction: OverviewPrimaryAction.CheckAgain,
                primaryActionLabelKey: "OverviewActionCheckAgain",
                primaryActionHelpKey: "OverviewActionCheckAgainHelp",
                canCheckAgain: !isBusy && !checkNotAnswered,
                canCopyReport: !isBusy && !checkNotAnswered,
                canSaveReport: !isBusy && !checkNotAnswered,
                disabledReasonKey: checkNotAnswered ? "ChargeStatusCheckNotAnswered" : isBusy ? "OverviewDisabledBusy" : null,
                ppmState: ppmState,
                ppmStatusKey: ppmStatusKey,
                showPpmOpen: showPpmOpen,
                showPpmGet: showPpmGet);
        }

        if (support is null)
        {
            return Create(
                state: OverviewPageState.CheckingSupport,
                statusKey: "SupportChecking",
                sentenceKey: "SupportCheckingNote",
                showBatteryCard: true,
                showLimitText: false,
                primaryAction: OverviewPrimaryAction.None,
                primaryActionLabelKey: null,
                primaryActionHelpKey: null,
                canCheckAgain: false,
                canCopyReport: false,
                canSaveReport: false,
                disabledReasonKey: "OverviewDisabledChecking",
                ppmState: ppmState,
                ppmStatusKey: ppmStatusKey,
                showPpmOpen: showPpmOpen,
                showPpmGet: showPpmGet);
        }

        bool showLimit = support.ChargeLimitAvailable && support.CurrentLimit is not null;
        string? busyReason = isBusy ? "OverviewDisabledBusy" : null;

        if (support.State == DeviceSupportState.Supported)
        {
            return Create(
                state: OverviewPageState.Supported,
                statusKey: "SupportStateSupported",
                sentenceKey: "SupportTextSupported",
                showBatteryCard: true,
                showLimitText: showLimit,
                primaryAction: OverviewPrimaryAction.OpenCharging,
                primaryActionLabelKey: "OverviewActionOpenCharging",
                primaryActionHelpKey: "OverviewActionOpenChargingHelp",
                canCheckAgain: !isBusy,
                canCopyReport: !isBusy,
                canSaveReport: !isBusy,
                disabledReasonKey: busyReason,
                ppmState: ppmState,
                ppmStatusKey: ppmStatusKey,
                showPpmOpen: showPpmOpen,
                showPpmGet: showPpmGet);
        }

        if (support.BetaActive)
        {
            return Create(
                state: OverviewPageState.BetaActive,
                statusKey: "OverviewStateBetaActive",
                sentenceKey: "SupportTextOnTestListBeta",
                showBatteryCard: true,
                showLimitText: showLimit,
                primaryAction: OverviewPrimaryAction.OpenCharging,
                primaryActionLabelKey: "OverviewActionOpenCharging",
                primaryActionHelpKey: "OverviewActionOpenChargingHelp",
                canCheckAgain: !isBusy,
                canCopyReport: !isBusy,
                canSaveReport: !isBusy,
                disabledReasonKey: busyReason,
                ppmState: ppmState,
                ppmStatusKey: ppmStatusKey,
                showPpmOpen: showPpmOpen,
                showPpmGet: showPpmGet);
        }

        if (LimitChangeBlocks.Of(support.State) is var block and not LimitChangeBlock.None)
        {
            return Create(
                state: OverviewPageState.CannotChange,
                statusKey: "SupportState" + support.State,
                sentenceKey: LimitChangeBlocks.StatusKey(block),
                showBatteryCard: true,
                showLimitText: false,
                primaryAction: OverviewPrimaryAction.ShowMakerSteps,
                primaryActionLabelKey: LimitChangeBlocks.ActionLabelKey,
                primaryActionHelpKey: LimitChangeBlocks.ActionTooltipKey,
                canCheckAgain: !isBusy,
                canCopyReport: !isBusy,
                canSaveReport: !isBusy,
                disabledReasonKey: busyReason,
                ppmState: ppmState,
                ppmStatusKey: ppmStatusKey,
                showPpmOpen: showPpmOpen,
                showPpmGet: showPpmGet);
        }

        if (support.State == DeviceSupportState.OnTestList)
        {
            return Create(
                state: OverviewPageState.OnTestList,
                statusKey: "SupportStateOnTestList",
                sentenceKey: "SupportTextOnTestList",
                showBatteryCard: true,
                showLimitText: false,
                primaryAction: OverviewPrimaryAction.OpenSettings,
                primaryActionLabelKey: "OverviewActionEnableBeta",
                primaryActionHelpKey: "OverviewActionEnableBetaHelp",
                canCheckAgain: !isBusy,
                canCopyReport: !isBusy,
                canSaveReport: !isBusy,
                disabledReasonKey: busyReason,
                ppmState: ppmState,
                ppmStatusKey: ppmStatusKey,
                showPpmOpen: showPpmOpen,
                showPpmGet: showPpmGet);
        }

        if (support.State == DeviceSupportState.OneStepMissing)
        {
            return Create(
                state: OverviewPageState.OneStepMissing,
                statusKey: support.TitleKey,
                sentenceKey: support.DriverCause switch
                {
                    OneStepCause.DriverNotAnswering => "SupportTextDriverNotAnswering",
                    OneStepCause.CheckIncomplete => "SupportTextCheckIncomplete",
                    _ => "SupportTextOneStepMissing",
                },
                showBatteryCard: true,
                showLimitText: false,
                primaryAction: OverviewPrimaryAction.CheckAgain,
                primaryActionLabelKey: "OverviewActionCheckAgain",
                primaryActionHelpKey: "OverviewActionCheckAgainHelp",
                canCheckAgain: !isBusy,
                canCopyReport: !isBusy,
                canSaveReport: !isBusy,
                disabledReasonKey: busyReason,
                ppmState: ppmState,
                ppmStatusKey: ppmStatusKey,
                showPpmOpen: showPpmOpen,
                showPpmGet: showPpmGet);
        }

        return Create(
            state: OverviewPageState.MonitorMode,
            statusKey: "SupportStateMonitorMode",
            sentenceKey: "SupportTextMonitorMode",
            showBatteryCard: true,
            showLimitText: false,
            primaryAction: OverviewPrimaryAction.CopyReport,
            primaryActionLabelKey: "OverviewActionCopyReport",
            primaryActionHelpKey: "OverviewActionCopyReportHelp",
            canCheckAgain: !isBusy,
            canCopyReport: !isBusy,
            canSaveReport: !isBusy,
            disabledReasonKey: busyReason,
            ppmState: ppmState,
            ppmStatusKey: ppmStatusKey,
            showPpmOpen: showPpmOpen,
            showPpmGet: showPpmGet);
    }

    private static (OverviewPpmState State, string StatusKey, bool ShowOpen, bool ShowGet) BuildPpm(PowerPlanManagerLaunch? ppm)
    {
        if (ppm is null)
            return (OverviewPpmState.Checking, "OverviewPpmChecking", false, false);
        if (ppm.Unknown)
            return (OverviewPpmState.Unknown, "OverviewPpmUnknown", false, false);
        if (ppm.AppsFolderTarget is not null)
            return (OverviewPpmState.Installed, "OverviewPpmInstalled", true, false);
        return (OverviewPpmState.NotInstalled, "OverviewPpmNotInstalled", false, true);
    }

    private static OverviewPageStateModel Create(
        OverviewPageState state,
        string statusKey,
        string sentenceKey,
        bool showBatteryCard,
        bool showLimitText,
        OverviewPrimaryAction primaryAction,
        string? primaryActionLabelKey,
        string? primaryActionHelpKey,
        bool canCheckAgain,
        bool canCopyReport,
        bool canSaveReport,
        string? disabledReasonKey,
        OverviewPpmState ppmState,
        string ppmStatusKey,
        bool showPpmOpen,
        bool showPpmGet)
    {
        bool primaryBlocked = primaryAction switch
        {
            OverviewPrimaryAction.None => true,
            OverviewPrimaryAction.CheckAgain => !canCheckAgain,
            OverviewPrimaryAction.CopyReport => !canCopyReport,
            _ => false,
        };

        return new OverviewPageStateModel(
            State: state,
            StatusKey: statusKey,
            SentenceKey: sentenceKey,
            ShowBatteryCard: showBatteryCard,
            ShowLimitText: showLimitText,
            PrimaryAction: primaryAction,
            PrimaryActionLabelKey: primaryActionLabelKey,
            PrimaryActionHelpKey: primaryActionHelpKey,
            CanRunPrimaryAction: !primaryBlocked,
            PrimaryActionDisabledReasonKey: primaryAction != OverviewPrimaryAction.None && primaryBlocked ? disabledReasonKey : null,
            CanCheckAgain: canCheckAgain,
            CheckAgainDisabledReasonKey: canCheckAgain ? null : disabledReasonKey,
            CanCopyReport: canCopyReport,
            CopyReportDisabledReasonKey: canCopyReport ? null : disabledReasonKey,
            CanSaveReport: canSaveReport,
            SaveReportDisabledReasonKey: canSaveReport ? null : disabledReasonKey,
            PpmState: ppmState,
            PpmStatusKey: ppmStatusKey,
            ShowPpmOpen: showPpmOpen,
            ShowPpmGet: showPpmGet);
    }
}
