namespace Portal.Core.Battery;

/// <summary>
/// Which startup overlay (if any) the main window schedules when it launches.
/// </summary>
public enum MainWindowLaunchOverlay
{
    /// <summary>No startup overlay; open directly into the main window.</summary>
    None,

    /// <summary>First-run welcome flow is shown and What's new is marked seen.</summary>
    Welcome,

    /// <summary>What's new is queued and shown when the window is first presented.</summary>
    WhatsNewPending,
}

/// <summary>
/// What the main window should do when asked to show the welcome window.
/// </summary>
public enum MainWindowWelcomeAction
{
    /// <summary>Bring the already-open welcome window to the front.</summary>
    FocusExisting,

    /// <summary>Wait for device support probing to finish before opening the welcome window.</summary>
    WaitForSupport,

    /// <summary>Create and present a new welcome window.</summary>
    CreateAndShow,
}

/// <summary>
/// What the main window should do when the user closes it.
/// </summary>
public enum MainWindowCloseAction
{
    /// <summary>Cancel the close and hide the window to the system tray.</summary>
    HideToTray,

    /// <summary>Allow the window to close because the application is exiting.</summary>
    AllowClose,
}

/// <summary>
/// Snapshot of inputs that determine the main window's initial chrome and startup overlay state.
/// </summary>
public sealed record MainWindowLaunchInput(
    BatterySettings Settings,
    string CurrentVersion,
    bool IsFakeBatteryEnabled);

/// <summary>
/// Derived chrome and startup state for the main window.
/// </summary>
public sealed record MainWindowLaunchState(
    bool ShowSimulatedBadge,
    string? TitleSuffixResourceKey,
    string InitialPageTag,
    MainWindowLaunchOverlay LaunchOverlay,
    bool ShouldShowWelcomeOnLaunch,
    bool ShouldMarkWhatsNewSeenOnLaunch,
    bool WhatsNewPending);

/// <summary>
/// Derived window presentation and deferred-overlay decision for ShowAndActivate.
/// </summary>
public sealed record MainWindowActivateDecision(
    bool ShouldShowWindow,
    bool ShouldActivateWindow,
    bool ShouldRestoreWindow,
    bool ShouldShowWhatsNew,
    bool ShouldMarkWhatsNewSeen,
    bool NextWhatsNewPending);

/// <summary>
/// Derived close decision for AppWindow.Closing.
/// </summary>
public sealed record MainWindowCloseDecision(
    MainWindowCloseAction Action,
    bool CancelClose,
    bool HideWindow);

/// <summary>
/// Pure state model for <c>MainWindow</c>: window chrome, startup overlay selection,
/// welcome readiness gating, close-to-tray behavior, activation, and navigation routing.
/// </summary>
public static class MainWindowStateModel
{
    public const string DefaultPageTag = "Overview";
    public const string SettingsPageTag = "Settings";
    public const string SimulatedTitleSuffixKey = "WindowTitleSimulated";
    public const string SettingsShortcut = "Ctrl+,";
    public const int MaxPrimaryShortcuts = 5;

    private static readonly string[] OrderedPageTags =
    [
        "Overview",
        "Charging",
        "HeatProtection",
        "PowerFlow",
        "History",
        "Settings",
    ];

    private static readonly HashSet<string> KnownPageTags = new(OrderedPageTags, StringComparer.Ordinal);

    /// <summary>All navigation page tags in pane order.</summary>
    public static IReadOnlyList<string> PageTags => OrderedPageTags;

    /// <summary>
    /// Computes the initial chrome and startup overlay state for the main window.
    /// </summary>
    public static MainWindowLaunchState ComputeLaunch(MainWindowLaunchInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(input.Settings);

        string version = input.CurrentVersion ?? string.Empty;
        bool showWelcome = FirstRunLogic.ShouldShow(input.Settings);
        bool whatsNewPending = WhatsNewLogic.ShouldShow(input.Settings.WhatsNewSeenVersion, version, showWelcome);

        MainWindowLaunchOverlay overlay = showWelcome
            ? MainWindowLaunchOverlay.Welcome
            : whatsNewPending
                ? MainWindowLaunchOverlay.WhatsNewPending
                : MainWindowLaunchOverlay.None;

        return new MainWindowLaunchState(
            ShowSimulatedBadge: input.IsFakeBatteryEnabled,
            TitleSuffixResourceKey: input.IsFakeBatteryEnabled ? SimulatedTitleSuffixKey : null,
            InitialPageTag: DefaultPageTag,
            LaunchOverlay: overlay,
            ShouldShowWelcomeOnLaunch: showWelcome,
            ShouldMarkWhatsNewSeenOnLaunch: showWelcome && CanMarkWhatsNewSeen(version),
            WhatsNewPending: whatsNewPending);
    }

    /// <summary>
    /// Formats the main window title, appending the simulated suffix when fake-battery mode is active.
    /// </summary>
    public static string FormatTitle(string appName, string? simulatedSuffix, bool isFakeBatteryEnabled)
    {
        string baseName = appName ?? string.Empty;
        if (!isFakeBatteryEnabled || string.IsNullOrEmpty(simulatedSuffix))
            return baseName;
        return $"{baseName} - {simulatedSuffix}";
    }

    /// <summary>
    /// True when the version string is non-empty and safe to persist as the last seen What's new version.
    /// </summary>
    public static bool CanMarkWhatsNewSeen(string? version) => !string.IsNullOrEmpty(version);

    /// <summary>
    /// Decides what to do when <c>ShowWelcome</c> is invoked.
    /// </summary>
    public static MainWindowWelcomeAction ResolveWelcomeAction(bool isWelcomeAlreadyOpen, bool isSupportReady)
    {
        if (isWelcomeAlreadyOpen) return MainWindowWelcomeAction.FocusExisting;
        if (!isSupportReady) return MainWindowWelcomeAction.WaitForSupport;
        return MainWindowWelcomeAction.CreateAndShow;
    }

    /// <summary>
    /// Decides how to present the window and whether to trigger the pending What's new dialog.
    /// </summary>
    public static MainWindowActivateDecision ComputeActivate(
        bool isQuietMode,
        bool movedToSecondary,
        bool isMinimized,
        bool whatsNewPending,
        string? currentVersion)
    {
        bool shouldShowWindow = !isQuietMode || movedToSecondary;
        bool shouldActivateWindow = !isQuietMode;
        bool shouldRestoreWindow = !isQuietMode && isMinimized;
        bool triggerWhatsNew = shouldShowWindow && whatsNewPending;

        return new MainWindowActivateDecision(
            ShouldShowWindow: shouldShowWindow,
            ShouldActivateWindow: shouldActivateWindow,
            ShouldRestoreWindow: shouldRestoreWindow,
            ShouldShowWhatsNew: triggerWhatsNew,
            ShouldMarkWhatsNewSeen: triggerWhatsNew && CanMarkWhatsNewSeen(currentVersion),
            NextWhatsNewPending: triggerWhatsNew ? false : whatsNewPending);
    }

    /// <summary>
    /// Decides whether closing the window hides it to the tray or allows exit.
    /// </summary>
    public static MainWindowCloseDecision ComputeClose(bool isAppExiting) =>
        isAppExiting
            ? new MainWindowCloseDecision(MainWindowCloseAction.AllowClose, CancelClose: false, HideWindow: false)
            : new MainWindowCloseDecision(MainWindowCloseAction.HideToTray, CancelClose: true, HideWindow: true);

    /// <summary>
    /// True when <paramref name="tag"/> matches one of the main window's registered pages.
    /// </summary>
    public static bool IsKnownPageTag(string? tag) =>
        tag is not null && KnownPageTags.Contains(tag);

    /// <summary>
    /// Returns <paramref name="tag"/> if it is a known page tag, otherwise null.
    /// </summary>
    public static string? ResolvePageTag(string? tag) =>
        IsKnownPageTag(tag) ? tag : null;

    /// <summary>
    /// Returns the keyboard shortcut label for a primary navigation item index (0..4), or null if out of range.
    /// </summary>
    public static string? ShortcutForPrimaryIndex(int index) =>
        index >= 0 && index < MaxPrimaryShortcuts ? $"Ctrl+{index + 1}" : null;

    /// <summary>
    /// Formats a navigation item tooltip with its keyboard shortcut.
    /// </summary>
    public static string FormatNavigationTooltip(string? label, string shortcut) =>
        string.IsNullOrWhiteSpace(label) ? shortcut : $"{label} ({shortcut})";
}
