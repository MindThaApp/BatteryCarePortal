namespace Portal.Core.Battery;

/// <summary>
/// The charge-limit clicks of the surfaces without a value control of their own: the tray switch, the tray icon menu's
/// Charge limit item and the welcome's Turn on. Each passes the change number taken on the click; the controller reads the
/// laptop only while it holds the write lock (<see cref="ChargeLimitController.SetLimitWithPreferredValueAsync"/>), so a
/// click during another write is Busy at once and a click whose write could not start in time writes nothing.
/// </summary>
public static class ChargeClicks
{
    /// <summary>The tray switch: on or off, as the user set it.</summary>
    public static Task<ChargeActionResult> TraySwitch(ChargeLimitController controller, long change, bool on) =>
        controller.SetLimitWithPreferredValueAsync(on, change);

    /// <summary>
    /// The tray icon menu's Charge limit item: aims at the opposite of what the user saw on the click
    /// (<paramref name="sawOn"/>: the item was checked), never at the opposite of what is read later.
    /// </summary>
    public static Task<ChargeActionResult> TrayMenu(ChargeLimitController controller, long change, bool sawOn) =>
        controller.SetLimitWithPreferredValueAsync(!sawOn, change);

    /// <summary>
    /// The welcome's Turn on: exactly the value its button names (<paramref name="shown"/>), so nothing the user did not see
    /// is written. Null for a laptop whose limit has no value to choose.
    /// </summary>
    public static Task<ChargeActionResult> WelcomeTurnOn(ChargeLimitController controller, long change, int? shown) =>
        controller.SetLimitAsync(true, shown, change: change);
}
