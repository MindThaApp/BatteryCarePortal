using Portal.Core.Battery;
using Portal.Core.Tray;
using Xunit;

namespace Portal.Core.Tests;

/// <summary>
/// "Turn off" that was cut off before its write (quit, crash, a read that hung): the saved choice says off and the laptop keeps
/// its limit. That is said, the user decides, and nothing is written without a click.
/// </summary>
public sealed class OffNotConfirmedTests : IDisposable
{
    private sealed class ManualTime : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 26, 9, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
        public override long GetTimestamp() => Now.UtcTicks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    }

    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "bcp-off-test-" + Guid.NewGuid().ToString("N"));
    private readonly ManualTime _time = new();
    private readonly FakeBattery _battery;
    private readonly ManualResetEventSlim _hangEnds = new(false);
    private int _writes, _reads, _hangAtRead = -1;

    public OffNotConfirmedTests()
    {
        _battery = new FakeBattery(_time);
        _battery.Backend.LimitWriteStarted += _ => Interlocked.Increment(ref _writes);
        _battery.Backend.StateReadStarted += () =>
        {
            if (Interlocked.Increment(ref _reads) == Volatile.Read(ref _hangAtRead)) _hangEnds.Wait(Wait);
        };
    }

    public void Dispose()
    {
        _hangEnds.Set();
        try { Directory.Delete(_folder, recursive: true); } catch { }
    }

    private string IntentPath => Path.Combine(_folder, ChargeIntentStore.FileName);

    private ChargeLimitController NewProcess() => new(_battery.Backend, new OriginalStateStore(_folder), new ChargeIntentStore(_folder), _time, new ChargeWriteLock(_time));

    private void Laptop(int limit) => typeof(FakeBattery).GetProperty(nameof(FakeBattery.Limit))!.SetValue(_battery, limit);

    private static ChargeStatusViewState Status(ChargeLimitController c) => ChargeStatusViewStateModel.Evaluate(new ChargeStatusViewInput
    {
        HasController = true, GateAllowed = true, Intent = c.LoadIntent(), FirmwareLimit = c.ReadState().Limit,
    });

    private static ChargingNoticeKind Notice(ChargeLimitController c) => ChargingNoticeModel.KindOf(c.LoadIntent(), c.ReadState().Limit, null);

    /// <summary>The limit is on at 75, "Turn off" hangs in the last read before its write, and the app is gone.</summary>
    private async Task CutOffClick()
    {
        // One prompt click tells which read is the last one before the write.
        ChargeLimitController app = NewProcess();
        Assert.True((await app.SetLimitAsync(true, 75)).Succeeded);
        int last = 0;
        _battery.Backend.LimitWriteStarted += _ => { if (last == 0) last = Volatile.Read(ref _reads); };
        Interlocked.Exchange(ref _reads, 0);
        Assert.True((await app.SetLimitAsync(false)).Succeeded);
        Assert.True((await app.SetLimitAsync(true, 75)).Succeeded);

        Interlocked.Exchange(ref _reads, 0);
        Interlocked.Exchange(ref _writes, 0);
        Volatile.Write(ref _hangAtRead, last);
        long number = app.IssueChange();
        Task<ChargeActionResult> click = Task.Run(() => app.SetLimitAsync(false, change: number));
        DateTime end = DateTime.UtcNow + Wait;
        while (Volatile.Read(ref _reads) < last && DateTime.UtcNow < end) await Task.Delay(10);
        string left = File.ReadAllText(IntentPath);

        // The old process is gone: its read ends without a write, and what it would still save does not count.
        _time.Now += TimeSpan.FromMinutes(1);
        _hangEnds.Set();
        await click.WaitAsync(Wait);
        File.WriteAllText(IntentPath, left);
        Assert.Equal(0, Volatile.Read(ref _writes));
        Assert.Equal(75, _battery.Limit);
    }

    [Fact]
    public async Task A_turn_off_that_was_cut_off_is_said_and_never_written_by_itself()
    {
        await CutOffClick();

        ChargeLimitController next = NewProcess();
        foreach (ReapplyReason reason in Enum.GetValues<ReapplyReason>()) await next.ReapplyAsync(reason);

        Assert.Equal(ChargeStatusKind.OffNotConfirmed, Status(next).Kind);
        Assert.Equal(75, Status(next).DisplayLimit);
        Assert.Equal(ChargingNoticeKind.OffNotConfirmed, Notice(next));
        Assert.Equal(0, Volatile.Read(ref _writes));
        Assert.Equal(75, _battery.Limit);
    }

    /// <summary>The page's button turns off what its notice names; every other notice's button turns the limit on.</summary>
    [Fact]
    public void The_button_of_the_notice_turns_the_limit_off_only_for_this_cause()
    {
        string page = CheckRunSurfaceStateTests.ReadApp("Pages", "ChargingPage.xaml.cs");
        string click = AccentThemeResourcesTests.Method(page, "private async void OnNoticePrimary(");
        Assert.Contains("ChargingNoticeModel.ClickFor(_noticeKind)", click, StringComparison.Ordinal);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(click, @"SetLimitAsync\(false"));
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(click, @"SetLimitAsync\(true"));
        Assert.Contains("state.Limit, change.Busy || change.NotAnswered)", page, StringComparison.Ordinal);
        Assert.Contains("_noticeKind = noticeView.IsOpen ? kind : ChargingNoticeKind.None;", AccentThemeResourcesTests.Method(page, "private void ShowNotice("), StringComparison.Ordinal);
    }

    [Fact]
    public void Each_notice_does_what_its_button_names_and_no_notice_does_nothing()
    {
        foreach (ChargingNoticeKind kind in Enum.GetValues<ChargingNoticeKind>())
            Assert.Equal(kind == ChargingNoticeKind.None ? ChargingNoticeClick.Nothing
                : kind == ChargingNoticeKind.OffNotConfirmed ? ChargingNoticeClick.TurnOff : ChargingNoticeClick.TurnOn, ChargingNoticeModel.ClickFor(kind));
    }

    /// <summary>While the change runs nothing is lost yet; when it ends without a confirmation the notice is news.</summary>
    [Theory]
    [InlineData(ChargingNoticeKind.OffNotConfirmed)]
    [InlineData(ChargingNoticeKind.WrittenNotKnown)]
    public void A_change_that_still_runs_has_no_notice(ChargingNoticeKind kind)
    {
        var notices = new ChargingNoticeModel();
        Assert.False(notices.Update(kind, "a", changing: true).IsOpen);
        ChargingNoticeView after = notices.Update(kind, "a");
        Assert.True(after.IsOpen && after.IsNew);
        notices.Dismissed();
        Assert.False(notices.Update(kind, "a", changing: true).IsOpen);
        Assert.False(notices.Update(kind, "a").IsOpen);
    }

    /// <summary>An older version noted neither who turned the limit off nor whether the laptop took it: nothing is claimed.</summary>
    [Fact]
    public async Task A_file_of_an_older_version_never_claims_a_lost_turn_off()
    {
        await CutOffClick();
        var file = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(IntentPath))!.AsObject();
        file.Remove("OffAskedUtc", out var asked);
        File.WriteAllText(IntentPath, file.ToJsonString());
        Assert.Equal(ChargeStatusKind.On, Status(NewProcess()).Kind);

        // Saved again by an older version, which keeps the field; the newer ones of them also mark their own save.
        file["OffAskedUtc"] = asked;
        file["UpdatedUtc"] = "2026-12-27T09:00:00+00:00";
        file["MarkedUtc"] = "2026-12-27T09:00:00+00:00";
        File.WriteAllText(IntentPath, file.ToJsonString());
        Assert.Equal(ChargeStatusKind.On, Status(NewProcess()).Kind);
        Assert.Equal(ChargingNoticeKind.None, Notice(NewProcess()));
    }

    [Fact]
    public async Task Turning_it_off_again_ends_it()
    {
        await CutOffClick();
        ChargeLimitController next = NewProcess();

        Assert.True((await next.SetLimitAsync(false, change: next.IssueChange())).Succeeded);

        Assert.Equal(100, _battery.Limit);
        Assert.Equal(ChargeStatusKind.Off, Status(next).Kind);
        Assert.Equal(ChargingNoticeKind.None, Notice(next));
        Assert.Equal(75, next.LoadIntent()!.OwnLimit);
    }

    [Fact]
    public async Task Keeping_the_limit_ends_it_without_a_write()
    {
        await CutOffClick();
        ChargeLimitController next = NewProcess();

        Assert.True(next.KeepFirmwareValue(next.IssueChange()).Succeeded);

        Assert.Equal(0, Volatile.Read(ref _writes));
        Assert.Equal(ChargeStatusKind.On, Status(next).Kind);
        Assert.Equal(ChargingNoticeKind.None, Notice(next));
    }

    /// <summary>The laptop showed that the limit was off: what turns it on later is not the lost click.</summary>
    [Fact]
    public async Task A_confirmed_turn_off_is_never_called_lost()
    {
        ChargeLimitController app = NewProcess();
        Assert.True((await app.SetLimitAsync(true, 75)).Succeeded);
        Assert.True((await app.SetLimitAsync(false)).Succeeded);
        Laptop(60);

        Assert.Equal(ChargeStatusKind.On, Status(NewProcess()).Kind);
        Assert.Equal(ChargingNoticeKind.None, Notice(NewProcess()));
    }

    /// <summary>The write got there and the app died before it could note that: a later reading does.</summary>
    [Fact]
    public async Task A_reading_that_shows_the_limit_off_confirms_it()
    {
        await CutOffClick();
        Laptop(100);
        ChargeLimitController next = NewProcess();
        Assert.Equal(ChargeStatusKind.Off, Status(next).Kind);

        Assert.True(next.ConfirmFromReading(next.LoadIntent(), 100, next.BeginRead()));
        Assert.False(next.ConfirmFromReading(next.LoadIntent(), 100, next.BeginRead()));
        Laptop(60);

        Assert.Equal(ChargeStatusKind.On, Status(NewProcess()).Kind);
        Assert.Equal(0, Volatile.Read(ref _writes));
    }

    [Fact]
    public async Task Keeping_a_limit_that_is_off_counts_as_confirmed()
    {
        ChargeLimitController app = NewProcess();
        Assert.True((await app.SetLimitAsync(true, 75)).Succeeded);
        Laptop(100);
        Assert.True(app.KeepFirmwareValue(app.IssueChange()).Succeeded);
        Laptop(60);

        Assert.Equal(ChargeStatusKind.On, Status(NewProcess()).Kind);
    }

    [Fact]
    public async Task A_limit_that_cannot_be_read_is_named_first()
    {
        await CutOffClick();
        ChargeIntent off = NewProcess().LoadIntent()!;

        Assert.Equal(ChargeStatusKind.Unreadable, ChargeStatusViewStateModel.Evaluate(new ChargeStatusViewInput
        {
            HasController = true, GateAllowed = true, Intent = off, FirmwareLimit = null,
        }).Kind);
        Assert.Equal(ChargingNoticeKind.None, ChargingNoticeModel.KindOf(off, null, null));
        Assert.Equal(ChargeStatusKind.OffNotConfirmed, TrayLimitItemState.TooltipKind(ChargeStatusKind.OffNotConfirmed, 75));
    }
}
