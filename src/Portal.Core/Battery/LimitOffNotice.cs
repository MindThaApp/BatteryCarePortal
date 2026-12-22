namespace Portal.Core.Battery;

/// <summary>What the app shows for one unattended outcome.</summary>
/// <param name="KeepForPage">The Charging page and the status line may show this result.</param>
/// <param name="Notice">The Windows notification to raise, or None.</param>
public readonly record struct ReapplyReport(bool KeepForPage, ReapplyNotice Notice);

public sealed class ReapplyReporter
{
    public ReapplyReport Reapplied(ChargeActionResult result) => default;

    public ReapplyReport TopUpEnded(TopUpCheckResult ended) => default;
}

public static class ChargeResultDisplay
{
    public static bool Shows(ChargeActionResult result) => true;
}

public static class LimitOffNoticeText
{
    public static string? TitleKey(ReapplyNotice notice) => null;

    public static string? TextKey(ReapplyNotice notice) => null;
}
