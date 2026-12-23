using System.Text.RegularExpressions;
using Portal.Core.Battery;
using Xunit;

namespace Portal.Core.Tests;

/// <summary>
/// What the app shows after an unattended re-apply (start, wake) or a top-up end: a Windows notification only for news,
/// naming the real cause, and nothing at all for a result that is tried again by itself.
/// </summary>
public sealed class LimitOffNoticeTests
{
    private static ChargeActionResult Untrusted(IntentFileState state) =>
        new(ChargeActionStatus.OriginalsUnavailable, "untrusted") { NotAttempted = true, SavedState = state };

    private static readonly ChargeActionResult Failed = new(ChargeActionStatus.Failed, "failed", new ChargeLimitState { Limit = 100 });
    private static readonly ChargeActionResult Applied = new(ChargeActionStatus.Applied, "ok");

    [Theory]
    [InlineData(IntentFileState.Unusable, ReapplyNotice.OriginalsUnusable)]
    [InlineData(IntentFileState.Locked, ReapplyNotice.StateFileLocked)]
    [InlineData(IntentFileState.Newer, ReapplyNotice.StateFileNewer)]
    public void A_reapply_notice_names_the_saved_state_cause(IntentFileState state, ReapplyNotice expected)
    {
        ReapplyReport report = new ReapplyReporter().Reapplied(Untrusted(state));
        Assert.True(report.KeepForPage);
        Assert.Equal(expected, report.Notice);
    }

    [Fact]
    public void A_failed_write_with_the_limit_reported_off_is_the_limit_off_notice()
    {
        Assert.Equal(ReapplyNotice.LimitOff, new ReapplyReporter().Reapplied(Failed).Notice);
    }

    [Fact]
    public void The_same_problem_at_every_wake_is_told_once()
    {
        var reporter = new ReapplyReporter();
        Assert.Equal(ReapplyNotice.OriginalsUnusable, reporter.Reapplied(Untrusted(IntentFileState.Unusable)).Notice);
        for (int i = 0; i < 5; i++)
        {
            ReapplyReport again = reporter.Reapplied(Untrusted(IntentFileState.Unusable));
            Assert.Equal(ReapplyNotice.None, again.Notice);
            Assert.True(again.KeepForPage);
        }

        // A different cause is news; so is the first one again after it was fixed.
        Assert.Equal(ReapplyNotice.StateFileNewer, reporter.Reapplied(Untrusted(IntentFileState.Newer)).Notice);
        Assert.Equal(ReapplyNotice.None, reporter.Reapplied(Applied).Notice);
        Assert.Equal(ReapplyNotice.StateFileNewer, reporter.Reapplied(Untrusted(IntentFileState.Newer)).Notice);
    }

    [Fact]
    public void A_result_that_will_be_retried_shows_nothing()
    {
        var reporter = new ReapplyReporter();
        ChargeActionResult retry = Untrusted(IntentFileState.Locked) with { WillRetry = true };

        Assert.Equal(new ReapplyReport(false, ReapplyNotice.None), reporter.Reapplied(retry));
        Assert.Equal(new ReapplyReport(false, ReapplyNotice.None),
            reporter.TopUpEnded(new TopUpCheckResult(TopUpEndReason.Expired, retry, 80) { NeedsUser = true }));
        Assert.False(ChargeResultDisplay.Shows(retry));
        Assert.True(ChargeResultDisplay.Shows(Untrusted(IntentFileState.Locked)));
    }

    [Fact]
    public void A_top_up_that_could_not_end_is_told_each_time_with_its_cause()
    {
        var reporter = new ReapplyReporter();
        var ended = new TopUpCheckResult(TopUpEndReason.Expired, Untrusted(IntentFileState.Unusable), 80) { NeedsUser = true };

        Assert.Equal(ReapplyNotice.OriginalsUnusable, reporter.TopUpEnded(ended).Notice);
        Assert.Equal(ReapplyNotice.OriginalsUnusable, reporter.TopUpEnded(ended).Notice);
        // The wake right after it finds the same problem: not told again.
        Assert.Equal(ReapplyNotice.None, reporter.Reapplied(Untrusted(IntentFileState.Unusable)).Notice);
    }

    [Fact]
    public void A_top_up_end_that_needs_nobody_raises_no_notice()
    {
        var reporter = new ReapplyReporter();
        Assert.Equal(ReapplyNotice.None, reporter.TopUpEnded(new TopUpCheckResult(TopUpEndReason.Full, Applied, 80)).Notice);

        var elsewhere = new ChargeActionResult(ChargeActionStatus.ChangedElsewhere, "set to 60");
        ReapplyReport report = reporter.TopUpEnded(new TopUpCheckResult(TopUpEndReason.Full, elsewhere, 80));
        Assert.Equal(ReapplyNotice.None, report.Notice);
        Assert.True(report.KeepForPage);
    }

    [Fact]
    public void Every_notice_has_its_own_text_naming_its_cause()
    {
        ReapplyNotice[] notices = [ReapplyNotice.LimitOff, ReapplyNotice.OriginalsUnusable, ReapplyNotice.StateFileLocked, ReapplyNotice.StateFileNewer];
        var texts = new HashSet<string>();
        foreach (ReapplyNotice n in notices)
        {
            string title = Resw(LimitOffNoticeText.TitleKey(n)!);
            string text = Resw(LimitOffNoticeText.TextKey(n)!);
            Assert.False(string.IsNullOrWhiteSpace(title));
            Assert.True(texts.Add(text), $"{n} reuses another notice's text");
            // A notification opens the Charging page; it never names a button that page may not show.
            foreach (string button in new[] { "Turn off", "Reset", "Check again", "Update app", "Put back" })
                Assert.DoesNotContain(button, text, StringComparison.OrdinalIgnoreCase);
        }

        Assert.Null(LimitOffNoticeText.TitleKey(ReapplyNotice.None));
        Assert.Null(LimitOffNoticeText.TextKey(ReapplyNotice.None));
        Assert.Contains("missing or damaged", Resw(LimitOffNoticeText.TextKey(ReapplyNotice.OriginalsUnusable)!));
        Assert.Contains("another program", Resw(LimitOffNoticeText.TextKey(ReapplyNotice.StateFileLocked)!), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("newer version", Resw(LimitOffNoticeText.TextKey(ReapplyNotice.StateFileNewer)!));
        // Only the plain limit-off cause promises that a click puts the limit back.
        foreach (ReapplyNotice n in notices.Where(n => n != ReapplyNotice.LimitOff))
            Assert.DoesNotContain("put it back", Resw(LimitOffNoticeText.TitleKey(n)!), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Notice_keys_are_defined_once()
    {
        string resw = File.ReadAllText(ReswPath());
        foreach (Match m in Regex.Matches(resw, "<data name=\"(Notify[^\"]*)\""))
            Assert.Single(Regex.Matches(resw, "<data name=\"" + Regex.Escape(m.Groups[1].Value) + "\""));
    }

    private static string ReswPath()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "BatteryCarePortal.sln"))) dir = Path.GetDirectoryName(dir);
        return Path.Combine(dir ?? throw new FileNotFoundException("solution root"), "src", "BatteryCarePortal.App", "Strings", "en-US", "Resources.resw");
    }

    private static string Resw(string key)
    {
        Match m = Regex.Match(File.ReadAllText(ReswPath()), "<data name=\"" + Regex.Escape(key) + "\"[^>]*>\\s*<value>(.*?)</value>", RegexOptions.Singleline);
        Assert.True(m.Success, $"Missing resource {key}");
        return m.Groups[1].Value;
    }
}
