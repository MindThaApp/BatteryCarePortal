using Portal.Core.Battery;
using Xunit;

namespace Portal.Core.Tests;

public sealed class HistoryChartViewStateModelTests
{
    private static HistoryChartInput CreateInput(
        IReadOnlyList<IReadOnlyList<HistoryChartPlotPoint>>? lines = null,
        HistoryScale? scale = null,
        IReadOnlyList<double>? yTicks = null,
        double plotWidth = 200,
        double plotHeight = 180,
        double verticalInset = 8,
        double? hoverPointerX = null)
    {
        return new HistoryChartInput(
            Lines: lines ?? new[]
            {
                new[]
                {
                    new HistoryChartPlotPoint(0.0, 20, "00:00 — 20%"),
                    new HistoryChartPlotPoint(0.5, 50, "12:00 — 50%"),
                    new HistoryChartPlotPoint(1.0, 80, "24:00 — 80%"),
                },
            },
            Scale: scale ?? new HistoryScale(0, 100),
            YTicks: yTicks ?? new double[] { 0, 50, 100 },
            FormatTick: v => $"{v:0}%",
            StartLabel: "00:00",
            MiddleLabel: "12:00",
            EndLabel: "24:00",
            Summary: "Charge level 20% to 80%",
            PlotWidth: plotWidth,
            PlotHeight: plotHeight,
            VerticalInset: verticalInset,
            HoverPointerX: hoverPointerX);
    }

    [Fact]
    public void Evaluate_NullInput_ReturnsNoDataState()
    {
        HistoryChartViewState state = HistoryChartViewStateModel.Evaluate(null);

        Assert.Equal(HistoryChartRenderMode.NoData, state.Mode);
        Assert.False(state.CanRender);
        Assert.Equal("", state.StartLabel);
        Assert.Equal("", state.MiddleLabel);
        Assert.Equal("", state.EndLabel);
        Assert.Equal("", state.HoverText);
        Assert.Equal("", state.AccessibleName);
        Assert.Empty(state.Ticks);
        Assert.Empty(state.Series);
        Assert.Null(state.HoveredPoint);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-10)]
    [InlineData(39.9)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void Evaluate_PlotTooNarrowOrInvalid_ReturnsTooNarrowState(double width)
    {
        HistoryChartViewState state = HistoryChartViewStateModel.Evaluate(CreateInput(plotWidth: width, hoverPointerX: 10));

        Assert.Equal(HistoryChartRenderMode.TooNarrow, state.Mode);
        Assert.False(state.CanRender);
        Assert.Equal("00:00", state.StartLabel);
        Assert.Equal("12:00", state.MiddleLabel);
        Assert.Equal("24:00", state.EndLabel);
        Assert.Equal("Charge level 20% to 80%", state.HoverText);
        Assert.Equal("Charge level 20% to 80%", state.AccessibleName);
        Assert.Empty(state.Ticks);
        Assert.Empty(state.Series);
        Assert.Null(state.HoveredPoint);
    }

    [Fact]
    public void Evaluate_EmptyLines_ReturnsEmptyRenderableStateWithTicks()
    {
        HistoryChartInput input = CreateInput(
            lines: new[] { Array.Empty<HistoryChartPlotPoint>() },
            hoverPointerX: 100);

        HistoryChartViewState state = HistoryChartViewStateModel.Evaluate(input);

        Assert.Equal(HistoryChartRenderMode.Empty, state.Mode);
        Assert.True(state.CanRender);
        Assert.Equal(3, state.Ticks.Count);
        Assert.Empty(state.Series);
        Assert.Null(state.HoveredPoint);
        Assert.Equal("Charge level 20% to 80%", state.HoverText);
    }

    [Fact]
    public void Evaluate_SinglePointLine_ProducesSinglePointGeometryWithoutArea()
    {
        var point = new HistoryChartPlotPoint(0.25, 50, "06:00 — 50%");
        HistoryChartInput input = CreateInput(lines: new[] { new[] { point } }, plotWidth: 200);

        HistoryChartViewState state = HistoryChartViewStateModel.Evaluate(input);

        Assert.Equal(HistoryChartRenderMode.Ready, state.Mode);
        Assert.True(state.CanRender);
        HistoryChartSeriesGeometry series = Assert.Single(state.Series);
        Assert.True(series.IsSinglePoint);
        Assert.Empty(series.AreaPoints);
        HistoryChartPoint2D pt = Assert.Single(series.Points);
        Assert.Equal(50.0, pt.X, precision: 6);
        Assert.Equal(90.0, pt.Y, precision: 6);
    }

    [Fact]
    public void Evaluate_MultiPointLine_ProducesLineAndClosedAreaGeometry()
    {
        HistoryChartViewState state = HistoryChartViewStateModel.Evaluate(CreateInput(plotWidth: 200));

        Assert.Equal(HistoryChartRenderMode.Ready, state.Mode);
        HistoryChartSeriesGeometry series = Assert.Single(state.Series);
        Assert.False(series.IsSinglePoint);
        Assert.Equal(3, series.Points.Count);
        Assert.Equal(5, series.AreaPoints.Count);

        // Baseline for 0..100 scale is 0 -> y = 180 - 8 = 172
        Assert.Equal(172.0, state.BaselineY, precision: 6);
        Assert.Equal(new HistoryChartPoint2D(0.0, 172.0), series.AreaPoints[0]);
        Assert.Equal(new HistoryChartPoint2D(200.0, 172.0), series.AreaPoints[^1]);
    }

    [Fact]
    public void Evaluate_BipolarScale_PlacesBaselineAtZero()
    {
        HistoryChartInput input = CreateInput(
            scale: new HistoryScale(-20, 20),
            yTicks: new double[] { -20, 0, 20 });

        HistoryChartViewState state = HistoryChartViewStateModel.Evaluate(input);

        // Midpoint of 180 with inset 8 is 90
        Assert.Equal(90.0, state.BaselineY, precision: 6);
        Assert.Equal(172.0, state.Ticks[0].Y, precision: 6);
        Assert.Equal(90.0, state.Ticks[1].Y, precision: 6);
        Assert.Equal(8.0, state.Ticks[2].Y, precision: 6);
        Assert.Equal("0%", state.Ticks[1].Label);
    }

    [Fact]
    public void Evaluate_PositiveOnlyScale_ClampsBaselineToScaleLow()
    {
        HistoryChartInput input = CreateInput(
            scale: new HistoryScale(20, 80),
            yTicks: new double[] { 20, 80 });

        HistoryChartViewState state = HistoryChartViewStateModel.Evaluate(input);

        Assert.Equal(172.0, state.BaselineY, precision: 6);
    }

    [Fact]
    public void Evaluate_MultipleLinesWithEmptyGap_SkipsEmptyLines()
    {
        HistoryChartInput input = CreateInput(lines: new[]
        {
            new[] { new HistoryChartPlotPoint(0.1, 40, "A") },
            Array.Empty<HistoryChartPlotPoint>(),
            new[]
            {
                new HistoryChartPlotPoint(0.6, 50, "B"),
                new HistoryChartPlotPoint(0.8, 70, "C"),
            },
        });

        HistoryChartViewState state = HistoryChartViewStateModel.Evaluate(input);

        Assert.Equal(HistoryChartRenderMode.Ready, state.Mode);
        Assert.Equal(2, state.Series.Count);
        Assert.True(state.Series[0].IsSinglePoint);
        Assert.False(state.Series[1].IsSinglePoint);
    }

    [Fact]
    public void Evaluate_HoverPointerX_SelectsNearestPointAcrossLines()
    {
        HistoryChartInput input = CreateInput(
            lines: new[]
            {
                new[] { new HistoryChartPlotPoint(0.1, 40, "Early") },
                new[] { new HistoryChartPlotPoint(0.8, 70, "Late") },
            },
            plotWidth: 200,
            hoverPointerX: 155); // normalized 0.775 -> nearest is 0.8

        HistoryChartViewState state = HistoryChartViewStateModel.Evaluate(input);

        Assert.NotNull(state.HoveredPoint);
        Assert.Equal("Late", state.HoveredPoint!.Hover);
        Assert.Equal("Late", state.HoverText);
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.NegativeInfinity)]
    public void Evaluate_NonFiniteHoverPointerX_FallsBackToSummary(double pointerX)
    {
        HistoryChartViewState state = HistoryChartViewStateModel.Evaluate(CreateInput(hoverPointerX: pointerX));

        Assert.Null(state.HoveredPoint);
        Assert.Equal("Charge level 20% to 80%", state.HoverText);
    }

    [Fact]
    public void ValueToY_ClampsOutOfRangeValues()
    {
        var scale = new HistoryScale(0, 100);

        Assert.Equal(172.0, HistoryChartViewStateModel.ValueToY(-10, scale), precision: 6);
        Assert.Equal(8.0, HistoryChartViewStateModel.ValueToY(150, scale), precision: 6);
        Assert.Equal(90.0, HistoryChartViewStateModel.ValueToY(50, scale), precision: 6);
    }

    [Fact]
    public void FindNearestPoint_EmptyOrNonFinite_ReturnsNull()
    {
        var lines = new[] { new[] { new HistoryChartPlotPoint(0.5, 50, "Mid") } };

        Assert.Null(HistoryChartViewStateModel.FindNearestPoint(Array.Empty<IReadOnlyList<HistoryChartPlotPoint>>(), 0.5));
        Assert.Null(HistoryChartViewStateModel.FindNearestPoint(lines, double.NaN));
        Assert.Null(HistoryChartViewStateModel.FindNearestPoint(lines, double.PositiveInfinity));
    }
}
