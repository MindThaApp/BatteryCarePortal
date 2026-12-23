using System.Net;
using System.Xml.Linq;
using Portal.Core.Battery;
using Portal.Core.Services;
using Xunit;

namespace Portal.Core.Tests;

/// <summary>The order of the steps behind the crash report switch, the block at the network call and what the pages say.</summary>
public sealed class CrashReportChoiceTests
{
    private readonly List<string> _steps = [];
    private bool _saveFails;

    private CrashReportChoice Choice() => new(
        () => _steps.Add("block"),
        on => _steps.Add(on ? "start" : "stop"),
        on =>
        {
            _steps.Add(on ? "save on" : "save off");
            if (_saveFails) throw new IOException("The file is in use.");
        },
        () => StoredOn);

    private static CrashChoiceRead StoredOn => new(StoredCrashChoice.On, AtomicJsonFile.ReadStatus.Ok);

    /// <summary>As in the app: the run starts with a stored "on".</summary>
    private CrashReportChoice StartedOn()
    {
        CrashReportChoice choice = Choice();
        choice.Start(() => StoredOn);
        Assert.True(choice.IsOn);
        Assert.Equal(["start"], _steps);
        _steps.Clear();
        return choice;
    }

    [Fact]
    public void Off_blocks_first_then_saves_and_then_stops()
    {
        Choice().Set(false);

        Assert.Equal(["block", "save off", "stop"], _steps);
    }

    // The stop throws, as if the app ended there: by then the choice is saved and nothing may leave.
    [Fact]
    public void Off_is_saved_before_the_library_stops()
    {
        bool blocked = false;
        bool? stored = null;
        var choice = new CrashReportChoice(() => blocked = true, _ => throw new InvalidOperationException("Ended here."), on =>
        {
            Assert.True(blocked);
            stored = on;
        }, () => StoredOn);

        Assert.Throws<InvalidOperationException>(() => choice.Set(false));

        Assert.False(stored);
        Assert.False(choice.IsOn);
    }

    [Fact]
    public void The_library_stops_whatever_happens_to_the_block_or_the_save()
    {
        bool stopped = false, saved = false;
        var choice = new CrashReportChoice(() => throw new InvalidOperationException("The block failed."), on => stopped = !on, on => saved = !on, () => StoredOn);

        Assert.Throws<InvalidOperationException>(() => choice.Set(false));
        Assert.True(saved);
        Assert.True(stopped);

        _saveFails = true;
        Choice().Set(false);
        Assert.Equal(["block", "save off", "stop"], _steps);
    }

    [Fact]
    public void On_saves_first_and_then_starts()
    {
        Choice().Set(true);

        Assert.Equal(["save on", "start"], _steps);
    }

    [Fact]
    public void A_failed_save_of_off_has_stopped_and_keeps_the_switch_off()
    {
        _saveFails = true;
        CrashReportChoice choice = StartedOn();

        choice.Set(false);

        Assert.Equal(["block", "save off", "stop"], _steps);
        Assert.Equal(CrashChoiceState.OffNotSaved, choice.State);
        Assert.False(choice.IsOn);
        // A page that opens reads the stored "on"; the switch off stands.
        choice.Refresh();
        Assert.False(choice.IsOn);
        Assert.Equal(["block", "save off", "stop"], _steps);
    }

    [Fact]
    public void A_failed_save_of_on_does_not_start()
    {
        _saveFails = true;
        CrashReportChoice choice = Choice();

        choice.Set(true);

        Assert.Equal(["save on"], _steps);
        Assert.Equal(CrashChoiceState.OnNotSaved, choice.State);
        Assert.False(choice.IsOn);
    }

    // Reports were switched off for this run; a failed switch back on changes nothing about that.
    [Fact]
    public void A_failed_switch_on_after_a_failed_switch_off_stays_off()
    {
        _saveFails = true;
        CrashReportChoice choice = StartedOn();
        choice.Set(false);

        choice.Set(true);

        Assert.Equal(CrashChoiceState.OffNotSaved, choice.State);
        Assert.False(choice.IsOn);
        Assert.DoesNotContain("start", _steps);
    }

    [Fact]
    public void Trying_again_saves_off_again()
    {
        _saveFails = true;
        CrashReportChoice choice = Choice();
        choice.Set(false);
        _steps.Clear();
        _saveFails = false;

        choice.Retry();

        Assert.Equal(["block", "save off", "stop"], _steps);
        Assert.Equal(CrashChoiceState.AsStored, choice.State);
        Assert.False(choice.IsOn);
        choice.Set(true);
        Assert.True(choice.IsOn);
    }

    // Settings and the welcome window are open at once: both show what applies, whichever of them was clicked.
    [Fact]
    public void Two_windows_show_what_applies_after_every_change()
    {
        CrashReportChoice choice = StartedOn();
        bool settings = choice.IsOn, welcome = choice.IsOn;
        choice.Changed += () => settings = choice.IsOn;
        choice.Changed += () => welcome = choice.IsOn;

        foreach ((bool on, bool saveFails, bool applies) in new[]
        {
            (false, false, false), (true, false, true), (false, true, false), (true, true, false),
            (true, false, true), (false, false, false), (true, true, false),
        })
        {
            _saveFails = saveFails;
            choice.Set(on);
            Assert.Equal(applies, choice.IsOn);
            Assert.Equal(applies, settings);
            Assert.Equal(applies, welcome);
        }
    }

    [Fact]
    public void Showing_the_same_again_changes_nothing_and_tells_nobody()
    {
        CrashReportChoice choice = StartedOn();
        int told = 0;
        choice.Changed += () => told++;

        choice.Refresh();
        Assert.Empty(_steps);
        choice.Set(true);

        Assert.Equal(0, told);
        Assert.Equal(["save on", "start"], _steps);
    }

    [Fact]
    public void The_change_is_told_outside_the_lock()
    {
        CrashReportChoice choice = StartedOn();
        bool answered = false;
        // Another thread can use the choice while the pages are being told.
        choice.Changed += () => answered |= Task.Run(choice.Refresh).Wait(TimeSpan.FromSeconds(5));

        choice.Set(false);

        Assert.True(answered);
    }

    [Fact]
    public void The_settings_page_names_the_unsaved_switch_off_and_offers_to_try_again()
    {
        SettingsPageStateModel model = SettingsPageStateModel.Build(crash: CrashChoiceNotice.For(
            new CrashChoiceView(IsOn: false, CrashChoiceState.OffNotSaved, Error: "The file is in use.")));

        Assert.Equal(SettingsPageState.CrashOffNotSaved, model.State);
        Assert.Equal("CrashOffNotSaved", model.StatusKey);
        Assert.Equal("The file is in use.", model.ErrorDetail);
        Assert.True(model.ShowStatusBanner);
        Assert.Equal(SettingsPrimaryAction.RetryCrashSave, model.PrimaryAction);
        Assert.Equal("CrashTryAgain", model.PrimaryActionLabelKey);
        Assert.True(model.CanRunPrimaryAction);
        Assert.True(model.CanEditCrashReporting);
    }

    [Fact]
    public void The_text_for_an_unsaved_switch_off_is_exact()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "src", "BatteryCarePortal.App"))) dir = Path.GetDirectoryName(dir);
        XDocument strings = XDocument.Load(Path.Combine(dir!, "src", "BatteryCarePortal.App", "Strings", "en-US", "Resources.resw"));
        string Value(string key) => strings.Root!.Elements("data").Single(e => (string?)e.Attribute("name") == key).Element("value")!.Value;

        Assert.Equal("Your choice could not be saved. Crash reports are off until you close the app.", Value("CrashOffNotSaved"));
        Assert.Equal("Try again", Value("CrashTryAgain"));
    }

    [Fact]
    public async Task A_closed_gate_lets_no_request_reach_the_network()
    {
        var network = new Network();
        var gate = new CrashSendGate();
        using var invoker = new HttpMessageInvoker(gate.Guard(network));
        using var first = new HttpRequestMessage(HttpMethod.Post, "https://localhost.invalid/");
        using var second = new HttpRequestMessage(HttpMethod.Post, "https://localhost.invalid/");
        (await invoker.SendAsync(first, CancellationToken.None)).Dispose();

        gate.Close();

        Assert.False(gate.IsOpen);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => invoker.SendAsync(second, CancellationToken.None));
        Assert.Equal(1, network.Calls);
    }

    [Fact]
    public async Task Closing_the_gate_cancels_a_request_under_way()
    {
        var network = new Network { Hang = true };
        var gate = new CrashSendGate();
        using var invoker = new HttpMessageInvoker(gate.Guard(network));
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://localhost.invalid/");
        Task<HttpResponseMessage> underWay = invoker.SendAsync(request, CancellationToken.None);

        gate.Close();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => underWay.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    private sealed class Network : HttpMessageHandler
    {
        public bool Hang { get; init; }

        public int Calls { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            if (Hang) await Task.Delay(TimeSpan.FromSeconds(30), cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }
}
