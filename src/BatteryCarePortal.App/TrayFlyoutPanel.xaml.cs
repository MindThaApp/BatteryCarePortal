using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Portal.Core.Battery;
using Portal.Core.Services;
using Portal.Core.Theming;
using Portal.Core.Tray;
using VirtualKey = Windows.System.VirtualKey;

namespace BatteryCarePortal;

/// <summary>
/// The flyout content: a pinned header, a scrolling grid of tiles and a pinned footer. The charge-limit switch and Top up
/// call the same <see cref="ChargeLimitController"/> methods as the Charging page and are gated the same way; the tile
/// order and visibility are the only things written here (through the settings store).
/// </summary>
public sealed partial class TrayFlyoutPanel : UserControl
{
    private sealed class Tile
    {
        public string Id = "";
        public bool Wide;
        public bool Available;
        public ContentControl Host = null!;
        public Border Card = null!;
        public TextBlock Title = null!, Value = null!, Caption = null!;
        public ToggleSwitch ShowSwitch = null!;
        public UIElement? Extra;
        public string TitleText = "";
    }

    private readonly Dictionary<string, Tile> _tiles = new();
    private readonly ToggleSwitch _limitSwitch = new() { OnContent = "", OffContent = "", MinWidth = 0 };
    private readonly TextBlock _limitReasonText = new();
    private readonly Border _topUpButtonHost = TooltipHost();
    private readonly Border _stopTopUpButtonHost = TooltipHost();
    private string _editHelp = string.Empty;

    // Transparent, so the pointer reaches it over a disabled button.
    private static Border TooltipHost() => new() { Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent) };
    private readonly Button _readAgainButton = new() { Visibility = Visibility.Collapsed };
    private readonly Button _chooseLimitButton = new() { Visibility = Visibility.Collapsed };
    private readonly Button _makerStepsButton = new() { Visibility = Visibility.Collapsed };
    private readonly Button _checkAgainButton = new() { Visibility = Visibility.Collapsed };
    private readonly ProgressRing _busyRing = new() { IsActive = false, Width = 20, Height = 20 };
    private readonly TextBlock _failedText = new();
    private readonly Button _topUpButton = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly Button _stopTopUpButton = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly DispatcherQueueTimer _timer;
    private TrayTileLayout _layout = TrayTileLayout.Default();
    private readonly VisualFirstRunner _runner = new();
    private bool _shown;
    // The tiles were filled since the panel was opened.
    private bool _appliedWhileShown;
    private bool _updating;
    private bool _gateAllowed;
    private TrayFlyoutStateModel? _stateModel;
    private readonly TrayRefreshGate _refreshGate = new();

    /// <summary>Raised on the UI thread when the content may have changed size.</summary>
    public event Action? ContentChanged;

    /// <summary>Raised when the user asks for the main window.</summary>
    public event Action? OpenRequested;

    /// <summary>Raised by "Choose a limit": the Charging page has the value control.</summary>
    public event Action? ChooseLimitRequested;

    /// <summary>"How to set it" was pressed: the main window shows the laptop maker's steps.</summary>
    public event Action? MakerStepsRequested;

    /// <summary>Raised when Esc is pressed outside edit mode.</summary>
    public event Action? CloseRequested;

    /// <summary>Edit mode keeps the pop-up open when it loses focus.</summary>
    public bool IsEditing { get; private set; }

    /// <summary>Only a visible flyout refreshes on its own (every 1.5 s and on battery events).</summary>
    public bool IsShown
    {
        get => _shown;
        set
        {
            _shown = value;
            if (!value) _appliedWhileShown = false;
            if (value) _timer.Start(); else _timer.Stop();
        }
    }

    public TrayFlyoutPanel()
    {
        InitializeComponent();
        _timer = DispatcherQueue.CreateTimer();
        _timer.Interval = TimeSpan.FromMilliseconds(1500);
        _timer.Tick += (_, _) => RefreshIfShown();

        OpenButton.Content = Strings.Get("TrayOpenApp");
        AutomationProperties.SetName(OpenButton, Strings.Get("TrayOpenApp"));
        _topUpButton.Content = Strings.Get("FlyoutTopUp");
        _topUpButton.Style = (Style)Resources["TrayAccentButton"];
        _topUpButton.Click += OnTopUp;
        AutomationProperties.SetName(_topUpButton, Strings.Get("FlyoutTopUp"));
        _stopTopUpButton.Content = Strings.Get("FlyoutStopTopUp");
        _stopTopUpButton.Click += OnStopTopUp;
        AutomationProperties.SetName(_stopTopUpButton, Strings.Get("FlyoutStopTopUp"));
        _limitSwitch.Toggled += OnLimitToggled;
        AutomationProperties.SetName(_limitSwitch, Strings.Get("FlyoutLimitTitle"));
        _readAgainButton.Content = Strings.Get("TrayReadAgain");
        _readAgainButton.Style = (Style)Resources["TrayAccentButton"];
        AutomationProperties.SetName(_readAgainButton, Strings.Get("TrayReadAgain"));
        AutomationProperties.SetAutomationId(_readAgainButton, "TrayReadAgain");
        AutomationProperties.SetHelpText(_readAgainButton, Strings.Get("ChargeActionReadAgainTip"));
        ToolTipService.SetToolTip(_readAgainButton, Strings.Get("ChargeActionReadAgainTip"));
        // Every view and the tray read the laptop again; nothing is written.
        _readAgainButton.Click += (_, _) => AppServices.NotifyChargeChanged();
        _chooseLimitButton.Content = Strings.Get("TrayChooseLimit");
        _chooseLimitButton.Style = (Style)Resources["TrayAccentButton"];
        AutomationProperties.SetName(_chooseLimitButton, Strings.Get("TrayChooseLimit"));
        AutomationProperties.SetAutomationId(_chooseLimitButton, "TrayChooseLimit");
        AutomationProperties.SetHelpText(_chooseLimitButton, Strings.Get("TrayChooseLimitTip"));
        ToolTipService.SetToolTip(_chooseLimitButton, Strings.Get("TrayChooseLimitTip"));
        _chooseLimitButton.Click += (_, _) => ChooseLimitRequested?.Invoke();
        _makerStepsButton.Content = Strings.Get(LimitChangeBlocks.ActionLabelKey);
        _makerStepsButton.Style = (Style)Resources["TrayAccentButton"];
        AutomationProperties.SetName(_makerStepsButton, Strings.Get(LimitChangeBlocks.ActionLabelKey));
        AutomationProperties.SetAutomationId(_makerStepsButton, "TrayMakerSteps");
        AutomationProperties.SetHelpText(_makerStepsButton, Strings.Get(LimitChangeBlocks.ActionTooltipKey));
        ToolTipService.SetToolTip(_makerStepsButton, Strings.Get(LimitChangeBlocks.ActionTooltipKey));
        _makerStepsButton.Click += (_, _) => MakerStepsRequested?.Invoke();
        _checkAgainButton.Content = Strings.Get("ChargeActionCheckAgain");
        AutomationProperties.SetName(_checkAgainButton, Strings.Get("ChargeActionCheckAgain"));
        AutomationProperties.SetAutomationId(_checkAgainButton, "TrayCheckAgain");
        AutomationProperties.SetHelpText(_checkAgainButton, Strings.Get("ChargeActionCheckAgainTip"));
        ToolTipService.SetToolTip(_checkAgainButton, Strings.Get("ChargeActionCheckAgainTip"));
        // A device check that only reads; every surface shows what it found.
        _checkAgainButton.Click += (_, _) => App.Instance?.CheckAgain();
        _failedText.Style = (Style)Resources["TrayTileError"];
        _failedText.IsTextSelectionEnabled = true;
        _failedText.Visibility = Visibility.Collapsed;
        _limitReasonText.Style = (Style)Resources["TrayTileCaption"];
        _limitReasonText.IsTextSelectionEnabled = true;
        _limitReasonText.Visibility = Visibility.Collapsed;
        _editHelp = AutomationProperties.GetHelpText(EditButton);

        var limitExtra = new StackPanel { Spacing = 6 };
        limitExtra.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { _limitSwitch, _readAgainButton, _chooseLimitButton, _makerStepsButton, _checkAgainButton, _busyRing } });
        limitExtra.Children.Add(_limitReasonText);
        limitExtra.Children.Add(_failedText);
        var topUpExtra = new StackPanel { Spacing = 6 };
        _topUpButtonHost.Child = _topUpButton;
        _stopTopUpButtonHost.Child = _stopTopUpButton;
        topUpExtra.Children.Add(_topUpButtonHost);
        topUpExtra.Children.Add(_stopTopUpButtonHost);

        MakeTile(TrayTileLayout.Battery, "TrayTileBattery", wide: false, null);
        MakeTile(TrayTileLayout.Limit, "FlyoutLimitTitle", wide: true, limitExtra);
        MakeTile(TrayTileLayout.TopUp, "TrayTileTopUp", wide: false, topUpExtra);
        MakeTile(TrayTileLayout.Heat, "TrayTileHeat", wide: false, null);
        MakeTile(TrayTileLayout.Health, "TrayTileHealth", wide: false, null);

        EditButton.Content = Strings.Get("TrayEditWidgets");
        AutomationProperties.SetName(EditButton, Strings.Get("TrayEditWidgets"));
        KeyDown += OnPanelKeyDown;
        ActualThemeChanged += (_, _) => { if (IsShown) Refresh(); };
        HighContrastWatcher.FollowWhileLoaded(this, () => { if (IsShown) Refresh(); });

        AppServices.Battery.SnapshotChanged += (_, _) => DispatcherQueue.TryEnqueue(RefreshIfShown);
        AppServices.SupportChanged += RefreshIfShown;
        AppServices.ChargeStateChanged += RefreshIfShown;
        AppServices.ChargeWriteChanged += () =>
        {
            _writeEpoch++;
            if (AppServices.Charge is { IsBusy: true }) _readSinceWrite = false;
            UpdateEnabled();
            RefreshIfShown();
        };
    }

    private void MakeTile(string id, string titleKey, bool wide, UIElement? extra)
    {
        var tile = new Tile { Id = id, Wide = wide, Extra = extra, TitleText = Strings.Get(titleKey) };
        tile.Title = new TextBlock { Style = (Style)Resources["TrayTileTitle"], Text = tile.TitleText };
        // Not a Tab stop: the tile itself is one, and names both.
        tile.Value = new TextBlock { Style = (Style)Resources["TrayTileValue"], IsTextSelectionEnabled = true, IsTabStop = false };
        tile.Caption = new TextBlock { Style = (Style)Resources["TrayTileCaption"], IsTextSelectionEnabled = true, IsTabStop = false };
        tile.ShowSwitch = new ToggleSwitch { OnContent = "", OffContent = "", MinWidth = 0, Visibility = Visibility.Collapsed, VerticalAlignment = VerticalAlignment.Top };
        AutomationProperties.SetName(tile.ShowSwitch, string.Format(Strings.Get("TrayShowTile"), tile.TitleText));
        tile.ShowSwitch.Toggled += (_, _) =>
        {
            if (_updating) return;
            _layout.SetVisible(id, tile.ShowSwitch.IsOn);
            tile.Card.Opacity = tile.ShowSwitch.IsOn ? 1 : 0.5;
            SaveLayout();
        };

        var grid = new Grid { RowSpacing = 2 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        for (int i = 0; i < 4; i++) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.Children.Add(tile.Title);
        Grid.SetColumn(tile.ShowSwitch, 1);
        grid.Children.Add(tile.ShowSwitch);
        Grid.SetRow(tile.Value, 1);
        Grid.SetColumnSpan(tile.Value, 2);
        grid.Children.Add(tile.Value);
        Grid.SetRow(tile.Caption, 2);
        Grid.SetColumnSpan(tile.Caption, 2);
        grid.Children.Add(tile.Caption);
        if (extra is FrameworkElement fe)
        {
            fe.Margin = new Thickness(0, 8, 0, 0);
            fe.HorizontalAlignment = HorizontalAlignment.Stretch;
            Grid.SetRow(fe, 3);
            Grid.SetColumnSpan(fe, 2);
            grid.Children.Add(fe);
        }

        tile.Card = new Border { Style = (Style)Resources["TrayTileCard"], Child = grid };
        tile.Host = new ContentControl
        {
            Content = tile.Card,
            IsTabStop = true,
            UseSystemFocusVisuals = true,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            Padding = new Thickness(0),
            Tag = id,
        };
        _tiles[id] = tile;
    }

    // ---- appearance, layout, edit mode ----

    public TextSizeChoice TextSizeStep { get; private set; }

    /// <summary>Applies the in-app text size to the tiles now on screen; call after the tiles are built.</summary>
    public void ApplyTextSize() => AppAppearance.ScaleText(this, TextSizeStep);

    /// <summary>Theme follows the Appearance setting; the pane is 82 % over a backdrop and solid in high contrast or without one.</summary>
    public void ApplyAppearance(AppearanceSettings appearance, bool solid)
    {
        RequestedTheme = appearance.Theme switch
        {
            ThemeChoice.Light => ElementTheme.Light,
            ThemeChoice.Dark => ElementTheme.Dark,
            _ => ElementTheme.Default,
        };
        TextSizeStep = appearance.TextSize;
        PaneFill.Opacity = solid ? 1 : 0.82;
        double radius = appearance.Corners == CornerChoice.Square ? 0 : 8;
        PaneRoot.CornerRadius = new CornerRadius(radius);
        PaneFill.CornerRadius = new CornerRadius(radius);
    }

    /// <summary>Called when the pop-up opens: reads the saved tile order and leaves edit mode.</summary>
    public void PrepareToShow()
    {
        try { _layout = TrayTileLayout.Parse(AppServices.Settings.Load().TrayTiles); }
        catch (Exception) { _layout = TrayTileLayout.Default(); }
        IsEditing = false;
        ApplyEditState();
        RebuildGrid();
    }

    private void SaveLayout()
    {
        string text = _layout.Serialize();
        _ = Task.Run(() =>
        {
            try { AppServices.Settings.Update(s => s.TrayTiles = text); }
            catch (Exception ex) { AppComposition.Log($"flyout: tile layout save failed: {StartNotes.Describe(ex)}"); }
        });
    }

    private void ApplyEditState()
    {
        EditButton.Content = Strings.Get(IsEditing ? "TrayDoneEditing" : "TrayEditWidgets");
        AutomationProperties.SetName(EditButton, Strings.Get(IsEditing ? "TrayDoneEditing" : "TrayEditWidgets"));
        _updating = true;
        foreach (Tile t in _tiles.Values)
        {
            bool visible = _layout.IsVisible(t.Id);
            t.ShowSwitch.Visibility = IsEditing ? Visibility.Visible : Visibility.Collapsed;
            t.ShowSwitch.IsOn = visible;
            t.Card.Opacity = IsEditing && !visible ? 0.5 : 1;
            if (t.Extra is not null) t.Extra.Visibility = IsEditing ? Visibility.Collapsed : Visibility.Visible;
        }
        _updating = false;
    }

    private void RebuildGrid()
    {
        TileGrid.Children.Clear();
        TileGrid.RowDefinitions.Clear();
        int row = -1, col = 2;
        foreach ((string id, bool visible) in _layout.Items)
        {
            if (!_tiles.TryGetValue(id, out Tile? t) || !t.Available || (!visible && !IsEditing)) continue;
            if (t.Wide || col >= 2)
            {
                TileGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                row++;
                col = 0;
            }
            Grid.SetRow(t.Host, row);
            Grid.SetColumn(t.Host, col);
            Grid.SetColumnSpan(t.Host, t.Wide ? 2 : 1);
            col += t.Wide ? 2 : 1;
            TileGrid.Children.Add(t.Host);
        }
        ContentChanged?.Invoke();
    }

    /// <summary>After a Measure: the height of each tile row, so the pop-up can cut the scroll area between whole rows.</summary>
    public (IReadOnlyList<double> Rows, double Gap, double PadTop, double PadBottom, double ScrollHeight) MeasureTileRows()
    {
        var rows = new double[TileGrid.RowDefinitions.Count];
        foreach (UIElement child in TileGrid.Children)
        {
            int r = Grid.GetRow((FrameworkElement)child);
            if (r >= 0 && r < rows.Length) rows[r] = Math.Max(rows[r], child.DesiredSize.Height);
        }
        return (rows, TileGrid.RowSpacing, TileGrid.Padding.Top, TileGrid.Padding.Bottom, TileScroll.DesiredSize.Height);
    }

    private void OnEditToggle(object sender, RoutedEventArgs e) => SetEditing(!IsEditing);

    private void SetEditing(bool on)
    {
        IsEditing = on;
        ApplyEditState();
        RebuildGrid();
    }

    private void OnPanelKeyDown(object sender, KeyRoutedEventArgs e)
    {
        bool ctrl = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
        if (e.Key == VirtualKey.Escape)
        {
            e.Handled = true;
            if (IsEditing) SetEditing(false);
            else CloseRequested?.Invoke();
        }
        else if (ctrl && IsEditing && (e.Key == VirtualKey.Up || e.Key == VirtualKey.Down) && FocusedTile() is { } tile)
        {
            e.Handled = true;
            string[] shown = _tiles.Values.Where(t => t.Available).Select(t => t.Id).ToArray();
            if (_layout.Move(tile.Id, e.Key == VirtualKey.Up ? -1 : 1, shown))
            {
                RebuildGrid();
                SaveLayout();
                tile.Host.Focus(FocusState.Keyboard);
            }
        }
    }

    private Tile? FocusedTile()
    {
        DependencyObject? node = FocusManager.GetFocusedElement(XamlRoot) as DependencyObject;
        while (node is not null)
        {
            if (node is ContentControl { Tag: string id } && _tiles.TryGetValue(id, out Tile? t)) return t;
            node = VisualTreeHelper.GetParent(node);
        }
        return null;
    }

    /// <summary>First tile gets the focus when the pop-up opens, so Up/Down work straight away.</summary>
    public void FocusFirst()
    {
        foreach ((string id, _) in _layout.Items)
            if (_tiles[id].Host.Parent is not null && _tiles[id].Host.Focus(FocusState.Keyboard)) return;
        OpenButton.Focus(FocusState.Keyboard);
    }

    // ---- live values ----

    private void RefreshIfShown()
    {
        if (IsShown) Refresh();
    }

    public async void Refresh()
    {
        // No read of the laptop while a check hangs: it may hang too, and this refresh would never end.
        bool checkHangs = AppServices.CheckNotAnswered;
        // One read at a time; a change that lands meanwhile is read afterwards. A hanging check shows beside a stuck read.
        if (_refreshGate.Start(checkHangs) is not { } ticket) return;
        bool busyChanged = false;
        try
        {
            BatterySnapshot s = AppServices.Battery.Current;
            DeviceSupport? support = AppServices.Support;
            ChargeLimitController? controller = AppServices.Charge;
            bool busy = _runner.IsBusy || controller?.IsBusy == true;
            int writeEpoch = _writeEpoch;
            // Taken right before the reads: a write that took or let go of the lock meanwhile is counted at once.
            ChargeReadWindow? read = controller?.BeginRead();

            ChargeStatusView? view = null;
            ChargeLimitState? state = null;
            WriteGateResult? gate = null;
            HeatProtectionModel? heat = null;
            bool heatOn = false;
            if (s.Present)
            {
                (view, state, gate, heat, heatOn) = await Task.Run(() =>
                {
                    bool hasSupport = support is not null && !checkHangs;
                    HeatProtectionSettings? settings = null;
                    try { settings = AppServices.Settings.LoadLastGood().HeatProtection; } catch (Exception) { }
                    return (
                        hasSupport ? ChargeStatusView.Build(null, busy) : null,
                        hasSupport ? controller?.ReadState() : null,
                        hasSupport ? controller?.EvaluateGate() : null,
                        settings is null ? null : HeatProtectionModel.Build(s, settings, controller?.Capabilities),
                        settings?.Enabled == true);
                });
            }
            // Reads run one at a time, one asked for meanwhile runs afterwards and an older result never replaces a newer one,
            // so the last one applied started after the change ended. A busy state that changed during the reads also asks
            // for that next refresh.
            bool busyNow = _runner.IsBusy || controller?.IsBusy == true;
            busyChanged = busy != busyNow;
            if (!_refreshGate.TryApply(ticket, AppServices.CheckNotAnswered)) return;
            // These reads started after the last write let go (nothing busy at their start or end) and no write started or
            // ended meanwhile: the charge controls may follow them again. Any other read turns them off until the next one
            // (the write's end asks for it), as it does the tray menu's item.
            _readSinceWrite = ticket.ReadsLaptop && TrayReadRule.ReadAfterWrite(busy, busyNow, read) && writeEpoch == _writeEpoch;

            // While a change runs the panel keeps what it showed, so it doesn't change its height: only the limit tile's text
            // says so. The refresh after the change shows the result.
            if (_appliedWhileShown && view is { Kind: ChargeStatusKind.Writing })
            {
                UpdateEnabled();
                return;
            }
            HoldLimitCaption(null);

            DeviceText.Text = support is null ? string.Empty : DeviceNameText.Join(support.Device.Manufacturer,
                support.Device.Family.Length > 0 ? support.Device.Family : support.Device.Model);
            DeviceText.Visibility = DeviceText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

            string stateWord = Strings.Get(s.IsCharging ? "TrayStateCharging" : s.IsOnAc ? "TrayStatePlugged" : "TrayStateBattery");
            string percentText = s.Percent is int p ? BatteryFormat.Percent(p, format: "0") : BatteryFormat.None;
            bool showLimit = s.Present && controller is not null && state is not null && ReferenceEquals(controller, AppServices.Charge);
            bool canStart = showLimit && view?.CanStartTopUp == true;
            bool canStop = showLimit && view?.CanStopTopUp == true;
            bool heatShown = s.Present && heat is { SwitchOffered: true };
            // A saved state file the app cannot use stops every charge change, like a refusing write gate.
            _gateAllowed = gate?.Allowed == true && view?.SavedStateUsable == true;

            TrayFlyoutStateModel model = TrayFlyoutStateModel.Build(
                battery: s,
                support: support,
                hasChargeControl: showLimit,
                currentLimit: state?.Limit,
                gateAllowed: _gateAllowed,
                canStartTopUp: canStart,
                canStopTopUp: canStop,
                heatSwitchOffered: heatShown,
                isEditing: IsEditing,
                isBusy: busy,
                savedStateUsable: view?.SavedStateUsable != false,
                turnOn: showLimit ? ChargeLimitChoice.TurnOn(controller!.Capabilities, state!, view?.Intent) : default,
                block: view?.Block ?? LimitChangeBlock.None,
                checkNotAnswered: checkHangs);
            _stateModel = model;
            // The limit tile names the cause then; the header says only what is known.
            HeaderText.Text = model.State is TrayFlyoutState.LimitUnreadable or TrayFlyoutState.CannotChange ? stateWord : HeaderFor(s, view, state, support, stateWord);

            _tiles[TrayTileLayout.Battery].Available = model.ShowBatteryTile;
            SetTile(TrayTileLayout.Battery, percentText, stateWord, s.IsCharging);

            _tiles[TrayTileLayout.Limit].Available = model.ShowLimitTile;
            if (model.ShowLimitTile && view is { Block: not LimitChangeBlock.None })
            {
                _busyRing.IsActive = model.ShowBusyIndicator;
                int? known = state?.Limit;
                SetTile(TrayTileLayout.Limit,
                    known is null ? Strings.Get("TrayValueNotKnown") : known < 100 ? BatteryFormat.Percent(known.Value, format: "0") : Strings.Get("TrayValueOff"),
                    Strings.Get(LimitChangeBlocks.StatusKey(view.Block)), false);
            }
            else if (model.ShowLimitTile && checkHangs)
            {
                _busyRing.IsActive = model.ShowBusyIndicator;
                SetTile(TrayTileLayout.Limit, Strings.Get("TrayValueNotKnown"), Strings.Get(model.StatusKey), false);
            }
            else if (model.ShowLimitTile)
            {
                int? limit = state!.Limit;
                bool on = limit is int l && l < 100;
                _updating = true;
                _limitSwitch.IsOn = on;
                _updating = false;
                _busyRing.IsActive = model.ShowBusyIndicator;
                SetTile(TrayTileLayout.Limit,
                    limit is null ? Strings.Get("TrayValueNotKnown") : on ? BatteryFormat.Percent(limit.Value, format: "0") : Strings.Get("TrayValueOff"),
                    limit is null ? Strings.Get(ChargeStatusSentence.ResourceKey(ChargeStatusKind.Unreadable))
                        : on ? string.Format(Strings.Get("FlyoutLimitOn"), limit)
                        : model.TurnsOnAt is int turnsOnAt ? string.Format(Strings.Get("FlyoutLimitOffTurnsOnAt"), turnsOnAt)
                        : Strings.Get(model.State == TrayFlyoutState.LimitNotChosen ? "TrayFlyoutStatusNotChosen" : "FlyoutLimitOff"), on);
            }

            _tiles[TrayTileLayout.TopUp].Available = model.ShowTopUpTile;
            SetTile(TrayTileLayout.TopUp, Strings.Get(model.ShowStopTopUpButton ? "TrayTopUpRunning" : "TrayTopUpReady"),
                model.ShowStopTopUpButton && view is not null ? view.Sentence : string.Empty, model.ShowStopTopUpButton);

            _tiles[TrayTileLayout.Heat].Available = model.ShowHeatTile;
            if (model.ShowHeatTile)
            {
                string temp = heat!.TemperatureC is double t ? $"{t:0} °C" : BatteryFormat.None;
                SetTile(TrayTileLayout.Heat, temp,
                    Strings.Get(heat.Zone == HeatZone.Hot ? "TrayHeatHot" : heatOn ? "TrayHeatOn" : "TrayHeatOff"), heatOn);
            }

            _tiles[TrayTileLayout.Health].Available = model.ShowHealthTile;
            if (s.HealthPercent is double h)
                SetTile(TrayTileLayout.Health, BatteryFormat.Percent((int)Math.Round(h), format: "0"),
                    s.CycleCount is int cycles ? string.Format(Strings.Get("TrayHealthCycles"), cycles) : string.Empty, false);

            ApplyStateModel(model);
            _appliedWhileShown = IsShown;
            if (!_readSinceWrite) UpdateEnabled();
            string key =string.Concat(_tiles.Values.Select(t => t.Available ? '1' : '0'));
            if (key != _availKey)
            {
                _availKey = key;
                RebuildGrid();
            }
        }
        catch (Exception ex) { AppComposition.Log($"flyout: refresh failed: {StartNotes.Describe(ex)}"); }
        finally
        {
            bool again = _refreshGate.End(ticket, AppServices.CheckNotAnswered, busyChanged);
            try { ContentChanged?.Invoke(); } catch (Exception) { }
            if (again) Refresh();
        }
    }

    // The set of tiles that exist decides the grid; values changing do not rebuild it.
    private string _availKey = "";

    private string HeaderFor(BatterySnapshot s, ChargeStatusView? view, ChargeLimitState? state, DeviceSupport? support, string stateWord)
    {
        if (!s.Present) return Strings.Get("FlyoutNoBattery");
        if (view is null || support is null) return stateWord;
        int limit = state?.Limit ?? view.Limit ?? 100;
        return view.Kind switch
        {
            ChargeStatusKind.On when s.IsCharging => string.Format(Strings.Get("TrayHeaderCharging"), limit),
            ChargeStatusKind.On when s.IsOnAc && s.Percent is int pc && pc >= limit - 1 => string.Format(Strings.Get("TrayHeaderHolding"), limit),
            ChargeStatusKind.On => string.Format(Strings.Get("TrayHeaderOn"), stateWord),
            ChargeStatusKind.Off => string.Format(Strings.Get("TrayHeaderOff"), stateWord),
            ChargeStatusKind.TopUp => string.Format(Strings.Get("TrayHeaderTopUp"), stateWord),
            _ => view.Sentence,
        };
    }

    private void SetTile(string id, string value, string caption, bool selected)
    {
        Tile t = _tiles[id];
        t.Value.Text = value;
        t.Caption.Text = caption;
        t.Caption.Visibility = caption.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetName(t.Host, caption.Length > 0 ? $"{t.TitleText}, {value}, {caption}" : $"{t.TitleText}, {value}");
        if (selected)
        {
            Brush accentBrush = Controls.ThemeResources.Brush(t.Card, "AccentFillColorDefaultBrush");
            if (Controls.ThemeResources.IsHighContrast)
            {
                t.Card.ClearValue(Border.BackgroundProperty);
                t.Card.BorderBrush = accentBrush;
            }
            else
            {
                t.Card.Background = accentBrush is SolidColorBrush sb
                    ? new SolidColorBrush(sb.Color) { Opacity = 0.18 }
                    : accentBrush;
                t.Card.BorderBrush = accentBrush;
            }
        }
        else
        {
            t.Card.ClearValue(Border.BackgroundProperty);
            t.Card.ClearValue(Border.BorderBrushProperty);
        }
    }

    private void ApplyStateModel(TrayFlyoutStateModel model)
    {
        _limitSwitch.IsEnabled = model.CanToggleLimit;
        _limitSwitch.Visibility = model.ShowLimitSwitch ? Visibility.Visible : Visibility.Collapsed;
        _readAgainButton.Visibility = model.ShowReadAgain ? Visibility.Visible : Visibility.Collapsed;
        _chooseLimitButton.Visibility = model.ShowChooseLimit ? Visibility.Visible : Visibility.Collapsed;
        _makerStepsButton.Visibility = model.ShowMakerSteps ? Visibility.Visible : Visibility.Collapsed;
        _checkAgainButton.Visibility = model.ShowCheckAgain ? Visibility.Visible : Visibility.Collapsed;
        // Without the switch its reason is the tile's own tooltip.
        SetDisabledReason(_tiles[TrayTileLayout.Limit].Host, model.ShowLimitSwitch ? null : model.LimitDisabledReasonKey);
        HoldLimitCaption(null);
        ShowLimitReason(model.LimitReasonLineKey, model.LimitDisabledReasonKey);
        ShowTopUpButtons(model, model.CanStartTopUp, model.StartTopUpDisabledReasonKey, model.CanStopTopUp, model.StopTopUpDisabledReasonKey);
        ShowEditButton(model.CanEditWidgets, model.EditWidgetsDisabledReasonKey);
        OpenButton.IsEnabled = model.CanOpenApp;
    }

    internal string StateForCheck => _stateModel is not { } m ? "none"
        : $"{m.State}, limit tile '{_tiles[TrayTileLayout.Limit].Value.Text}', switch shown {_limitSwitch.Visibility == Visibility.Visible} enabled {_limitSwitch.IsEnabled}, "
            + $"try again shown {_readAgainButton.Visibility == Visibility.Visible}, choose shown {_chooseLimitButton.Visibility == Visibility.Visible}, "
            + $"steps shown {_makerStepsButton.Visibility == Visibility.Visible}, check again shown {_checkAgainButton.Visibility == Visibility.Visible}, "
            + $"limit text '{_tiles[TrayTileLayout.Limit].Caption.Text}', header '{HeaderText.Text}'";

    private static void SetDisabledReason(FrameworkElement control, string? reasonKey)
    {
        ToolTipService.SetToolTip(control, reasonKey is null ? null : Strings.Get(reasonKey));
    }

    private void ShowLimitReason(string? lineKey, string? reasonKey)
    {
        _limitReasonText.Text = lineKey is null ? string.Empty : Strings.Get(lineKey);
        _limitReasonText.Visibility = lineKey is null ? Visibility.Collapsed : Visibility.Visible;
        AutomationProperties.SetHelpText(_limitSwitch, reasonKey is null ? string.Empty : Strings.Get(reasonKey));
    }

    private string? _captionBeforeHold;

    // A short-lived reason takes the place of the limit tile's text, in the space that text has: the panel keeps its height.
    // A tooltip keeps the full text readable when trimmed. Null gives the text its own words and height back.
    private void HoldLimitCaption(string? key)
    {
        TextBlock caption = _tiles[TrayTileLayout.Limit].Caption;
        if (key is null)
        {
            if (_captionBeforeHold is null) return;
            caption.Text = _captionBeforeHold;
            _captionBeforeHold = null;
            caption.ClearValue(HeightProperty);
            caption.ClearValue(TextBlock.TextTrimmingProperty);
            ToolTipService.SetToolTip(caption, null);
            return;
        }
        if (_captionBeforeHold is null)
        {
            _captionBeforeHold = caption.Text;
            if (caption.ActualHeight > 0) caption.Height = caption.ActualHeight;
            caption.TextTrimming = TextTrimming.CharacterEllipsis;
        }
        string held = Strings.Get(key);
        caption.Text = held;
        ToolTipService.SetToolTip(caption, held);
    }

    // Buttons get no line under them: the reason is the tooltip of the host around each.
    private void ShowTopUpButtons(TrayFlyoutStateModel model, bool canStart, string? startReasonKey, bool canStop, string? stopReasonKey)
    {
        Controls.HostedButton.Apply(_topUpButtonHost, _topUpButton, model.ShowTopUpButton, canStart,
            startReasonKey is null ? string.Empty : Strings.Get(startReasonKey));
        Controls.HostedButton.Apply(_stopTopUpButtonHost, _stopTopUpButton, model.ShowStopTopUpButton, canStop,
            stopReasonKey is null ? string.Empty : Strings.Get(stopReasonKey));
    }

    private void ShowEditButton(bool enabled, string? reasonKey)
    {
        Controls.HostedButton.Apply(EditButtonHost, EditButton, visible: true, enabled,
            reasonKey is null ? string.Empty : Strings.Get(reasonKey));
        if (enabled) AutomationProperties.SetHelpText(EditButton, _editHelp);
    }

    /// <summary>
    /// False from the moment a write holds the laptop until a read that started after it let go has come back: until then
    /// the tiles show a reading from before the write (also when that write never answered and the reads still hang).
    /// </summary>
    private bool _readSinceWrite = true;

    // Counts the write lock's takes and releases (on the UI thread), so a refresh knows whether a write came during its reads.
    private int _writeEpoch;

    // Stop top-up does not need the gate: the controller answers, and a refusal is shown.
    private void UpdateEnabled()
    {
        bool idle = !_runner.IsBusy && AppServices.Charge is { IsBusy: false };
        if (AppServices.Charge is { IsBusy: true }) _readSinceWrite = false;
        if (!idle || !_readSinceWrite)
        {
            // While a write holds the laptop, has not answered, or nothing was read since it let go: no charge control.
            _limitSwitch.IsEnabled = false;
            _topUpButton.IsEnabled = false;
            _stopTopUpButton.IsEnabled = false;
            if (_stateModel is { } held)
            {
                string? why = TrayFlyoutStateModel.HeldReasonKey(idle, _readSinceWrite);
                if (held.ShowLimitSwitch)
                {
                    HoldLimitCaption(TrayFlyoutStateModel.HeldTextKey(idle, _readSinceWrite));
                    AutomationProperties.SetHelpText(_limitSwitch, why is null ? string.Empty : Strings.Get(why));
                }
                ShowTopUpButtons(held, false, why, false, why);
                if (!idle) ShowEditButton(false, why);
            }
            return;
        }
        if (_stateModel is { } model)
        {
            ApplyStateModel(model);
            return;
        }
        _limitSwitch.IsEnabled = _topUpButton.IsEnabled = _gateAllowed;
        _stopTopUpButton.IsEnabled = true;
    }

    // ---- charge actions (unchanged calls) ----

    private void OnLimitToggled(object sender, RoutedEventArgs e)
    {
        if (_updating || _runner.IsBusy) return;
        bool on = _limitSwitch.IsOn;
        // On at exactly the value the tile names.
        int? turnsOnAt = _stateModel?.TurnsOnAt;
        Run(
            (controller, number) => ChargeClicks.TraySwitch(controller, number, on, turnsOnAt),
            rollback: () =>
            {
                _updating = true;
                _limitSwitch.IsOn = !on;
                _updating = false;
            });
    }

    /// <summary>
    /// The tray icon menu's Charge limit item: aims at the opposite of what the item showed when the user clicked it
    /// (<paramref name="sawOn"/>), never at the opposite of a reading taken later, and on at the value it named.
    /// </summary>
    public Task ToggleLimitFromMenu(bool sawOn, int? turnsOnAt) =>
        RunAsync((controller, number) => ChargeClicks.TrayMenu(controller, number, sawOn, turnsOnAt));

    private void OnTopUp(object sender, RoutedEventArgs e) => Run((c, n) => c.StartTopUpAsync(TopUpPolicy.MaxDuration, change: n));

    private void OnStopTopUp(object sender, RoutedEventArgs e) => Run((c, n) => c.EndTopUpAsync(change: n));

    // Same controller methods as the Charging page; one change at a time.
    private void Run(Func<ChargeLimitController, long, Task<ChargeActionResult>> action, Action? rollback = null) => _ = RunAsync(action, rollback);

    /// <summary>Ends after the action and its refresh request; the tray menu waits for it before it reads the laptop again.</summary>
    private async Task RunAsync(Func<ChargeLimitController, long, Task<ChargeActionResult>> action, Action? rollback = null)
    {
        if (_runner.IsBusy || AppServices.Charge is not { } controller) return;
        // Numbered on the click: the controller never writes it after a newer change from any surface.
        long number = controller.IssueChange();
        try
        {
            VisualCommandOutcome<bool, ChargeActionResult> outcome = await _runner.ExecuteAsync(
                previousState: false,
                optimisticState: true,
                applyVisual: _ =>
                {
                    // An older failure is gone at once; its space goes when the change has ended.
                    _failedText.Text = string.Empty;
                    if (_failedText.ActualHeight > 0) _failedText.Height = _failedText.ActualHeight;
                    _busyRing.IsActive = true;
                    UpdateEnabled();
                },
                workAsync: () => Task.Run(() => action(controller, number)),
                isSuccess: r => r.Succeeded,
                rollbackVisual: _ => rollback?.Invoke());

            if (outcome.WasBusy) return;

            if (outcome.Error is not null)
            {
                ShowFailure(Strings.Get(ChargeResultNotices.For(outcome.Error) == ChargeResultNotice.NotChanged ? "FlyoutLimitFailed" : "FlyoutMayHaveChanged"));
            }
            else if (outcome.Result is { } result)
            {
                if (result.Succeeded) AppServices.ClearReapplyNotice();
                ShowFailure(ChargeResultNotices.For(result) switch
                {
                    ChargeResultNotice.None => null,
                    ChargeResultNotice.Busy => Strings.Get("FlyoutBusy"),
                    ChargeResultNotice.Refused => ChargeStatusView.RefusalText(result.Refusal, result.Message),
                    ChargeResultNotice.Message => result.Message,
                    ChargeResultNotice.NotChanged => Strings.Get("FlyoutLimitFailed"),
                    ChargeResultNotice.ClickExpired => string.Format(Strings.Get("ChargeResultClickExpired"), ChargeWriteLock.ClickValidFor.TotalSeconds),
                    ChargeResultNotice.HelperExpired => Strings.Get("ChargeResultHelperExpired"),
                    ChargeResultNotice.ValueNotKnown => Strings.Get("ChargeResultValueNotKnown"),
                    _ => Strings.Get("FlyoutMayHaveChanged"),
                });
            }
        }
        finally
        {
            _busyRing.IsActive = false;
            _failedText.ClearValue(HeightProperty);
            if (_failedText.Text.Length == 0) _failedText.Visibility = Visibility.Collapsed;
            UpdateEnabled();
            AppServices.NotifyChargeChanged();
            Refresh();
        }
    }

    private void ShowFailure(string? text)
    {
        if (text is null) return;
        if (!IsShown)
        {
            AppToasts.ShowFailure(text);
            return;
        }
        _failedText.Text = text;
        _failedText.Visibility = Visibility.Visible;
    }

    private void OnOpen(object sender, RoutedEventArgs e) => OpenRequested?.Invoke();
}
