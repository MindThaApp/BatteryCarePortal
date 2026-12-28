using Portal.Core.Battery;
using Xunit;

namespace Portal.Core.Tests;

/// <summary>Data-safety tests for BatteryHistoryLogger health trend writes.</summary>
public sealed class BatteryHistoryDataSafetyTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "bcp-hist-safe-" + Guid.NewGuid().ToString("N"));
    private readonly ManualTimeProvider _time = new(new DateTimeOffset(2026, 12, 28, 12, 0, 0, TimeSpan.Zero));

    public BatteryHistoryDataSafetyTests() => Directory.CreateDirectory(_folder);
    public void Dispose() { try { Directory.Delete(_folder, recursive: true); } catch (IOException) { } }

    private string HistoryFolder => Path.Combine(_folder, "battery-history");
    private string HealthPath => Path.Combine(HistoryFolder, "health-trend.json");

    private static BatterySnapshot MakeSnap(int fullChargeMwh) =>
        Snap.At(80, onAc: true, charging: false) with
        {
            DesignCapacityMwh = 50000,
            FullChargeCapacityMwh = fullChargeMwh,
            CycleCount = 12,
            HealthPercent = Math.Round(fullChargeMwh * 100.0 / 50000.0, 1),
        };

    [Fact]
    public void RecordHealth_renames_corrupt_health_file_aside_and_leaves_no_tmp()
    {
        Directory.CreateDirectory(HistoryFolder);
        File.WriteAllText(HealthPath, "{ corrupt");
        var logger = new BatteryHistoryLogger(_folder, _time);

        Assert.True(logger.Record(MakeSnap(45750)));

        Assert.Single(Directory.GetFiles(HistoryFolder, "health-trend.json.corrupt-*"));
        Assert.Empty(Directory.GetFiles(HistoryFolder, "health-trend.json.*.tmp"));
        Assert.True(File.Exists(HealthPath));
        var trend = logger.ReadHealthTrend();
        Assert.Single(trend);
        Assert.Equal(91.5, trend[0].HealthPercent, 1);
    }

    [Fact]
    public void RecordHealth_skips_when_health_file_is_locked_and_leaves_existing_data_intact()
    {
        var logger = new BatteryHistoryLogger(_folder, _time);
        Assert.True(logger.Record(MakeSnap(47500)));
        var original = File.ReadAllText(HealthPath);

        _time.Advance(TimeSpan.FromDays(1));
        using (new FileStream(HealthPath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            logger.Record(MakeSnap(45000));
        }

        Assert.Equal(original, File.ReadAllText(HealthPath));
        Assert.Empty(Directory.GetFiles(HistoryFolder, "health-trend.json.*.tmp"));
    }

    [Fact]
    public void RecordHealth_does_not_overwrite_unrelated_fixed_tmp_file()
    {
        Directory.CreateDirectory(HistoryFolder);
        var fixedTmp = HealthPath + ".tmp";
        File.WriteAllText(fixedTmp, "other");
        var logger = new BatteryHistoryLogger(_folder, _time);

        Assert.True(logger.Record(MakeSnap(46500)));

        Assert.Equal("other", File.ReadAllText(fixedTmp));
        Assert.Empty(Directory.GetFiles(HistoryFolder, "health-trend.json.*.tmp"));
    }
}
