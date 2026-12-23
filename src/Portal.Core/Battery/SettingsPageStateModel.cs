namespace Portal.Core.Battery;

/// <summary>Explicit state for the Settings page.</summary>
public enum SettingsPageState
{
    LoadFailed,
    CheckingDevice,
    SaveFailed,
    BetaActiveWithChanges,
    BetaActive,
    Customized,
    Ready,
}

/// <summary>Single primary action offered by the Settings page for the current state.</summary>
public enum SettingsPrimaryAction
{
    None,
    ReloadSettings,
    ResetAppearance,
}

/// <summary>Visual severity for the Settings page status banner.</summary>
public enum SettingsStatusSeverity
{
    Informational,
    Warning,
    Error,
}

/// <summary>
/// Unit-tested state model for the Settings page.
/// Every state has one honest status key naming the real cause, a single primary action,
/// and explicit enablement flags with disabled-reason keys for every control group.
/// </summary>
public sealed record SettingsPageStateModel(
    SettingsPageState State,
    string StatusKey,
    string? ErrorDetail,
    bool ShowStatusBanner,
    SettingsStatusSeverity StatusSeverity,
    SettingsPrimaryAction PrimaryAction,
    string? PrimaryActionLabelKey,
    string? PrimaryActionHelpKey,
    bool CanRunPrimaryAction,
    string? PrimaryActionDisabledReasonKey,
    bool CanEditAppearance,
    string? AppearanceDisabledReasonKey,
    bool CanResetAppearance,
    string? ResetAppearanceDisabledReasonKey,
    bool CanEditNotifications,
    string? NotificationsDisabledReasonKey,
    bool CanToggleBeta,
    string? BetaDisabledReasonKey,
    bool CanEditCrashReporting,
    string? CrashReportingDisabledReasonKey,
    bool CanUseAboutActions)
{
    /// <summary>
    /// As the other one; while this version cannot change this laptop's limit, beta testing cannot be turned on (off always works).
    /// While a device check has not answered (<paramref name="checkNotAnswered"/>), the beta switch is off with that reason,
    /// because a changed choice would get no check. The rest of the page works, also when this page started that check.
    /// </summary>
    public static SettingsPageStateModel Build(LimitChangeBlock block, bool isBusy, bool isDefaultAppearance, bool betaOptIn, bool betaActive,
        bool hasSavedOriginals, string? loadError, string? saveError, bool checkNotAnswered = false)
    {
        if (checkNotAnswered)
        {
            const string hangs = "ChargeStatusCheckNotAnswered";
            SettingsPageStateModel idle = Build(block, false, isDefaultAppearance, betaOptIn, betaActive, hasSavedOriginals, loadError, saveError);
            idle = idle with { CanToggleBeta = false, BetaDisabledReasonKey = hangs };
            // A load or save error keeps its own line: it carries its detail and its own action.
            return !string.IsNullOrWhiteSpace(loadError) || !string.IsNullOrWhiteSpace(saveError) ? idle
                : idle with { StatusKey = hangs, ShowStatusBanner = true, StatusSeverity = SettingsStatusSeverity.Warning };
        }
        SettingsPageStateModel model = Build(isBusy, isDefaultAppearance, betaOptIn, betaActive, hasSavedOriginals, loadError, saveError);
        return block == LimitChangeBlock.None || betaOptIn || !model.CanToggleBeta ? model
            : model with { CanToggleBeta = false, BetaDisabledReasonKey = LimitChangeBlocks.StatusKey(block) };
    }

    public static SettingsPageStateModel Build(
        bool isBusy = false,
        bool isDefaultAppearance = true,
        bool betaOptIn = false,
        bool betaActive = false,
        bool hasSavedOriginals = false,
        string? loadError = null,
        string? saveError = null)
    {
        if (!string.IsNullOrWhiteSpace(loadError))
        {
            return new SettingsPageStateModel(
                State: SettingsPageState.LoadFailed,
                StatusKey: "SettingsStateLoadFailed",
                ErrorDetail: loadError,
                ShowStatusBanner: true,
                StatusSeverity: SettingsStatusSeverity.Error,
                PrimaryAction: SettingsPrimaryAction.ReloadSettings,
                PrimaryActionLabelKey: "SettingsActionReload",
                PrimaryActionHelpKey: "SettingsActionReloadHelp",
                CanRunPrimaryAction: !isBusy,
                PrimaryActionDisabledReasonKey: isBusy ? "SettingsDisabledBusy" : null,
                CanEditAppearance: false,
                AppearanceDisabledReasonKey: "SettingsDisabledLoadFailed",
                CanResetAppearance: false,
                ResetAppearanceDisabledReasonKey: "SettingsDisabledLoadFailed",
                CanEditNotifications: false,
                NotificationsDisabledReasonKey: "SettingsDisabledLoadFailed",
                CanToggleBeta: false,
                BetaDisabledReasonKey: "SettingsDisabledLoadFailed",
                CanEditCrashReporting: false,
                CrashReportingDisabledReasonKey: "SettingsDisabledLoadFailed",
                CanUseAboutActions: true);
        }

        if (isBusy)
        {
            return new SettingsPageStateModel(
                State: SettingsPageState.CheckingDevice,
                StatusKey: "SettingsStateCheckingDevice",
                ErrorDetail: null,
                ShowStatusBanner: true,
                StatusSeverity: SettingsStatusSeverity.Informational,
                PrimaryAction: SettingsPrimaryAction.None,
                PrimaryActionLabelKey: null,
                PrimaryActionHelpKey: null,
                CanRunPrimaryAction: false,
                PrimaryActionDisabledReasonKey: null,
                CanEditAppearance: false,
                AppearanceDisabledReasonKey: "SettingsDisabledBusy",
                CanResetAppearance: false,
                ResetAppearanceDisabledReasonKey: "SettingsDisabledBusy",
                CanEditNotifications: false,
                NotificationsDisabledReasonKey: "SettingsDisabledBusy",
                CanToggleBeta: false,
                BetaDisabledReasonKey: "SettingsDisabledBusy",
                CanEditCrashReporting: false,
                CrashReportingDisabledReasonKey: "SettingsDisabledBusy",
                CanUseAboutActions: true);
        }

        bool canReset = !isDefaultAppearance;
        string? resetDisabledReason = canReset ? null : "SettingsDisabledAlreadyDefault";

        if (!string.IsNullOrWhiteSpace(saveError))
        {
            return new SettingsPageStateModel(
                State: SettingsPageState.SaveFailed,
                StatusKey: "SettingsStateSaveFailed",
                ErrorDetail: saveError,
                ShowStatusBanner: true,
                StatusSeverity: SettingsStatusSeverity.Error,
                PrimaryAction: SettingsPrimaryAction.ReloadSettings,
                PrimaryActionLabelKey: "SettingsActionReload",
                PrimaryActionHelpKey: "SettingsActionReloadHelp",
                CanRunPrimaryAction: true,
                PrimaryActionDisabledReasonKey: null,
                CanEditAppearance: true,
                AppearanceDisabledReasonKey: null,
                CanResetAppearance: canReset,
                ResetAppearanceDisabledReasonKey: resetDisabledReason,
                CanEditNotifications: true,
                NotificationsDisabledReasonKey: null,
                CanToggleBeta: true,
                BetaDisabledReasonKey: null,
                CanEditCrashReporting: true,
                CrashReportingDisabledReasonKey: null,
                CanUseAboutActions: true);
        }

        if (betaActive && hasSavedOriginals)
        {
            return new SettingsPageStateModel(
                State: SettingsPageState.BetaActiveWithChanges,
                StatusKey: "SettingsStateBetaActiveWithChanges",
                ErrorDetail: null,
                ShowStatusBanner: true,
                StatusSeverity: SettingsStatusSeverity.Warning,
                PrimaryAction: SettingsPrimaryAction.None,
                PrimaryActionLabelKey: null,
                PrimaryActionHelpKey: null,
                CanRunPrimaryAction: false,
                PrimaryActionDisabledReasonKey: null,
                CanEditAppearance: true,
                AppearanceDisabledReasonKey: null,
                CanResetAppearance: canReset,
                ResetAppearanceDisabledReasonKey: resetDisabledReason,
                CanEditNotifications: true,
                NotificationsDisabledReasonKey: null,
                CanToggleBeta: true,
                BetaDisabledReasonKey: null,
                CanEditCrashReporting: true,
                CrashReportingDisabledReasonKey: null,
                CanUseAboutActions: true);
        }

        if (betaOptIn || betaActive)
        {
            return new SettingsPageStateModel(
                State: SettingsPageState.BetaActive,
                StatusKey: "SettingsStateBetaActive",
                ErrorDetail: null,
                ShowStatusBanner: false,
                StatusSeverity: SettingsStatusSeverity.Informational,
                PrimaryAction: SettingsPrimaryAction.None,
                PrimaryActionLabelKey: null,
                PrimaryActionHelpKey: null,
                CanRunPrimaryAction: false,
                PrimaryActionDisabledReasonKey: null,
                CanEditAppearance: true,
                AppearanceDisabledReasonKey: null,
                CanResetAppearance: canReset,
                ResetAppearanceDisabledReasonKey: resetDisabledReason,
                CanEditNotifications: true,
                NotificationsDisabledReasonKey: null,
                CanToggleBeta: true,
                BetaDisabledReasonKey: null,
                CanEditCrashReporting: true,
                CrashReportingDisabledReasonKey: null,
                CanUseAboutActions: true);
        }

        if (!isDefaultAppearance)
        {
            return new SettingsPageStateModel(
                State: SettingsPageState.Customized,
                StatusKey: "SettingsStateCustomized",
                ErrorDetail: null,
                ShowStatusBanner: false,
                StatusSeverity: SettingsStatusSeverity.Informational,
                PrimaryAction: SettingsPrimaryAction.ResetAppearance,
                PrimaryActionLabelKey: "SettingsActionResetAppearance",
                PrimaryActionHelpKey: "SettingsActionResetAppearanceHelp",
                CanRunPrimaryAction: true,
                PrimaryActionDisabledReasonKey: null,
                CanEditAppearance: true,
                AppearanceDisabledReasonKey: null,
                CanResetAppearance: true,
                ResetAppearanceDisabledReasonKey: null,
                CanEditNotifications: true,
                NotificationsDisabledReasonKey: null,
                CanToggleBeta: true,
                BetaDisabledReasonKey: null,
                CanEditCrashReporting: true,
                CrashReportingDisabledReasonKey: null,
                CanUseAboutActions: true);
        }

        return new SettingsPageStateModel(
            State: SettingsPageState.Ready,
            StatusKey: "SettingsStateReady",
            ErrorDetail: null,
            ShowStatusBanner: false,
            StatusSeverity: SettingsStatusSeverity.Informational,
            PrimaryAction: SettingsPrimaryAction.None,
            PrimaryActionLabelKey: null,
            PrimaryActionHelpKey: null,
            CanRunPrimaryAction: false,
            PrimaryActionDisabledReasonKey: null,
            CanEditAppearance: true,
            AppearanceDisabledReasonKey: null,
            CanResetAppearance: false,
            ResetAppearanceDisabledReasonKey: "SettingsDisabledAlreadyDefault",
            CanEditNotifications: true,
            NotificationsDisabledReasonKey: null,
            CanToggleBeta: true,
            BetaDisabledReasonKey: null,
            CanEditCrashReporting: true,
            CrashReportingDisabledReasonKey: null,
            CanUseAboutActions: true);
    }
}
