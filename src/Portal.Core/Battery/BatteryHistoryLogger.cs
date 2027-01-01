using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Portal.Core.Battery;

public sealed record BatteryHistoryEntry
{
    [JsonPropertyName("t")] public long UnixSeconds { get; init; }
    [JsonPropertyName("p")] public int? Percent { get; init; }
    [JsonPropertyName("c")] public bool Charging { get; init; }
    [JsonPropertyName("ac")] public bool OnAc { get; init; }
    /// <summary>Battery watts, positive charging, negative discharging; null when not measured.</summary>
    [JsonPropertyName("w")] public double? BatteryW { get; init; }
    [JsonPropertyName("sw")] public double? SystemW { get; init; }
    [JsonPropertyName("tc")] public double? TemperatureC { get; init; }

    [JsonIgnore] public DateTimeOffset Time => DateTimeOffset.FromUnixTimeSeconds(UnixSeconds);
}

public sealed record BatteryHealthPoint(DateOnly Date, double HealthPercent, int? CycleCount);

/// <summary>What a read of the recorded files gave.</summary>
/// <param name="Unread">A file that is there could not be read (in use, no access, damaged), so <paramref name="Items"/> is not all there is.</param>
public sealed record HistoryReading<T>(IReadOnlyList<T> Items, bool Unread);

/// <summary>
/// Records one sample per minute as JSON lines, one file per UTC day under <c>battery-history</c>,
/// keeps the last 30 days, and keeps one health value per day for the health trend. Never throws.
/// </summary>
public sealed class BatteryHistoryLogger
{
    public static readonly TimeSpan DefaultInterval = TimeSpan.FromSeconds(60);
    public const int DefaultRetentionDays = 30;
    public const int MaxHealthPoints = 1100;
    /// <summary>Larger health trend files are treated as unreadable rather than loaded into memory.</summary>
    public const long MaxHealthFileBytes = 2 * 1024 * 1024;
    private static readonly long MinUnixSeconds = DateTimeOffset.MinValue.ToUnixTimeSeconds();
    private static readonly long MaxUnixSeconds = DateTimeOffset.MaxValue.ToUnixTimeSeconds();
    private const string HealthFileName = "health-trend.json";

    private readonly string _folder;
    private readonly TimeProvider _time;
    private readonly TimeSpan _interval;
    private readonly int _retentionDays;
    private readonly object _gate = new();
    private DateTimeOffset? _lastRecord;
    private (bool OnAc, bool Charging)? _lastState;
    private DateOnly? _lastPrunedDay;
    private BatteryHealthPoint? _lastHealthWritten;

    public BatteryHistoryLogger(string localStateFolder, TimeProvider? time = null, TimeSpan? interval = null,
        int retentionDays = DefaultRetentionDays)
    {
        _folder = Path.Combine(localStateFolder, "battery-history");
        _time = time ?? TimeProvider.System;
        _interval = interval ?? DefaultInterval;
        _retentionDays = Math.Max(1, retentionDays);
    }

    public string Folder => _folder;

    /// <summary>Appends a sample when at least the interval has passed since the last one. Returns true when written.</summary>
    public bool Record(BatterySnapshot snapshot, PowerFlowSnapshot? flow = null)
    {
        if (!snapshot.Present) return false;
        DateTimeOffset now = _time.GetUtcNow();
        lock (_gate)
        {
            if (_lastRecord is DateTimeOffset last && now >= last && !ShouldRecord(now - last, _lastState, snapshot, _interval)) return false;
            try
            {
                Directory.CreateDirectory(_folder);
                var entry = new BatteryHistoryEntry
                {
                    UnixSeconds = now.ToUnixTimeSeconds(),
                    Percent = snapshot.Percent,
                    Charging = snapshot.IsCharging,
                    OnAc = snapshot.IsOnAc,
                    BatteryW = flow?.BatteryW.HasValue == true ? flow.BatteryW.Watts : null,
                    SystemW = flow?.SystemW.HasValue == true ? flow.SystemW.Watts : null,
                    TemperatureC = snapshot.TemperatureC,
                };
                File.AppendAllText(DayFile(DateOnly.FromDateTime(now.UtcDateTime)), JsonSerializer.Serialize(entry) + "\n");
                _lastRecord = now;
                _lastState = (snapshot.IsOnAc, snapshot.IsCharging);
                if (snapshot.HealthPercent is double health) RecordHealth(DateOnly.FromDateTime(now.UtcDateTime), health, snapshot.CycleCount);
                PruneIfNewDay(DateOnly.FromDateTime(now.UtcDateTime));
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }
    }

    /// <summary>Shortest gap between two samples, even when the plug or charging state changed in between.</summary>
    public static readonly TimeSpan MinChangeGap = TimeSpan.FromSeconds(2);

    /// <summary>
    /// True when a sample is due: the interval has passed, or the plug or charging state changed since the last sample
    /// (so the Today log sees each change when it happens). Pure.
    /// </summary>
    public static bool ShouldRecord(TimeSpan sinceLast, (bool OnAc, bool Charging)? lastState, BatterySnapshot snapshot, TimeSpan interval)
    {
        if (sinceLast >= interval) return true;
        bool changed = lastState is { } s && (s.OnAc != snapshot.IsOnAc || s.Charging != snapshot.IsCharging);
        return changed && sinceLast >= MinChangeGap;
    }

    /// <summary>Samples between two times, oldest first. Corrupt lines are skipped.</summary>
    public IReadOnlyList<BatteryHistoryEntry> Read(DateTimeOffset from, DateTimeOffset to) => ReadChecked(from, to).Items;

    /// <summary>
    /// As <see cref="Read"/>, and says when a day could not be read, so nothing recorded and not readable stay apart. A
    /// single corrupt line is skipped; a file without one good line counts as not read.
    /// </summary>
    public HistoryReading<BatteryHistoryEntry> ReadChecked(DateTimeOffset from, DateTimeOffset to)
    {
        var entries = new List<BatteryHistoryEntry>();
        bool unread = false;
        lock (_gate)
        {
            for (DateOnly day = DateOnly.FromDateTime(from.UtcDateTime); day <= DateOnly.FromDateTime(to.UtcDateTime); day = day.AddDays(1))
            {
                string file = DayFile(day);
                bool anyLine = false, anyGood = false;
                try
                {
                    foreach (string line in File.ReadLines(file))
                    {
                        if (string.IsNullOrWhiteSpace(line)) continue;
                        anyLine = true;
                        BatteryHistoryEntry? entry = null;
                        try { entry = JsonSerializer.Deserialize<BatteryHistoryEntry>(line); }
                        catch (JsonException) { }
                        if (entry is null || entry.UnixSeconds < MinUnixSeconds || entry.UnixSeconds > MaxUnixSeconds) continue;
                        anyGood = true;
                        if (entry.Time >= from && entry.Time <= to) entries.Add(entry);
                    }
                    if (anyLine && !anyGood) unread = true;
                }
                catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { unread = true; }
                if (day == DateOnly.MaxValue) break;
            }
        }
        return new(entries, unread);
    }

    public IReadOnlyList<BatteryHealthPoint> ReadHealthTrend() => ReadHealthTrendChecked().Items;

    /// <summary>As <see cref="ReadHealthTrend"/>, and says when the file is there but could not be read.</summary>
    public HistoryReading<BatteryHealthPoint> ReadHealthTrendChecked()
    {
        lock (_gate) { return LoadHealth(); }
    }

    public void Clear()
    {
        lock (_gate)
        {
            // Only the files this logger writes; the folder itself and anything else in it are left alone.
            try
            {
                if (Directory.Exists(_folder))
                {
                    foreach (string file in Directory.EnumerateFiles(_folder, "????-??-??.jsonl")) File.Delete(file);
                    foreach (string name in new[] { HealthFileName, HealthFileName + ".tmp" })
                    {
                        string path = Path.Combine(_folder, name);
                        if (File.Exists(path)) File.Delete(path);
                    }
                    foreach (string file in Directory.EnumerateFiles(_folder, HealthFileName + ".*.tmp"))
                    {
                        if (IsGuidTempFile(Path.GetFileName(file))) File.Delete(file);
                    }
                    if (!Directory.EnumerateFileSystemEntries(_folder).Any()) Directory.Delete(_folder);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                System.Diagnostics.Debug.WriteLine($"BatteryCarePortal: history clear failed: {ex.Message}");
            }
            _lastRecord = null;
            _lastState = null;
            _lastHealthWritten = null;
        }
    }

    /// <summary>
    /// A health file that cannot be read now (locked, no access) is left alone and this point is skipped; one that is
    /// damaged is renamed aside to a unique "health-trend.json.corrupt-&lt;time&gt;" first. The trend is never replaced by one point.
    /// </summary>
    private void RecordHealth(DateOnly day, double health, int? cycles)
    {
        var latest = new BatteryHealthPoint(day, health, cycles);
        if (_lastHealthWritten == latest) return;
        string path = Path.Combine(_folder, HealthFileName);
        List<BatteryHealthPoint>? loaded;
        try
        {
            var info = new FileInfo(path);
            if (info.Exists && info.Length > MaxHealthFileBytes) return;
            loaded = info.Exists ? JsonSerializer.Deserialize<List<BatteryHealthPoint>>(File.ReadAllText(path)) : new();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Debug.WriteLine($"BatteryCarePortal: health trend read failed: {ex.Message}");
            return;
        }
        catch (JsonException) { loaded = null; }
        if (loaded is null || loaded.Any(p => p is null))
        {
            try { AtomicJsonFile.RenameAside(path, _time.GetUtcNow()); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                System.Diagnostics.Debug.WriteLine($"BatteryCarePortal: damaged health trend rename failed: {ex.Message}");
                return;
            }
            loaded = new();
        }

        List<BatteryHealthPoint> points = loaded.Where(p => p is not null && p.Date != day).ToList();
        points.Add(latest);
        points = points.OrderBy(p => p.Date).TakeLast(MaxHealthPoints).ToList();
        string temp = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, points);
                // On the disk before it takes the old file's place, so a power cut leaves one of the two whole.
                stream.Flush(flushToDisk: true);
            }
            File.Move(temp, path, overwrite: true);
            // Clean up any leftover from older fixed-name writes beside this logger's own health file.
            string legacyTemp = path + ".tmp";
            if (File.Exists(legacyTemp))
            {
                try { File.Delete(legacyTemp); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
            _lastHealthWritten = latest;
        }
        catch
        {
            try { if (File.Exists(temp)) File.Delete(temp); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            throw;
        }
    }

    private HistoryReading<BatteryHealthPoint> LoadHealth()
    {
        string path = Path.Combine(_folder, HealthFileName);
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists) return new(Array.Empty<BatteryHealthPoint>(), Unread: false);
            if (info.Length > MaxHealthFileBytes) return new(Array.Empty<BatteryHealthPoint>(), Unread: true);
            var points = JsonSerializer.Deserialize<List<BatteryHealthPoint>>(File.ReadAllText(path));
            if (points is null || points.Any(p => p is null))
                return new(Array.Empty<BatteryHealthPoint>(), Unread: true);
            return new(points, Unread: false);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return new(Array.Empty<BatteryHealthPoint>(), Unread: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return new(Array.Empty<BatteryHealthPoint>(), Unread: true);
        }
    }

    /// <summary>
    /// Once per day. A day goes only when it is out of the retention window counted from today and there are also that many
    /// newer recorded days before today, so a long gap between runs or a clock that is ahead for some days deletes nothing.
    /// </summary>
    private void PruneIfNewDay(DateOnly today)
    {
        if (_lastPrunedDay == today) return;
        _lastPrunedDay = today;
        var files = new List<(DateOnly Day, string Path)>();
        foreach (string file in Directory.EnumerateFiles(_folder, "????-??-??.jsonl"))
        {
            if (DateOnly.TryParseExact(Path.GetFileNameWithoutExtension(file), "yyyy-MM-dd", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out DateOnly day))
                files.Add((day, file));
        }

        List<DateOnly> newest = files.Select(f => f.Day).Where(d => d < today).OrderDescending().Take(_retentionDays).ToList();
        if (newest.Count < _retentionDays) return;
        DateOnly oldestKept = today.AddDays(-(_retentionDays - 1));
        if (newest[^1] < oldestKept) oldestKept = newest[^1];

        foreach ((DateOnly day, string file) in files)
        {
            if (day >= oldestKept) continue;
            try { File.Delete(file); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private static bool IsGuidTempFile(string fileName)
    {
        const string prefix = HealthFileName + ".";
        const string suffix = ".tmp";
        if (!fileName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ||
            !fileName.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            return false;
        int middleLength = fileName.Length - prefix.Length - suffix.Length;
        if (middleLength != 32) return false;
        for (int i = prefix.Length; i < prefix.Length + 32; i++)
        {
            if (!Uri.IsHexDigit(fileName[i])) return false;
        }
        return true;
    }

    private string DayFile(DateOnly day) =>
        Path.Combine(_folder, day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".jsonl");
}
