using Portal.Core.Battery;

namespace Portal.Core.Tray;

/// <summary>When a status read of the tray flyout counts as the read after a write, so its charge controls may follow it again.</summary>
public static class TrayReadRule
{
    /// <param name="busyAtStart">The flyout's own action or a write was running when the read started.</param>
    /// <param name="busyNow">The same, now that the read came back.</param>
    /// <param name="read">The lock window taken right before the read; null without a controller.</param>
    public static bool ReadAfterWrite(bool busyAtStart, bool busyNow, ChargeReadWindow? read) =>
        !busyAtStart && !busyNow && read?.RanWhileNothingWrote() != false;
}
