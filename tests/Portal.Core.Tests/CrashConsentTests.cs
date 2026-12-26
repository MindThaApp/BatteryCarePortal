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
        CrashReporting.NewRunForTests();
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
        // The block cancels a request under way without waiting for it: only then does the network return.
        Assert.True(_network.Cancelled.Wait(TimeSpan.FromSeconds(5)));
        _network.Release();
        Crash("AfterSwitchOnAgain");
        Thread.Sleep(500);

        string only = Assert.Single(_network.Sent);
        Assert.Contains("AfterSwitchOnAgain", only, StringComparison.Ordinal);
        Assert.DoesNotContain("OldUnderWay", only, StringComparison.Ordinal);
        Assert.DoesNotContain("OldWaiting", only, StringComparison.Ordinal);
    }

    [Fact]
    public void Switching_off_lets_nothing_leave_from_before_the_save_and_then_stops_the_library()
    {
        CrashReporting.Apply(userOptedIn: true);
        Crash("BeforeSwitchOff");
        int before = _network.Sent.Count;
        bool? runningWhileSaving = null;
        var choice = new CrashReportChoice(CrashReporting.Block, CrashReporting.Apply, _ =>
        {
            runningWhileSaving = CrashReporting.IsRunning;
            Crash("WhileSaving");
            // The library's own way in, as its hooks would use it.
            SentrySdk.CaptureException(new InvalidOperationException("WhileSavingDirect"));
            SentrySdk.Flush(TimeSpan.FromSeconds(1));
        }, () => new CrashChoiceRead(StoredCrashChoice.On, AtomicJsonFile.ReadStatus.Ok));

        choice.Set(false);

        // The save does not wait for the library to stop.
        Assert.True(runningWhileSaving);
        Assert.False(CrashReporting.IsRunning);
        Assert.Equal(before, _network.Sent.Count);
    }

    // A long save that fails in the end: what waited and what was under way when the switch went off stays here.
    [Fact]
    public void While_a_long_save_runs_and_then_fails_nothing_leaves()
    {
        _network.Hold();
        CrashReporting.Apply(userOptedIn: true);
        CrashReporting.CaptureCrash(new InvalidOperationException("UnderWay"), "Application.UnhandledException", handled: true);
        Assert.True(_network.Entered.Wait(TimeSpan.FromSeconds(5)));
        CrashReporting.CaptureCrash(new InvalidOperationException("Waiting"), "Application.UnhandledException", handled: true);
        var choice = new CrashReportChoice(CrashReporting.Block, CrashReporting.Apply, _ =>
        {
            // The request under way is cancelled a moment after the block, on another thread; the network comes back later.
            Thread.Sleep(500);
            _network.Release();
            Thread.Sleep(500);
            throw new IOException("The file is in use.");
        }, () => new CrashChoiceRead(StoredCrashChoice.On, AtomicJsonFile.ReadStatus.Ok));

        choice.Set(false);
        Thread.Sleep(500);

        Assert.False(CrashReporting.IsRunning);
        Assert.Equal(CrashChoiceState.OffNotSaved, choice.State);
        Assert.Empty(_network.Sent);
    }

    // The app is ended after the save and before the library has stopped: the next start reads off.
    [Fact]
    public void Ended_while_the_library_stops_the_next_start_sends_nothing()
    {
        var store = new BatterySettingsStore(_folder);
        store.Update(s => s.SendCrashReports = true);
        bool ends = false;
        var choice = new CrashReportChoice(CrashReporting.Block, on =>
        {
            if (ends) throw new InvalidOperationException("The app ended here.");
            CrashReporting.Apply(on);
        }, on => store.Update(s => s.SendCrashReports = on), store.ReadCrash);
        choice.Start(store.ReadCrash);
        ends = true;

        Assert.Throws<InvalidOperationException>(() => choice.Set(false));
        Crash("BetweenSaveAndStop");
        Assert.Equal(StoredCrashChoice.Off, new BatterySettingsStore(_folder).ReadCrashChoice());

        CrashReporting.Shutdown();
        CrashReporting.NewRunForTests();
        CrashReportChoice next = StartWith(new BatterySettingsStore(_folder));
        Crash("NextStart");

        Assert.False(next.IsOn);
        Assert.False(next.Unreadable);
        Assert.False(CrashReporting.IsRunning);
        Assert.Empty(_network.Sent);
    }

    [Fact]
    public void Quitting_right_after_the_block_sends_nothing_and_does_not_wait()
    {
        _network.Hold();
        CrashReporting.Apply(userOptedIn: true);
        CrashReporting.CaptureCrash(new InvalidOperationException("Held"), "Application.UnhandledException", handled: true);
        Assert.True(_network.Entered.Wait(TimeSpan.FromSeconds(5)));

        CrashReporting.Block();
        var watch = Stopwatch.StartNew();
        CrashReporting.Shutdown();

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(1.5), watch.Elapsed.ToString());
        Assert.False(CrashReporting.IsRunning);
        Assert.Empty(_network.Sent);
    }

    [Fact]
    public void When_saving_the_switch_off_fails_nothing_goes_out_and_trying_again_saves()
    {
        var store = new BatterySettingsStore(_folder);
        store.Update(s => s.SendCrashReports = true);
        bool fail = true;
        var choice = new CrashReportChoice(CrashReporting.Block, CrashReporting.Apply, on =>
        {
            if (fail) throw new IOException("The file is in use.");
            store.Update(s => s.SendCrashReports = on);
        }, store.ReadCrash);
        choice.Start(store.ReadCrash);
        Assert.True(CrashReporting.IsRunning);

        choice.Set(false);
        Crash("AfterFailedSwitchOff");

        Assert.False(CrashReporting.IsRunning);
        Assert.Empty(_network.Sent);
        Assert.Equal(CrashChoiceState.OffNotSaved, choice.State);
        Assert.Equal("The file is in use.", choice.Error);
        // The stored choice still says on; the switch shows what is true now.
        Assert.True(store.Load().SendCrashReports);
        Assert.False(choice.IsOn);
        // A page that opens now reads that "on" and starts nothing.
        choice.Refresh();
        Assert.False(CrashReporting.IsRunning);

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
        var choice = new CrashReportChoice(CrashReporting.Block, CrashReporting.Apply, _ => throw new IOException("The file is in use."),
            () => new CrashChoiceRead(StoredCrashChoice.Off, AtomicJsonFile.ReadStatus.Ok));

        choice.Set(true);
        Crash("NotSwitchedOn");

        Assert.False(CrashReporting.IsRunning);
        Assert.Empty(_network.Sent);
        Assert.Equal(CrashChoiceState.OnNotSaved, choice.State);
        Assert.False(choice.IsOn);
    }

    // Never chosen counts as on.
    [Fact]
    public void With_no_settings_file_a_crash_goes_out()
    {
        StartWith(new BatterySettingsStore(_folder));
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

    [Fact]
    public void A_setting_that_throws_leaves_the_library_stopped()
    {
        var store = new BatterySettingsStore(_folder);
        CrashReportChoice choice = NewChoice(store);

        choice.Start(() => throw new InvalidOperationException("The setting cannot be read."));
        Crash("NeverStarted");

        Assert.False(CrashReporting.IsRunning);
        Assert.Empty(_network.Sent);
        Assert.False(choice.IsOn);
        Assert.True(choice.Unreadable);
    }

    [Theory]
    [InlineData("""{"SendCrashReports":true}""", true)]
    [InlineData("{}", false)]
    [InlineData("""{"NotifyPlugIn":false}""", false)]
    [InlineData("""{"Version":2,"NotifyPlugIn":false}""", false)]
    [InlineData("""{"SendCrashReports":false}""", false)]
    [InlineData("""{"SendCrashReports":"yes"}""", false)]
    [InlineData("""{"Version":2,"SendCrashReports":7}""", false)]
    public void The_stored_choice_decides_at_the_start(string content, bool sends)
    {
        var store = new BatterySettingsStore(_folder);
        File.WriteAllText(store.Path, content);

        CrashReportChoice choice = StartWith(store);
        Crash("AtTheStart");

        Assert.Equal(sends, CrashReporting.IsRunning);
        Assert.Equal(sends, choice.IsOn);
        Assert.Equal(sends, _network.Sent.Any(sent => sent.Contains("AtTheStart", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task A_lock_at_the_start_sends_nothing_until_the_stored_on_can_be_read()
    {
        var store = new BatterySettingsStore(_folder);
        store.Update(s => s.SendCrashReports = true);
        var pause = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var choice = new CrashReportChoice(CrashReporting.Block, CrashReporting.Apply, _ => { }, store.ReadCrash, _ => pause.Task);
        using (new FileStream(store.Path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            choice.Start(store.ReadCrash);
            Crash("WhileLocked");
            Assert.False(CrashReporting.IsRunning);
        }

        pause.SetResult();
        await choice.Retrying.WaitAsync(TimeSpan.FromSeconds(10));
        Crash("AfterTheLock");

        Assert.True(CrashReporting.IsRunning);
        Assert.DoesNotContain(_network.Sent, sent => sent.Contains("WhileLocked", StringComparison.Ordinal));
        Assert.Contains(_network.Sent, sent => sent.Contains("AfterTheLock", StringComparison.Ordinal));
    }

    [Fact]
    public async Task After_quitting_a_late_read_does_not_start_the_library_again()
    {
        var store = new BatterySettingsStore(_folder);
        store.Update(s => s.SendCrashReports = true);
        var pause = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var choice = new CrashReportChoice(CrashReporting.Block, CrashReporting.Apply, _ => { }, store.ReadCrash, _ => pause.Task);
        using (new FileStream(store.Path, FileMode.Open, FileAccess.Read, FileShare.None)) choice.Start(store.ReadCrash);

        CrashReporting.Shutdown();
        pause.SetResult();
        await choice.Retrying.WaitAsync(TimeSpan.FromSeconds(10));
        CrashReporting.Apply(userOptedIn: true);
        Crash("AfterQuitting");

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

    private static CrashReportChoice NewChoice(BatterySettingsStore store) =>
        new(CrashReporting.Block, CrashReporting.Apply, on => store.Update(s => s.SendCrashReports = on), store.ReadCrash);

    // As the app starts: one read of the settings decides.
    private static CrashReportChoice StartWith(BatterySettingsStore store)
    {
        CrashReportChoice choice = NewChoice(store);
        choice.Start(() =>
        {
            store.Load(out CrashChoiceRead crash);
            return crash;
        });
        return choice;
    }

    private void AssertNothingGoesOut(BatterySettingsStore store)
    {
        StartWith(store);
        Crash("SettingNotReadable");

        Assert.False(CrashReporting.IsRunning);
        Assert.Empty(_network.Sent);
    }

    private static void Crash(string marker)
    {
        CrashReporting.CaptureCrash(new InvalidOperationException(marker), "Application.UnhandledException", handled: true);
        SentrySdk.Flush(TimeSpan.FromSeconds(5));
    }

    private sealed class Recording : HttpMessageHandler
    {
        private readonly ManualResetEventSlim _open = new(initialState: true);

        public ManualResetEventSlim Entered { get; } = new();

        public ManualResetEventSlim Cancelled { get; } = new();

        public ConcurrentQueue<string> Sent { get; } = new();

        public void Hold() => _open.Reset();

        public void Release() => _open.Set();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Entered.Set();
            // Off the caller's thread, so that holding back never blocks it. A cancelled request is not recorded.
            try
            {
                await Task.Run(() => _open.Wait(TimeSpan.FromSeconds(10), cancellationToken), CancellationToken.None);
            }
            catch (OperationCanceledException)
            {
                Cancelled.Set();
                throw;
            }
            Sent.Enqueue(await request.Content!.ReadAsStringAsync(cancellationToken));
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}") };
        }
    }
}
