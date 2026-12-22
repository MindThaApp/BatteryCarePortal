namespace Portal.Core.Services;

/// <summary>
/// The contrast check is test-only: it runs only in a check run (its own data root, simulated battery, off-screen), never
/// on a normal start and never from a link. It can imitate the other Windows theme inside its own process.
/// </summary>
public static class ContrastCheckMode
{
    /// <summary>True when this launch runs the contrast check.</summary>
    public static bool Runs(LaunchOptions options) => options.CheckRun && options.ContrastCheck && options.DataRoot is not null;

    /// <summary>"light" or "dark": the Windows theme the check run acts as if Windows used, or null to leave the application theme alone.</summary>
    public static string? ImitatedWindowsTheme(LaunchOptions options) => options.CheckRun ? options.WindowsTheme : null;
}
