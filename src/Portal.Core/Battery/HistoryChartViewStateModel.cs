namespace Portal.Core.Battery;

/// <summary>Render readiness state for the history line chart control.</summary>
public enum HistoryChartRenderMode
{
    /// <summary>No chart data has been supplied yet.</summary>
    NoData,
    /// <summary>The plot surface is narrower than the minimum drawable width.</summary>
    TooNarrow,
    /// <summary>The plot surface is drawable, but all series are empty.</summary>
    Empty,
    /// <summary>The plot surface is drawable and has at least one series with data.</summary>
    Ready,
}

/// <summary>One point on a chart line: <see cref="X"/> runs from 0 to 1 across the plot.</summary>
public sealed record HistoryChartPlotPoint(double X, double Value, string Hover);

/// <summary>Inputs for evaluating <see cref="HistoryChartViewStateModel"/>.</summary>
public sealed record HistoryChartInput(
    IReadOnlyList<IReadOnlyList<HistoryChartPlotPoint>> Lines,
    HistoryScale Scale,
    IReadOnlyList<double> YTicks,
    Func<double, string> FormatTick,
    string StartLabel,
    string MiddleLabel,
    string EndLabel,
    string Summary,
    double PlotWidth,
    double PlotHeight = HistoryChartViewStateModel.DefaultPlotHeight,
    double VerticalInset = HistoryChartViewStateModel.DefaultVerticalInset,
    double? HoverPointerX = null);

/// <summary>A positioned horizontal gridline tick and its formatted axis label.</summary>
public sealed record HistoryChartTick(double Value, double Y, string Label);

/// <summary>A 2D point in plot canvas coordinates.</summary>
public sealed record HistoryChartPoint2D(double X, double Y);

/// <summary>Prepared geometry for one contiguous chart series.</summary>
public sealed record HistoryChartSeriesGeometry(
    IReadOnlyList<HistoryChartPoint2D> Points,
    bool IsSinglePoint,
    IReadOnlyList<HistoryChartPoint2D> AreaPoints);

/// <summary>Complete visual, hover, and accessibility state for the history chart control.</summary>
public sealed record HistoryChartViewState(
    HistoryChartRenderMode Mode,
    bool CanRender,
    string StartLabel,
    string MiddleLabel,
    string EndLabel,
    string HoverText,
    string AccessibleName,
    double BaselineY,
    IReadOnlyList<HistoryChartTick> Ticks,
    IReadOnlyList<HistoryChartSeriesGeometry> Series,
    HistoryChartPlotPoint? HoveredPoint);

/// <summary>
/// Pure state model for the history line chart control: evaluates render readiness,
/// tick and series geometry, hover hit-testing, and accessibility text.
/// </summary>
public static class HistoryChartViewStateModel
{
    /// <summary>Minimum plot width in DIPs required before drawing ticks and series.</summary>
    public const double MinPlotWidth = 40;

    /// <summary>Default plot height in DIPs.</summary>
    public const double DefaultPlotHeight = 180;

    /// <summary>Default top and bottom padding inside the plot in DIPs.</summary>
    public const double DefaultVerticalInset = 8;

    /// <summary>Maps a data value to a vertical canvas coordinate within the plot.</summary>
    public static double ValueToY(
        double value,
        HistoryScale scale,
        double plotHeight = DefaultPlotHeight,
        double verticalInset = DefaultVerticalInset)
    {
        ArgumentNullException.ThrowIfNull(scale);
        double usableHeight = Math.Max(0, plotHeight - 2 * verticalInset);
        return verticalInset + usableHeight * (1 - scale.Fraction(value));
    }

    /// <summary>Finds the plot point closest horizontally to <paramref name="normalizedX"/> (0 to 1).</summary>
    public static HistoryChartPlotPoint? FindNearestPoint(
        IReadOnlyList<IReadOnlyList<HistoryChartPlotPoint>> lines,
        double normalizedX)
    {
        ArgumentNullException.ThrowIfNull(lines);
        if (double.IsNaN(normalizedX) || double.IsInfinity(normalizedX)) return null;

        HistoryChartPlotPoint? best = null;
        double bestDistance = double.MaxValue;
        foreach (IReadOnlyList<HistoryChartPlotPoint> line in lines)
        {
            foreach (HistoryChartPlotPoint point in line)
            {
                double dist = Math.Abs(point.X - normalizedX);
                if (dist < bestDistance)
                {
                    bestDistance = dist;
                    best = point;
                }
            }
        }
        return best;
    }

    /// <summary>Evaluates the full chart state from raw chart data and layout inputs.</summary>
    public static HistoryChartViewState Evaluate(HistoryChartInput? input)
    {
        if (input is null)
        {
            return new HistoryChartViewState(
                Mode: HistoryChartRenderMode.NoData,
                CanRender: false,
                StartLabel: "",
                MiddleLabel: "",
                EndLabel: "",
                HoverText: "",
                AccessibleName: "",
                BaselineY: 0,
                Ticks: Array.Empty<HistoryChartTick>(),
                Series: Array.Empty<HistoryChartSeriesGeometry>(),
                HoveredPoint: null);
        }

        string start = input.StartLabel ?? "";
        string middle = input.MiddleLabel ?? "";
        string end = input.EndLabel ?? "";
        string summary = input.Summary ?? "";

        if (double.IsNaN(input.PlotWidth) || double.IsInfinity(input.PlotWidth) || input.PlotWidth < MinPlotWidth)
        {
            return new HistoryChartViewState(
                Mode: HistoryChartRenderMode.TooNarrow,
                CanRender: false,
                StartLabel: start,
                MiddleLabel: middle,
                EndLabel: end,
                HoverText: summary,
                AccessibleName: summary,
                BaselineY: 0,
                Ticks: Array.Empty<HistoryChartTick>(),
                Series: Array.Empty<HistoryChartSeriesGeometry>(),
                HoveredPoint: null);
        }

        double width = input.PlotWidth;
        double height = input.PlotHeight;
        double inset = input.VerticalInset;

        var ticks = new List<HistoryChartTick>(input.YTicks.Count);
        foreach (double tick in input.YTicks)
        {
            double y = ValueToY(tick, input.Scale, height, inset);
            ticks.Add(new HistoryChartTick(tick, y, input.FormatTick(tick)));
        }

        double baselineValue = Math.Clamp(0, input.Scale.Low, input.Scale.High);
        double baselineY = ValueToY(baselineValue, input.Scale, height, inset);

        var series = new List<HistoryChartSeriesGeometry>();
        foreach (IReadOnlyList<HistoryChartPlotPoint> line in input.Lines)
        {
            if (line.Count == 0) continue;

            var points = new List<HistoryChartPoint2D>(line.Count);
            foreach (HistoryChartPlotPoint p in line)
                points.Add(new HistoryChartPoint2D(p.X * width, ValueToY(p.Value, input.Scale, height, inset)));

            if (points.Count == 1)
            {
                series.Add(new HistoryChartSeriesGeometry(points, IsSinglePoint: true, Array.Empty<HistoryChartPoint2D>()));
                continue;
            }

            var area = new List<HistoryChartPoint2D>(points.Count + 2)
            {
                new(points[0].X, baselineY),
            };
            area.AddRange(points);
            area.Add(new(points[^1].X, baselineY));

            series.Add(new HistoryChartSeriesGeometry(points, IsSinglePoint: false, area));
        }

        HistoryChartRenderMode mode = series.Count > 0
            ? HistoryChartRenderMode.Ready
            : HistoryChartRenderMode.Empty;

        HistoryChartPlotPoint? hovered = null;
        if (mode == HistoryChartRenderMode.Ready
            && input.HoverPointerX is double pointerX
            && !double.IsNaN(pointerX)
            && !double.IsInfinity(pointerX))
        {
            hovered = FindNearestPoint(input.Lines, pointerX / width);
        }

        string hoverText = hovered?.Hover ?? summary;

        return new HistoryChartViewState(
            Mode: mode,
            CanRender: true,
            StartLabel: start,
            MiddleLabel: middle,
            EndLabel: end,
            HoverText: hoverText,
            AccessibleName: summary,
            BaselineY: baselineY,
            Ticks: ticks,
            Series: series,
            HoveredPoint: hovered);
    }
}
