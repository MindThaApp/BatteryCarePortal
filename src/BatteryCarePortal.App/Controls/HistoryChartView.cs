using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Portal.Core.Battery;

namespace BatteryCarePortal.Controls;

/// <summary>One point of a chart line: <see cref="X"/> runs 0 to 1 across the plot.</summary>
internal sealed record PlotPoint(double X, double Value, string Hover);

internal sealed record ChartData(
    IReadOnlyList<IReadOnlyList<PlotPoint>> Lines,
    HistoryScale Scale,
    IReadOnlyList<double> YTicks,
    Func<double, string> FormatTick,
    string StartLabel,
    string MiddleLabel,
    string EndLabel,
    string Summary);

/// <summary>
/// A plain line chart drawn with shapes in the app's theme brushes. The plot has a fixed height but every label sits
/// outside it in auto-sized cells, so larger text never clips. Time runs left to right in every language.
/// </summary>
internal sealed class HistoryChartView : Grid
{
    private const double PlotHeight = 180;
    private const double TickLabelWidth = 56;

    private readonly TextBlock _hover = new() { TextWrapping = TextWrapping.Wrap, Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"] };
    private readonly Canvas _labels = new() { Height = PlotHeight, Width = TickLabelWidth };
    private readonly Canvas _plot = new() { Height = PlotHeight, Background = new SolidColorBrush(Windows.UI.Color.FromArgb(1, 0, 0, 0)) };
    private readonly TextBlock _start = new(), _middle = new() { HorizontalAlignment = HorizontalAlignment.Center }, _end = new() { HorizontalAlignment = HorizontalAlignment.Right };
    private ChartData? _data;
    private IReadOnlyList<IReadOnlyList<HistoryChartPlotPoint>>? _coreLines;
    private double? _hoverPointerX;

    public HistoryChartView()
    {
        FlowDirection = FlowDirection.LeftToRight;
        RowSpacing = 4;
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        Place(_hover, 0, 1);
        Place(_labels, 1, 0);
        Place(_plot, 1, 1);
        var axis = new Grid { Margin = new Thickness(0, 0, 0, 0) };
        axis.ColumnDefinitions.Add(new ColumnDefinition());
        axis.ColumnDefinitions.Add(new ColumnDefinition());
        axis.ColumnDefinitions.Add(new ColumnDefinition());
        foreach (TextBlock t in new[] { _start, _middle, _end })
        {
            t.Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"];
            ThemeResources.Bind(t, TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        }
        SetColumn(_start, 0); SetColumn(_middle, 1); SetColumn(_end, 2);
        axis.Children.Add(_start); axis.Children.Add(_middle); axis.Children.Add(_end);
        Place(axis, 2, 1);

        _plot.SizeChanged += (_, _) => Draw();
        _plot.PointerMoved += OnPointerMoved;
        _plot.PointerExited += (_, _) =>
        {
            _hoverPointerX = null;
            _hover.Text = EvaluateState().HoverText;
        };
        ActualThemeChanged += (_, _) => Draw();
        var access = new Windows.UI.ViewManagement.AccessibilitySettings();
        Windows.Foundation.TypedEventHandler<Windows.UI.ViewManagement.AccessibilitySettings, object> onContrast =
            (_, _) => DispatcherQueue?.TryEnqueue(Draw);
        Loaded += (_, _) => { try { access.HighContrastChanged += onContrast; } catch (System.Runtime.InteropServices.COMException) { } };
        Unloaded += (_, _) => { try { access.HighContrastChanged -= onContrast; } catch (System.Runtime.InteropServices.COMException) { } };
    }

    public void SetData(ChartData data)
    {
        _data = data;
        _hoverPointerX = null;
        _coreLines = data.Lines
            .Select(line => (IReadOnlyList<HistoryChartPlotPoint>)line
                .Select(p => new HistoryChartPlotPoint(p.X, p.Value, p.Hover))
                .ToList())
            .ToList();

        HistoryChartViewState state = EvaluateState();
        _start.Text = state.StartLabel;
        _middle.Text = state.MiddleLabel;
        _end.Text = state.EndLabel;
        _hover.Text = state.HoverText;
        AutomationProperties.SetName(_plot, state.AccessibleName);
        Draw();
    }

    private HistoryChartViewState EvaluateState()
    {
        if (_data is not { } d || _coreLines is null)
            return HistoryChartViewStateModel.Evaluate(null);

        return HistoryChartViewStateModel.Evaluate(new HistoryChartInput(
            Lines: _coreLines,
            Scale: d.Scale,
            YTicks: d.YTicks,
            FormatTick: d.FormatTick,
            StartLabel: d.StartLabel,
            MiddleLabel: d.MiddleLabel,
            EndLabel: d.EndLabel,
            Summary: d.Summary,
            PlotWidth: _plot.ActualWidth,
            PlotHeight: PlotHeight,
            VerticalInset: HistoryChartViewStateModel.DefaultVerticalInset,
            HoverPointerX: _hoverPointerX));
    }

    private void Place(UIElement element, int row, int column)
    {
        SetRow((FrameworkElement)element, row);
        SetColumn((FrameworkElement)element, column);
        Children.Add(element);
    }

    private Brush Secondary() => ThemeResources.Brush(this, "TextFillColorSecondaryBrush");

    private void Draw()
    {
        _plot.Children.Clear();
        _labels.Children.Clear();
        HistoryChartViewState state = EvaluateState();
        if (!state.CanRender) return;

        double w = _plot.ActualWidth;
        Brush grid = ThemeResources.Brush(this, "ControlStrongStrokeColorDefaultBrush");
        Brush accent = ThemeResources.Brush(this, "AccentFillColorDefaultBrush");
        Brush text = Secondary();

        foreach (HistoryChartTick tick in state.Ticks)
        {
            _plot.Children.Add(new Line { X1 = 0, X2 = w, Y1 = tick.Y, Y2 = tick.Y, Stroke = grid, StrokeThickness = 1, Opacity = 0.4 });
            var label = new TextBlock { Text = tick.Label, Foreground = text, Width = TickLabelWidth - 6, TextAlignment = TextAlignment.Right, FontSize = 12 };
            label.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
            Canvas.SetTop(label, tick.Y - label.DesiredSize.Height / 2);
            _labels.Children.Add(label);
        }

        foreach (HistoryChartSeriesGeometry series in state.Series)
        {
            if (series.IsSinglePoint)
            {
                HistoryChartPoint2D pt = series.Points[0];
                var dot = new Ellipse { Width = 6, Height = 6, Fill = accent };
                Canvas.SetLeft(dot, pt.X - 3);
                Canvas.SetTop(dot, pt.Y - 3);
                _plot.Children.Add(dot);
                continue;
            }
            var points = new PointCollection();
            foreach (HistoryChartPoint2D p in series.Points) points.Add(new Windows.Foundation.Point(p.X, p.Y));
            var area = new PointCollection();
            foreach (HistoryChartPoint2D p in series.AreaPoints) area.Add(new Windows.Foundation.Point(p.X, p.Y));
            _plot.Children.Add(new Polygon { Points = area, Fill = accent, Opacity = 0.15 });
            _plot.Children.Add(new Polyline { Points = points, Stroke = accent, StrokeThickness = 2, StrokeLineJoin = PenLineJoin.Round });
        }
    }

    private void OnPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        _hoverPointerX = e.GetCurrentPoint(_plot).Position.X;
        HistoryChartViewState state = EvaluateState();
        if (state.HoveredPoint is not null) _hover.Text = state.HoverText;
    }
}
