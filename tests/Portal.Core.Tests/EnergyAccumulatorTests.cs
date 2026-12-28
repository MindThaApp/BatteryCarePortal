using Portal.Core.Power;
using Xunit;

namespace Portal.Core.Tests;

public sealed class EnergyAccumulatorTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 10, 15, 10, 0, 0, TimeSpan.Zero);

    private static PowerTreeSnapshot Snapshot(
        DateTimeOffset at,
        double totalWatts,
        PowerQuality quality = PowerQuality.Measured,
        PowerModelMode mode = PowerModelMode.WallMeter,
        double? cpuWatts = null)
    {
        PowerNode[] children = cpuWatts is double cpu
            ? [PowerNodes.Leaf("cpu", "CPU", PowerCategory.Cpu, cpu, PowerQuality.Estimated)]
            : [];
        var root = new PowerNode
        {
            Id = "pc",
            Name = "Whole PC",
            Category = PowerCategory.Total,
            Watts = totalWatts,
            Quality = quality,
            Children = children,
        };
        return new PowerTreeSnapshot { Timestamp = at, Mode = mode, Root = root };
    }

    [Fact]
    public void Add_FirstSnapshotSetsWindowWithoutEnergy()
    {
        var acc = new EnergyAccumulator(t => DateOnly.FromDateTime(t.UtcDateTime));

        EnergyTotals totals = acc.Add(Snapshot(BaseTime, totalWatts: 100));

        Assert.Equal(BaseTime, totals.Since);
        Assert.Equal(BaseTime, totals.Until);
        Assert.Equal(0, totals.TotalWh);
        Assert.Equal(0, totals.BatteryWh);
        Assert.Equal(PowerQuality.Unavailable, totals.TotalQuality);
        Assert.Empty(totals.NodeWh);
    }

    [Fact]
    public void Add_IntegratesAcAndBatterySeparatelyAndTracksNodesAndWeakestQuality()
    {
        var acc = new EnergyAccumulator(t => DateOnly.FromDateTime(t.UtcDateTime));

        // 10s at 360W AC (Measured) = 1.0 Wh, CPU 180W = 0.5 Wh
        acc.Add(Snapshot(BaseTime, totalWatts: 360, quality: PowerQuality.Measured, mode: PowerModelMode.WallMeter, cpuWatts: 180));
        // 10s at 180W Battery (Estimated) = 0.5 Wh battery
        acc.Add(Snapshot(BaseTime.AddSeconds(10), totalWatts: 180, quality: PowerQuality.Estimated, mode: PowerModelMode.Battery, cpuWatts: 36));
        EnergyTotals totals = acc.Add(Snapshot(BaseTime.AddSeconds(20), totalWatts: 0, quality: PowerQuality.Measured, mode: PowerModelMode.WallMeter));

        Assert.Equal(1.0, totals.TotalWh);
        Assert.Equal(0.5, totals.BatteryWh);
        Assert.Equal(PowerQuality.Estimated, totals.TotalQuality);
        Assert.Equal(0.6, totals.NodeWh["cpu"]);
        Assert.Equal(BaseTime.AddSeconds(20), totals.Until);
    }

    [Fact]
    public void Add_SkipsIntegrationWhenGapExceedsMaxGapOrTimeDoesNotAdvance()
    {
        var acc = new EnergyAccumulator(t => DateOnly.FromDateTime(t.UtcDateTime));

        acc.Add(Snapshot(BaseTime, totalWatts: 360));
        // Equal timestamp: ignored.
        EnergyTotals afterEqual = acc.Add(Snapshot(BaseTime, totalWatts: 360));
        Assert.Equal(0, afterEqual.TotalWh);
        Assert.Equal(BaseTime, afterEqual.Until);

        // Negative delta: ignored, Until does not move backwards.
        EnergyTotals afterBackward = acc.Add(Snapshot(BaseTime.AddSeconds(-5), totalWatts: 360));
        Assert.Equal(0, afterBackward.TotalWh);
        Assert.Equal(BaseTime, afterBackward.Until);

        // Gap from -5s (previous snapshot) to +6s is 11s (> MaxGap): not integrated, but Until advances.
        DateTimeOffset afterGap = BaseTime.AddSeconds(6);
        EnergyTotals result = acc.Add(Snapshot(afterGap, totalWatts: 360));
        Assert.Equal(0, result.TotalWh);
        Assert.Equal(afterGap, result.Until);
    }

    [Fact]
    public void Add_DayRolloverRaisesDayCompletedResetsTodayAndKeepsSinceStart()
    {
        var beforeMidnight = new DateTimeOffset(2026, 10, 15, 23, 59, 55, TimeSpan.Zero);
        var acc = new EnergyAccumulator(t => DateOnly.FromDateTime(t.UtcDateTime));
        EnergyDay? completed = null;
        acc.DayCompleted += (_, day) => completed = day;

        acc.Add(Snapshot(beforeMidnight, totalWatts: 360));
        // 10s crosses midnight into Oct 16; the 10s (1.0 Wh) belongs to Oct 15.
        acc.Add(Snapshot(beforeMidnight.AddSeconds(10), totalWatts: 360));

        Assert.NotNull(completed);
        Assert.Equal(new DateOnly(2026, 10, 15), completed!.Day);
        Assert.Equal(1.0, completed.Totals.TotalWh);

        Assert.Equal(0, acc.Today.TotalWh);
        Assert.Equal(beforeMidnight.AddSeconds(10), acc.Today.Since);
        Assert.Equal(1.0, acc.SinceStart.TotalWh);
        Assert.Equal(beforeMidnight, acc.SinceStart.Since);
    }

    [Fact]
    public void Add_SwallowsExceptionFromDayCompletedSubscriber()
    {
        var beforeMidnight = new DateTimeOffset(2026, 10, 15, 23, 59, 55, TimeSpan.Zero);
        var acc = new EnergyAccumulator(t => DateOnly.FromDateTime(t.UtcDateTime));
        acc.DayCompleted += (_, _) => throw new InvalidOperationException("storage unavailable");

        acc.Add(Snapshot(beforeMidnight, totalWatts: 360));
        EnergyTotals totals = acc.Add(Snapshot(beforeMidnight.AddSeconds(10), totalWatts: 360));

        Assert.Equal(1.0, totals.TotalWh);
        Assert.Equal(0, acc.Today.TotalWh);
    }

    [Fact]
    public void Reset_ClearsBothPeriodsAndStartsClean()
    {
        var acc = new EnergyAccumulator(t => DateOnly.FromDateTime(t.UtcDateTime));

        acc.Add(Snapshot(BaseTime, totalWatts: 360));
        acc.Add(Snapshot(BaseTime.AddSeconds(10), totalWatts: 360));
        Assert.Equal(1.0, acc.SinceStart.TotalWh);

        acc.Reset();

        Assert.Equal(0, acc.SinceStart.TotalWh);
        Assert.Equal(DateTimeOffset.MinValue, acc.SinceStart.Since);
        Assert.Equal(0, acc.Today.TotalWh);

        DateTimeOffset restart = BaseTime.AddHours(1);
        EnergyTotals restarted = acc.Add(Snapshot(restart, totalWatts: 100));
        Assert.Equal(restart, restarted.Since);
        Assert.Equal(0, restarted.TotalWh);
    }
}
