using System.Globalization;

namespace Portal.Core.Services;

/// <summary>What the command line and the environment ask for. Every field is for check runs only.</summary>
public sealed record LaunchOptions
{
    /// <summary>--data-root=&lt;folder&gt; or the <see cref="LaunchGuard.DataRootVariable"/> environment variable.</summary>
    public string? DataRoot { get; init; }

    /// <summary>--offscreen: windows are placed outside every display and never activated.</summary>
    public bool OffScreen { get; init; }

    /// <summary>--exit-after=N: quit through the normal exit path after N seconds.</summary>
    public double? ExitAfterSeconds { get; init; }

    /// <summary>True when any check-run switch (or the data-root variable) is present, even a mistyped one.</summary>
    public bool CheckRun { get; init; }

    /// <summary>Every check-run switch that was found, for the check-run log.</summary>
    public IReadOnlyList<string> Switches { get; init; } = Array.Empty<string>();
}

/// <summary>
/// Check runs must name their own data folder and can never reach real user data or real battery hardware.
/// Same rule as the other Portal apps: a check-run switch without a usable --data-root refuses to start.
/// </summary>
public static class LaunchGuard
{
    public const string DataRootVariable = "BCP_DATA_ROOT";

    /// <summary>Exit code when the launch is refused before anything starts.</summary>
    public const int RefusedExitCode = 2;

    /// <summary>Exit code when a check run would have loaded a real hardware provider.</summary>
    public const int RealProviderExitCode = 3;

    /// <summary>Every switch meant for check runs. A new test switch must be added here so the guard sees it.</summary>
    public static readonly IReadOnlyList<string> TestSwitches = ["--check-run", "--data-root", "--offscreen", "--exit-after"];

    /// <summary>True for any switch meant for check runs, with or without a value, so a mistyped value cannot slip past the guard.</summary>
    public static bool IsTestSwitch(string arg) =>
        TestSwitches.Any(s => arg.StartsWith(s, StringComparison.OrdinalIgnoreCase));

    public static LaunchOptions Parse(IEnumerable<string> args, Func<string, string?> environment)
    {
        string? dataRoot = null;
        bool offScreen = false;
        double? exitAfter = null;
        var switches = new List<string>();
        foreach (string a in args)
        {
            if (!IsTestSwitch(a)) continue;
            switches.Add(a);
            if (a.StartsWith("--data-root=", StringComparison.OrdinalIgnoreCase)) dataRoot = a["--data-root=".Length..].Trim().Trim('"');
            else if (a.Equals("--offscreen", StringComparison.OrdinalIgnoreCase)) offScreen = true;
            else if (a.StartsWith("--exit-after=", StringComparison.OrdinalIgnoreCase) &&
                     double.TryParse(a["--exit-after=".Length..], NumberStyles.Float, CultureInfo.InvariantCulture, out double s) && s > 0)
                exitAfter = s;
        }

        string? fromEnvironment = environment(DataRootVariable);
        if (!string.IsNullOrWhiteSpace(fromEnvironment))
        {
            switches.Add(DataRootVariable);
            dataRoot ??= fromEnvironment.Trim().Trim('"');
        }

        return new LaunchOptions
        {
            DataRoot = string.IsNullOrWhiteSpace(dataRoot) ? null : dataRoot,
            OffScreen = offScreen,
            ExitAfterSeconds = exitAfter,
            CheckRun = switches.Count > 0,
            Switches = switches,
        };
    }

    /// <summary>
    /// One plain line saying why the app will not start, or null when the launch is allowed.
    /// </summary>
    /// <param name="packaged">The process has package identity.</param>
    /// <param name="realLocalFolder">The packaged app's own LocalFolder, when it is known.</param>
    /// <param name="realLocalAppData">The user's real %LOCALAPPDATA%.</param>
    public static string? Refusal(LaunchOptions options, bool packaged, string? realLocalFolder, string realLocalAppData)
    {
        if (!options.CheckRun)
            return packaged ? null : "Battery Care Portal will not start unpackaged without --data-root=<folder>, so it cannot touch real data.";

        if (options.DataRoot is not { } root)
            return "Battery Care Portal will not start a check run without --data-root=<folder>, so it cannot touch real data.";
        if (!Path.IsPathFullyQualified(root))
            return "Battery Care Portal will not start a check run: --data-root must be a full path.";

        string full = Normalize(root);
        if (!string.IsNullOrWhiteSpace(realLocalFolder) && Overlaps(full, Normalize(realLocalFolder)))
            return "Battery Care Portal will not start a check run in the app's real data folder.";
        if (!string.IsNullOrWhiteSpace(realLocalAppData))
        {
            string localAppData = Normalize(realLocalAppData);
            if (IsSameOrInside(localAppData, full))
                return "Battery Care Portal will not start a check run with --data-root at or above %LOCALAPPDATA%.";
            if (IsSameOrInside(full, Path.Combine(localAppData, "Packages")))
                return "Battery Care Portal will not start a check run inside a packaged app's data folder.";
            if (IsSameOrInside(full, Path.Combine(localAppData, "BatteryCarePortal")))
                return "Battery Care Portal will not start a check run in the app's real data folder.";
        }
        return null;
    }

    private static string Normalize(string path) =>
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(path.Replace('/', '\\')));

    /// <summary>True when <paramref name="path"/> is <paramref name="folder"/> or below it.</summary>
    private static bool IsSameOrInside(string path, string folder)
    {
        folder = Normalize(folder);
        string prefix = folder.EndsWith('\\') ? folder : folder + "\\"; // a drive root keeps its separator
        return path.Equals(folder, StringComparison.OrdinalIgnoreCase) ||
               path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    private static bool Overlaps(string a, string b) => IsSameOrInside(a, b) || IsSameOrInside(b, a);
}
