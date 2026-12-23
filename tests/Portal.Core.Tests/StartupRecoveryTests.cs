using Portal.Core.Battery;
using Xunit;

namespace Portal.Core.Tests;

public class StartupRecoveryTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "bcp-recovery-test-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); } catch { }
    }

    [Fact]
    public void Retries_back_off_and_stop()
    {
        Assert.Equal(new[] { TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(5) },
            StartupRecovery.RetryDelays);
    }

    [Theory]
    [InlineData(true, false, false, true)]
    [InlineData(false, true, false, true)]
    [InlineData(false, false, false, false)]
    [InlineData(true, true, true, false)]
    public void Check_is_retried_only_for_an_unfinished_top_up_or_pending_reapply(bool topUp, bool needsReapply, bool failed, bool expected)
    {
        var store = new ChargeIntentStore(_folder);
        store.TrySave(new ChargeIntent
        {
            BackendId = "x", Managed = true, LimitOn = true, Limit = 80, TopUpActive = topUp, NeedsReapply = needsReapply, ReapplyFailed = failed,
        });
        Assert.Equal((expected, false), (StartupRecovery.PendingOf(store).Any, StartupRecovery.PendingOf(store).Locked));
    }

    [Fact]
    public void No_retry_without_a_readable_intent()
    {
        var store = new ChargeIntentStore(_folder);
        Assert.False(StartupRecovery.PendingOf(store).Any);
        Directory.CreateDirectory(_folder);
        File.WriteAllText(store.Path, "nope");
        Assert.False(StartupRecovery.PendingOf(store).Any);
        Assert.Equal("nope", File.ReadAllText(store.Path));
    }

    [Theory]
    [InlineData(ChargeActionStatus.NeedsElevation, true)]
    [InlineData(ChargeActionStatus.Failed, true)]
    [InlineData(ChargeActionStatus.ReadBackMismatch, true)]
    [InlineData(ChargeActionStatus.OriginalsUnavailable, true)]
    [InlineData(ChargeActionStatus.Applied, false)]
    [InlineData(ChargeActionStatus.ChangedElsewhere, false)]
    [InlineData(ChargeActionStatus.NothingToDo, false)]
    public void User_is_told_when_an_unattended_reapply_left_the_limit_off(ChargeActionStatus status, bool expected) =>
        Assert.Equal(expected, StartupRecovery.NeedsUserNotice(new ChargeActionResult(status, string.Empty)));

    private static ChargeActionResult Untrusted(IntentFileState state) => new(ChargeActionStatus.OriginalsUnavailable, "") { SavedState = state };

    private static readonly ChargeLimitState Off = new() { Limit = 100 };

    [Fact]
    public void A_notice_names_its_cause_and_never_repeats_at_every_wake()
    {
        var gate = new ReapplyNoticeGate();
        Assert.Equal(ReapplyNotice.OriginalsUnusable, gate.Next(Untrusted(IntentFileState.Unusable)));
        Assert.Equal(ReapplyNotice.None, gate.Next(Untrusted(IntentFileState.Unusable)));
        Assert.Equal(ReapplyNotice.StateFileNewer, gate.Next(Untrusted(IntentFileState.Newer)));
        Assert.Equal(ReapplyNotice.StateFileLocked, gate.Next(Untrusted(IntentFileState.Locked)));
        Assert.Equal(ReapplyNotice.LimitOff, gate.Next(new(ChargeActionStatus.NeedsElevation, "", Off)));
        Assert.Equal(ReapplyNotice.None, gate.Next(new(ChargeActionStatus.NeedsElevation, "", Off)));

        // Solved, then broken again: that is news.
        Assert.Equal(ReapplyNotice.None, gate.Next(new(ChargeActionStatus.AlreadySet, "")));
        Assert.Equal(ReapplyNotice.LimitOff, gate.Next(new(ChargeActionStatus.Failed, "", Off)));
    }

    /// <summary>"Off" is the laptop's own report, never a guess from a change that failed.</summary>
    [Theory]
    [InlineData(ChargeActionStatus.Failed)]
    [InlineData(ChargeActionStatus.ReadBackMismatch)]
    [InlineData(ChargeActionStatus.NeedsElevation)]
    public void Off_is_claimed_only_when_the_laptop_reported_it(ChargeActionStatus status)
    {
        foreach (bool notAttempted in new[] { false, true })
        {
            foreach (ChargeLimitState? state in new[] { null, new ChargeLimitState(), new ChargeLimitState { Limit = 70 } })
            {
                ReapplyNotice notice = StartupRecovery.CauseOf(new(status, "", state) { NotAttempted = notAttempted });
                Assert.False(notice is ReapplyNotice.LimitOff or ReapplyNotice.None, $"{status} {state?.Limit} {notAttempted}: {notice}");
            }
            Assert.Equal(ReapplyNotice.LimitOff, StartupRecovery.CauseOf(new(status, "", Off) { NotAttempted = notAttempted }));
        }
    }

    [Fact]
    public void A_top_up_that_could_not_end_is_told_once_and_a_retry_not_at_all()
    {
        var gate = new ReapplyNoticeGate();
        Assert.Equal(ReapplyNotice.None, gate.Next(Untrusted(IntentFileState.Locked) with { WillRetry = true }));
        Assert.Equal(ReapplyNotice.OriginalsUnusable, gate.TopUpNotEnded(Untrusted(IntentFileState.Unusable)));
        Assert.Equal(ReapplyNotice.None, gate.Next(Untrusted(IntentFileState.Unusable)));
    }

    [Fact]
    public async Task Dell_style_reapply_needs_the_user_and_never_prompts()
    {
        var backend = new TestBackend(new ChargeLimitCapabilities { Kind = ChargeLimitKind.ContinuousRange, MinLimit = 50, MaxLimit = 100 }, requiresElevation: true);
        var controller = new ChargeLimitController(backend, new OriginalStateStore(_folder), new ChargeIntentStore(_folder), writeLock: new ChargeWriteLock());
        Assert.True((await controller.SetLimitAsync(true, 80)).Succeeded);
        // A top-up this backend can no longer start (an older build, or the limit turned off with a prompt).
        new ChargeIntentStore(_folder).TrySave(controller.LoadIntent()! with { TopUpActive = true, TopUpUntil = DateTimeOffset.UnixEpoch });
        backend.Limit = 100;
        int writes = backend.Applied.Count;

        ChargeActionResult result = await controller.ReapplyAsync(ReapplyReason.Startup);
        Assert.True(StartupRecovery.NeedsUserNotice(result));
        Assert.Equal(writes, backend.Applied.Count);
    }
}
