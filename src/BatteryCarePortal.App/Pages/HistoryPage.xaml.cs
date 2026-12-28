using System.Globalization;
using BatteryCarePortal.Controls;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Portal.Core.Battery;
using Portal.Core.Services;

namespace BatteryCarePortal.Pages;

/// <summary>Reads the recorded history and shows it; it never writes, moves or deletes any history file.</summary>
public sealed partial class HistoryPage : Page
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(60) };
    private readonly Card _level = new("HistoryLevelTitle");
    private readonly Card _watts = new("HistoryWattsTitle");
    private readonly Card _health = new("HistoryHealthTitle");
    private readonly IReadOnlyList<HistoryRange> _ranges = HistoryShaping.AvailableRanges(FeatureTiers.HistoryWindowDays(hasPro: false));
    private HistoryRange _range = HistoryRange.Day;
    private HistoryPrimaryAction _primaryAction = HistoryPrimaryAction.None;
    private bool _building;
    private bool _hostVisible = true;
    private XamlRoot? _hookedRoot;
    private int _version;

    public HistoryPage()
    {
        InitializeComponent();
        LayoutHelper.AlignToStart(Column);
        LayoutHelper.AlignToStart(SimulatedChip);

        AutomationProperties.SetName(RangeButtons, Strings.Get("TitleHistory"));
        _building = true;
        foreach (HistoryRange r in _ranges) RangeButtons.Items.Add(Strings.Get(RangeKey(r)));
        RangeButtons.SelectedIndex = 0;
        RangeButtons.Visibility = _ranges.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        _building = false;

        Cards.Children.Add(_level.Root);
        Cards.Children.Add(_watts.Root);
        Cards.Children.Add(_health.Root);
        _timer.Tick += (_, _) => _ = RefreshAsync();
        Loaded += (_, _) =>
        {
            HookRoot();
            if (_hostVisible) _timer.Start();
            _ = RefreshAsync();
        };
        Unloaded += (_, _) =>
        {
            UnhookRoot();
            _timer.Stop();
        };
    }

    private void HookRoot()
    {
        if (XamlRoot is not { } root || ReferenceEquals(root, _hookedRoot)) return;
        UnhookRoot();
        _hookedRoot = root;
        root.Changed += OnRootChanged;
        _hostVisible = root.IsHostVisible;
    }

    private void UnhookRoot()
    {
        if (_hookedRoot is not null) _hookedRoot.Changed -= OnRootChanged;
        _hookedRoot = null;
    }

    private void OnRootChanged(XamlRoot sender, XamlRootChangedEventArgs args)
    {
        if (_hostVisible == sender.IsHostVisible) return;
        _hostVisible = sender.IsHostVisible;
        if (!_hostVisible)
        {
            _timer.Stop();
            return;
        }
        _timer.Start();
        _ = RefreshAsync();
    }

    private static string RangeKey(HistoryRange r) => r switch
    {
        HistoryRange.Day => "HistoryRangeDay",
        HistoryRange.Week => "HistoryRangeWeek",
        _ => "HistoryRangeMonth",
    };

    private void OnRangeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_building || RangeButtons.SelectedIndex < 0 || RangeButtons.SelectedIndex >= _ranges.Count) return;
        _range = _ranges[RangeButtons.SelectedIndex];
        _ = RefreshAsync();
    }

    private void OnPrimaryActionClick(object sender, RoutedEventArgs e)
    {
        if (_primaryAction is HistoryPrimaryAction.RefreshHistory or HistoryPrimaryAction.RetryLoad)
            _ = RefreshAsync();
    }

    private void ApplyState(HistoryPageStateModel state)
    {
        _primaryAction = state.PrimaryAction;
        SimulatedChip.Visibility = state.ShowSimulatedBadge ? Visibility.Visible : Visibility.Collapsed;
        RangeButtonsHost.Visibility = RangeButtons.Visibility = state.ShowRangeSelector ? Visibility.Visible : Visibility.Collapsed;
        Controls.HostedButton.Enable(RangeButtons, state.CanChangeRange, state.RangeDisabledReasonKey is string rKey ? Strings.Get(rKey) : null);

        Cards.Visibility = state.ShowCards ? Visibility.Visible : Visibility.Collapsed;

        NoteText.Text = state.State == HistoryPageState.PartialWindow && state.FirstSampleTime is DateTimeOffset first
            ? string.Format(Strings.Get(state.StatusKey), first.ToLocalTime().ToString("g", CultureInfo.CurrentCulture))
            : Strings.Get(state.StatusKey);
        NoteText.Visibility = NoteText.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;

        if (state.PrimaryAction != HistoryPrimaryAction.None && state.PrimaryActionLabelKey is string labelKey)
        {
            PrimaryActionButton.Content = Strings.Get(labelKey);
            string? help = state.PrimaryActionHelpKey is string helpKey ? Strings.Get(helpKey) : null;
            ToolTipService.SetToolTip(PrimaryActionButton, help);
            AutomationProperties.SetHelpText(PrimaryActionButton, help ?? "");
            PrimaryActionButton.Visibility = Visibility.Visible;
        }
        else
        {
            PrimaryActionButton.Visibility = Visibility.Collapsed;
        }
    }

    private async Task RefreshAsync()
    {
        int version = ++_version;
        HistoryRange range = _range;
        ApplyState(HistoryPageStateModel.Build(
            selectedRange: range,
            availableRangeCount: _ranges.Count,
            isLoading: true,
            readFailed: false,
            isSimulatedEntries: false,
            isSimulatedHealth: false,
            levelHasData: false,
            wattsHasData: false,
            healthHasData: false));

        try
        {
            DateTimeOffset now = DateTimeOffset.UtcNow;
            TimeSpan span = HistoryShaping.Span(range);
            bool fake = BatteryEnvironment.IsFakeBatteryEnabled;

            (HistoryReading<BatteryHistoryEntry> samples, HistoryReading<BatteryHealthPoint> health) =
                await Task.Run(() => (AppServices.History.ReadChecked(now - span, now), AppServices.History.ReadHealthTrendChecked()));
            if (version != _version) return;
            IReadOnlyList<BatteryHistoryEntry> entries = samples.Items;
            IReadOnlyList<BatteryHealthPoint> healthPoints = health.Items;

            bool simulatedEntries = HistoryShaping.UseSimulatedEntries(fake, entries.Count);
            bool simulatedHealth = HistoryShaping.UseSimulatedHealth(fake, healthPoints.Count);
            if (simulatedEntries)
                entries = HistoryShaping.SimulatedEntries(now, span, range == HistoryRange.Day ? TimeSpan.FromMinutes(5) : TimeSpan.FromMinutes(30));
            if (simulatedHealth) healthPoints = HistoryShaping.SimulatedHealth(DateOnly.FromDateTime(DateTime.Now));

            HistorySeries levelSeries = HistoryShaping.Build(entries, range, now, HistoryShaping.Level);
            HistorySeries wattsSeries = HistoryShaping.Build(entries, range, now, HistoryShaping.Watts);
            HealthTrendModel healthModel = HealthTrendModel.Build(healthPoints);

            DateTimeOffset? firstSample = entries.Count > 0 ? entries.Min(e => e.Time) : null;
            bool startedInside = firstSample is DateTimeOffset first &&
                HistoryShaping.StartedInsideWindow(first, levelSeries.From, levelSeries.BucketSize);

            HistoryPageStateModel state = HistoryPageStateModel.Build(
                selectedRange: range,
                availableRangeCount: _ranges.Count,
                isLoading: false,
                readFailed: samples.Unread && entries.Count == 0 && !healthModel.HasData,
                isSimulatedEntries: simulatedEntries,
                isSimulatedHealth: simulatedHealth,
                levelHasData: levelSeries.HasData,
                wattsHasData: wattsSeries.HasData,
                healthHasData: healthModel.HasData,
                startedInsideWindow: startedInside,
                firstSampleTime: firstSample,
                partUnread: samples.Unread);

            ApplyState(state);
            ShowLevel(levelSeries, samples.Unread);
            ShowWatts(wattsSeries, levelSeries.HasData, samples.Unread);
            ShowHealth(healthModel, health.Unread);
        }
        catch (Exception ex)
        {
            PageErrors.Note("history page: reading", ex);
            if (version != _version) return;
            ApplyState(HistoryPageStateModel.Build(
                selectedRange: range,
                availableRangeCount: _ranges.Count,
                isLoading: false,
                readFailed: true,
                isSimulatedEntries: false,
                isSimulatedHealth: false,
                levelHasData: false,
                wattsHasData: false,
                healthHasData: false));
        }
    }

    private static string RangeName(HistoryRange r) => Strings.Get(RangeKey(r)).ToLowerInvariant();

    private static string AxisLabel(DateTimeOffset t, HistoryRange range) =>
        t.ToLocalTime().ToString(range == HistoryRange.Day ? "t" : "m", CultureInfo.CurrentCulture);

    private static string FullTime(DateTimeOffset t) => t.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);

    private static double X(HistorySeries s, HistoryBucket b) =>
        (b.Start + s.BucketSize / 2 - s.From) / (s.To - s.From);

    private static string Range(HistoryBucket b, Func<double?, string> format) =>
        b.Min == b.Max ? "" : $" ({format(b.Min)} – {format(b.Max)})";

    private void ShowLevel(HistorySeries s, bool unread)
    {
        string Pct(double? v) => BatteryFormat.Percent(v);
        if (!s.HasData) { _level.ShowMessage(Strings.Get(HistoryPageStateModel.SamplesEmptyKey(unread))); return; }
        var lines = s.Segments().Select(seg => (IReadOnlyList<PlotPoint>)seg.Buckets
            .Select(b => new PlotPoint(X(s, b), b.Average!.Value, $"{FullTime(b.Start)} · {Pct(b.Average)}{Range(b, Pct)}")).ToList()).ToList();
        var data = new ChartData(lines, HistoryShaping.LevelScale(), new double[] { 0, 50, 100 }, v => v.ToString("0", CultureInfo.CurrentCulture),
            AxisLabel(s.From, s.Range), AxisLabel(s.From + (s.To - s.From) / 2, s.Range), AxisLabel(s.To, s.Range),
            string.Format(Strings.Get("HistoryLevelSummary"), RangeName(s.Range), Pct(s.Last), Pct(s.Min), Pct(s.Max)));
        _level.ShowChart(data, () => Table(Strings.Get("HistoryLevelTitle"),
            new[] { Strings.Get("HistoryColTime"), Strings.Get("HistoryColAverage"), Strings.Get("HistoryColLowest"), Strings.Get("HistoryColHighest") },
            HistoryShaping.TableRows(s).Select(r => new[] { FullTime(r.Start), Pct(r.Average), Pct(r.Min), Pct(r.Max) })), null);
    }

    private void ShowWatts(HistorySeries s, bool levelHasData, bool unread)
    {
        string W(double? v) => BatteryFormat.Watts(v);
        string Dir(double? v) => v is > 0 ? " " + Strings.Get("HistoryCharging") : v is < 0 ? " " + Strings.Get("HistoryDischarging") : "";
        if (!s.HasData) { _watts.ShowMessage(Strings.Get(levelHasData ? "HistoryNoWatts" : HistoryPageStateModel.SamplesEmptyKey(unread))); return; }
        HistoryScale scale = HistoryShaping.WattsScale(s.Min, s.Max);
        var lines = s.Segments().Select(seg => (IReadOnlyList<PlotPoint>)seg.Buckets
            .Select(b => new PlotPoint(X(s, b), b.Average!.Value, $"{FullTime(b.Start)} · {W(b.Average)}{Dir(b.Average)}{Range(b, W)}")).ToList()).ToList();
        var ticks = new List<double> { scale.Low, scale.High };
        if (scale.Low < 0 && scale.High > 0) ticks.Add(0);
        var data = new ChartData(lines, scale, ticks, v => v.ToString("0", CultureInfo.CurrentCulture),
            AxisLabel(s.From, s.Range), AxisLabel(s.From + (s.To - s.From) / 2, s.Range), AxisLabel(s.To, s.Range),
            string.Format(Strings.Get("HistoryWattsSummary"), RangeName(s.Range), W(s.Last), W(s.Min), W(s.Max)));
        _watts.ShowChart(data, () => Table(Strings.Get("HistoryWattsTitle"),
            new[] { Strings.Get("HistoryColTime"), Strings.Get("HistoryColAverage"), Strings.Get("HistoryColLowest"), Strings.Get("HistoryColHighest") },
            HistoryShaping.TableRows(s).Select(r => new[] { FullTime(r.Start), W(r.Average), W(r.Min), W(r.Max) })), null);
    }

    private void ShowHealth(HealthTrendModel m, bool unread)
    {
        string Pct(double? v) => BatteryFormat.Percent(v);
        string Day(DateOnly d) => d.ToString("d", CultureInfo.CurrentCulture);
        if (!m.HasData) { _health.ShowMessage(Strings.Get(HistoryPageStateModel.HealthEmptyKey(unread))); return; }
        string note = Strings.Get("HistoryHealthNote");
        Func<UIElement> table = () => Table(Strings.Get("HistoryHealthTitle"),
            new[] { Strings.Get("HistoryColDate"), Strings.Get("HistoryColHealth"), Strings.Get("HistoryColCycles") },
            m.Points.Reverse().Select(p => new[] { Day(p.Date), Pct(p.HealthPercent), BatteryFormat.Count(p.CycleCount) }));
        if (m.Points.Count < 2)
        {
            _health.ShowMessage(string.Format(Strings.Get("HistoryHealthSingle"), Pct(m.Last), Day(m.Points[0].Date)), note, table);
            return;
        }

        DateOnly first = m.Points[0].Date, last = m.Points[^1].Date;
        var line = m.Points.Select(p => new PlotPoint(m.DayFraction(p.Date), p.HealthPercent,
            $"{Day(p.Date)} · {Pct(p.HealthPercent)}" + (p.CycleCount is int c ? " · " + string.Format(Strings.Get("HistoryCyclesPart"), c).TrimStart(',', ' ') : ""))).ToList();
        string cycles = m.Cycles is int n ? string.Format(Strings.Get("HistoryCyclesPart"), n) : "";
        var data = new ChartData(new[] { (IReadOnlyList<PlotPoint>)line }, HealthTrendModel.Scale(), new double[] { 0, 50, 100 },
            v => v.ToString("0", CultureInfo.CurrentCulture), Day(first), Day(first.AddDays((last.DayNumber - first.DayNumber) / 2)), Day(last),
            string.Format(Strings.Get("HistoryHealthSummary"), Day(first), Pct(m.First), Pct(m.Last), (m.Change ?? 0).ToString("+0.0;-0.0;0.0", CultureInfo.CurrentCulture), cycles));
        _health.ShowChart(data, table, note);
    }

    private static UIElement Table(string name, string[] headers, IEnumerable<string[]> rows)
    {
        var grid = new Grid { ColumnSpacing = 12, RowSpacing = 2 };
        foreach (string _ in headers) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        int row = 0;
        void AddRow(IEnumerable<string> cells, bool header)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            int col = 0;
            foreach (string cell in cells)
            {
                var t = new TextBlock { Text = cell, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true, FontWeight = header ? FontWeights.SemiBold : FontWeights.Normal };
                Grid.SetRow(t, row);
                Grid.SetColumn(t, col++);
                grid.Children.Add(t);
            }
            row++;
        }
        AddRow(headers, true);
        foreach (string[] cells in rows) AddRow(cells, false);
        var scroller = new ScrollViewer { MaxHeight = 360, Content = grid, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        AutomationProperties.SetName(scroller, string.Format(Strings.Get("HistoryTableName"), name));
        return scroller;
    }

    /// <summary>A card with a title, a chart or a message, and a switch between the chart and the same data as a table.</summary>
    private sealed class Card
    {
        private readonly HistoryChartView _chart = new();
        private readonly TextBlock _message = new() { TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
        private readonly TextBlock _note = new() { TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true, Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"] };
        private readonly ToggleButton _toggle = new();
        private readonly ContentControl _table = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, Visibility = Visibility.Collapsed };
        private Func<UIElement>? _buildTable;

        public Card(string titleKey)
        {
            var title = new TextBlock { Text = Strings.Get(titleKey), Style = (Style)Application.Current.Resources["SubtitleTextBlockStyle"] };
            var stack = new StackPanel { Spacing = 12 };
            stack.Children.Add(title);
            stack.Children.Add(_message);
            stack.Children.Add(_chart);
            stack.Children.Add(_table);
            stack.Children.Add(_toggle);
            stack.Children.Add(_note);
            _toggle.Click += (_, _) => Apply();
            ThemeResources.Bind(_note, TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
            var root = new Border
            {
                Padding = new Thickness(20),
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1),
                Child = stack,
            };
            ThemeResources.Bind(root, Border.BackgroundProperty, "CardBackgroundFillColorDefaultBrush");
            ThemeResources.Bind(root, Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");
            Root = root;
        }

        public Border Root { get; }

        public void ShowMessage(string text, string? note = null, Func<UIElement>? table = null)
        {
            _message.Text = text;
            _buildTable = table;
            _chart.Visibility = Visibility.Collapsed;
            _toggle.Visibility = table is null ? Visibility.Collapsed : Visibility.Visible;
            if (table is null) _toggle.IsChecked = false;
            SetNote(note);
            Apply();
        }

        public void ShowChart(ChartData data, Func<UIElement> table, string? note)
        {
            _message.Text = "";
            _chart.SetData(data);
            _buildTable = table;
            _toggle.Visibility = Visibility.Visible;
            SetNote(note);
            Apply();
        }

        private void SetNote(string? note)
        {
            _note.Text = note ?? "";
            _note.Visibility = string.IsNullOrEmpty(note) ? Visibility.Collapsed : Visibility.Visible;
        }

        private void Apply()
        {
            bool asTable = _toggle.IsChecked == true && _buildTable is not null;
            _toggle.Content = Strings.Get(asTable ? "HistoryShowChart" : "HistoryShowTable");
            _message.Visibility = _message.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            _table.Visibility = asTable ? Visibility.Visible : Visibility.Collapsed;
            _table.Content = asTable ? _buildTable!() : null;
            _chart.Visibility = !asTable && _message.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
    }
}
