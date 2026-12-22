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

    private void ShowsTheLaptop(string step)
    {
        Assert.True(_item.IsEnabled, step + ": the item is on");
        Assert.True(LaptopOn == _item.ShownOn, $"{step}: the check mark shows {(_item.ShownOn ? "on" : "off")}, the laptop is {(LaptopOn ? "on" : "off")}");
    }

    private async Task ClickMenu(string step)
    {
        Assert.True(_item.IsEnabled, step + ": the item is on before the click");
        bool sawOn = _item.ShownOn;
        ChargeActionResult result = await ChargeClicks.TrayMenu(_controller, _controller.IssueChange(), sawOn).WaitAsync(Wait);
        Assert.True(LaptopOn == !sawOn, $"{step}: the item showed {(sawOn ? "on" : "off")}, the click left the laptop {(LaptopOn ? "on" : "off")} ({result.Status}: {result.Message})");

        // Until the lock's events and a read have come back, the item is off.
        Assert.True(!_item.IsEnabled || _item.ShownOn == LaptopOn, step + ": no click on an old reading");
        await TrayUpdates();
        ShowsTheLaptop(step);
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
        ShowsTheLaptop("start");

        await ClickMenu("on");
        await ClickMenu("off");
        await ClickMenu("on again");

        // The Charging page turns the limit off while a tray read is under way: that read is older than the write.
        ChargeReadWindow read = _controller.BeginRead();
        int? beforePage = _controller.ReadState().Limit;
        Assert.True((await _controller.SetLimitAsync(false, change: _controller.IssueChange()).WaitAsync(Wait)).Succeeded);
        _item.StatusRead(read, savedStateUsable: true, beforePage);
        Assert.False(_item.IsEnabled && _item.ShownOn != LaptopOn, "page change: the item offers a click on the old reading");
        await TrayUpdates();
        ShowsTheLaptop("page off");

        await ClickMenu("on after the page");

        // A top-up turns the limit off for a while; ending it puts it back.
        Assert.True((await _controller.StartTopUpAsync(TimeSpan.FromHours(1), change: _controller.IssueChange()).WaitAsync(Wait)).Succeeded);
        await TrayUpdates();
        ShowsTheLaptop("top-up running");
        Assert.True((await _controller.EndTopUpAsync(change: _controller.IssueChange()).WaitAsync(Wait)).Succeeded);
        await TrayUpdates();
        ShowsTheLaptop("top-up ended");

        await ClickMenu("off after the top-up");
        await ClickMenu("on after the top-up");
    }
}
