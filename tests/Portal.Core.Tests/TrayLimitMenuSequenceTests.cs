using Portal.Core.Battery;
using Portal.Core.Tray;
using Xunit;

namespace Portal.Core.Tests;

/// <summary>
/// The tray icon menu's Charge limit item over whole click sequences, wired as the app wires it: the lock's events reach
/// the item later (on the UI thread), then one status read of the controller follows. After every step the check mark is
/// the laptop's real state, and every click aims at the opposite of what the item showed.
/// </summary>
public sealed class TrayLimitMenuSequenceTests : IDisposable
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "bcp-tray-menu-" + Guid.NewGuid().ToString("N"));
    private readonly FakeBattery _battery = new();
    private readonly ChargeWriteLock _lock = new();
    private readonly ChargeLimitController _controller;
    private readonly TrayLimitItemState _item = new();
    private readonly Queue<bool> _lockEvents = new();

    public TrayLimitMenuSequenceTests()
    {
        _controller = new ChargeLimitController(_battery.Backend, new OriginalStateStore(_folder), new ChargeIntentStore(_folder), null, _lock);
        // Delivered later, as the dispatcher delivers them in the app.
        _lock.HeldChanged += held => { lock (_lockEvents) _lockEvents.Enqueue(held); };
        _item.Capabilities(hasController: true, limitAvailable: true);
    }

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); } catch { }
    }

    private const int On = 80, Off = 100;

    private int? LaptopLimit => _battery.Backend.GetState().Limit;

    private bool LaptopOn => _battery.Backend.GetState().Limit is int limit && limit < 100;

    private void DeliverLockEvents()
    {
        lock (_lockEvents)
            while (_lockEvents.TryDequeue(out bool held)) _item.Writing(held);
    }

    /// <summary>The app's UpdateTray: the lock's events, then one status read off the UI thread.</summary>
    private async Task TrayUpdates()
    {
        DeliverLockEvents();
        ChargeReadWindow read = _controller.BeginRead();
        int? limit = await Task.Run(() => _controller.ReadState().Limit);
        _item.StatusRead(read, savedStateUsable: true, limit);
    }

    /// <summary>The value in the laptop after the step, the check mark for it, and the item on.</summary>
    private void ShowsTheLaptop(string step, int expected)
    {
        Assert.True(expected == LaptopLimit, $"{step}: the laptop's limit is {LaptopLimit}, expected {expected}");
        Assert.True((expected < 100) == _item.ShownOn, $"{step}: the check mark shows {(_item.ShownOn ? "on" : "off")}, the laptop's limit is {expected}");
        Assert.True(_item.IsEnabled, step + ": the item is on");
        Assert.True(LaptopOn == _item.ShownOn, $"{step}: the check mark shows {(_item.ShownOn ? "on" : "off")}, the laptop is {(LaptopOn ? "on" : "off")}");
    }

    /// <summary>The user chose this limit, and the laptop lost it since: a click on "off" knows what to write.</summary>
    private async Task ChoseBefore(int limit)
    {
        Assert.True((await _controller.SetLimitAsync(true, limit)).Succeeded);
        await _battery.Backend.SetLimitAsync(Off);
        await TrayUpdates();
    }

    private async Task ClickMenu(string step, int expected)
    {
        if (ChargeLimitChoice.SavedValue(_controller.LoadIntent()) is null) await ChoseBefore(expected);
        int writes = _battery.Backend.WriteCount;
        Assert.True(_item.IsEnabled, step + ": the item is on before the click");
        // As the app's click handler: what the item showed, then off until the click ended and a read came back.
        bool sawOn = _item.ShownOn;
        Assert.False(_item.Clicked());
        ChargeActionResult result;
        try { result = await ChargeClicks.TrayMenu(_controller, _controller.IssueChange(), sawOn).WaitAsync(Wait); }
        finally { _item.ClickEnded(); }
        Assert.True(_battery.Backend.WriteCount > writes, step + ": the click wrote");
        Assert.True(LaptopOn == !sawOn, $"{step}: the item showed {(sawOn ? "on" : "off")}, the click left the laptop {(LaptopOn ? "on" : "off")} ({result.Status}: {result.Message})");

        // Until the lock's events and a read have come back, the item is off.
        Assert.True(!_item.IsEnabled || _item.ShownOn == LaptopOn, step + ": no click on an old reading");
        await TrayUpdates();
        ShowsTheLaptop(step, expected);
    }

    /// <summary>
    /// Red before the fix: the check mark came from the device check, read once, so after the first click the item kept
    /// showing off, aimed at on again, and the user could never turn the limit off from the menu.
    /// </summary>
    [Fact]
    public async Task On_off_on_off_with_a_page_change_between_and_after_a_top_up_the_item_shows_and_aims_right()
    {
        Assert.False(_item.IsEnabled);                       // nothing read yet
        await TrayUpdates();
        ShowsTheLaptop("start", Off);

        await ClickMenu("on", On);
        await ClickMenu("off", Off);
        await ClickMenu("on again", On);

        // The Charging page turns the limit off while a tray read is under way: that read is older than the write.
        ChargeReadWindow read = _controller.BeginRead();
        int? beforePage = _controller.ReadState().Limit;
        Assert.True((await _controller.SetLimitAsync(false, change: _controller.IssueChange()).WaitAsync(Wait)).Succeeded);
        _item.StatusRead(read, savedStateUsable: true, beforePage);
        Assert.False(_item.IsEnabled && _item.ShownOn != LaptopOn, "page change: the item offers a click on the old reading");
        await TrayUpdates();
        ShowsTheLaptop("page off", Off);

        await ClickMenu("on after the page", On);

        // A top-up turns the limit off for a while; ending it puts it back.
        Assert.True((await _controller.StartTopUpAsync(TimeSpan.FromHours(1), change: _controller.IssueChange()).WaitAsync(Wait)).Succeeded);
        await TrayUpdates();
        ShowsTheLaptop("top-up running", Off);
        Assert.True((await _controller.EndTopUpAsync(change: _controller.IssueChange()).WaitAsync(Wait)).Succeeded);
        await TrayUpdates();
        ShowsTheLaptop("top-up ended", On);

        await ClickMenu("off after the top-up", Off);
        await ClickMenu("on after the top-up", On);
    }

    /// <summary>
    /// Red before the fix: a read that came back between the click and its write's take of the lock ran while nothing
    /// wrote, so the item came back on with the reading from before the click. Mutation red: drop the click gate.
    /// </summary>
    [Fact]
    public async Task A_read_between_the_click_and_its_write_keeps_the_item_off_and_the_next_read_shows_the_write()
    {
        await ChoseBefore(On);
        Assert.False(_item.ShownOn);
        bool sawOn = _item.ShownOn;
        _item.Clicked();

        await TrayUpdates();                                // a battery change reads the laptop before the write starts
        Assert.False(_item.IsEnabled);

        await ChargeClicks.TrayMenu(_controller, _controller.IssueChange(), sawOn).WaitAsync(Wait);
        _item.ClickEnded();
        Assert.False(_item.IsEnabled);
        await TrayUpdates();
        ShowsTheLaptop("after the click", On);
        Assert.True(_item.ShownOn);
    }

    /// <summary>A limit other than 80 (75, set on the Charging page) shows as on, and the click aims at off; the glyph's tick is that value.</summary>
    [Fact]
    public async Task A_limit_of_75_shows_as_on_and_the_click_turns_it_off()
    {
        Assert.True((await _controller.SetLimitAsync(true, 75, change: _controller.IssueChange()).WaitAsync(Wait)).Succeeded);
        await TrayUpdates();
        ShowsTheLaptop("75 from the page", 75);
        Assert.Equal(75, _item.ShownLimit);

        await ClickMenu("off from 75", Off);
        Assert.Equal(Off, _item.ShownLimit);
    }

    /// <summary>The app's own limit is 75 and the laptop lost it: the item shows off, and the click writes 75, not 80.</summary>
    [Fact]
    public async Task With_a_saved_limit_of_75_the_click_on_an_item_showing_off_writes_75()
    {
        Assert.True((await _controller.SetLimitAsync(true, 75, change: _controller.IssueChange()).WaitAsync(Wait)).Succeeded);
        await _battery.Backend.SetLimitAsync(Off);
        await TrayUpdates();
        ShowsTheLaptop("lost", Off);

        await ClickMenu("on again", 75);
        Assert.Equal(75, _item.ShownLimit);
    }

    /// <summary>
    /// Red before the fix, on the path of a real backend: the limit is on, one read is refused (access denied, or any
    /// error after wake), and the menu showed off and could be clicked, so the click could only turn it on.
    /// </summary>
    [Theory]
    [InlineData(80, Portal.Core.Battery.Backends.DeviceIoResult.ErrorAccessDenied)]
    [InlineData(80, 31)]
    [InlineData(60, 31)]
    public async Task One_failed_read_keeps_the_check_and_stops_the_click_until_a_read_works(int percent, int error)
    {
        var driver = new FakeEnergyDriver();
        var wmi = new FakeWmiReader();
        wmi.Add("Win32_ComputerSystem", new() { ["Manufacturer"] = "LENOVO" });
        var backend = new Portal.Core.Battery.Backends.LenovoConservationBackend(wmi, new RecordingExecutor(), driver, null, percent)
        {
            GateContext = new WriteGateContext { BetaOptIn = () => true },
        };
        Assert.True(backend.Detect());
        string folder = Path.Combine(_folder, "lenovo");
        var controller = new ChargeLimitController(backend, new OriginalStateStore(folder), new ChargeIntentStore(folder), null, _lock);
        Assert.True((await controller.SetLimitAsync(true, change: controller.IssueChange()).WaitAsync(Wait)).Succeeded);

        bool Read()
        {
            DeliverLockEvents();
            return _item.StatusRead(controller.BeginRead(), savedStateUsable: true, controller.ReadState().Limit);
        }
        Assert.True(Read());
        Assert.Equal(percent, _item.ShownLimit);

        driver.FailAllWith = error;
        Assert.False(Read());
        Assert.True(_item.ShownOn);
        Assert.Equal(percent, _item.ShownLimit);

        driver.FailAllWith = null;
        Assert.True(Read());
        ChargeActionResult off = await ChargeClicks.TrayMenu(controller, controller.IssueChange(), _item.ShownOn).WaitAsync(Wait);
        Assert.True(off.Succeeded, off.Message);
        Assert.Equal(Off, controller.ReadState().Limit);
    }
}
