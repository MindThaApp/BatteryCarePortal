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

    /// <summary>--contrast-check: draw every page and judge the real pixels (see ContrastCheckMode).</summary>
    public bool ContrastCheck { get; init; }

    /// <summary>--windows-theme=light|dark: the Windows theme a check run acts as if Windows used; null for any other value.</summary>
    public string? WindowsTheme { get; init; }

    /// <summary>--open-tray-flyout: open the tray flyout once the app has started (see TrayFlyoutCheckMode).</summary>
    public bool OpenTrayFlyout { get; init; }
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
    public static readonly IReadOnlyList<string> TestSwitches = ["--check-run", "--data-root", "--offscreen", "--exit-after", "--contrast-check", "--windows-theme", "--open-tray-flyout"];

    /// <summary>True for any switch meant for check runs, with or without a value, so a mistyped value cannot slip past the guard.</summary>
    public static bool IsTestSwitch(string arg) =>
        TestSwitches.Any(s => arg.StartsWith(s, StringComparison.OrdinalIgnoreCase));

    /// <summary>The app's link scheme. Windows starts the app with the link on the command line, by itself or after the marker below.</summary>
    public const string LinkScheme = "battery-care-portal:";

    /// <summary>How the Windows App SDK marks a protocol activation of a packaged app on its command line.</summary>
    public const string ProtocolActivationMarker = "----ms-protocol:";

    /// <summary>True when the command line comes from a link (protocol activation), whose text anyone can choose.</summary>
    public static bool IsLinkActivation(IEnumerable<string> args) => args.Any(a =>
        a is not null && (
            a.StartsWith(ProtocolActivationMarker, StringComparison.OrdinalIgnoreCase) ||
            a.TrimStart('"').StartsWith(LinkScheme, StringComparison.OrdinalIgnoreCase)));

    public static LaunchOptions Parse(IEnumerable<string> args, Func<string, string?> environment)
    {
        string? dataRoot = null;
        bool offScreen = false;
        double? exitAfter = null;
        bool contrastCheck = false;
        string? windowsTheme = null;
        bool openTrayFlyout = false;
        var switches = new List<string>();
        string[] all = args.ToArray();
        // A link never starts a check run or sets a data root: its switches are ignored, whatever the link text holds.
        foreach (string a in IsLinkActivation(all) ? Array.Empty<string>() : all)
        {
            if (a is null || !IsTestSwitch(a)) continue;
            switches.Add(a);
            if (a.StartsWith("--data-root=", StringComparison.OrdinalIgnoreCase)) dataRoot = a["--data-root=".Length..].Trim().Trim('"');
            else if (a.Equals("--offscreen", StringComparison.OrdinalIgnoreCase)) offScreen = true;
            else if (a.Equals("--contrast-check", StringComparison.OrdinalIgnoreCase)) contrastCheck = true;
            else if (a.Equals("--open-tray-flyout", StringComparison.OrdinalIgnoreCase)) openTrayFlyout = true;
            else if (a.StartsWith("--windows-theme=", StringComparison.OrdinalIgnoreCase))
            {
                string theme = a["--windows-theme=".Length..].Trim().ToLowerInvariant();
                windowsTheme = theme is "light" or "dark" ? theme : null;
            }
            else if (a.StartsWith("--exit-after=", StringComparison.OrdinalIgnoreCase) &&
                     double.TryParse(a["--exit-after=".Length..], NumberStyles.Float, CultureInfo.InvariantCulture, out double s) &&
                     double.IsFinite(s) && s > 0)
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
            ContrastCheck = contrastCheck,
            WindowsTheme = windowsTheme,
            OpenTrayFlyout = openTrayFlyout,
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

        // Only a folder on a drive letter: device-namespace (GLOBALROOT), volume (Volume{GUID}) and network (UNC) forms
        // can name the real data without looking like it, so they are refused outright.
        if (DriveLetterPath(root) is not { } full)
            return "Battery Care Portal will not start a check run: --data-root must be a folder on a drive letter, like D:\\checks\\run1.";

        // Judged twice: as written, and as the real target (every folder link followed), so neither a device path prefix
        // nor a junction or symbolic link can point a check run at the real data. A link that cannot be followed to a
        // drive-letter folder (a volume mount, a loop, an unreadable link) refuses the launch.
        if (ResolveRealPathOrNull(full) is not { } real)
            return "Battery Care Portal will not start a check run: --data-root goes through a folder link that cannot be followed.";
        foreach (string candidate in new[] { full, real }.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (Judge(candidate, realLocalFolder, realLocalAppData) is { } refusal) return refusal;
        }
        return null;
    }

    /// <summary>
    /// The path as a full drive-letter path (C:\...), without a \\?\, \\.\ or \??\ prefix, or null for any other form:
    /// UNC shares, \\?\UNC\, \\?\GLOBALROOT\, \\?\Volume{GUID}\, or a bare drive.
    /// </summary>
    public static string? DriveLetterPath(string path)
    {
        string p = path.Trim().Replace('/', '\\');
        foreach (string prefix in new[] { @"\\?\", @"\\.\", @"\??\" })
        {
            if (p.StartsWith(prefix, StringComparison.Ordinal)) { p = p[prefix.Length..]; break; }
        }
        if (p.Length < 3 || !char.IsAsciiLetter(p[0]) || p[1] != ':' || p[2] != '\\') return null;
        try { return Path.TrimEndingDirectorySeparator(Path.GetFullPath(p)); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or IOException) { return null; }
    }

    private static string? Judge(string full, string? realLocalFolder, string realLocalAppData)
    {
        foreach (string? folder in new[] { realLocalFolder, ResolveIfSet(realLocalFolder) })
        {
            if (!string.IsNullOrWhiteSpace(folder) && Overlaps(full, Normalize(folder)))
                return "Battery Care Portal will not start a check run in the app's real data folder.";
        }
        if (string.IsNullOrWhiteSpace(realLocalAppData)) return null;
        foreach (string localAppData in new[] { Normalize(realLocalAppData), ResolveRealPath(Normalize(realLocalAppData)) }.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (IsSameOrInside(localAppData, full))
                return "Battery Care Portal will not start a check run with --data-root at or above %LOCALAPPDATA%.";
            if (IsSameOrInside(full, Path.Combine(localAppData, "Packages")))
                return "Battery Care Portal will not start a check run inside a packaged app's data folder.";
            if (IsSameOrInside(full, Path.Combine(localAppData, "BatteryCarePortal")))
                return "Battery Care Portal will not start a check run in the app's real data folder.";
        }
        return null;
    }

    private static string? ResolveIfSet(string? path) => string.IsNullOrWhiteSpace(path) ? null : ResolveRealPath(Normalize(path));

    /// <summary>
    /// The real location of <paramref name="path"/>: without a \\?\ or \\.\ prefix, and with every existing folder link
    /// (junction or symbolic link) on the way followed to its final target. Parts that do not exist yet are kept as
    /// written. Read-only; never throws.
    /// </summary>
    public static string ResolveRealPath(string path) => ResolveRealPathOrNull(path) ?? path;

    /// <summary>
    /// Like <see cref="ResolveRealPath"/>, but fails closed: null when the path is not a drive-letter path, or when a
    /// folder on the way is a reparse point that cannot be followed to a drive-letter folder (a volume mount, a network
    /// target, a loop or a link that cannot be read).
    /// </summary>
    public static string? ResolveRealPathOrNull(string path)
    {
        if (DriveLetterPath(path) is not { } current) return null;

        // Each pass follows the first link found from the root down; a chain of links is followed at most this often.
        for (int pass = 0; pass < 32; pass++)
        {
            string root = Path.GetPathRoot(current)!;
            string[] parts = current[root.Length..].Split('\\', StringSplitOptions.RemoveEmptyEntries);
            string built = root;
            string? resolved = null;
            for (int i = 0; i < parts.Length; i++)
            {
                built = Path.Combine(built, parts[i]);
                LinkStep step = LinkTargetOf(built);
                if (step == LinkStep.Unresolvable) return null;
                if (step.Target is not { } target) continue;
                resolved = DriveLetterPath(Path.Combine([target, .. parts[(i + 1)..]]));
                if (resolved is null) return null;
                break;
            }
            if (resolved is null) return ExpandShortNames(current);
            current = resolved;
        }
        return null; // still following links after 32 passes: a loop
    }

    private readonly record struct LinkStep(string? Target, bool Failed)
    {
        public static readonly LinkStep None = new(null, false);
        public static readonly LinkStep Unresolvable = new(null, true);
    }

    /// <summary>Expands 8.3 short names (C:\Users\ABCDEF~1) in the part of the path that exists. Read-only.</summary>
    private static string ExpandShortNames(string path)
    {
        if (!path.Contains('~')) return path;
        try
        {
            string existing = path;
            while (!Directory.Exists(existing) && Path.GetDirectoryName(existing) is { } parent) existing = parent;
            var buffer = new System.Text.StringBuilder(1024);
            uint length = GetLongPathNameW(existing, buffer, (uint)buffer.Capacity);
            if (length == 0 || length >= buffer.Capacity) return path;
            return Normalize(buffer + path[existing.Length..]);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or IOException)
        {
            return path;
        }
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
    private static extern uint GetLongPathNameW(string shortPath, System.Text.StringBuilder longPath, uint bufferLength);

    // One step: a plain folder (or one that does not exist yet), a link with its drive-letter target, or a reparse point
    // that cannot be followed to a drive-letter folder.
    private static LinkStep LinkTargetOf(string folder)
    {
        try
        {
            var info = new DirectoryInfo(folder);
            if (!info.Exists) return LinkStep.None;
            if (!info.Attributes.HasFlag(FileAttributes.ReparsePoint)) return LinkStep.None;
            string? raw = info.LinkTarget;
            // Only an absolute drive-letter target is followed. A volume mount (Volume{GUID}\), a network or device
            // target and a relative link are not: the check run is refused rather than guessing where they lead.
            if (string.IsNullOrEmpty(raw)) return LinkStep.Unresolvable;
            return DriveLetterPath(raw) is { } target ? new LinkStep(target, false) : LinkStep.Unresolvable;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException)
        {
            return LinkStep.Unresolvable;
        }
    }

    private static string StripDevicePrefix(string path)
    {
        if (path.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)) return @"\\" + path[8..];
        foreach (string prefix in new[] { @"\\?\", @"\\.\", @"\??\" })
            if (path.StartsWith(prefix, StringComparison.Ordinal)) return path[prefix.Length..];
        return path;
    }

    private static string Normalize(string path) =>
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(StripDevicePrefix(path.Replace('/', '\\'))));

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
