namespace Portal.Core.Battery;

/// <summary>
/// Which card is shown on step 2 of the welcome flow.
/// </summary>
public enum WelcomeLimitMode
{
    /// <summary>The device supports a charge limit and the user can turn it on.</summary>
    Offered,

    /// <summary>Power Plan Manager currently owns charging, so the note card is shown instead.</summary>
    PowerPlanManagerNote,

    /// <summary>Charge limit is not available on this device; the unavailable card is shown.</summary>
    Unavailable,

    /// <summary>The device offers a limit, but the app's saved charge settings stop every change; the unavailable card names the cause.</summary>
    SavedStateBlocked,

    /// <summary>
    /// The laptop's limit cannot be read and the app has none of its own: a limit someone set may be on, so no value is
    /// offered; the unavailable card names the cause.
    /// </summary>
    LimitUnreadable,
    /// <summary>This version cannot change this laptop's limit: the unavailable card names the cause and offers the maker's steps.</summary>
    CannotChange,
}

/// <summary>
/// Platform-neutral projection of Windows StartupTaskState for the welcome flow.
/// </summary>
public enum WelcomeStartupState
{
    Unavailable,
    Disabled,
    DisabledByUser,
    DisabledByPolicy,
    Enabled,
    EnabledByPolicy,
}

/// <summary>
/// Snapshot of inputs that determine the welcome panel's visible controls and enabled states.
/// </summary>
public sealed record WelcomePanelInput(
    FirstRunPlan Plan,
    int StepIndex,
    bool IsBusy,
    bool LimitApplied,
    int? PreferredLimit,
    WelcomeStartupState StartupState,
    bool HasChargeController,
    bool SavedStateUsable = true,
    bool CheckRun = false,
    bool LimitUnreadable = false,
    LimitChangeBlock Block = LimitChangeBlock.None);

/// <summary>
/// Derived state for step 2 (charge limit).
/// </summary>
public sealed record WelcomeLimitSectionState(
    WelcomeLimitMode Mode,
    string HeadingResourceKey,
    string BodyResourceKey,
    bool ShowLimitPanel,
    bool ShowPpmPanel,
    bool ShowUnavailablePanel,
    bool ShowPreferredLimit,
    int? PreferredLimit,
    bool ShowActionButton,
    bool ActionButtonEnabled,
    bool ShowBusyRing,
    bool ShowLimitDoneBanner)
{
    /// <summary>The steps for the laptop maker's own app are offered in the unavailable card.</summary>
    public bool ShowMakerSteps => Mode == WelcomeLimitMode.CannotChange;
}

/// <summary>
/// Derived state for step 3 (startup and notifications).
/// </summary>
public sealed record WelcomeStartupSectionState(
    bool ShowStartupAndNotifyPanels,
    WelcomeStartupState StartupState,
    bool StartupIsOn,
    bool StartupIsBlocked,
    bool StartupSwitchEnabled,
    bool ShowStartupBlockedDetail,
    string? StartupDetailResourceKey);

/// <summary>
/// Result of computing the footer button layout for the available width.
/// </summary>
public readonly record struct WelcomeFooterLayout(bool Stack, bool LeftVertical);

/// <summary>
/// Result of attempting to advance from the current welcome step.
/// </summary>
public readonly record struct WelcomeStepTransition(int StepIndex, bool ShouldFinish);

/// <summary>
/// Complete, immutable UI state for the welcome panel.
/// </summary>
public sealed record WelcomePanelState(
    int StepIndex,
    int StepNumber,
    int TotalSteps,
    bool IsFirstStep,
    bool IsLastStep,
    bool ShowBackButton,
    bool ShowSkipButton,
    bool ShowRecommendedButton,
    string NextButtonResourceKey,
    bool BackButtonEnabled,
    bool NextButtonEnabled,
    bool SkipButtonEnabled,
    bool RecommendedButtonEnabled,
    WelcomeLimitSectionState LimitSection,
    WelcomeStartupSectionState StartupSection)
{
    /// <summary>Why "Start with recommended settings" is disabled (its tooltip), or null when it works.</summary>
    public string? RecommendedDisabledReasonKey { get; init; }
}

/// <summary>
/// Pure state model for <c>WelcomePanel</c>: computes step visibility, footer buttons,
/// charge-limit card mode, startup-switch availability, and layout decisions from explicit inputs.
/// </summary>
public static class WelcomePanelStateModel
{
    public const int PageCount = 3;
    public const double CompactHeroTextFactorThreshold = 1.25;
    public const double CompactHeroHeightThreshold = 280.0;
    public const double MoreCueScrollThreshold = 4.0;

    public static WelcomePanelState Evaluate(WelcomePanelInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(input.Plan);

        int stepIndex = Math.Clamp(input.StepIndex, 0, PageCount - 1);
        bool isFirst = stepIndex == 0;
        bool isLast = stepIndex == PageCount - 1;
        bool busy = input.IsBusy;

        bool blocked = input.Block != LimitChangeBlock.None;
        bool offersLimit = !blocked && input.Plan.OffersChargeLimit && input.SavedStateUsable && !input.LimitUnreadable;
        bool hasPpmNote = input.Plan.Steps.Contains(FirstRunStep.PowerPlanManagerNote);

        WelcomeLimitMode limitMode = blocked ? WelcomeLimitMode.CannotChange
            : offersLimit ? WelcomeLimitMode.Offered
            : input.Plan.OffersChargeLimit
                ? (input.SavedStateUsable ? WelcomeLimitMode.LimitUnreadable : WelcomeLimitMode.SavedStateBlocked)
            : hasPpmNote
                ? WelcomeLimitMode.PowerPlanManagerNote
                : WelcomeLimitMode.Unavailable;

        bool showLimitPanel = limitMode == WelcomeLimitMode.Offered;
        bool showActionButton = showLimitPanel && !input.LimitApplied;

        var limitSection = new WelcomeLimitSectionState(
            Mode: limitMode,
            HeadingResourceKey: offersLimit ? "WelcomeLimitTitle" : "WelcomeLimitTitleOff",
            BodyResourceKey: offersLimit ? "WelcomeLimitBody" : "WelcomeLimitBodyOff",
            ShowLimitPanel: showLimitPanel,
            ShowPpmPanel: limitMode == WelcomeLimitMode.PowerPlanManagerNote,
            ShowUnavailablePanel: limitMode is WelcomeLimitMode.Unavailable or WelcomeLimitMode.SavedStateBlocked or WelcomeLimitMode.LimitUnreadable
                or WelcomeLimitMode.CannotChange,
            ShowPreferredLimit: showLimitPanel && input.PreferredLimit is not null,
            PreferredLimit: showLimitPanel ? input.PreferredLimit : null,
            ShowActionButton: showActionButton,
            ActionButtonEnabled: showActionButton && !busy && input.HasChargeController,
            ShowBusyRing: busy,
            ShowLimitDoneBanner: showLimitPanel && input.LimitApplied);

        bool startupOffered = input.Plan.Steps.Contains(FirstRunStep.StartWithWindows);
        bool startupIsOn = IsStartupEnabled(input.StartupState);
        bool startupIsBlocked = IsStartupBlocked(input.StartupState);
        // A check run never changes the real Start with Windows entry: the switch is off and says why.
        bool startupSwitchEnabled = startupOffered && !input.CheckRun && !startupIsBlocked && input.StartupState != WelcomeStartupState.Unavailable;
        string? startupDetailKey = input.CheckRun ? "FirstRunStartupCheckRun" : startupIsBlocked ? "FirstRunStartupBlocked" : null;

        var startupSection = new WelcomeStartupSectionState(
            ShowStartupAndNotifyPanels: startupOffered,
            StartupState: input.StartupState,
            StartupIsOn: startupIsOn,
            StartupIsBlocked: startupIsBlocked,
            StartupSwitchEnabled: startupSwitchEnabled,
            ShowStartupBlockedDetail: startupOffered && startupDetailKey is not null,
            StartupDetailResourceKey: startupDetailKey);

        return new WelcomePanelState(
            StepIndex: stepIndex,
            StepNumber: stepIndex + 1,
            TotalSteps: PageCount,
            IsFirstStep: isFirst,
            IsLastStep: isLast,
            ShowBackButton: !isFirst,
            ShowSkipButton: !isLast,
            ShowRecommendedButton: !isLast,
            NextButtonResourceKey: isLast ? "FirstRunDone" : "FirstRunNext",
            BackButtonEnabled: !busy && !isFirst,
            NextButtonEnabled: !busy,
            SkipButtonEnabled: !busy,
            // The recommended settings finish the welcome; while the saved charge settings block every change the user
            // should see the cause first (on the Charging page), so the button says why it is off.
            RecommendedButtonEnabled: !busy && input.SavedStateUsable,
            LimitSection: limitSection,
            StartupSection: startupSection)
        {
            RecommendedDisabledReasonKey = !input.SavedStateUsable ? "WelcomeRecommendedBlockedTip" : busy ? "WelcomeRecommendedBusyTip" : null,
        };
    }

    /// <summary>
    /// The sentence a welcome step shows for a saved-state cause. The welcome has no Check again button, so the locked
    /// cause gets its own text that does not name one; every other cause keeps the Charging page's sentence.
    /// </summary>
    public static string SavedStateTextKey(ChargeStatusKind kind) =>
        kind == ChargeStatusKind.StateFileLocked ? "WelcomeSavedStateLocked" : ChargeStatusSentence.ResourceKey(kind);

    /// <summary>
    /// The value the welcome names on its button and writes on the click, for a laptop that takes a value: the one the app
    /// knows, else a suggestion while the laptop reports that no limit is on. <c>Unreadable</c>: neither, so no button.
    /// </summary>
    public static (int? Value, bool Unreadable) LimitToOffer(ChargeLimitCapabilities caps, ChargeLimitState state, ChargeIntent? intent)
    {
        if (ChargeLimitChoice.Suggestion(caps) is not int suggestion) return (null, false);
        if (ChargeLimitChoice.PreferredValue(caps, state, intent) is int known) return (known, false);
        return state.Limit is null ? (null, true) : (suggestion, false);
    }

    /// <summary>The value <see cref="LimitToOffer"/> gives is only the suggestion: the app knows no value and the laptop reports none.</summary>
    public static bool IsSuggestion(ChargeLimitCapabilities caps, ChargeLimitState state, ChargeIntent? intent) =>
        LimitToOffer(caps, state, intent).Value is not null && ChargeLimitChoice.PreferredValue(caps, state, intent) is null;

    /// <summary>The cause's sentence in the welcome, which has no Check again button: a sentence that names one has its own text here.</summary>
    public static string BlockTextKey(LimitChangeBlock block) =>
        block == LimitChangeBlock.TopUpUnfinished ? "WelcomeTopUpUnfinished" : LimitChangeBlocks.StatusKey(block);

    public static bool IsStartupEnabled(WelcomeStartupState state) =>
        state is WelcomeStartupState.Enabled or WelcomeStartupState.EnabledByPolicy;

    public static bool IsStartupBlocked(WelcomeStartupState state) =>
        state is WelcomeStartupState.DisabledByUser or WelcomeStartupState.DisabledByPolicy;

    public static WelcomeStepTransition StepNext(int currentIndex, bool isBusy)
    {
        int clamped = Math.Clamp(currentIndex, 0, PageCount - 1);
        if (isBusy) return new WelcomeStepTransition(clamped, ShouldFinish: false);
        if (clamped == PageCount - 1) return new WelcomeStepTransition(clamped, ShouldFinish: true);
        return new WelcomeStepTransition(clamped + 1, ShouldFinish: false);
    }

    public static int StepBack(int currentIndex, bool isBusy)
    {
        int clamped = Math.Clamp(currentIndex, 0, PageCount - 1);
        if (isBusy || clamped == 0) return clamped;
        return clamped - 1;
    }

    public static bool CanStartLimitAction(bool isBusy, bool hasChargeController, bool limitApplied) =>
        !isBusy && hasChargeController && !limitApplied;

    public static bool CanToggleStartupOn(bool isLoading, bool switchIsOn, bool switchIsEnabled, WelcomeStartupState currentState, bool checkRun = false) =>
        !checkRun && !isLoading && switchIsOn && switchIsEnabled && !IsStartupEnabled(currentState);

    public static bool CanToggleStartupOff(bool isLoading, bool switchIsOn, bool switchIsEnabled, WelcomeStartupState currentState, bool checkRun = false) =>
        !checkRun && !isLoading && !switchIsOn && switchIsEnabled && IsStartupEnabled(currentState);

    public static bool IsCompactHero(double effectiveTextFactor, double pagesActualHeight) =>
        effectiveTextFactor > CompactHeroTextFactorThreshold || pagesActualHeight < CompactHeroHeightThreshold;

    public static bool ShouldShowMoreCue(double scrollableHeight, double verticalOffset) =>
        scrollableHeight - verticalOffset > MoreCueScrollThreshold;

    public static WelcomeFooterLayout ComputeFooterLayout(double availableWidth, double leftWidth, double rightWidth, double columnSpacing)
    {
        bool stack = leftWidth + rightWidth + columnSpacing > availableWidth;
        bool leftVertical = stack && leftWidth > availableWidth;
        return new WelcomeFooterLayout(stack, leftVertical);
    }
}
