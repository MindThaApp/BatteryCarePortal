using Portal.Core.Battery;
using Portal.Core.Services;
using Xunit;

namespace Portal.Core.Tests;

/// <summary>A choice that was never made counts as on; one that cannot be read sends nothing.</summary>
public sealed class CrashStoredChoiceTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "bcp-choice-" + Guid.NewGuid().ToString("N"));
    private readonly BatterySettingsStore _store;

    public CrashStoredChoiceTests()
    {
        Directory.CreateDirectory(_folder);
        _store = new BatterySettingsStore(_folder, sleep: _ => { });
    }

    // Only the folder this test made.
    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void A_first_start_counts_as_never_chosen_and_on()
    {
        Assert.Equal(StoredCrashChoice.NeverChosen, _store.ReadCrashChoice());
        Assert.True(_store.Load().SendCrashReports);
        Assert.True(_store.LoadLastGood().SendCrashReports);
    }

    [Theory]
    [InlineData("{}", StoredCrashChoice.NotStated, false)]
    [InlineData("""{"Limit":80}""", StoredCrashChoice.NotStated, false)]
    [InlineData("""{"Version":2}""", StoredCrashChoice.NotStated, false)]
    [InlineData("""{"Version":2,"SendCrashReports":true}""", StoredCrashChoice.On, true)]
    [InlineData("""{"SendCrashReports":true}""", StoredCrashChoice.On, true)]
    [InlineData("""{"SendCrashReports":false}""", StoredCrashChoice.Off, false)]
    [InlineData("""{"SendCrashReports":"yes"}""", StoredCrashChoice.Unreadable, false)]
    [InlineData("""{"SendCrashReports":null}""", StoredCrashChoice.Unreadable, false)]
    [InlineData("""{"SendCrashReports":tr""", StoredCrashChoice.Unreadable, false)]
    [InlineData("", StoredCrashChoice.Unreadable, false)]
    [InlineData("not json", StoredCrashChoice.Unreadable, false)]
    public void The_file_is_read_as_it_stands(string content, StoredCrashChoice expected, bool sends)
    {
        File.WriteAllText(_store.Path, content);

        Assert.Equal(expected, _store.ReadCrashChoice());
        Assert.Equal(sends, _store.Load().SendCrashReports);
        Assert.Equal(sends, _store.LoadLastGood().SendCrashReports);
    }

    [Fact]
    public void A_file_that_does_not_say_stays_off_after_another_setting_is_saved()
    {
        File.WriteAllText(_store.Path, """{"Later":1}""");

        _store.Update(s => s.NotifyPlugIn = false);

        Assert.Equal(StoredCrashChoice.Off, new BatterySettingsStore(_folder).ReadCrashChoice());
        Assert.Contains("\"Later\"", File.ReadAllText(_store.Path), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"Version":2,"Later":1}""")]
    public void A_newer_or_empty_file_is_not_changed_by_reading_it(string content)
    {
        File.WriteAllText(_store.Path, content);

        _store.Load();
        _store.LoadLastGood();

        Assert.Equal(content, File.ReadAllText(_store.Path));
        Assert.Single(Directory.GetFiles(_folder));
    }

    [Fact]
    public void A_locked_file_is_unreadable()
    {
        File.WriteAllText(_store.Path, """{"SendCrashReports":true}""");
        using var held = new FileStream(_store.Path, FileMode.Open, FileAccess.Read, FileShare.None);

        Assert.Equal(StoredCrashChoice.Unreadable, _store.ReadCrashChoice());
        Assert.False(_store.Load().SendCrashReports);
    }

    [Theory]
    [InlineData(".corrupt-20260101T000000Z")]
    [InlineData(".bak")]
    public void A_missing_file_with_a_copy_beside_it_is_unreadable(string suffix)
    {
        File.WriteAllText(_store.Path + suffix, "{");

        Assert.Equal(StoredCrashChoice.Unreadable, _store.ReadCrashChoice());
        Assert.False(_store.Load().SendCrashReports);
        Assert.False(_store.LoadLastGood().SendCrashReports);
    }

    [Fact]
    public void Another_change_to_a_damaged_file_stores_crash_reports_as_off()
    {
        File.WriteAllText(_store.Path, "{ not json");

        _store.Update(s => s.NotifyPlugIn = false);

        Assert.Equal(StoredCrashChoice.Off, _store.ReadCrashChoice());
        Assert.False(_store.Load().NotifyPlugIn);
        AssertOffAtTheNextStart();
    }

    [Fact]
    public void Another_change_beside_a_copy_stores_crash_reports_as_off()
    {
        File.WriteAllText(_store.Path + ".corrupt-20260101T000000Z", "{");

        _store.Update(s => s.NotifyPlugIn = false);

        AssertOffAtTheNextStart();
    }

    // "@" stands for the broken text: in a name or in a value, of the crash report choice or of another setting.
    [Theory]
    [InlineData("""{"SendCrashReports@":false}""")]
    [InlineData("""{"SendCrashReports":"@"}""")]
    [InlineData("""{"TrayTiles@":"","SendCrashReports":true}""")]
    [InlineData("""{"TrayTiles":"@","SendCrashReports":true}""")]
    [InlineData("""{"Unknown":"@","SendCrashReports":true}""")]
    [InlineData("""{"HeatProtection":{"@":1},"SendCrashReports":true}""")]
    public void Broken_text_makes_the_choice_unreadable_and_a_later_change_stores_off(string template)
    {
        foreach (byte[] broken in new[] { new byte[] { 0xFF }, """\uD800"""u8.ToArray() })
        {
            string[] parts = template.Split('@');
            byte[] content = [.. System.Text.Encoding.UTF8.GetBytes(parts[0]), .. broken, .. System.Text.Encoding.UTF8.GetBytes(parts[1])];
            foreach (string copy in Directory.GetFiles(_folder, "*.corrupt-*")) File.Delete(copy);
            File.WriteAllBytes(_store.Path, content);
            var start = new BatterySettingsStore(_folder, sleep: _ => { });

            Assert.False(start.LoadLastGood().SendCrashReports);
            Assert.False(start.Load().SendCrashReports);
            Assert.Equal(StoredCrashChoice.Unreadable, start.ReadCrashChoice());

            start.Update(s => s.NotifyPlugIn = false);

            // A damaged file is kept as it was, beside the new one. A raw byte leaves the rest of the file in use, so nothing is set aside.
            string[] copies = Directory.GetFiles(_folder, "*.corrupt-*");
            if (broken.Length == 1) Assert.Empty(copies);
            else Assert.Equal(content, File.ReadAllBytes(Assert.Single(copies)));
            AssertOffAtTheNextStart();
        }
    }

    [Fact]
    public void A_file_seen_locked_and_then_missing_is_unreadable_and_a_later_change_stores_off()
    {
        File.WriteAllText(_store.Path, """{"SendCrashReports":true}""");
        using (new FileStream(_store.Path, FileMode.Open, FileAccess.Read, FileShare.None)) Assert.False(_store.Load().SendCrashReports);
        File.Delete(_store.Path);

        Assert.Equal(StoredCrashChoice.Unreadable, _store.ReadCrashChoice());
        Assert.False(_store.Load().SendCrashReports);
        _store.Update(s => s.NotifyPlugIn = false);

        AssertOffAtTheNextStart();
    }

    [Theory]
    [InlineData("true")]
    [InlineData("false")]
    public void A_lock_never_changes_what_is_stored(string stored)
    {
        File.WriteAllText(_store.Path, $$"""{"SendCrashReports":{{stored}}, "NotifyPlugIn":true}""");
        byte[] before = File.ReadAllBytes(_store.Path);
        using (new FileStream(_store.Path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.False(_store.Load().SendCrashReports);
            Assert.Equal(StoredCrashChoice.Unreadable, _store.ReadCrashChoice());
            Assert.ThrowsAny<IOException>(() => _store.Update(s => s.NotifyPlugIn = false));
        }
        Assert.Equal(before, File.ReadAllBytes(_store.Path));

        _store.Update(s => s.NotifyPlugIn = false);

        Assert.Equal(stored == "true" ? StoredCrashChoice.On : StoredCrashChoice.Off, _store.ReadCrashChoice());
    }

    [Fact]
    public void One_read_gives_the_settings_and_the_choice()
    {
        File.WriteAllText(_store.Path, """{"SendCrashReports":true,"NotifyPlugIn":false}""");

        BatterySettings settings = _store.Load(out CrashChoiceRead crash);

        Assert.False(settings.NotifyPlugIn);
        Assert.Equal(new CrashChoiceRead(StoredCrashChoice.On, AtomicJsonFile.ReadStatus.Ok), crash);
    }

    [Fact]
    public void The_store_tells_of_every_read_that_was_not_stopped_by_a_lock()
    {
        int told = 0;
        _store.FileWasRead += () => told++;
        _store.Load();
        _store.LoadLastGood();
        _store.Update(s => s.NotifyPlugIn = false);
        Assert.Equal(3, told);
        using (new FileStream(_store.Path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            _store.Load();
            _store.LoadLastGood();
            Assert.ThrowsAny<IOException>(() => _store.Update(s => s.NotifyPlugIn = true));
        }
        // The look for the choice itself does not count, so it never starts another one.
        _store.ReadCrash();
        Assert.Equal(3, told);
    }

    [Fact]
    public void An_unreadable_choice_comes_with_how_the_file_could_be_read()
    {
        Assert.Equal(new CrashChoiceRead(StoredCrashChoice.NeverChosen, AtomicJsonFile.ReadStatus.Missing), _store.ReadCrash());
        File.WriteAllText(_store.Path, "not json");
        Assert.Equal(new CrashChoiceRead(StoredCrashChoice.Unreadable, AtomicJsonFile.ReadStatus.Damaged), _store.ReadCrash());
        File.WriteAllText(_store.Path, """{"Version":2,"SendCrashReports":7}""");
        Assert.Equal(new CrashChoiceRead(StoredCrashChoice.Unreadable, AtomicJsonFile.ReadStatus.Newer), _store.ReadCrash());
        File.WriteAllText(_store.Path, """{"SendCrashReports":true}""");
        using (new FileStream(_store.Path, FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.Equal(new CrashChoiceRead(StoredCrashChoice.Unreadable, AtomicJsonFile.ReadStatus.Locked), _store.ReadCrash());
        Assert.Equal(new CrashChoiceRead(StoredCrashChoice.On, AtomicJsonFile.ReadStatus.Ok), _store.ReadCrash());
    }

    // What a later run reads, and so what Settings shows: off, as a stored choice.
    private void AssertOffAtTheNextStart()
    {
        var next = new BatterySettingsStore(_folder);
        Assert.False(next.LoadLastGood().SendCrashReports);
        Assert.False(next.Load().SendCrashReports);
        Assert.Equal(StoredCrashChoice.Off, next.ReadCrashChoice());
    }

    [Fact]
    public void Turning_reports_on_over_a_damaged_file_counts_at_once()
    {
        File.WriteAllText(_store.Path, "{ not json");

        _store.Update(s => s.SendCrashReports = true);

        Assert.Equal(StoredCrashChoice.On, _store.ReadCrashChoice());
    }

    [Fact]
    public void An_unreadable_choice_stops_reporting_stores_nothing_and_lasts_until_the_user_chooses()
    {
        var steps = new List<string>();
        var stored = new CrashChoiceRead(StoredCrashChoice.Unreadable, AtomicJsonFile.ReadStatus.Damaged);
        var choice = new CrashReportChoice(() => steps.Add("block"), on => steps.Add(on ? "start" : "stop"), on => steps.Add(on ? "save on" : "save off"), () => stored);

        choice.Refresh();
        // A later read of a file another change has rewritten does not count as the user's choice, whatever it says.
        foreach (StoredCrashChoice later in new[] { StoredCrashChoice.Off, StoredCrashChoice.On, StoredCrashChoice.NeverChosen })
        {
            stored = new CrashChoiceRead(later, AtomicJsonFile.ReadStatus.Ok);
            choice.Refresh();
        }

        Assert.Equal(["block", "stop"], steps);
        Assert.True(choice.Unreadable);
        Assert.False(choice.IsOn);

        choice.Set(true);

        Assert.Equal(["block", "stop", "save on", "start"], steps);
        Assert.False(choice.Unreadable);
        Assert.True(choice.IsOn);
    }

    [Theory]
    [InlineData(StoredCrashChoice.NeverChosen)]
    [InlineData(StoredCrashChoice.On)]
    [InlineData(StoredCrashChoice.Off)]
    public void A_readable_choice_changes_nothing(StoredCrashChoice stored)
    {
        var steps = new List<string>();
        var choice = new CrashReportChoice(() => steps.Add("block"), on => steps.Add("apply"), on => steps.Add("save"), () => new CrashChoiceRead(stored, AtomicJsonFile.ReadStatus.Ok));

        choice.Refresh();

        Assert.Empty(steps);
        Assert.False(choice.Unreadable);
    }

    [Fact]
    public void The_settings_page_says_why_nothing_is_sent_and_offers_to_keep_it_so()
    {
        SettingsPageStateModel model = SettingsPageStateModel.Build(crash: CrashChoiceNotice.For(new CrashChoiceView(IsOn: false, Problem: CrashChoiceProblem.Damaged)));

        Assert.Equal(SettingsPageState.CrashChoiceUnreadable, model.State);
        Assert.Equal("CrashChoiceUnreadable", model.StatusKey);
        Assert.True(model.ShowStatusBanner);
        Assert.Equal(SettingsPrimaryAction.KeepCrashOff, model.PrimaryAction);
        Assert.Equal("CrashKeepOff", model.PrimaryActionLabelKey);
        Assert.True(model.CanRunPrimaryAction);
        Assert.True(model.CanEditCrashReporting);
    }
}
