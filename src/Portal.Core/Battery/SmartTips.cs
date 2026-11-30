using System.Text.Json.Serialization;

namespace Portal.Core.Battery;

public enum TipFamily { FullCharge, Heat, DeepDischarge }

public enum TipsMode { Off, Basic }

/// <summary>One suggestion. The numbers are the exact figures the rule used, shown under "Why am I seeing this?".</summary>
public sealed record Tip(TipFamily Family, int A, int B, string TargetPage);

/// <summary>Plain-code rules over the app's own history samples and settings. Pure; nothing is changed.</summary>
public static class TipsEngine
{
    public const int WindowDays = 7;
    public const int MinDaysWithData = 5;
    public const int MinSamplesPerDay = 10;
    public const double HotTempC = 40;
    public const double HotShareLimit = 0.15;
    public const int MinTempSamples = 120;
    public const int DeepPercent = 10;

    public static IReadOnlyList<Tip> Evaluate(IReadOnlyList<BatteryHistoryEntry> samples, BatterySettings settings, TimeZoneInfo? zone = null)
    {
        zone ??= TimeZoneInfo.Local;
        var tips = new List<Tip>();
        var byDay = samples.Where(s => s.Percent.HasValue)
            .GroupBy(s => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(s.Time, zone).DateTime))
            .Where(g => g.Count() >= MinSamplesPerDay)
            .ToList();
        int days = byDay.Count;

        if (days >= MinDaysWithData)
        {
            bool limited = settings.Enabled && settings.Limit < 100;
            int fullDays = byDay.Count(g => g.Any(s => s.OnAc && s.Percent >= 99));
            if (!limited && fullDays >= 4 && fullDays * 10 >= days * 7)
                tips.Add(new Tip(TipFamily.FullCharge, fullDays, days, "Charging"));

            int deepDays = byDay.Count(g => g.Any(s => !s.OnAc && s.Percent <= DeepPercent));
            if (!settings.RemindersEnabled && deepDays >= 3)
                tips.Add(new Tip(TipFamily.DeepDischarge, deepDays, days, "Settings"));
        }

        var temps = samples.Where(s => s.TemperatureC.HasValue).ToList();
        if (temps.Count >= MinTempSamples && !settings.HeatProtection.Enabled)
        {
            double share = temps.Count(s => s.TemperatureC >= HotTempC) / (double)temps.Count;
            if (share >= HotShareLimit)
                tips.Add(new Tip(TipFamily.Heat, (int)Math.Round(share * 100), (int)HotTempC, "HeatProtection"));
        }
        return tips;
    }
}

public enum TipStatus { Shown, Opened, NotNow, Dismissed }

public sealed class TipRecord
{
    public TipFamily Family { get; set; }
    public DateTimeOffset ShownUtc { get; set; }
    public TipStatus Status { get; set; }
    public int A { get; set; }
    public int B { get; set; }
    public string TargetPage { get; set; } = "";
    /// <summary>When the person chose Show me, Not now or Don't show this again.</summary>
    public DateTimeOffset? ResolvedUtc { get; set; }
}

/// <summary>Contents of tips.json: mode, switched-off families and the last shown tips. No process or file names.</summary>
public sealed class TipsState
{
    public const int MaxHistory = 10;
    public const int RepeatDays = 30;
    public const int SnoozeDays = 7;

    public TipsMode Mode { get; set; } = TipsMode.Basic;
    public List<TipFamily> DisabledFamilies { get; set; } = new();
    public List<TipRecord> History { get; set; } = new();

    [JsonIgnore] public TipRecord? Last => History.Count > 0 ? History[^1] : null;
}

public static class TipsPicker
{
    private static DateOnly Day(DateTimeOffset t, TimeZoneInfo zone) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(t, zone).DateTime);

    /// <summary>
    /// The one tip to show now, or null. At most one new tip a day; a tip shown today stays until the person acts on it.
    /// A family is quiet for 30 days after Dismissed or Opened and for 7 after Not now. Records a new pick in <paramref name="state"/>.
    /// </summary>
    public static TipRecord? Pick(TipsState state, IReadOnlyList<Tip> candidates, DateTimeOffset now, TimeZoneInfo? zone = null)
    {
        zone ??= TimeZoneInfo.Local;
        if (state.Mode == TipsMode.Off) return null;
        if (state.Last is { } last && Day(last.ShownUtc, zone) == Day(now, zone))
            return last.Status == TipStatus.Shown && !state.DisabledFamilies.Contains(last.Family) ? last : null;

        foreach (Tip tip in candidates)
        {
            if (state.DisabledFamilies.Contains(tip.Family)) continue;
            if (state.History.Any(r => r.Family == tip.Family && Quiet(r, now))) continue;
            var record = new TipRecord { Family = tip.Family, ShownUtc = now, Status = TipStatus.Shown, A = tip.A, B = tip.B, TargetPage = tip.TargetPage };
            state.History.Add(record);
            if (state.History.Count > TipsState.MaxHistory) state.History.RemoveRange(0, state.History.Count - TipsState.MaxHistory);
            return record;
        }
        return null;
    }

    private static bool Quiet(TipRecord r, DateTimeOffset now) => r.Status switch
    {
        TipStatus.Dismissed or TipStatus.Opened => now - (r.ResolvedUtc ?? r.ShownUtc) < TimeSpan.FromDays(TipsState.RepeatDays),
        TipStatus.NotNow => now - (r.ResolvedUtc ?? r.ShownUtc) < TimeSpan.FromDays(TipsState.SnoozeDays),
        _ => false,
    };

    public static void Resolve(TipsState state, TipRecord record, TipStatus status, DateTimeOffset now, bool turnFamilyOff = false)
    {
        record.Status = status;
        record.ResolvedUtc = now;
        if (turnFamilyOff && !state.DisabledFamilies.Contains(record.Family)) state.DisabledFamilies.Add(record.Family);
    }
}

/// <summary>Reads and writes the app's own tips.json atomically. Never throws on read; a bad file gives the defaults.</summary>
public sealed class TipsStore
{
    public const string FileName = "tips.json";
    private readonly object _gate;

    public TipsStore(string folder)
    {
        Path = System.IO.Path.Combine(folder, FileName);
        _gate = AppStateFileLock.For(Path);
    }

    public string Path { get; }

    public TipsState Load()
    {
        lock (_gate)
            return AtomicJsonFile.TryRead(Path, out TipsState? s) == AtomicJsonFile.ReadStatus.Ok ? s! : new TipsState();
    }

    /// <summary>Loads, applies the change, writes. Returns false when the write failed.</summary>
    public bool Update(Action<TipsState> change)
    {
        lock (_gate)
        {
            TipsState s = AtomicJsonFile.TryRead(Path, out TipsState? read) == AtomicJsonFile.ReadStatus.Ok ? read! : new TipsState();
            change(s);
            try { AtomicJsonFile.Write(Path, s); return true; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
        }
    }

    /// <summary>Clears the shown/dismissed history and switched-off families; keeps the mode.</summary>
    public bool ClearHistory() => Update(s => { s.History.Clear(); s.DisabledFamilies.Clear(); });
}
