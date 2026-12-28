using Portal.Core.Power.Dashboard;
using Xunit;

namespace Portal.Core.Tests;

public sealed class PowerHistoryBufferTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 10, 15, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Add_IgnoresInvalidWattsAndNonIncreasingTimestamps()
    {
        var buffer = new PowerHistoryBuffer();

        buffer.Add(BaseTime, double.NaN);
        buffer.Add(BaseTime, double.PositiveInfinity);
        buffer.Add(BaseTime, double.NegativeInfinity);
        buffer.Add(BaseTime, -1);
        Assert.Equal(0, buffer.FineCount);

        buffer.Add(BaseTime, 50);
        buffer.Add(BaseTime, 60);
        buffer.Add(BaseTime.AddSeconds(-1), 70);

        Assert.Equal(1, buffer.FineCount);
        PowerSeries series = buffer.Get(TimeSpan.FromMinutes(1), 10, BaseTime);
        Assert.Single(series.Points);
        Assert.Equal(50, series.Points[0].Watts);
    }

    [Fact]
    public void Get_ShortRangeReturnsFineSamplesAndStats()
    {
        var buffer = new PowerHistoryBuffer();
        buffer.Add(BaseTime, 10);
        buffer.Add(BaseTime.AddSeconds(1), 20);
        buffer.Add(BaseTime.AddSeconds(2), 30);

        PowerSeries series = buffer.Get(TimeSpan.FromMinutes(5), 10, BaseTime.AddSeconds(2));

        Assert.Equal(3, series.Points.Count);
        Assert.Equal(10, series.Min);
        Assert.Equal(30, series.Max);
        Assert.Equal(20, series.Average);
    }

    [Fact]
    public void Get_LongRangeUsesCoarseBucketsPlusCurrentPendingBucket()
    {
        var buffer = new PowerHistoryBuffer();
        // Bucket 0: 0s and 10s (average 20W)
        buffer.Add(BaseTime, 10);
        buffer.Add(BaseTime.AddSeconds(10), 30);
        // Bucket 1: 30s and 40s (still filling, average 100W)
        buffer.Add(BaseTime.AddSeconds(30), 80);
        buffer.Add(BaseTime.AddSeconds(40), 120);

        Assert.Equal(1, buffer.CoarseCount);

        PowerSeries series = buffer.Get(TimeSpan.FromHours(2), 10, BaseTime.AddSeconds(40));

        Assert.Equal(2, series.Points.Count);
        Assert.Equal(20, series.Points[0].Watts);
        Assert.Equal(100, series.Points[1].Watts);
        Assert.Equal(20, series.Min);
        Assert.Equal(100, series.Max);
        Assert.Equal(60, series.Average);
    }

    [Fact]
    public void Get_ReturnsEmptyWhenNoSamplesInRange()
    {
        var buffer = new PowerHistoryBuffer();
        buffer.Add(BaseTime, 40);

        PowerSeries empty = buffer.Get(TimeSpan.FromMinutes(1), 10, BaseTime.AddHours(1));

        Assert.Same(PowerSeries.Empty, empty);
    }

    [Fact]
    public void Clear_RemovesFineCoarseAndPendingBucketState()
    {
        var buffer = new PowerHistoryBuffer();
        buffer.Add(BaseTime, 10);
        buffer.Add(BaseTime.AddSeconds(35), 20);
        Assert.Equal(2, buffer.FineCount);
        Assert.Equal(1, buffer.CoarseCount);

        buffer.Clear();

        Assert.Equal(0, buffer.FineCount);
        Assert.Equal(0, buffer.CoarseCount);
        Assert.Same(PowerSeries.Empty, buffer.Get(TimeSpan.FromHours(2), 10, BaseTime.AddSeconds(35)));

        // After clear, earlier timestamps are accepted again.
        buffer.Add(BaseTime.AddHours(-1), 55);
        Assert.Equal(1, buffer.FineCount);
    }

    [Fact]
    public void Downsample_AveragesIntoBinsAndSkipsEmptyBins()
    {
        PowerSample[] samples =
        [
            new(BaseTime.AddSeconds(1), 10),
            new(BaseTime.AddSeconds(2), 20),
            new(BaseTime.AddSeconds(9), 90),
        ];

        IReadOnlyList<PowerSample> result = PowerHistoryBuffer.Downsample(
            samples,
            BaseTime,
            TimeSpan.FromSeconds(10),
            maxPoints: 2);

        Assert.Equal(2, result.Count);
        Assert.Equal(15, result[0].Watts);
        Assert.Equal(90, result[1].Watts);

        // Middle bin empty should be skipped (more samples than maxPoints triggers binning).
        PowerSample[] gapped =
        [
            new(BaseTime.AddSeconds(1), 5),
            new(BaseTime.AddSeconds(2), 15),
            new(BaseTime.AddSeconds(29), 30),
            new(BaseTime.AddSeconds(29.5), 50),
        ];

        IReadOnlyList<PowerSample> gappedResult = PowerHistoryBuffer.Downsample(
            gapped,
            BaseTime,
            TimeSpan.FromSeconds(30),
            maxPoints: 3);

        Assert.Equal(2, gappedResult.Count);
        Assert.Equal(10, gappedResult[0].Watts);
        Assert.Equal(40, gappedResult[1].Watts);
    }

    [Fact]
    public void Add_TrimsFineSamplesBeyondFineSpanInChunks()
    {
        var buffer = new PowerHistoryBuffer();
        for (int i = 0; i < 80; i++)
            buffer.Add(BaseTime.AddSeconds(i), 25);

        // Jump past FineSpan + 80s so all 80 old samples expire (> 64 chunk threshold).
        DateTimeOffset later = BaseTime.AddHours(2);
        buffer.Add(later, 30);

        Assert.Equal(1, buffer.FineCount);
    }
}
