using Portal.Core.Battery;
using Portal.Core.Services;
using Sentry;
using Sentry.Protocol;

namespace BatteryCarePortal;

/// <summary>
/// Crash reports through Sentry (EU region), behind the user's opt-in. The SDK is started only while the setting is on, so an
/// exception raised before consent (or with the setting off) is never kept and never sent later. Every event passes
/// <see cref="BeforeSend"/>: paths, bare file names, the user name and the PC name are replaced and the server name, user details,
/// device identifier, loaded modules, debug images, non-app breadcrumbs and request data are dropped.
/// No tracing, no profiling, no user feedback, no battery serials or history, no disk cache. Never started in tests, harness runs,
/// fake-battery mode, or when no DSN was compiled in (<c>secrets\sentry-dsn.txt</c> at build time).
/// </summary>
internal static class CrashReporting
{
    private static readonly object Gate = new();
    private static volatile bool _enabled;
    private static IDisposable? _sdk;
    private static CrashReportRedactor? _redactor;

    public static bool IsRunning => _sdk is not null;

#if DEBUG
    // Debug builds only: BCP_CRASH_TEST=1 forces consent on and the environment to dev-test (for the single verification event).
    internal static bool TestOverride => Environment.GetEnvironmentVariable("BCP_CRASH_TEST") == "1";
#else
    internal static bool TestOverride => false;
#endif

    private static bool Blocked =>
        !TestOverride && CrashReportPolicy.IsBlocked(Environment.GetEnvironmentVariable, BatteryEnvironment.IsFakeBatteryEnabled);

    /// <summary>Starts or stops the SDK to match the setting. Safe to call again; call after <see cref="AppServices"/> has read the fake-battery flag.</summary>
    public static void Apply(bool userOptedIn)
    {
        lock (Gate)
        {
            bool run = CrashReportPolicy.MayReport(CrashReportConfig.Dsn, userOptedIn || TestOverride, Blocked);
            _enabled = run;
            if (run == (_sdk is not null)) return;
            if (!run)
            {
                Stop();
                return;
            }

            try { _sdk = Start(); }
            catch (Exception) { _enabled = false; _sdk = null; }
        }
    }

    // Kept apart so that a run that never reports never loads the SDK.
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static IDisposable Start()
    {
        _redactor = CrashReportRedactor.ForThisPc(AppContext.BaseDirectory);
        return SentrySdk.Init(Configure);
    }

    private static void Configure(SentryOptions options) =>
        CrashReportScrubber.Configure(
            options,
            CrashReportConfig.Dsn,
            AppVersion(),
            TestOverride ? "dev-test" : CrashReportPolicy.NormalizeChannel(CrashReportConfig.Channel),
            BeforeSend,
            RedactBreadcrumb);

    private static string AppVersion()
    {
        try
        {
            Windows.ApplicationModel.PackageVersion v = Windows.ApplicationModel.Package.Current.Id.Version;
            return $"{v.Major}.{v.Minor}.{v.Build}.{v.Revision}";
        }
        catch (Exception)
        {
            return System.Diagnostics.FileVersionInfo.GetVersionInfo(Environment.ProcessPath ?? string.Empty).FileVersion ?? "unknown";
        }
    }

    public static void CaptureCrash(Exception? exception, string source, bool handled)
    {
        if (!_enabled || !IsRunning || exception is null) return;
        try
        {
            exception.Data[Mechanism.HandledKey] = handled;
            exception.Data[Mechanism.MechanismKey] = source;
            SentrySdk.CaptureException(exception, scope => scope.SetTag("source", source));
            // The process ends next: give the event a moment to leave.
            if (!handled) SentrySdk.Flush(TimeSpan.FromSeconds(2));
        }
        catch (Exception) { }
    }

    /// <summary>On quit: lets a pending event leave (bounded) and stops the SDK.</summary>
    public static void Shutdown()
    {
        lock (Gate)
        {
            if (_sdk is null)
            {
                _enabled = false;
                return;
            }
            try { SentrySdk.Flush(TimeSpan.FromSeconds(2)); } catch (Exception) { }
            _enabled = false;
            Stop();
        }
    }

    private static void Stop()
    {
        _enabled = false;
        try { _sdk?.Dispose(); } catch (Exception) { }
        _sdk = null;
    }

#if DEBUG
    /// <summary>
    /// <c>--crash-test</c> (Debug builds, before any window or WinRT call): sends one message event, flushes and returns the
    /// exit code. The event id goes to %TEMP%\bcp-crash-test.txt.
    /// </summary>
    internal static int RunCrashTest()
    {
        if (string.IsNullOrWhiteSpace(CrashReportConfig.Dsn)) return 2;
        Environment.SetEnvironmentVariable("BCP_CRASH_TEST", "1");
        Apply(userOptedIn: true);
        if (!IsRunning) return 3;
        SentryId id = SentrySdk.CaptureMessage("Battery Care Portal crash reporting test");
        SentrySdk.FlushAsync(TimeSpan.FromSeconds(15)).GetAwaiter().GetResult();
        File.WriteAllText(Path.Combine(Path.GetTempPath(), "bcp-crash-test.txt"), $"{id} {DateTimeOffset.UtcNow:O}");
        Shutdown();
        return id == SentryId.Empty ? 4 : 0;
    }
#endif

    private static SentryEvent? BeforeSend(SentryEvent evt, SentryHint hint) =>
        _redactor is { } redactor ? CrashReportScrubber.BeforeSend(evt, hint, redactor, _enabled, Blocked) : null;

    private static Breadcrumb? RedactBreadcrumb(Breadcrumb crumb) =>
        _redactor is { } redactor ? CrashReportScrubber.RedactBreadcrumb(crumb, redactor, _enabled, Blocked) : null;
}
