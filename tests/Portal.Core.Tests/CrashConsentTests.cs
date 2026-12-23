using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using BatteryCarePortal;
using Portal.Core.Battery;
using Portal.Core.Services;
using Sentry;
using Xunit;

namespace Portal.Core.Tests;

/// <summary>
/// The app's own start and stop of the crash library, with its own options, the real library and, in place of the network, a handler that only records.
/// The library is one for the whole process, so only this class starts it.
/// </summary>
public sealed class CrashConsentTests : IDisposable
{
    private static readonly string[] Variables = ["BCP_HARNESS", "NO_CRASH_REPORTS", "BCP_CRASH_TEST"];

    private readonly Dictionary<string, string?> _saved = Variables.ToDictionary(static v => v, Environment.GetEnvironmentVariable);
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "bcp-consent-" + Guid.NewGuid().ToString("N"));
    private readonly Recording _network = new();

    public CrashConsentTests()
    {
        foreach (string variable in Variables) Environment.SetEnvironmentVariable(variable, null);
        Directory.CreateDirectory(_folder);
        CrashReporting.OptionsForTests = options =>
        {
            // The library's own transport stays; only the network under it is replaced.
            options.CreateHttpMessageHandler = () => _network;
            options.RequestBodyCompressionLevel = CompressionLevel.NoCompression;
            options.DisableFileWrite = true;
        };
    }

    public void Dispose()
    {
        _network.Release();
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

        Assert.Contains(_network.Sent, sent => sent.Contains("WhileSwitchedOn", StringComparison.Ordinal));
    }

    [Fact]
    public void Switched_off_in_the_same_run_nothing_more_goes_out()
    {
        CrashReporting.Apply(userOptedIn: true);
        Crash("BeforeSwitchOff");
        int before = _network.Sent.Count;
        Assert.True(before >= 1);

        CrashReporting.Apply(userOptedIn: false);
        Crash("AfterSwitchOff");
        // The library's own way in, as its hooks would use it.
        SentrySdk.CaptureException(new InvalidOperationException("AfterSwitchOffDirect"));
        SentrySdk.Flush(TimeSpan.FromSeconds(1));

        Assert.False(CrashReporting.IsRunning);
        Assert.Equal(before, _network.Sent.Count);
    }

    [Fact]
    public void A_crash_waiting_in_the_queue_does_not_go_after_the_switch_off()
    {
        _network.Hold();
        CrashReporting.Apply(userOptedIn: true);
        CrashReporting.CaptureCrash(new InvalidOperationException("InFlight"), "Application.UnhandledException", handled: true);
        Assert.True(_network.Entered.Wait(TimeSpan.FromSeconds(5)));
        CrashReporting.CaptureCrash(new InvalidOperationException("StillWaiting"), "Application.UnhandledException", handled: true);

        Task release = Task.Delay(200).ContinueWith(_ => _network.Release(), TaskScheduler.Default);
        CrashReporting.Apply(userOptedIn: false);
        release.Wait(TimeSpan.FromSeconds(5));
        Thread.Sleep(500);

        Assert.DoesNotContain(_network.Sent, sent => sent.Contains("StillWaiting", StringComparison.Ordinal));
        // The one under way is cancelled too.
        Assert.Empty(_network.Sent);
    }

    [Fact]
    public void Switching_off_does_not_wait_for_the_network()
    {
        _network.Hold();
        CrashReporting.Apply(userOptedIn: true);
        CrashReporting.CaptureCrash(new InvalidOperationException("Held"), "Application.UnhandledException", handled: true);
        Assert.True(_network.Entered.Wait(TimeSpan.FromSeconds(5)));

        var watch = Stopwatch.StartNew();
        CrashReporting.Apply(userOptedIn: false);

        // The library's own wait for its queue is two seconds.
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(1.5), watch.Elapsed.ToString());
    }

    [Fact]
    public void Switched_off_and_on_again_a_crash_goes_out_once_and_nothing_old_with_it()
    {
        _network.Hold();
        CrashReporting.Apply(userOptedIn: true);
        CrashReporting.CaptureCrash(new InvalidOperationException("OldUnderWay"), "Application.UnhandledException", handled: true);
        Assert.True(_network.Entered.Wait(TimeSpan.FromSeconds(5)));
        CrashReporting.CaptureCrash(new InvalidOperationException("OldWaiting"), "Application.UnhandledException", handled: true);

        CrashReporting.Apply(userOptedIn: false);
        CrashReporting.Apply(userOptedIn: true);
        _network.Release();
        Crash("AfterSwitchOnAgain");
        Thread.Sleep(500);

        string only = Assert.Single(_network.Sent);
        Assert.Contains("AfterSwitchOnAgain", only, StringComparison.Ordinal);
        Assert.DoesNotContain("OldUnderWay", only, StringComparison.Ordinal);
        Assert.DoesNotContain("OldWaiting", only, StringComparison.Ordinal);
    }

    [Fact]
    public void Switching_off_has_stopped_the_library_before_it_saves()
    {
        CrashReporting.Apply(userOptedIn: true);
        Crash("BeforeSwitchOff");
        int before = _network.Sent.Count;
        bool? runningWhileSaving = null;
        var choice = new CrashReportChoice(CrashReporting.Apply, _ =>
        {
            runningWhileSaving = CrashReporting.IsRunning;
            Crash("WhileSaving");
        });

        choice.Set(false);

        Assert.False(runningWhileSaving);
        Assert.Equal(before, _network.Sent.Count);
    }

    [Fact]
    public void When_saving_the_switch_off_fails_nothing_goes_out_and_trying_again_saves()
    {
        var store = new BatterySettingsStore(_folder);
        store.Update(s => s.SendCrashReports = true);
        bool fail = true;
        var choice = new CrashReportChoice(CrashReporting.Apply, on =>
        {
            if (fail) throw new IOException("The file is in use.");
            store.Update(s => s.SendCrashReports = on);
        });
        CrashReporting.Apply(userOptedIn: true);

        choice.Set(false);
        Crash("AfterFailedSwitchOff");

        Assert.False(CrashReporting.IsRunning);
        Assert.Empty(_network.Sent);
        Assert.Equal(CrashChoiceState.OffNotSaved, choice.State);
        Assert.Equal("The file is in use.", choice.Error);
        // The stored choice still says on; the switch shows what is true now.
        Assert.True(store.Load().SendCrashReports);
        Assert.False(choice.Shown(store.Load().SendCrashReports));

        fail = false;
        choice.Retry();

        Assert.Equal(CrashChoiceState.AsStored, choice.State);
        Assert.Null(choice.Error);
        Assert.False(store.Load().SendCrashReports);
        Assert.False(CrashReporting.IsRunning);
    }

    [Fact]
    public void When_saving_the_switch_on_fails_the_library_is_not_started()
    {
        var choice = new CrashReportChoice(CrashReporting.Apply, _ => throw new IOException("The file is in use."));

        choice.Set(true);
        Crash("NotSwitchedOn");

        Assert.False(CrashReporting.IsRunning);
        Assert.Empty(_network.Sent);
        Assert.Equal(CrashChoiceState.OnNotSaved, choice.State);
        Assert.False(choice.Shown(false));
    }

    // Never chosen counts as on.
    [Fact]
    public void With_no_settings_file_a_crash_goes_out()
    {
        CrashReporting.Apply(new BatterySettingsStore(_folder).LoadLastGood().SendCrashReports);
        Crash("NeverChosen");

        Assert.True(CrashReporting.IsRunning);
        Assert.Contains(_network.Sent, sent => sent.Contains("NeverChosen", StringComparison.Ordinal));
    }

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
        Assert.Empty(_network.Sent);
    }

    [Fact]
    public void Typed_feedback_never_goes_through_the_library()
    {
        CrashReporting.Apply(userOptedIn: true);

        SentrySdk.CaptureFeedback("The button does nothing", "reply@example.invalid");
        SentrySdk.Flush(TimeSpan.FromSeconds(5));

        Assert.Empty(_network.Sent);
    }

    // As the app starts: the stored setting decides.
    private void AssertNothingGoesOut(BatterySettingsStore store)
    {
        CrashReporting.Apply(store.LoadLastGood().SendCrashReports);
        Crash("SettingNotReadable");

        Assert.False(CrashReporting.IsRunning);
        Assert.Empty(_network.Sent);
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

    private sealed class Recording : HttpMessageHandler
    {
        private readonly ManualResetEventSlim _open = new(initialState: true);

        public ManualResetEventSlim Entered { get; } = new();

        public ConcurrentQueue<string> Sent { get; } = new();

        public void Hold() => _open.Reset();

        public void Release() => _open.Set();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Entered.Set();
            // Off the caller's thread, so that holding back never blocks it. A cancelled request is not recorded.
            await Task.Run(() => _open.Wait(TimeSpan.FromSeconds(10), cancellationToken), CancellationToken.None);
            Sent.Enqueue(await request.Content!.ReadAsStringAsync(cancellationToken));
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}") };
        }
    }
}
