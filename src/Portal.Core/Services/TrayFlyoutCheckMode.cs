namespace Portal.Core.Services;

/// <summary>
/// Opening the tray flyout without a click on the tray icon is test-only: a check run has no tray icon. It works only with
/// --check-run itself, the check run's own data root and the simulated battery, never on a normal start and never from a link.
/// </summary>
public static class TrayFlyoutCheckMode
{
    /// <summary>True when this launch opens the tray flyout by itself once the app has started.</summary>
    /// <param name="simulatedBattery">The app runs on the simulated battery and its simulated charge limit.</param>
    public static bool Opens(LaunchOptions options, bool simulatedBattery) =>
        options is { CheckRun: true, OpenTrayFlyout: true, DataRoot: not null } && simulatedBattery
        && options.Switches.Any(s => s.Equals("--check-run", StringComparison.OrdinalIgnoreCase));
}
