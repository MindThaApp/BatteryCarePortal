namespace Portal.Core.Localization;

public enum LanguageKeepStatusKind
{
    Idle,
    Quitting,
    AwaitingDecision,
    Expired,
    Kept,
    Reverted,
}

public enum LanguageKeepPrimaryAction
{
    None,
    Keep,
    GoBack,
}

public readonly record struct LanguageKeepControlState(
    bool Visible,
    bool Enabled,
    bool IsPrimary,
    string? LabelKey,
    string? DisabledReasonKey)
{
    public static readonly LanguageKeepControlState Hidden = new(false, false, false, null, null);

    public static LanguageKeepControlState Active(string labelKey, bool isPrimary = false) =>
        new(true, true, isPrimary, labelKey, null);

    public static LanguageKeepControlState Disabled(string reasonKey, string labelKey, bool visible = true) =>
        new(visible, false, false, labelKey, reasonKey);
}

public sealed record LanguageKeepInput(
    bool HasPendingSwitch,
    bool IsQuitting,
    bool IsFinished,
    bool? KeptDecision,
    TimeSpan Remaining,
    string? NewLanguageName,
    bool HasPreviousLanguagePrompt,
    string? NewKeepLabel,
    string? PreviousKeepLabel,
    string? NewGoBackLabel,
    string? PreviousGoBackLabel);

public sealed record LanguageKeepState(
    LanguageKeepStatusKind Kind,
    string StatusKey,
    LanguageKeepPrimaryAction PrimaryAction,
    bool IsVisible,
    bool IsTimerRunning,
    int RemainingSeconds,
    string NewLanguageName,
    bool ShowPreviousLanguage,
    bool ShowPreviousKeepLabel,
    bool ShowPreviousGoBackLabel,
    bool EnterActivatesKeep,
    bool EscapeReverts,
    bool ClosingReverts,
    bool? EffectiveKeptDecision,
    LanguageKeepControlState KeepButton,
    LanguageKeepControlState GoBackButton)
{
    public const string KeepLabelKey = "Language_Keep_Button";
    public const string GoBackLabelKey = "Language_GoBack_Button";

    public static LanguageKeepState Evaluate(LanguageKeepInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        var languageName = string.IsNullOrWhiteSpace(input.NewLanguageName)
            ? string.Empty
            : input.NewLanguageName.Trim();

        if (input.IsQuitting)
        {
            return new LanguageKeepState(
                Kind: LanguageKeepStatusKind.Quitting,
                StatusKey: "LanguageKeep_Status_Quitting",
                PrimaryAction: LanguageKeepPrimaryAction.None,
                IsVisible: false,
                IsTimerRunning: false,
                RemainingSeconds: 0,
                NewLanguageName: languageName,
                ShowPreviousLanguage: false,
                ShowPreviousKeepLabel: false,
                ShowPreviousGoBackLabel: false,
                EnterActivatesKeep: false,
                EscapeReverts: false,
                ClosingReverts: false,
                EffectiveKeptDecision: null,
                KeepButton: LanguageKeepControlState.Hidden,
                GoBackButton: LanguageKeepControlState.Hidden);
        }

        if (!input.HasPendingSwitch)
        {
            return new LanguageKeepState(
                Kind: LanguageKeepStatusKind.Idle,
                StatusKey: "LanguageKeep_Status_Idle",
                PrimaryAction: LanguageKeepPrimaryAction.None,
                IsVisible: false,
                IsTimerRunning: false,
                RemainingSeconds: 0,
                NewLanguageName: string.Empty,
                ShowPreviousLanguage: false,
                ShowPreviousKeepLabel: false,
                ShowPreviousGoBackLabel: false,
                EnterActivatesKeep: false,
                EscapeReverts: false,
                ClosingReverts: false,
                EffectiveKeptDecision: null,
                KeepButton: LanguageKeepControlState.Hidden,
                GoBackButton: LanguageKeepControlState.Hidden);
        }

        if (input.IsFinished)
        {
            var kept = input.KeptDecision == true;
            return new LanguageKeepState(
                Kind: kept ? LanguageKeepStatusKind.Kept : LanguageKeepStatusKind.Reverted,
                StatusKey: kept ? "LanguageKeep_Status_Kept" : "LanguageKeep_Status_Reverted",
                PrimaryAction: LanguageKeepPrimaryAction.None,
                IsVisible: false,
                IsTimerRunning: false,
                RemainingSeconds: 0,
                NewLanguageName: languageName,
                ShowPreviousLanguage: false,
                ShowPreviousKeepLabel: false,
                ShowPreviousGoBackLabel: false,
                EnterActivatesKeep: false,
                EscapeReverts: false,
                ClosingReverts: false,
                EffectiveKeptDecision: kept,
                KeepButton: LanguageKeepControlState.Hidden,
                GoBackButton: LanguageKeepControlState.Hidden);
        }

        if (input.Remaining <= TimeSpan.Zero)
        {
            return new LanguageKeepState(
                Kind: LanguageKeepStatusKind.Expired,
                StatusKey: "LanguageKeep_Status_Expired",
                PrimaryAction: LanguageKeepPrimaryAction.GoBack,
                IsVisible: false,
                IsTimerRunning: false,
                RemainingSeconds: 0,
                NewLanguageName: languageName,
                ShowPreviousLanguage: false,
                ShowPreviousKeepLabel: false,
                ShowPreviousGoBackLabel: false,
                EnterActivatesKeep: false,
                EscapeReverts: false,
                ClosingReverts: false,
                EffectiveKeptDecision: false,
                KeepButton: LanguageKeepControlState.Disabled("LanguageKeep_Disabled_Expired", KeepLabelKey, visible: false),
                GoBackButton: LanguageKeepControlState.Disabled("LanguageKeep_Disabled_Expired", GoBackLabelKey, visible: false));
        }

        var remainingSeconds = (int)Math.Ceiling(input.Remaining.TotalSeconds);
        var showPrevious = input.HasPreviousLanguagePrompt;
        var showPreviousKeep = showPrevious && ShouldShowPreviousLabel(input.PreviousKeepLabel, input.NewKeepLabel);
        var showPreviousGoBack = showPrevious && ShouldShowPreviousLabel(input.PreviousGoBackLabel, input.NewGoBackLabel);

        return new LanguageKeepState(
            Kind: LanguageKeepStatusKind.AwaitingDecision,
            StatusKey: "LanguageKeep_Status_AwaitingDecision",
            PrimaryAction: LanguageKeepPrimaryAction.Keep,
            IsVisible: true,
            IsTimerRunning: true,
            RemainingSeconds: remainingSeconds,
            NewLanguageName: languageName,
            ShowPreviousLanguage: showPrevious,
            ShowPreviousKeepLabel: showPreviousKeep,
            ShowPreviousGoBackLabel: showPreviousGoBack,
            EnterActivatesKeep: true,
            EscapeReverts: true,
            ClosingReverts: true,
            EffectiveKeptDecision: null,
            KeepButton: LanguageKeepControlState.Active(KeepLabelKey, isPrimary: true),
            GoBackButton: LanguageKeepControlState.Active(GoBackLabelKey));
    }

    private static bool ShouldShowPreviousLabel(string? previousLabel, string? newLabel)
    {
        if (string.IsNullOrWhiteSpace(previousLabel))
            return false;

        var trimmedPrevious = previousLabel.Trim();
        var trimmedNew = string.IsNullOrWhiteSpace(newLabel) ? string.Empty : newLabel.Trim();
        return !string.Equals(trimmedPrevious, trimmedNew, StringComparison.Ordinal);
    }
}
