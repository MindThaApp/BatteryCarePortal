using Portal.Core.Battery;
using Xunit;

namespace Portal.Core.Tests;

public class SmartTipsTests
{
    private static readonly TimeZoneInfo Utc = TimeZoneInfo.Utc;
    private static readonly DateTimeOffset Now = new(2026, 11, 20, 12, 0, 0, TimeSpan.Zero);
    private static readonly Tip Full = new(TipFamily.FullCharge, 6, 7, "Charging");
    private static readonly Tip Hot = new(TipFamily.Heat, 20, 40, "HeatProtection");

    private static List<BatteryHistoryEntry> Days(int days, Func<int, int, BatteryHistoryEntry> sample, int perDay = 12)
    {
        var list = new List<BatteryHistoryEntry>();
        for (int d = 0; d < days; d++)
            for (int i = 0; i < perDay; i++)
                list.Add(sample(d, i));
        return list;
    }

    private static BatteryHistoryEntry E(int day, int i, int pct, bool ac, double? temp = null) => new()
    {
        UnixSeconds = Now.AddDays(-day).AddMinutes(-i).ToUnixTimeSeconds(), Percent = pct, OnAc = ac, Charging = false, TemperatureC = temp,
    };

    [Fact]
    public void No_data_gives_no_tips() => Assert.Empty(TipsEngine.Evaluate(new List<BatteryHistoryEntry>(), new BatterySettings(), Utc));

    [Fact]
    public void First_days_are_too_few_for_a_tip() =>
        Assert.Empty(TipsEngine.Evaluate(Days(3, (d, i) => E(d, i, 100, true)), new BatterySettings(), Utc));

    [Fact]
    public void Charging_to_full_most_days_suggests_a_limit()
    {
        var tips = TipsEngine.Evaluate(Days(7, (d, i) => E(d, i, 100, true)), new BatterySettings(), Utc);
        Tip tip = Assert.Single(tips);
        Assert.Equal(TipFamily.FullCharge, tip.Family);
        Assert.Equal((7, 7), (tip.A, tip.B));
        Assert.Equal("Charging", tip.TargetPage);
    }

    [Fact]
    public void Active_limit_below_100_silences_the_full_charge_tip()
    {
        var s = new BatterySettings { Enabled = true, Limit = 80 };
        Assert.Empty(TipsEngine.Evaluate(Days(7, (d, i) => E(d, i, 100, true)), s, Utc));
    }

    [Fact]
    public void Desktop_without_battery_percent_gives_no_tips() =>
        Assert.Empty(TipsEngine.Evaluate(Days(7, (d, i) => new BatteryHistoryEntry { UnixSeconds = Now.AddDays(-d).AddMinutes(-i).ToUnixTimeSeconds() }), new BatterySettings(), Utc));

    [Fact]
    public void Hot_share_suggests_heat_protection_unless_already_on()
    {
        var hot = Days(5, (d, i) => E(d, i, 60, false, i < 10 ? 43 : 30), perDay: 30);
        Assert.Contains(TipsEngine.Evaluate(hot, new BatterySettings(), Utc), t => t.Family == TipFamily.Heat && t.A == 33 && t.B == 40);
        var on = new BatterySettings { HeatProtection = new HeatProtectionSettings { Enabled = true } };
        Assert.DoesNotContain(TipsEngine.Evaluate(hot, on, Utc), t => t.Family == TipFamily.Heat);
    }

    [Fact]
    public void Deep_discharge_tip_only_when_reminders_are_off()
    {
        var low = Days(6, (d, i) => E(d, i, i == 0 ? 8 : 50, false));
        Assert.DoesNotContain(TipsEngine.Evaluate(low, new BatterySettings(), Utc), t => t.Family == TipFamily.DeepDischarge);
        Assert.Contains(TipsEngine.Evaluate(low, new BatterySettings { RemindersEnabled = false }, Utc), t => t.Family == TipFamily.DeepDischarge);
    }

    [Fact]
    public void Days_are_grouped_by_local_day()
    {
        TimeZoneInfo zone = TimeZoneInfo.FindSystemTimeZoneById("Pacific Standard Time");
        var samples = new List<BatteryHistoryEntry>();
        for (int d = 0; d < 7; d++)
            for (int i = 0; i < 12; i++)
                samples.Add(new BatteryHistoryEntry { UnixSeconds = new DateTimeOffset(2026, 3, 5 + d, 18, i, 0, TimeSpan.Zero).ToUnixTimeSeconds(), Percent = 100, OnAc = true });
        Assert.Single(TipsEngine.Evaluate(samples, new BatterySettings(), zone));
    }

    [Fact]
    public void Off_shows_nothing()
    {
        var st = new TipsState { Mode = TipsMode.Off };
        Assert.Null(TipsPicker.Pick(st, new[] { Full }, Now, Utc));
    }

    [Fact]
    public void One_tip_a_day_and_it_stays_until_acted_on()
    {
        var st = new TipsState();
        TipRecord? first = TipsPicker.Pick(st, new[] { Full }, Now, Utc);
        Assert.NotNull(first);
        Assert.Same(first, TipsPicker.Pick(st, new[] { Full }, Now.AddHours(3), Utc));
        TipsPicker.Resolve(st, first!, TipStatus.NotNow, Now.AddHours(4));
        Assert.Null(TipsPicker.Pick(st, new[] { Full, Hot }, Now.AddHours(5), Utc));
        TipRecord? next = TipsPicker.Pick(st, new[] { Full, Hot }, Now.AddDays(1), Utc);
        Assert.Equal(TipFamily.Heat, next!.Family);
    }

    [Fact]
    public void Dismissed_tip_does_not_repeat_for_30_days()
    {
        var st = new TipsState();
        TipsPicker.Resolve(st, TipsPicker.Pick(st, new[] { Full }, Now, Utc)!, TipStatus.Dismissed, Now);
        Assert.Null(TipsPicker.Pick(st, new[] { Full }, Now.AddDays(29), Utc));
        Assert.NotNull(TipsPicker.Pick(st, new[] { Full }, Now.AddDays(31), Utc));
    }

    [Fact]
    public void Not_now_returns_after_a_week_and_dont_show_again_stays_off()
    {
        var st = new TipsState();
        TipsPicker.Resolve(st, TipsPicker.Pick(st, new[] { Full }, Now, Utc)!, TipStatus.NotNow, Now);
        Assert.Null(TipsPicker.Pick(st, new[] { Full }, Now.AddDays(6), Utc));
        TipRecord again = TipsPicker.Pick(st, new[] { Full }, Now.AddDays(8), Utc)!;
        TipsPicker.Resolve(st, again, TipStatus.Dismissed, Now.AddDays(8), turnFamilyOff: true);
        Assert.Null(TipsPicker.Pick(st, new[] { Full }, Now.AddDays(100), Utc));
    }

    [Fact]
    public void History_keeps_the_last_ten()
    {
        var st = new TipsState();
        for (int d = 0; d < 15; d++)
            TipsPicker.Resolve(st, TipsPicker.Pick(st, new[] { new Tip(TipFamily.Heat, d, 40, "HeatProtection") }, Now.AddDays(d * 40), Utc)!, TipStatus.NotNow, Now.AddDays(d * 40));
        Assert.Equal(TipsState.MaxHistory, st.History.Count);
    }

    [Fact]
    public void Store_round_trips_and_clear_keeps_mode()
    {
        string dir = Path.Combine(Path.GetTempPath(), "bcp-tips-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new TipsStore(dir);
            Assert.Equal(TipsMode.Basic, store.Load().Mode);
            Assert.True(store.Update(s => { s.Mode = TipsMode.Off; s.History.Add(new TipRecord { Family = TipFamily.Heat }); s.DisabledFamilies.Add(TipFamily.Heat); }));
            Assert.Single(store.Load().History);
            Assert.True(store.ClearHistory());
            TipsState loaded = store.Load();
            Assert.Empty(loaded.History);
            Assert.Empty(loaded.DisabledFamilies);
            Assert.Equal(TipsMode.Off, loaded.Mode);
            File.WriteAllText(store.Path, "{bad");
            Assert.Equal(TipsMode.Basic, store.Load().Mode);
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
    }
}
