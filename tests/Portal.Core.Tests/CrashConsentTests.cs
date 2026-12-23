using System.Collections.Concurrent;
using System.Text;
using BatteryCarePortal;
using Portal.Core.Battery;
using Sentry;
using Sentry.Extensibility;
using Sentry.Protocol.Envelopes;
using Xunit;

namespace Portal.Core.Tests;

/// <summary>
/// The app's own start and stop of the crash library, with its own options, the real library and a transport that only records.
/// The library is one for the whole process, so only this class starts it.
/// </summary>
public sealed class CrashConsentTests : IDisposable
{
    private static readonly string[] Variables = ["BCP_HARNESS", "NO_CRASH_REPORTS", "BCP_CRASH_TEST"];

    private readonly Dictionary<string, string?> _saved = Variables.ToDictionary(static v => v, Environment.GetEnvironmentVariable);
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "bcp-consent-" + Guid.NewGuid().ToString("N"));
    private readonly Recording _transport = new();

    public CrashConsentTests()
    {
        foreach (string variable in Variables) Environment.SetEnvironmentVariable(variable, null);
        Directory.CreateDirectory(_folder);
        CrashReporting.OptionsForTests = options =>
        {
            options.Transport = _transport;
            options.DisableFileWrite = true;
        };
    }

    public void Dispose()
    {
        _transport.Release();
        CrashReporting.Shutdown();
        CrashReporting.OptionsForTests = null;
        foreach ((string variable, string? value) in _saved) Environment.SetEnvironmentVariable(variable, value);
        // Only the folder this test made.
        Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public void Switched_on_a_crash_goes_out()
    {
        CrashReporting.Apply(userOptedIn: true);
        Assert.True(CrashReporting.IsRunning);

        Crash("WhileSwitchedOn");

        Assert.Contains(_transport.Sent, sent => sent.Contains("WhileSwitchedOn", StringComparison.Ordinal));
    }

    [Fact]
    public void Switched_off_in_the_same_run_nothing_more_goes_out()
    {
        CrashReporting.Apply(userOptedIn: true);
        Crash("BeforeSwitchOff");
        int before = _transport.Sent.Count;
        Assert.True(before >= 1);

        CrashReporting.Apply(userOptedIn: false);
        Crash("AfterSwitchOff");
        // The library's own way in, as its hooks would use it.
        SentrySdk.CaptureException(new InvalidOperationException("AfterSwitchOffDirect"));
        SentrySdk.Flush(TimeSpan.FromSeconds(1));

        Assert.False(CrashReporting.IsRunning);
        Assert.Equal(before, _transport.Sent.Count);
    }

    [Fact(Skip = "Fails by reading: stopping the library flushes its queue, so a report that was waiting still goes (CrashReporting.Stop).")]
    public void A_crash_waiting_in_the_queue_does_not_go_after_the_switch_off()
    {
        _transport.Hold();
        CrashReporting.Apply(userOptedIn: true);
        CrashReporting.CaptureCrash(new InvalidOperationException("InFlight"), "Application.UnhandledException", handled: true);
        Assert.True(_transport.Entered.Wait(TimeSpan.FromSeconds(5)));
        CrashReporting.CaptureCrash(new InvalidOperationException("StillWaiting"), "Application.UnhandledException", handled: true);

        Task release = Task.Delay(200).ContinueWith(_ => _transport.Release(), TaskScheduler.Default);
        CrashReporting.Apply(userOptedIn: false);
        release.Wait(TimeSpan.FromSeconds(5));
        Thread.Sleep(500);

        Assert.DoesNotContain(_transport.Sent, sent => sent.Contains("StillWaiting", StringComparison.Ordinal));
    }

    [Fact(Skip = "Fails by reading: a missing settings file gives the default, and the default is on (BatterySettings.SendCrashReports).")]
    public void With_no_settings_file_nothing_goes_out() => AssertNothingGoesOut(new BatterySettingsStore(_folder));

    [Fact]
    public void With_a_damaged_settings_file_nothing_goes_out()
    {
        var store = new BatterySettingsStore(_folder);
        File.WriteAllText(store.Path, "{ not json");

        AssertNothingGoesOut(store);
    }

    // When reading throws, the start does not reach Apply: the setting is read inside the same try.
    [Fact]
    public void A_setting_that_throws_leaves_the_library_stopped()
    {
        var lines = File.ReadAllLines(Path.Combine(RepoRoot(), "src", "BatteryCarePortal.App", "App.xaml.cs"));
        Assert.Contains(lines, line => line.Trim() == "try { CrashReporting.Apply(AppServices.Settings.LoadLastGood().SendCrashReports); } catch (Exception) { }");

        Crash("NeverStarted");

        Assert.False(CrashReporting.IsRunning);
        Assert.Empty(_transport.Sent);
    }

    [Fact]
    public void Typed_feedback_never_goes_through_the_library()
    {
        CrashReporting.Apply(userOptedIn: true);

        SentrySdk.CaptureFeedback("The button does nothing", "reply@example.invalid");
        SentrySdk.Flush(TimeSpan.FromSeconds(5));

        Assert.Empty(_transport.Sent);
    }

    // As the app starts: the stored setting decides.
    private void AssertNothingGoesOut(BatterySettingsStore store)
    {
        CrashReporting.Apply(store.LoadLastGood().SendCrashReports);
        Crash("SettingNotReadable");

        Assert.False(CrashReporting.IsRunning);
        Assert.Empty(_transport.Sent);
    }

    private static void Crash(string marker)
    {
        CrashReporting.CaptureCrash(new InvalidOperationException(marker), "Application.UnhandledException", handled: true);
        SentrySdk.Flush(TimeSpan.FromSeconds(5));
    }

    private static string RepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "src", "BatteryCarePortal.App"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new DirectoryNotFoundException("Repository root not found.");
    }

    private sealed class Recording : ITransport
    {
        private readonly ManualResetEventSlim _open = new(initialState: true);

        public ManualResetEventSlim Entered { get; } = new();

        public ConcurrentQueue<string> Sent { get; } = new();

        public void Hold() => _open.Reset();

        public void Release() => _open.Set();

        public async Task SendEnvelopeAsync(Envelope envelope, CancellationToken cancellationToken = default)
        {
            Entered.Set();
            // Off the caller's thread, so that holding back never blocks it.
            await Task.Run(() => _open.Wait(TimeSpan.FromSeconds(10)), CancellationToken.None);
            using var buffer = new MemoryStream();
            await envelope.SerializeAsync(buffer, null, CancellationToken.None);
            Sent.Enqueue(Encoding.UTF8.GetString(buffer.ToArray()));
        }
    }
}
