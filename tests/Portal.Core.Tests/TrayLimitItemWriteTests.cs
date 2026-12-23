using Portal.Core.Battery;
using Portal.Core.Tray;
using Xunit;

namespace Portal.Core.Tests;

/// <summary>
/// The tray icon menu's Charge limit item is off while a write holds the laptop (also one that has not answered) and,
/// after that write let go, until one read has come back: before that the item shows a reading from before the write.
/// </summary>
public sealed class TrayLimitItemWriteTests
{
    private readonly ChargeWriteLock _lock = new();

    private TrayLimitItemState Ready()
    {
        var item = new TrayLimitItemState();
        item.Capabilities(hasController: true, limitAvailable: true);
        Assert.True(item.StatusRead(_lock.BeginRead(), savedStateUsable: true, firmwareLimit: 80));
        return item;
    }

    /// <summary>Red before the fix: the item followed only the device check and the saved state.</summary>
    [Fact]
    public void The_item_is_off_while_a_write_holds_the_lock()
    {
        TrayLimitItemState item = Ready();

        Assert.False(item.Writing(lockHeld: true));
        Assert.False(item.IsEnabled);
    }

    /// <summary>Red before the fix: the hung write let go while the reads still hung, and the item came back on with the old reading.</summary>
    [Fact]
    public void After_the_write_let_go_the_item_stays_off_until_a_read_came_back()
    {
        TrayLimitItemState item = Ready();
        item.Writing(lockHeld: true);

        Assert.False(item.Writing(lockHeld: false));
        Assert.False(item.Capabilities(hasController: true, limitAvailable: true));

        Assert.True(item.StatusRead(_lock.BeginRead(), savedStateUsable: true, firmwareLimit: 100));
        Assert.True(item.IsEnabled);
    }

    [Fact]
    public void A_read_that_came_back_does_not_turn_on_an_item_the_saved_state_stops()
    {
        TrayLimitItemState item = Ready();
        item.Writing(lockHeld: true);
        item.Writing(lockHeld: false);

        Assert.False(item.StatusRead(_lock.BeginRead(), savedStateUsable: false, firmwareLimit: 80));
    }

    [Fact]
    public void Without_a_write_the_item_works_as_before()
    {
        TrayLimitItemState item = Ready();

        Assert.True(item.Writing(lockHeld: false));
        Assert.True(item.ShownOn);
    }

    /// <summary>Red before the fix: the item was on with a check mark from the device check, before the app had read the laptop.</summary>
    [Fact]
    public void Before_the_first_status_read_the_item_is_off()
    {
        var item = new TrayLimitItemState();

        Assert.False(item.Capabilities(hasController: true, limitAvailable: true));
        Assert.False(item.ShownOn);
        Assert.Null(item.ShownLimit);
    }

    /// <summary>
    /// Red before the fix: a write that took and let go of the lock during the read (its events not delivered yet) left
    /// the item on with the reading from before that write. Mutation red: drop the take and release count.
    /// </summary>
    [Fact]
    public void A_read_during_which_a_write_took_and_let_go_of_the_lock_leaves_the_item_off_and_its_check_as_it_was()
    {
        TrayLimitItemState item = Ready();
        ChargeReadWindow read = _lock.BeginRead();
        Assert.True(_lock.TryEnter());
        _lock.Exit();

        Assert.False(item.StatusRead(read, savedStateUsable: true, firmwareLimit: 100));
        Assert.True(item.ShownOn);
        Assert.Equal(80, item.ShownLimit);

        Assert.True(item.StatusRead(_lock.BeginRead(), savedStateUsable: true, firmwareLimit: 100));
        Assert.False(item.ShownOn);
        Assert.Equal(100, item.ShownLimit);
    }

    /// <summary>
    /// Red before the fix: the flyout counted a read as the read after a write when only the end was idle, also one that
    /// started while its own action was running. Mutation red: drop the start check.
    /// </summary>
    [Theory]
    [InlineData(false, false, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    public void The_flyout_counts_a_read_only_when_idle_at_its_start_and_end(bool busyAtStart, bool busyNow, bool counts)
    {
        Assert.Equal(counts, TrayReadRule.ReadAfterWrite(busyAtStart, busyNow, _lock.BeginRead()));
    }

    [Fact]
    public void The_flyout_does_not_count_a_read_during_which_a_write_ran()
    {
        ChargeReadWindow read = _lock.BeginRead();
        Assert.True(_lock.TryEnter());
        _lock.Exit();

        Assert.False(TrayReadRule.ReadAfterWrite(busyAtStart: false, busyNow: false, read));
    }

    /// <summary>
    /// Red before the fix: a read that failed (after wake, or access refused) counted as "off", so a limit that was on
    /// showed off and the item offered only turning it on. Not known is not off: the item is off, the last known check mark
    /// and the glyph's tick stay, and the next good read turns the item on again.
    /// </summary>
    [Theory]
    [InlineData(80)]
    [InlineData(75)]
    [InlineData(100)]
    public void A_read_that_failed_turns_the_item_off_and_keeps_the_last_known_check(int known)
    {
        TrayLimitItemState item = Ready();
        Assert.True(item.StatusRead(_lock.BeginRead(), savedStateUsable: true, firmwareLimit: known));

        Assert.False(item.StatusRead(_lock.BeginRead(), savedStateUsable: true, firmwareLimit: null));
        Assert.False(item.IsEnabled);
        Assert.Equal(known < 100, item.ShownOn);
        Assert.Equal(known, item.ShownLimit);

        // Nothing but a read that worked turns it on again.
        Assert.False(item.Writing(lockHeld: false));
        Assert.False(item.Capabilities(hasController: true, limitAvailable: true));
        Assert.True(item.StatusRead(_lock.BeginRead(), savedStateUsable: true, firmwareLimit: known));
        Assert.Equal(known < 100, item.ShownOn);
    }

    /// <summary>Red before the fix: with no reading that worked yet, a failed first read turned the item on, showing off.</summary>
    [Fact]
    public void A_first_read_that_failed_leaves_the_item_off_with_nothing_known()
    {
        var item = new TrayLimitItemState();
        item.Capabilities(hasController: true, limitAvailable: true);

        Assert.False(item.StatusRead(_lock.BeginRead(), savedStateUsable: true, firmwareLimit: null));
        Assert.Null(item.ShownLimit);
    }

    /// <summary>
    /// The tooltip says why the item is off. Red before the fix: with a failed read it named an earlier event (changed
    /// elsewhere, a re-apply) instead of the reading that is missing now. A cause that stops the item by itself stays.
    /// </summary>
    [Theory]
    [InlineData(ChargeStatusKind.ChangedElsewhere, null, ChargeStatusKind.Unreadable)]
    [InlineData(ChargeStatusKind.ReapplyFailed, null, ChargeStatusKind.Unreadable)]
    [InlineData(ChargeStatusKind.NeedsReapply, null, ChargeStatusKind.Unreadable)]
    [InlineData(ChargeStatusKind.Unreadable, null, ChargeStatusKind.Unreadable)]
    [InlineData(ChargeStatusKind.StateFileLocked, null, ChargeStatusKind.StateFileLocked)]
    [InlineData(ChargeStatusKind.OriginalsUnusable, null, ChargeStatusKind.OriginalsUnusable)]
    [InlineData(ChargeStatusKind.Writing, null, ChargeStatusKind.Writing)]
    [InlineData(ChargeStatusKind.PpmOwns, null, ChargeStatusKind.PpmOwns)]
    [InlineData(ChargeStatusKind.NotDetected, null, ChargeStatusKind.NotDetected)]
    [InlineData(ChargeStatusKind.ChangedElsewhere, 80, ChargeStatusKind.ChangedElsewhere)]
    [InlineData(ChargeStatusKind.On, 75, ChargeStatusKind.On)]
    public void The_tooltip_names_the_failed_read_unless_something_else_stops_the_item(ChargeStatusKind status, int? limit, ChargeStatusKind shown)
    {
        Assert.Equal(shown, TrayLimitItemState.TooltipKind(status, limit));
    }

    [Fact]
    public void The_flyout_and_the_tray_menu_use_the_rules()
    {
        string root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "BatteryCarePortal.sln"))) root = Path.GetDirectoryName(root)!;
        string flyout = File.ReadAllText(Path.Combine(root, "src", "BatteryCarePortal.App", "TrayFlyoutPanel.xaml.cs"));
        string app = File.ReadAllText(Path.Combine(root, "src", "BatteryCarePortal.App", "App.xaml.cs"));

        Assert.Contains("TrayReadRule.ReadAfterWrite(busy, busyNow, read)", flyout, StringComparison.Ordinal);
        // Each of the two items carries the check mark it was drawn with; the one in the menu follows the last status read.
        Assert.Contains("OnLimitItemClicked(sawOn, turnsOnAt)", app, StringComparison.Ordinal);
        Assert.Contains("_limitItemState.Kind switch", app, StringComparison.Ordinal);
        Assert.Contains("_limitItemState.Clicked()", app, StringComparison.Ordinal);
        Assert.Contains("_limitItemState.ClickEnded()", app, StringComparison.Ordinal);
        // The glyph's tick and the check mark are one value; the device check's reading is never shown in the tray.
        Assert.DoesNotContain("support.CurrentLimit", app, StringComparison.Ordinal);
        Assert.Contains("TrayLimitItemState.TooltipKind(view.Kind, view.FirmwareLimit)", app, StringComparison.Ordinal);
        // A read that does not count turns the flyout's charge controls off, as it does the menu item.
        Assert.Contains("_readSinceWrite = ticket.ReadsLaptop && TrayReadRule.ReadAfterWrite(busy, busyNow, read) && writeEpoch == _writeEpoch;", flyout, StringComparison.Ordinal);
    }

    /// <summary>
    /// Red before the fix: every item of the tray icon's menu had a Click handler, which the tray library never raises in
    /// PopupMenu mode (it runs the item's Command only), so Charge limit, Open and Exit did nothing.
    /// </summary>
    [Fact]
    public void Every_tray_menu_item_has_a_command_because_the_native_menu_never_raises_Click()
    {
        string root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "BatteryCarePortal.sln"))) root = Path.GetDirectoryName(root)!;
        string app = File.ReadAllText(Path.Combine(root, "src", "BatteryCarePortal.App", "App.xaml.cs"));

        Assert.Contains("ContextMenuMode.PopupMenu", app, StringComparison.Ordinal);
        Assert.DoesNotContain(".Click +=", app, StringComparison.Ordinal);
        int items = app.Split("new MenuFlyoutItem").Length - 1 + app.Split("ToggleMenuFlyoutItem LimitItem").Length - 1;
        Assert.Equal(6, items);
        Assert.Equal(items, app.Split("Command = MenuCommand(").Length - 1);
    }

    [Fact]
    public void A_compact_surface_names_a_dropped_click()
    {
        var result = new ChargeActionResult(ChargeActionStatus.ClickExpired, "late") { NotAttempted = true };

        Assert.Equal(ChargeResultNotice.ClickExpired, ChargeResultNotices.For(result));
    }
}
