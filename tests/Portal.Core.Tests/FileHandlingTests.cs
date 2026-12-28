using System.Reflection;
using Portal.Core.Battery;
using Portal.Core.Services;
using Xunit;

namespace Portal.Core.Tests;

/// <summary>
/// Direct file-handling tests for public methods that create, write, rename, prune, or delete
/// user/app files: BatteryHistoryLogger (Clear, ReadHealthTrend, Record), BatteryDiagnostics.WriteReport,
/// and CheckRunLog (Configure, Write). Temp folders and simulated snapshots only.
/// </summary>
public sealed class FileHandlingTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);
    private static readonly FieldInfo CheckRunLogPathField =
        typeof(CheckRunLog).GetField("_path", BindingFlags.Static | BindingFlags.NonPublic)!;

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "bcp-file-tests-" + Guid.NewGuid().ToString("N"));
    private readonly ManualTimeProvider _time = new(Now);
    private readonly string? _savedCheckRunLogPath;

    public FileHandlingTests()
    {
        Directory.CreateDirectory(_folder);
        _savedCheckRunLogPath = (string?)CheckRunLogPathField.GetValue(null);
    }

    public void Dispose()
    {
        CheckRunLogPathField.SetValue(null, _savedCheckRunLogPath);
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private static BatterySnapshot Sample(double? health = 92.5, int? cycles = 40, int percent = 80) => new()
    {
        Present = true,
        Percent = percent,
        IsOnAc = true,
        IsCharging = false,
        HealthPercent = health,
        CycleCount = cycles,
    };

    // ---- BatteryHistoryLogger.Clear ----

    [Fact]
    public void Clear_deletes_logger_files_and_removes_empty_folder()
    {
        var logger = new BatteryHistoryLogger(_folder, _time);
        Assert.True(logger.Record(Sample()));

        string tempFixed = Path.Combine(logger.Folder, "health-trend.json.tmp");
        string tempGuid = Path.Combine(logger.Folder, $"health-trend.json.{Guid.NewGuid():N}.tmp");
        File.WriteAllText(tempFixed, "[]");
        File.WriteAllText(tempGuid, "[]");

        Assert.True(Directory.Exists(logger.Folder));
        logger.Clear();

        Assert.False(Directory.Exists(logger.Folder));
    }

    [Fact]
    public void Clear_keeps_unrelated_files_and_non_guid_temp_files()
    {
        var logger = new BatteryHistoryLogger(_folder, _time);
        Assert.True(logger.Record(Sample()));

        string unrelated = Path.Combine(logger.Folder, "notes.txt");
        string corruptBackup = Path.Combine(logger.Folder, "health-trend.json.corrupt-20261220T120000Z");
        string nonGuidTemp = Path.Combine(logger.Folder, "health-trend.json.nothex.tmp");
        File.WriteAllText(unrelated, "keep me");
        File.WriteAllText(corruptBackup, "{bad");
        File.WriteAllText(nonGuidTemp, "keep temp");

        logger.Clear();

        Assert.True(Directory.Exists(logger.Folder));
        Assert.Empty(Directory.EnumerateFiles(logger.Folder, "????-??-??.jsonl"));
        Assert.False(File.Exists(Path.Combine(logger.Folder, "health-trend.json")));
        Assert.Equal("keep me", File.ReadAllText(unrelated));
        Assert.Equal("{bad", File.ReadAllText(corruptBackup));
        Assert.Equal("keep temp", File.ReadAllText(nonGuidTemp));
    }

    [Fact]
    public void Clear_is_safe_when_folder_missing_and_resets_throttle_and_health_dedup()
    {
        var logger = new BatteryHistoryLogger(_folder, _time);
        logger.Clear(); // missing folder

        Assert.True(logger.Record(Sample(health: 90.0, cycles: 10)));
        Assert.False(logger.Record(Sample(health: 90.0, cycles: 10))); // throttled within interval

        logger.Clear();

        // Same timestamp and identical health point should write again after Clear.
        Assert.True(logger.Record(Sample(health: 90.0, cycles: 10)));
        BatteryHealthPoint point = Assert.Single(logger.ReadHealthTrend());
        Assert.Equal(90.0, point.HealthPercent);
        Assert.Equal(10, point.CycleCount);
    }

    [Fact]
    public void Clear_does_not_throw_when_a_day_file_is_locked()
    {
        var logger = new BatteryHistoryLogger(_folder, _time);
        Assert.True(logger.Record(Sample()));
        string dayFile = Assert.Single(Directory.EnumerateFiles(logger.Folder, "????-??-??.jsonl"));

        using (new FileStream(dayFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Exception? ex = Record.Exception(() => logger.Clear());
            Assert.Null(ex);
        }
    }

    // ---- BatteryHistoryLogger.Record & ReadHealthTrend ----

    [Fact]
    public void Record_returns_false_for_absent_battery_and_creates_no_folder()
    {
        var logger = new BatteryHistoryLogger(_folder, _time);
        Assert.False(logger.Record(BatterySnapshot.NotPresent));
        Assert.False(Directory.Exists(logger.Folder));
        Assert.Empty(logger.ReadHealthTrend());
    }

    [Fact]
    public void Record_returns_false_when_folder_path_is_blocked_by_a_file()
    {
        string blocker = Path.Combine(_folder, "battery-history");
        File.WriteAllText(blocker, "not a directory");
        var logger = new BatteryHistoryLogger(_folder, _time);

        Assert.False(logger.Record(Sample()));
    }

    [Fact]
    public void Record_updates_same_day_health_point_and_appends_next_day()
    {
        var logger = new BatteryHistoryLogger(_folder, _time);
        Assert.True(logger.Record(Sample(health: 95.0, cycles: 20)));

        _time.Advance(TimeSpan.FromMinutes(2));
        Assert.True(logger.Record(Sample(health: 94.5, cycles: 21)));

        IReadOnlyList<BatteryHealthPoint> day1 = logger.ReadHealthTrend();
        BatteryHealthPoint first = Assert.Single(day1);
        Assert.Equal(new DateOnly(2026, 12, 20), first.Date);
        Assert.Equal(94.5, first.HealthPercent);
        Assert.Equal(21, first.CycleCount);

        _time.Advance(TimeSpan.FromDays(1));
        Assert.True(logger.Record(Sample(health: 94.0, cycles: 22)));

        IReadOnlyList<BatteryHealthPoint> day2 = logger.ReadHealthTrend();
        Assert.Equal(2, day2.Count);
        Assert.Equal(new DateOnly(2026, 12, 21), day2[1].Date);
    }

    [Fact]
    public void Record_renames_damaged_health_trend_aside_before_writing()
    {
        var logger = new BatteryHistoryLogger(_folder, _time);
        Directory.CreateDirectory(logger.Folder);
        string healthFile = Path.Combine(logger.Folder, "health-trend.json");
        File.WriteAllText(healthFile, "{corrupt json");

        Assert.True(logger.Record(Sample(health: 91.0, cycles: 50)));

        string[] backups = Directory.GetFiles(logger.Folder, "health-trend.json.corrupt-*");
        Assert.Single(backups);
        Assert.Equal("{corrupt json", File.ReadAllText(backups[0]));

        BatteryHealthPoint point = Assert.Single(logger.ReadHealthTrend());
        Assert.Equal(91.0, point.HealthPercent);
    }

    [Fact]
    public void Record_leaves_oversized_health_trend_untouched()
    {
        var logger = new BatteryHistoryLogger(_folder, _time);
        Directory.CreateDirectory(logger.Folder);
        string healthFile = Path.Combine(logger.Folder, "health-trend.json");
        using (var fs = new FileStream(healthFile, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            fs.SetLength(BatteryHistoryLogger.MaxHealthFileBytes + 1);
        }

        Assert.True(logger.Record(Sample(health: 90.0, cycles: 30)));
        Assert.Equal(BatteryHistoryLogger.MaxHealthFileBytes + 1, new FileInfo(healthFile).Length);
        Assert.Empty(Directory.GetFiles(logger.Folder, "health-trend.json.corrupt-*"));
    }

    [Fact]
    public void Record_prunes_old_day_files_only_after_retention_count_of_newer_days_exists()
    {
        var logger = new BatteryHistoryLogger(_folder, _time, retentionDays: 2);
        Directory.CreateDirectory(logger.Folder);

        // Only 1 newer day before today (2026-12-19) -> old file 2026-12-01 is kept.
        string oldFile = Path.Combine(logger.Folder, "2026-12-01.jsonl");
        string newerFile = Path.Combine(logger.Folder, "2026-12-19.jsonl");
        File.WriteAllText(oldFile, "{\"t\":1}\n");
        File.WriteAllText(newerFile, "{\"t\":2}\n");

        Assert.True(logger.Record(Sample()));
        Assert.True(File.Exists(oldFile));

        // Next day (2026-12-21): now 2026-12-20 and 2026-12-19 exist before today (2 >= retentionDays 2).
        _time.Advance(TimeSpan.FromDays(1));
        Assert.True(logger.Record(Sample()));
        Assert.False(File.Exists(oldFile));
        Assert.True(File.Exists(newerFile));
    }

    // ---- BatteryDiagnostics.WriteReport ----

    [Fact]
    public void WriteReport_creates_new_file_and_never_overwrites_existing_reports()
    {
        string target = Path.Combine(_folder, "diag.txt");

        string first = BatteryDiagnostics.WriteReport(target);
        Assert.Equal(target, first);
        string content = File.ReadAllText(first);
        Assert.Contains("Battery Care Portal diagnostics (read-only)", content, StringComparison.Ordinal);

        File.WriteAllText(target, "original report");
        string second = BatteryDiagnostics.WriteReport(target);
        string third = BatteryDiagnostics.WriteReport(target);

        Assert.Equal(Path.Combine(_folder, "diag (2).txt"), second);
        Assert.Equal(Path.Combine(_folder, "diag (3).txt"), third);
        Assert.Equal("original report", File.ReadAllText(target));
        Assert.True(File.Exists(second));
        Assert.True(File.Exists(third));
    }

    // ---- CheckRunLog.Configure & CheckRunLog.Write ----

    [Fact]
    public void CheckRunLog_write_is_noop_when_unconfigured()
    {
        CheckRunLogPathField.SetValue(null, null);
        Assert.Null(CheckRunLog.Path);

        Exception? ex = Record.Exception(() => CheckRunLog.Write("ignored line"));
        Assert.Null(ex);
    }

    [Fact]
    public void CheckRunLog_configure_creates_folder_and_write_appends_lines()
    {
        string logsFolder = Path.Combine(_folder, "nested", "logs");
        CheckRunLog.Configure(logsFolder);

        Assert.True(Directory.Exists(logsFolder));
        Assert.Equal(Path.Combine(logsFolder, CheckRunLog.FileName), CheckRunLog.Path);

        CheckRunLog.Write("first entry");
        CheckRunLog.Write("second entry");

        string[] lines = File.ReadAllLines(CheckRunLog.Path!);
        Assert.Equal(2, lines.Length);
        Assert.EndsWith(" first entry", lines[0], StringComparison.Ordinal);
        Assert.EndsWith(" second entry", lines[1], StringComparison.Ordinal);
    }

    [Fact]
    public void CheckRunLog_write_swallows_io_exception_when_path_is_a_directory()
    {
        string logsFolder = Path.Combine(_folder, "blocked-logs");
        Directory.CreateDirectory(Path.Combine(logsFolder, CheckRunLog.FileName));
        CheckRunLog.Configure(logsFolder);

        Exception? ex = Record.Exception(() => CheckRunLog.Write("cannot write"));
        Assert.Null(ex);
    }
}
