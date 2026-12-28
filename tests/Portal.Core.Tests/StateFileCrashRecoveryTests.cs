using System.Text.Json;
using Portal.Core.Battery;
using Xunit;

namespace Portal.Core.Tests;

/// <summary>
/// Recovery checks for state and history files: interrupted writes, unwritable paths, locked files,
/// corrupt JSON, and empty or whitespace-only files. Temp folders and simulated snapshots only.
/// </summary>
public sealed class StateFileCrashRecoveryTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 28, 12, 0, 0, TimeSpan.Zero);

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "bcp-crash-rec-" + Guid.NewGuid().ToString("N"));
    private readonly ManualTimeProvider _time = new(Now);

    public StateFileCrashRecoveryTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private string SettingsPath => Path.Combine(_folder, BatterySettingsStore.FileName);
    private string IntentPath => Path.Combine(_folder, ChargeIntentStore.FileName);
    private string OriginalsPath => Path.Combine(_folder, OriginalStateStore.FileName);

    private BatterySettingsStore NewSettings() => new(_folder, _time, _ => { });

    private string[] Backups(string folder, string fileName) =>
        Directory.GetFiles(folder, fileName + ".corrupt-*");

    [Fact]
    public void Leftover_temp_file_beside_missing_settings_fails_closed_for_crash_choice()
    {
        string leftover = SettingsPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        File.WriteAllText(leftover, "{\"Version\":1,\"Lim");

        BatterySettingsStore store = NewSettings();
        BatterySettings loaded = store.Load(out CrashChoiceRead crash);

        Assert.Equal(StoredCrashChoice.Unreadable, crash.Choice);
        Assert.Equal(AtomicJsonFile.ReadStatus.Missing, crash.File);
        Assert.False(loaded.SendCrashReports);
        Assert.True(File.Exists(leftover));
    }

    [Fact]
    public void Leftover_temp_file_beside_valid_state_files_leaves_them_readable()
    {
        var settings = NewSettings();
        settings.Save(new BatterySettings { Limit = 75, NotifyPlugIn = false, SendCrashReports = true });
        var intents = new ChargeIntentStore(_folder);
        Assert.True(intents.TrySave(new ChargeIntent { BackendId = "test", Managed = true, LimitOn = true, Limit = 75 }));
        var originals = new OriginalStateStore(_folder);
        Assert.Equal(OriginalCaptureResult.Saved,
            originals.SaveIfAbsent(new BackendOriginalState { BackendId = "test", Values = new() { ["Limit"] = "100" } }, _ => true));

        File.WriteAllText(SettingsPath + "." + Guid.NewGuid().ToString("N") + ".tmp", "{half");
        File.WriteAllText(IntentPath + "." + Guid.NewGuid().ToString("N") + ".tmp", "{half");
        File.WriteAllText(OriginalsPath + "." + Guid.NewGuid().ToString("N") + ".tmp", "{half");

        Assert.Equal(75, settings.Load().Limit);
        Assert.Equal(StoredCrashChoice.On, settings.ReadCrashChoice());
        Assert.Equal(AtomicJsonFile.ReadStatus.Ok, intents.Load(out ChargeIntent? loadedIntent));
        Assert.Equal(75, loadedIntent!.Limit);
        Assert.Equal("100", originals.Get("test", out AtomicJsonFile.ReadStatus origStatus)?.Values["Limit"]);
        Assert.Equal(AtomicJsonFile.ReadStatus.Ok, origStatus);
    }

    [Theory]
    [InlineData("{\"Version\":1,\"Limit\":7")]
    [InlineData("")]
    [InlineData("   \r\n\t  ")]
    public void Empty_whitespace_or_truncated_settings_are_preserved_aside_on_update_and_never_overwritten_by_save(string content)
    {
        File.WriteAllText(SettingsPath, content);
        BatterySettingsStore store = NewSettings();

        BatterySettings loaded = store.Load(out CrashChoiceRead crash);
        Assert.Equal(StoredCrashChoice.Unreadable, crash.Choice);
        Assert.Equal(AtomicJsonFile.ReadStatus.Damaged, crash.File);
        Assert.False(loaded.SendCrashReports);

        var ex = Assert.Throws<StateFileProtectedException>(() => store.Save(new BatterySettings { Limit = 70 }));
        Assert.Equal(AtomicJsonFile.ReadStatus.Damaged, ex.Status);
        Assert.Equal(content, File.ReadAllText(SettingsPath));
        Assert.Empty(Backups(_folder, BatterySettingsStore.FileName));

        BatterySettings updated = store.Update(s => s.Limit = 70);
        Assert.Equal(70, updated.Limit);
        Assert.False(updated.SendCrashReports);
        string backup = Assert.Single(Backups(_folder, BatterySettingsStore.FileName));
        Assert.Equal(content, File.ReadAllText(backup));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   \r\n\t  ")]
    [InlineData("{ broken")]
    public void Empty_whitespace_or_corrupt_intent_is_damaged_and_never_overwritten_by_save(string content)
    {
        File.WriteAllText(IntentPath, content);
        var store = new ChargeIntentStore(_folder);

        Assert.Equal(AtomicJsonFile.ReadStatus.Damaged, store.Load(out ChargeIntent? intent));
        Assert.Null(intent);
        Assert.False(store.TrySave(new ChargeIntent { BackendId = "test", Limit = 80 }));
        Assert.Equal(content, File.ReadAllText(IntentPath));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   \r\n\t  ")]
    [InlineData("{ broken")]
    public void Empty_whitespace_or_corrupt_originals_are_damaged_and_never_overwritten(string content)
    {
        File.WriteAllText(OriginalsPath, content);
        var store = new OriginalStateStore(_folder);

        Assert.Null(store.Get("test", out AtomicJsonFile.ReadStatus status));
        Assert.Equal(AtomicJsonFile.ReadStatus.Damaged, status);
        Assert.Equal(OriginalCaptureResult.FileUnreadable,
            store.SaveIfAbsent(new BackendOriginalState { BackendId = "test", Values = new() { ["Limit"] = "100" } }, _ => true));
        Assert.Equal(content, File.ReadAllText(OriginalsPath));
    }

    [Fact]
    public void LoadLastGood_keeps_notification_preferences_but_turns_crash_reports_off_when_file_becomes_locked_corrupt_or_empty()
    {
        BatterySettingsStore store = NewSettings();
        store.Save(new BatterySettings { Limit = 75, NotifyPlugIn = false, SendCrashReports = true });
        Assert.True(store.LoadLastGood().SendCrashReports);

        // Locked: keeps NotifyPlugIn=false from last good, but SendCrashReports must be false.
        using (new FileStream(SettingsPath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            BatterySettings whileLocked = store.LoadLastGood();
            Assert.False(whileLocked.NotifyPlugIn);
            Assert.False(whileLocked.SendCrashReports);
        }

        // Readable again: original SendCrashReports=true was not mutated in _lastGood.
        Assert.True(store.LoadLastGood().SendCrashReports);

        // Corrupt JSON.
        File.WriteAllText(SettingsPath, "{ truncated");
        BatterySettings whileCorrupt = store.LoadLastGood();
        Assert.False(whileCorrupt.NotifyPlugIn);
        Assert.False(whileCorrupt.SendCrashReports);

        // Empty (0-byte).
        File.WriteAllText(SettingsPath, string.Empty);
        BatterySettings whileEmpty = store.LoadLastGood();
        Assert.False(whileEmpty.NotifyPlugIn);
        Assert.False(whileEmpty.SendCrashReports);
    }

    [Fact]
    public void Unwritable_parent_path_fails_safely_without_leaving_temp_files()
    {
        string blockingFile = Path.Combine(_folder, "not-a-directory");
        File.WriteAllText(blockingFile, "block");

        Assert.ThrowsAny<IOException>(() => AtomicJsonFile.Write(Path.Combine(blockingFile, "state.json"), new BatterySettings()));
        Assert.False(new ChargeIntentStore(blockingFile).TrySave(new ChargeIntent { BackendId = "test" }));
        Assert.Equal(OriginalCaptureResult.WriteFailed,
            new OriginalStateStore(blockingFile).SaveIfAbsent(new BackendOriginalState { BackendId = "test", Values = new() { ["Limit"] = "100" } }, _ => true));
        Assert.False(new BatteryHistoryLogger(blockingFile, _time).Record(Snap.At(60, onAc: true)));
        Assert.Equal("block", File.ReadAllText(blockingFile));
        Assert.Empty(Directory.GetFiles(_folder, "*.tmp"));
    }

    [Fact]
    public void RenameAside_avoids_existing_file_and_directory_collisions()
    {
        string path = Path.Combine(_folder, "sample.json");
        File.WriteAllText(path, "{ bad");
        string stem = $"{path}.corrupt-{Now.UtcDateTime:yyyyMMdd'T'HHmmss'Z'}";
        File.WriteAllText(stem, "existing-file");
        Directory.CreateDirectory(stem + " (2)");

        string moved = AtomicJsonFile.RenameAside(path, Now);

        Assert.Equal(stem + " (3)", moved);
        Assert.False(File.Exists(path));
        Assert.Equal("existing-file", File.ReadAllText(stem));
        Assert.True(Directory.Exists(stem + " (2)"));
        Assert.Equal("{ bad", File.ReadAllText(moved));
    }

    [Theory]
    [InlineData("[null]")]
    [InlineData("[{\"Date\":\"2026-12-27\",\"HealthPercent\":92.0,\"CycleCount\":10},null]")]
    [InlineData("")]
    [InlineData("   \r\n  ")]
    public void Health_trend_with_null_entries_empty_or_whitespace_is_reported_unread_and_quarantined_without_throwing(string content)
    {
        var logger = new BatteryHistoryLogger(_folder, _time);
        Directory.CreateDirectory(logger.Folder);
        string healthPath = Path.Combine(logger.Folder, "health-trend.json");
        File.WriteAllText(healthPath, content);

        HistoryReading<BatteryHealthPoint> read = logger.ReadHealthTrendChecked();
        Assert.True(read.Unread);
        Assert.Empty(read.Items);

        Assert.True(logger.Record(Snap.At(60, onAc: true) with { HealthPercent = 91.5 }));

        string backup = Assert.Single(Backups(logger.Folder, "health-trend.json"));
        Assert.Equal(content, File.ReadAllText(backup));
        HistoryReading<BatteryHealthPoint> after = logger.ReadHealthTrendChecked();
        Assert.False(after.Unread);
        Assert.Equal(91.5, Assert.Single(after.Items).HealthPercent);
    }

    [Fact]
    public void History_day_file_empty_whitespace_and_truncated_lines_behave_honestly()
    {
        var logger = new BatteryHistoryLogger(_folder, _time);
        Directory.CreateDirectory(logger.Folder);
        string dayFile = Path.Combine(logger.Folder, Now.UtcDateTime.ToString("yyyy-MM-dd") + ".jsonl");

        // Empty (0-byte) day file.
        File.WriteAllText(dayFile, string.Empty);
        HistoryReading<BatteryHistoryEntry> empty = logger.ReadChecked(Now.AddHours(-1), Now.AddHours(1));
        Assert.False(empty.Unread);
        Assert.Empty(empty.Items);

        // Whitespace-only day file.
        File.WriteAllText(dayFile, "   \r\n\t\n");
        HistoryReading<BatteryHistoryEntry> ws = logger.ReadChecked(Now.AddHours(-1), Now.AddHours(1));
        Assert.False(ws.Unread);
        Assert.Empty(ws.Items);

        // One intact sample followed by a truncated mid-write line.
        string goodLine = JsonSerializer.Serialize(new BatteryHistoryEntry { UnixSeconds = Now.ToUnixTimeSeconds(), Percent = 55 });
        File.WriteAllText(dayFile, goodLine + "\n{\"t\":1798459200,\"p\":");
        HistoryReading<BatteryHistoryEntry> partial = logger.ReadChecked(Now.AddHours(-1), Now.AddHours(1));
        Assert.False(partial.Unread);
        Assert.Equal(55, Assert.Single(partial.Items).Percent);
    }

    [Fact]
    public void Locked_history_files_report_unread_without_throwing_or_changing_contents()
    {
        var logger = new BatteryHistoryLogger(_folder, _time);
        Assert.True(logger.Record(Snap.At(65, onAc: true) with { HealthPercent = 93.0 }));
        string dayFile = Assert.Single(Directory.GetFiles(logger.Folder, "*.jsonl"));
        string healthFile = Path.Combine(logger.Folder, "health-trend.json");
        string dayBefore = File.ReadAllText(dayFile);
        string healthBefore = File.ReadAllText(healthFile);

        using (new FileStream(dayFile, FileMode.Open, FileAccess.Read, FileShare.None))
        using (new FileStream(healthFile, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.True(logger.ReadChecked(Now.AddHours(-1), Now.AddHours(1)).Unread);
            Assert.True(logger.ReadHealthTrendChecked().Unread);
        }

        Assert.Equal(dayBefore, File.ReadAllText(dayFile));
        Assert.Equal(healthBefore, File.ReadAllText(healthFile));
    }
}
