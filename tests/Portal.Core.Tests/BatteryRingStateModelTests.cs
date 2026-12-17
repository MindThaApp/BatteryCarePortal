using Portal.Core.Battery;
using Xunit;

namespace Portal.Core.Tests;

public sealed class BatteryRingStateModelTests
{
    private static string FormatLimit(int limit) => $"Limit {limit}%";

    [Fact]
    public void Evaluate_NullInput_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => BatteryRingStateModel.Evaluate(null!));
    }

    [Fact]
    public void Evaluate_NoReading_ReturnsUnknownToneAndEmptyArc()
    {
        BatteryRingState state = BatteryRingStateModel.Evaluate(
            new BatteryRingInput(Percent: null, LimitPercent: null, IsCharging: false),
            FormatLimit);

        Assert.Equal(BatteryRingTone.Unknown, state.Tone);
        Assert.Null(state.ClampedPercent);
        Assert.Null(state.LevelArcPercent);
        Assert.False(state.ShowLevelArc);
        Assert.Equal(0.0, state.GlyphFillFraction);
        Assert.Null(state.EffectiveLimitPercent);
        Assert.False(state.ShowLimitTick);
        Assert.Null(state.GlyphLimitFraction);
        Assert.Equal(BatteryFormat.None, state.PercentText);
        Assert.Null(state.LimitLabel);
        Assert.Equal(BatteryFormat.None, state.AccessibleName);
        Assert.Null(state.ToolTip);
    }

    [Fact]
    public void Evaluate_NoReadingWhileCharging_StillReturnsUnknownTone()
    {
        BatteryRingState state = BatteryRingStateModel.Evaluate(
            new BatteryRingInput(Percent: null, LimitPercent: 80, IsCharging: true),
            FormatLimit);

        Assert.Equal(BatteryRingTone.Unknown, state.Tone);
        Assert.False(state.ShowLevelArc);
        Assert.Equal(80, state.EffectiveLimitPercent);
        Assert.True(state.ShowLimitTick);
        Assert.Equal(0.8, state.GlyphLimitFraction);
        Assert.Equal("Limit 80%", state.LimitLabel);
        Assert.Equal($"{BatteryFormat.None}, Limit 80%", state.AccessibleName);
        Assert.Equal("Limit 80%", state.ToolTip);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(15)]
    [InlineData(20)]
    public void Evaluate_AtOrBelowLowThresholdAndNotCharging_ReturnsLowTone(int percent)
    {
        BatteryRingState state = BatteryRingStateModel.Evaluate(
            new BatteryRingInput(Percent: percent, LimitPercent: null, IsCharging: false));

        Assert.Equal(BatteryRingTone.Low, state.Tone);
        Assert.Equal(percent, state.ClampedPercent);
        Assert.Equal(percent / 100.0, state.GlyphFillFraction, precision: 6);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(10)]
    [InlineData(20)]
    [InlineData(50)]
    [InlineData(100)]
    public void Evaluate_WhenCharging_ReturnsChargingToneEvenWhenLow(int percent)
    {
        BatteryRingState state = BatteryRingStateModel.Evaluate(
            new BatteryRingInput(Percent: percent, LimitPercent: 80, IsCharging: true),
            FormatLimit);

        Assert.Equal(BatteryRingTone.Charging, state.Tone);
        Assert.Equal(percent, state.ClampedPercent);
    }

    [Theory]
    [InlineData(21)]
    [InlineData(50)]
    [InlineData(80)]
    [InlineData(100)]
    public void Evaluate_AboveLowThresholdAndNotCharging_ReturnsNormalTone(int percent)
    {
        BatteryRingState state = BatteryRingStateModel.Evaluate(
            new BatteryRingInput(Percent: percent, LimitPercent: null, IsCharging: false));

        Assert.Equal(BatteryRingTone.Normal, state.Tone);
        Assert.Equal(percent, state.ClampedPercent);
    }

    [Fact]
    public void Evaluate_ZeroPercent_HidesLevelArc()
    {
        BatteryRingState state = BatteryRingStateModel.Evaluate(
            new BatteryRingInput(Percent: 0, LimitPercent: null, IsCharging: false));

        Assert.Equal(0, state.ClampedPercent);
        Assert.Null(state.LevelArcPercent);
        Assert.False(state.ShowLevelArc);
        Assert.Equal(0.0, state.GlyphFillFraction);
        Assert.Equal(BatteryFormat.Percent(0, format: "0"), state.PercentText);
    }

    [Fact]
    public void Evaluate_FullPercent_CapsArcAt99Point99()
    {
        BatteryRingState state = BatteryRingStateModel.Evaluate(
            new BatteryRingInput(Percent: 100, LimitPercent: null, IsCharging: false));

        Assert.Equal(100, state.ClampedPercent);
        Assert.True(state.ShowLevelArc);
        Assert.Equal(99.99, state.LevelArcPercent);
        Assert.Equal(1.0, state.GlyphFillFraction);
    }

    [Fact]
    public void Evaluate_OutOfRangePercent_ClampsToZeroAndHundred()
    {
        BatteryRingState negative = BatteryRingStateModel.Evaluate(
            new BatteryRingInput(Percent: -15, LimitPercent: null, IsCharging: false));
        Assert.Equal(0, negative.ClampedPercent);
        Assert.Equal(BatteryRingTone.Low, negative.Tone);
        Assert.False(negative.ShowLevelArc);
        Assert.Equal(0.0, negative.GlyphFillFraction);

        BatteryRingState over = BatteryRingStateModel.Evaluate(
            new BatteryRingInput(Percent: 145, LimitPercent: null, IsCharging: false));
        Assert.Equal(100, over.ClampedPercent);
        Assert.Equal(BatteryRingTone.Normal, over.Tone);
        Assert.Equal(99.99, over.LevelArcPercent);
        Assert.Equal(1.0, over.GlyphFillFraction);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(-1)]
    [InlineData(100)]
    [InlineData(120)]
    public void Evaluate_LimitAbsentOrOutOfTickRange_HidesLimitTick(int? limit)
    {
        BatteryRingState state = BatteryRingStateModel.Evaluate(
            new BatteryRingInput(Percent: 65, LimitPercent: limit, IsCharging: false),
            FormatLimit);

        Assert.Null(state.EffectiveLimitPercent);
        Assert.False(state.ShowLimitTick);
        Assert.Null(state.GlyphLimitFraction);
        Assert.Null(state.LimitLabel);
        Assert.Null(state.ToolTip);
        Assert.Equal(state.PercentText, state.AccessibleName);
    }

    [Theory]
    [InlineData(0, 0.0)]
    [InlineData(60, 0.6)]
    [InlineData(80, 0.8)]
    [InlineData(99, 0.99)]
    public void Evaluate_ValidLimit_ShowsLimitTickAndTooltip(int limit, double expectedFraction)
    {
        BatteryRingState state = BatteryRingStateModel.Evaluate(
            new BatteryRingInput(Percent: 72, LimitPercent: limit, IsCharging: false),
            FormatLimit);

        Assert.Equal(limit, state.EffectiveLimitPercent);
        Assert.True(state.ShowLimitTick);
        Assert.Equal(expectedFraction, state.GlyphLimitFraction!.Value, precision: 6);
        Assert.Equal($"Limit {limit}%", state.LimitLabel);
        Assert.Equal($"Limit {limit}%", state.ToolTip);
        Assert.Equal($"{state.PercentText}, Limit {limit}%", state.AccessibleName);
    }

    [Fact]
    public void Evaluate_ValidLimitWithoutFormatter_ShowsTickWithoutTooltip()
    {
        BatteryRingState state = BatteryRingStateModel.Evaluate(
            new BatteryRingInput(Percent: 72, LimitPercent: 80, IsCharging: false));

        Assert.Equal(80, state.EffectiveLimitPercent);
        Assert.True(state.ShowLimitTick);
        Assert.Null(state.LimitLabel);
        Assert.Null(state.ToolTip);
        Assert.Equal(state.PercentText, state.AccessibleName);
    }
}
