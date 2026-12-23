using System.Xml.Linq;
using Portal.Core.Battery;
using Portal.Core.Services;
using Xunit;

namespace Portal.Core.Tests;

/// <summary>What the pages say about crash reports: one sentence per cause, and only a button and a switch that can work.</summary>
public sealed class CrashNoticeTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "bcp-notice-" + Guid.NewGuid().ToString("N"));
    private readonly BatterySettingsStore _store;

    public CrashNoticeTests()
    {
        Directory.CreateDirectory(_folder);
        _store = new BatterySettingsStore(_folder, sleep: _ => { });
    }

    // Only the folder this test made.
    public void Dispose() => Directory.Delete(_folder, recursive: true);

    /// <summary>One view for every kind of notice.</summary>
    public static IReadOnlyList<CrashChoiceView> EveryView { get; } =
    [
        new(IsOn: false, CrashChoiceState.OffNotSaved, Error: "In use."),
        new(IsOn: false, CrashChoiceState.OffNotSaved, Error: "Newer.", FileIsNewer: true),
        new(IsOn: false, Problem: CrashChoiceProblem.Locked),
        new(IsOn: false, Problem: CrashChoiceProblem.Damaged),
        new(IsOn: false, Problem: CrashChoiceProblem.Newer),
    ];

    private CrashReportChoice Start()
    {
        var choice = new CrashReportChoice(() => { }, _ => { }, on => _store.Update(s => s.SendCrashReports = on), _store.ReadCrash, _ => Task.CompletedTask);
        choice.Start(_store.ReadCrash);
        return choice;
    }

    [Fact]
    public void Every_kind_has_its_own_words_and_nothing_to_say_has_none()
    {
        CrashChoiceNotice[] notices = EveryView.Select(view => CrashChoiceNotice.For(view)!).ToArray();

        Assert.Equal(Enum.GetValues<CrashNoticeKind>(), notices.Select(n => n.Kind).Order().ToArray());
        Assert.Equal(notices.Length, notices.Select(n => n.TextKey).Distinct().Count());
        Assert.Null(CrashChoiceNotice.For(new CrashChoiceView(IsOn: true)));
        Assert.Null(CrashChoiceNotice.For(new CrashChoiceView(IsOn: false)));
        Assert.Null(CrashChoiceNotice.For(new CrashChoiceView(IsOn: false, CrashChoiceState.OnNotSaved, Error: "In use.")));
    }

    [Fact]
    public void Every_text_is_there_in_every_language()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "src", "BatteryCarePortal.App"))) dir = Path.GetDirectoryName(dir);
        string[] files = Directory.GetFiles(Path.Combine(dir!, "src", "BatteryCarePortal.App", "Strings"), "Resources.resw", SearchOption.AllDirectories);
        Assert.NotEmpty(files);
        string[] keys = EveryView.Select(view => CrashChoiceNotice.For(view)!)
            .SelectMany(n => new[] { n.TextKey, n.ActionLabelKey, n.ActionHelpKey, n.SwitchDisabledReasonKey }).OfType<string>().Distinct().ToArray();

        foreach (string file in files)
        {
            XElement[] data = XDocument.Load(file).Root!.Elements("data").ToArray();
            foreach (string key in keys)
                Assert.False(string.IsNullOrWhiteSpace(data.Single(e => (string?)e.Attribute("name") == key).Element("value")!.Value), key);
        }
    }

    // Reports are off but not saved, and then another setting fails to save: both are said, and the way to save again stays.
    [Fact]
    public void Another_failed_save_does_not_hide_the_notice()
    {
        foreach (CrashChoiceView view in EveryView)
        {
            CrashChoiceNotice notice = CrashChoiceNotice.For(view)!;
            SettingsPageStateModel alone = SettingsPageStateModel.Build(crash: notice);
            SettingsPageStateModel both = SettingsPageStateModel.Build(saveError: "Disk full.", crash: notice);

            Assert.True(both.IsCrashNotice);
            Assert.Null(alone.OtherError);
            Assert.Equal(alone with { StatusSeverity = SettingsStatusSeverity.Error, OtherError = "Disk full." }, both);
        }

        // Once the notice is settled, the other error stands on its own.
        SettingsPageStateModel after = SettingsPageStateModel.Build(saveError: "Disk full.", crash: null);
        Assert.Equal(SettingsPageState.SaveFailed, after.State);
        Assert.Equal("Disk full.", after.ErrorDetail);
        Assert.False(after.IsCrashNotice);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("""{"SendCrashReports":"yes"}""")]
    public void Keep_off_stores_off_and_the_notice_goes(string content)
    {
        File.WriteAllText(_store.Path, content);
        CrashReportChoice choice = Start();
        CrashChoiceNotice notice = CrashChoiceNotice.For(choice.View)!;
        Assert.Equal(CrashNoticeKind.Damaged, notice.Kind);
        Assert.Equal(CrashNoticeAction.KeepOff, notice.Action);
        Assert.Null(notice.SwitchDisabledReasonKey);

        choice.Set(false);

        Assert.Null(CrashChoiceNotice.For(choice.View));
        Assert.Equal(StoredCrashChoice.Off, _store.ReadCrashChoice());
        Assert.False(choice.IsOn);
    }

    [Fact]
    public async Task While_the_file_is_locked_there_is_no_button_and_the_switch_says_why()
    {
        File.WriteAllText(_store.Path, """{"SendCrashReports":true}""");
        CrashReportChoice choice;
        using (new FileStream(_store.Path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            choice = Start();
            await choice.Retrying.WaitAsync(TimeSpan.FromSeconds(10));

            CrashChoiceNotice notice = CrashChoiceNotice.For(choice.View)!;
            Assert.Equal(CrashNoticeKind.Locked, notice.Kind);
            Assert.Equal(CrashNoticeAction.None, notice.Action);
            Assert.NotNull(notice.SwitchDisabledReasonKey);
        }

        choice.Refresh();
        Assert.Null(CrashChoiceNotice.For(choice.View));
        Assert.True(choice.IsOn);
    }

    [Fact]
    public void A_newer_file_whose_choice_cannot_be_read_offers_no_button()
    {
        const string newer = """{"Version":2,"SendCrashReports":7}""";
        File.WriteAllText(_store.Path, newer);

        CrashChoiceNotice notice = CrashChoiceNotice.For(Start().View)!;

        Assert.Equal(CrashNoticeKind.Newer, notice.Kind);
        Assert.Equal(CrashNoticeAction.None, notice.Action);
        Assert.NotNull(notice.SwitchDisabledReasonKey);
        Assert.Equal(newer, File.ReadAllText(_store.Path));
    }

    [Fact]
    public void Off_in_a_newer_file_counts_for_the_run_and_offers_no_try_again()
    {
        const string newer = """{"Version":2,"SendCrashReports":true}""";
        File.WriteAllText(_store.Path, newer);
        CrashReportChoice choice = Start();
        Assert.True(choice.IsOn);
        Assert.Null(CrashChoiceNotice.For(choice.View));

        choice.Set(false);

        Assert.False(choice.IsOn);
        CrashChoiceNotice notice = CrashChoiceNotice.For(choice.View)!;
        Assert.Equal(CrashNoticeKind.OffNotSavedNewer, notice.Kind);
        Assert.Equal(CrashNoticeAction.None, notice.Action);
        Assert.NotNull(notice.SwitchDisabledReasonKey);
        Assert.Equal(newer, File.ReadAllText(_store.Path));
    }

    [Fact]
    public void Off_in_a_locked_file_can_be_tried_again()
    {
        _store.Update(s => s.SendCrashReports = true);
        CrashReportChoice choice = Start();
        using (new FileStream(_store.Path, FileMode.Open, FileAccess.Read, FileShare.None)) choice.Set(false);
        Assert.Equal(CrashNoticeAction.TryAgain, CrashChoiceNotice.For(choice.View)!.Action);

        choice.Retry();

        Assert.Null(CrashChoiceNotice.For(choice.View));
        Assert.Equal(StoredCrashChoice.Off, _store.ReadCrashChoice());
    }
}
