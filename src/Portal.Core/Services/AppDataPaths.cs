namespace Portal.Core.Services;

/// <summary>
/// The one place every app data path comes from: settings, history, charge intent and originals, reports, logs and the
/// test flag files. A normal start uses the package's LocalFolder; a check run uses its --data-root and nothing else.
/// </summary>
public sealed class AppDataPaths
{
    private static AppDataPaths? _current;
    private readonly string _documents;

    private AppDataPaths(string root, bool checkRun, string documents, string localAppData)
    {
        Root = root;
        IsCheckRun = checkRun;
        _documents = documents;
        LocalAppData = localAppData;
    }

    /// <summary>The app's own data folder.</summary>
    public string Root { get; }

    public bool IsCheckRun { get; }

    /// <summary>
    /// Where read-only probes of other apps look (%LOCALAPPDATA% normally). In a check run it is a folder inside the data
    /// root, so even a probe that was somehow created could only see the check run's own files.
    /// </summary>
    public string LocalAppData { get; }

    /// <summary>The folder the test flag files (fake-battery.flag, test-quiet.flag) are read from. Only ever read.</summary>
    public string FlagFolder => Root;

    /// <summary>State files: the simulated subfolder with the simulated battery on, so real state is never touched. A check run's root is already isolated.</summary>
    public string StateFolder(bool simulated) =>
        IsCheckRun ? Root : Battery.AppStateFolder.Resolve(Root, simulated);

    public string LogsFolder => Path.Combine(Root, "logs");

    /// <summary>Where a saved diagnostics report goes: Documents normally, the state folder for simulated or check runs.</summary>
    public string ReportsFolder(bool simulated) =>
        simulated || IsCheckRun ? Path.Combine(StateFolder(simulated), "reports") : _documents;

    /// <summary>A normal start: the package's LocalFolder.</summary>
    public static AppDataPaths ForPackage(string localFolder, string documents, string localAppData) =>
        new(localFolder, checkRun: false, documents, localAppData);

    /// <summary>A check run: everything under <paramref name="dataRoot"/> (already checked by <see cref="LaunchGuard"/>).</summary>
    public static AppDataPaths ForCheckRun(string dataRoot)
    {
        string root = LaunchGuard.DriveLetterPath(dataRoot) ?? Path.TrimEndingDirectorySeparator(Path.GetFullPath(dataRoot));
        return new(root, checkRun: true, Path.Combine(root, "documents"), Path.Combine(root, "probe-localappdata"));
    }

    /// <summary>The user's real %LOCALAPPDATA%, for the launch guard only.</summary>
    public static string RealLocalAppData() => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    /// <summary>The package's real LocalFolder, or null when the process has no package identity. Read-only.</summary>
    public static string? TryPackageLocalFolder()
    {
        try { return Windows.Storage.ApplicationData.Current.LocalFolder.Path; }
        catch (Exception) { return null; }
    }

    /// <summary>The paths for this process. Set once at startup; a normal packaged start falls back to the package's LocalFolder.</summary>
    public static AppDataPaths Current
    {
        get => _current ??= ForPackage(
            Windows.Storage.ApplicationData.Current.LocalFolder.Path,
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
        set => _current = value;
    }
}

/// <summary>The check run's own log, under &lt;data-root&gt;\logs. Does nothing outside a check run.</summary>
public static class CheckRunLog
{
    public const string FileName = "check-run.log";
    private static readonly object Gate = new();
    private static string? _path;

    public static string? Path => _path;

    public static void Configure(string logsFolder)
    {
        Directory.CreateDirectory(logsFolder);
        _path = System.IO.Path.Combine(logsFolder, FileName);
    }

    public static void Write(string line)
    {
        if (_path is not { } path) return;
        try
        {
            lock (Gate)
                File.AppendAllText(path, $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff zzz} {line}{Environment.NewLine}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
