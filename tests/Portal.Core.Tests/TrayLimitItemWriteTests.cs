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
    private static TrayLimitItemState Ready()
    {
        var item = new TrayLimitItemState();
        Assert.True(item.Capabilities(hasController: true, limitAvailable: true));
        return item;
    }

    /// <summary>Red before the fix: the item followed only the device check and the saved state.</summary>
    [Fact]
    public void The_item_is_off_while_a_write_holds_the_lock()
    {
        TrayLimitItemState item = Ready();

        Assert.False(item.Writing(lockHeld: true));
        Assert.False(item.IsEnabled);
        Assert.False(item.SavedState(usable: true));
    }

    /// <summary>Red before the fix: the hung write let go while the reads still hung, and the item came back on with the old reading.</summary>
    [Fact]
    public void After_the_write_let_go_the_item_stays_off_until_a_read_came_back()
    {
        TrayLimitItemState item = Ready();
        item.Writing(lockHeld: true);

        Assert.False(item.Writing(lockHeld: false));
        Assert.False(item.Capabilities(hasController: true, limitAvailable: true));

        Assert.True(item.ReadCameBack(savedStateUsable: true));
        Assert.True(item.IsEnabled);
    }

    [Fact]
    public void A_read_that_came_back_does_not_turn_on_an_item_the_saved_state_stops()
    {
        TrayLimitItemState item = Ready();
        item.Writing(lockHeld: true);
        item.Writing(lockHeld: false);

        Assert.False(item.ReadCameBack(savedStateUsable: false));
    }

    [Fact]
    public void Without_a_write_the_item_works_as_before()
    {
        TrayLimitItemState item = Ready();

        Assert.True(item.Writing(lockHeld: false));
        Assert.True(item.SavedState(usable: true));
    }

    [Fact]
    public void A_compact_surface_names_a_dropped_click()
    {
        var result = new ChargeActionResult(ChargeActionStatus.ClickExpired, "late") { NotAttempted = true };

        Assert.Equal(ChargeResultNotice.ClickExpired, ChargeResultNotices.For(result));
    }
}
