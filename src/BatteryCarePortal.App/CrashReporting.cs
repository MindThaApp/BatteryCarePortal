using Portal.Core.Battery;
using Portal.Core.Services;
using Sentry;
using Sentry.Protocol;

namespace BatteryCarePortal;

/// <summary>
/// Crash reports through Sentry (EU region), behind the user's opt-in. The SDK is started only while the setting is on, so an
/// exception raised before consent (or with the setting off) is never kept and never sent later. Every event passes
/// <see cref="CrashCallbacks"/>: paths, the user name and the PC name are replaced and the server name, user details and request data are dropped.
/// No tracing, no profiling, no user feedback, no battery serials or history. Never started in tests, harness runs, fake-battery
/// mode, or when no DSN was compiled in (<c>secrets\sentry-dsn.txt</c> at build time).
/// </summary>
internal static class CrashReporting
{
    private static readonly object Gate = new();
    private static volatile Running? _running;
    private static bool _ended;

    // Null in the app. The tests set it to put a transport of their own in place of the network before the SDK starts.
    internal static Action<SentryOptions>? OptionsForTests;

    public static bool IsRunning => _running is not null;

    // One start of the library: its own block, and how to tell it not to wait for its queue.
    private sealed record Running(IDisposable Library, CrashSendGate Gate, Action DoNotWait);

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
            // A late read of the setting must not start it again while the app quits.
            if (_ended) return;
            bool run = CrashReportPolicy.MayReport(CrashReportConfig.Dsn, userOptedIn || TestOverride, Blocked);
            // Blocked and not stopped yet: it cannot be opened again, so a new start gets a new one.
            if (run && _running is { Gate.IsOpen: false }) SwitchOff();
            if (run == (_running is not null)) return;
            if (!run)
            {
                SwitchOff();
                return;
            }

            try { _running = Start(); }
            catch (Exception) { _running = null; }
        }
    }

    /// <summary>
    /// The first step of a switch off: from now on nothing leaves the PC, also not what waits in the library. Returns at
    /// once, also while another thread stops the library; <see cref="Apply"/> then stops it.
    /// </summary>
    public static void Block() => _running?.Gate.Close();

    // Kept apart so that a run that never reports never loads the SDK.
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static Running Start()
    {
        CrashReportRedactor redactor = CrashReportRedactor.ForThisPc(AppContext.BaseDirectory);
        var gate = new CrashSendGate();
        SentryOptions? used = null;
        IDisposable library = SentrySdk.Init(options =>
        {
            used = options;
            Configure(options, redactor, gate);
        });
        return new Running(library, gate, () => { if (used is not null) used.ShutdownTimeout = TimeSpan.Zero; });
    }

    private static void Configure(SentryOptions options, CrashReportRedactor redactor, CrashSendGate gate)
    {
        options.Dsn = CrashReportConfig.Dsn;
        options.Debug = false;
        options.SendDefaultPii = false;
        options.IsEnvironmentUser = false;
        options.IsGlobalModeEnabled = true;
        options.AutoSessionTracking = false;
        options.Release = AppVersion();
        options.Environment = TestOverride ? "dev-test" : CrashReportPolicy.NormalizeChannel(CrashReportConfig.Channel);
        options.AttachStacktrace = false;
        options.SendClientReports = false;
        options.MaxBreadcrumbs = 30;
        options.TracesSampleRate = 0;
        options.ProfilesSampleRate = 0;
        options.ShutdownTimeout = TimeSpan.FromSeconds(2);
        // Unobserved task exceptions are captured by our own handler, as handled.
        options.DisableUnobservedTaskExceptionCapture();
        CrashCallbacks.Register(options, redactor, gate);
        OptionsForTests?.Invoke(options);
        // Last, so that the block sits directly above whatever does the network call.
        Func<HttpMessageHandler>? network = options.CreateHttpMessageHandler;
        options.CreateHttpMessageHandler = () => gate.Guard(network?.Invoke() ?? new HttpClientHandler());
    }

    private static string AppVersion()
    {
        if (System.OperatingSystem.IsWindows())
        {
            try
            {
                Windows.ApplicationModel.PackageVersion v = Windows.ApplicationModel.Package.Current.Id.Version;
                return $"{v.Major}.{v.Minor}.{v.Build}.{v.Revision}";
            }
            catch (Exception) { }
        }
        return System.Diagnostics.FileVersionInfo.GetVersionInfo(Environment.ProcessPath ?? string.Empty).FileVersion ?? "unknown";
    }

    public static void CaptureCrash(Exception? exception, string source, bool handled)
    {
        if (_running is not { Gate.IsOpen: true } || exception is null) return;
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

    /// <summary>On quit: lets a pending event leave (bounded) and stops the SDK. Final: nothing starts it again in this run.</summary>
    public static void Shutdown()
    {
        lock (Gate)
        {
            _ended = true;
            if (_running is null) return;
            // Switched off a moment ago: what waits is not sent, and quitting does not wait for it.
            if (!_running.Gate.IsOpen)
            {
                SwitchOff();
                return;
            }
            try { SentrySdk.Flush(TimeSpan.FromSeconds(2)); } catch (Exception) { }
            Stop();
        }
    }

    // The tests share one process, and each of them is a run of its own.
    internal static void NewRunForTests()
    {
        lock (Gate) _ended = false;
    }

    // The user's off: first nothing more may be sent, then the library stops without waiting for its queue or the network.
    private static void SwitchOff()
    {
        _running?.Gate.Close();
        _running?.DoNotWait();
        Stop();
    }

    private static void Stop()
    {
        try { _running?.Library.Dispose(); } catch (Exception) { }
        _running = null;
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
}
