using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Portal.Core.Battery;
using Windows.ApplicationModel.DataTransfer;

namespace BatteryCarePortal.Pages;

public sealed partial class OverviewPage : Page
{
    private readonly DispatcherQueue _dispatcher = DispatcherQueue.GetForCurrentThread();
    private bool _busy;

    public OverviewPage()
    {
        InitializeComponent();
        // Errors in these bars can be copied whole (the bar's own text cannot be selected).
        Controls.ErrorCopy.Attach(MessageInfo);
        Controls.ErrorCopy.Attach(ReportInfo);
        Controls.ErrorCopy.Attach(PpmInfo);
        LayoutHelper.AlignToStart(Column);
        LayoutHelper.AlignToStart(SimulatedChip);
        RingHost.Child = Ring;
        Loaded += (_, _) =>
        {
            AppServices.Battery.SnapshotChanged += OnSnapshotChanged;
            AppServices.SupportChanged += RefreshSupport;
            AppServices.ChargeStateChanged += RefreshStatus;
            AppServices.ChargeWriteChanged += RefreshStatus;
            // Also raised when a check stops answering and when it ends.
            AppServices.ChargeStateChanged += RefreshSupport;
            AppServices.SupportChanged += RefreshStatus;
            RefreshBattery();
            RefreshSupport();
            RefreshStatus();
            RefreshToday();
            RefreshPowerPlans();
            AppToasts.Messages.Changed += OnMessagesChanged;
            ShowMessages();
        };
        Unloaded += (_, _) =>
        {
            AppToasts.Messages.Changed -= OnMessagesChanged;
            AppServices.Battery.SnapshotChanged -= OnSnapshotChanged;
            AppServices.SupportChanged -= RefreshSupport;
            AppServices.ChargeStateChanged -= RefreshStatus;
            AppServices.ChargeWriteChanged -= RefreshStatus;
            AppServices.ChargeStateChanged -= RefreshSupport;
            AppServices.SupportChanged -= RefreshStatus;
        };
    }

    // Messages arrive on any thread; the page shows them on its own.
    private void OnMessagesChanged() => DispatcherQueue.TryEnqueue(ShowMessages);

    private AppMessage? _shownMessage;

    private void ShowMessages()
    {
        AppMessage? open = AppToasts.Messages.Open;
        _shownMessage = open;
        if (open is not null)
        {
            MessageInfo.Title = open.Title;
            MessageInfo.Message = open.Text;
            MessageInfo.Severity = open.Warning ? InfoBarSeverity.Warning : InfoBarSeverity.Informational;
        }
        MessageInfo.IsOpen = open is not null;

        IReadOnlyList<AppMessage> recent = AppToasts.Messages.Recent;
        MessagesExpander.Visibility = recent.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        MessagesList.Children.Clear();
        foreach (AppMessage m in recent)
        {
            MessagesList.Children.Add(new TextBlock
            {
                Text = $"{m.Time:t}  {m.Title}: {m.Text}",
                TextWrapping = TextWrapping.Wrap,
                IsTextSelectionEnabled = true,
            });
        }
    }

    private void OnMessageClosed(InfoBar sender, InfoBarClosedEventArgs args)
    {
        if (args.Reason == InfoBarCloseReason.CloseButton && _shownMessage is { } m) AppToasts.Messages.Close(m);
    }

    private int? _limit;
    private int _statusRead;
    private OverviewPrimaryAction _primaryAction = OverviewPrimaryAction.None;
    private readonly BatteryCarePortal.Controls.BatteryRing Ring = new();

    // Reads firmware state and the intent file off the UI thread; the sentence covers every engine state.
    private async void RefreshStatus()
    {
        int read = 0;
        try
        {
            // The status sentence reads the laptop, which may hang like the check; the page's own line names that.
            if (AppServices.CheckNotAnswered) { LimitSentence.Visibility = Visibility.Collapsed; return; }
            read = ++_statusRead;
            bool busy = AppServices.Charge?.IsBusy == true;
            ChargeStatusView view = await Task.Run(() => ChargeStatusView.Build(null, busy));
            // Another read started meanwhile; it knows what this one can't.
            if (read != _statusRead) return;
            if (AppServices.CheckNotAnswered) return;
            _limit = view.Limit;
            LimitSentence.Text = AppServices.Support is null ? string.Empty : view.Sentence;
            LimitSentence.Visibility = LimitSentence.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            BatterySnapshot s = AppServices.Battery.Current;
            Ring.Set(s.Percent, _limit, s.IsCharging);
        }
        catch (Exception ex)
        {
            PageErrors.Note("overview page: reading the charge status", ex);
            if (read != _statusRead || AppServices.CheckNotAnswered) return;
            // What was shown before may no longer be true; keep the sentence plain and let PageErrors hold the detail.
            _limit = null;
            LimitSentence.Text = PageErrors.WithoutDetail("ChargeReadBackUnknown");
            LimitSentence.Visibility = Visibility.Visible;
            try
            {
                BatterySnapshot s = AppServices.Battery.Current;
                Ring.Set(s.Percent, null, s.IsCharging);
            }
            // Drawing the ring may be what failed; nothing may leave an async void method.
            catch (Exception again) { PageErrors.Note("overview page: drawing the ring", again); }
        }
    }

    private TodayLogState? _todayShown;

    private async void RefreshToday()
    {
        _todayAt = DateTime.UtcNow;
        try
        {
            DateTimeOffset now = DateTimeOffset.Now;
            HistoryReading<BatteryHistoryEntry> samples = await Task.Run(() => AppServices.History.ReadChecked(TodayLog.DayStart(now), now));
            IReadOnlyList<TodayEvent> events = TodayLog.Build(samples.Items);
            List<string> lines = events.Select(e =>
            {
                string pct = e.Percent is int p ? BatteryFormat.Percent(p, format: "0") : BatteryFormat.None;
                return $"{e.Time:t}  {string.Format(Strings.Get("Today" + e.Kind), pct)}";
            }).ToList();
            // Replacing the source resets the scroll position, so only do it when the list really changed.
            if (TodayList.ItemsSource is not List<string> shown || !shown.SequenceEqual(lines))
                TodayList.ItemsSource = lines;
            ShowTodayState(TodayLog.StateOf(events.Count, samples.Unread));
        }
        catch (Exception ex)
        {
            PageErrors.Note("overview page: reading today", ex);
            TodayList.ItemsSource = null;
            ShowTodayState(TodayLogState.Unread);
        }
    }

    // Built again only when the state changed, so its button keeps the focus.
    private void ShowTodayState(TodayLogState state)
    {
        if (_todayShown == state) return;
        _todayShown = state;
        TodayEmpty.Content = state switch
        {
            TodayLogState.Quiet => BatteryCarePortal.Controls.EmptyState.Create("\uE9D9", Strings.Get("OverviewTodayEmptyTitle"), Strings.Get("OverviewTodayEmpty"), Strings.Get("OverviewTodayEmptyAction"), () => ((App)Application.Current).OpenPage("History")),
            TodayLogState.Unread => TodayProblem("HistoryStateReadError"),
            TodayLogState.PartUnread => TodayProblem("HistoryStatePartUnread"),
            _ => null,
        };
        TodayEmpty.Visibility = TodayEmpty.Content is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private StackPanel TodayProblem(string textKey) =>
        BatteryCarePortal.Controls.EmptyState.Create("\uE7BA", Strings.Get(textKey), string.Empty, Strings.Get("HistoryActionRetry"), RefreshToday);

    private DateTime _todayAt = DateTime.MinValue;

    private void OnSnapshotChanged(object? sender, BatterySnapshot snapshot) => _dispatcher.TryEnqueue(() =>
    {
        RefreshBattery();
        if (DateTime.UtcNow - _todayAt > TimeSpan.FromSeconds(30)) RefreshToday();
    });

    // Monitor mode: the live reading is shown on every device, whatever the charge-limit state.
    private void RefreshBattery()
    {
        BatterySnapshot s = AppServices.Battery.Current;
        BatteryCard.Visibility = s.Present ? Visibility.Visible : Visibility.Collapsed;
        if (!s.Present) return;

        LevelText.Text = s.Percent is int p ? BatteryFormat.Percent(p, format: "0") : BatteryFormat.None;
        StatusText.Text = Strings.Get(s.IsCharging ? "BatteryCharging" : s.IsOnAc ? "BatteryPluggedIn" : "BatteryOnBattery");
        RateText.Text = s.PowerW is double w && Math.Abs(w) >= 0.05
            ? string.Format(Strings.Get(w > 0 ? "BatteryRateIn" : "BatteryRateOut"), BatteryFormat.Watts(Math.Abs(w)).TrimStart('+'))
            : string.Empty;
        RateText.Visibility = RateText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        SimulatedChip.Visibility = s.IsSimulated ? Visibility.Visible : Visibility.Collapsed;
        Ring.Set(s.Percent, _limit, s.IsCharging);
    }

    private void RefreshSupport()
    {
        BatterySnapshot battery = AppServices.Battery.Current;
        DeviceSupport? support = AppServices.Support;
        OverviewPageStateModel model = OverviewPageStateModel.Build(battery, support, _ppm, _busy, AppServices.CheckNotAnswered);
        _primaryAction = model.PrimaryAction;

        BatteryCard.Visibility = model.ShowBatteryCard ? Visibility.Visible : Visibility.Collapsed;
        if (!model.ShowLimitSentence) LimitSentence.Visibility = Visibility.Collapsed;
        StateText.Text = Strings.Get(model.StatusKey);
        SentenceText.Text = support is null
            ? Strings.Get(model.SentenceKey)
            : string.Format(Strings.Get(model.SentenceKey), Brand(support.Device));

        if (support is null)
        {
            DeviceText.Text = string.Empty;
            DeviceText.Visibility = Visibility.Collapsed;
        }
        else
        {
            DeviceText.Text = DeviceNameText.Join(support.Device.Manufacturer, support.Device.Family.Length > 0 ? support.Device.Family : support.Device.Model);
            DeviceText.Visibility = DeviceText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        // Read only here: changes happen on the Charging page.
        if (model.ShowLimitText && support?.CurrentLimit is int limit)
        {
            LimitText.Text = limit >= 100 ? Strings.Get("SupportLimitNone") : string.Format(Strings.Get("SupportLimitValue"), limit);
            LimitText.Visibility = Visibility.Visible;
        }
        else
        {
            LimitText.Visibility = Visibility.Collapsed;
        }

        ApplyPrimaryAction(model);
        ApplySupportButton(
            CheckAgainButtonHost, CheckAgainButton,
            visible: model.PrimaryAction != OverviewPrimaryAction.CheckAgain,
            enabled: model.CanCheckAgain,
            defaultTip: Strings.Get("OverviewActionCheckAgainHelp"),
            disabledReasonKey: model.CheckAgainDisabledReasonKey);
        ApplySupportButton(
            CopyButtonHost, CopyButton,
            visible: model.PrimaryAction != OverviewPrimaryAction.CopyReport,
            enabled: model.CanCopyReport,
            defaultTip: Strings.Get("OverviewActionCopyReportHelp"),
            disabledReasonKey: model.CopyReportDisabledReasonKey);
        ApplySupportButton(
            SaveButtonHost, SaveButton,
            visible: true,
            enabled: model.CanSaveReport,
            defaultTip: Strings.Get("OverviewActionSaveReportHelp"),
            disabledReasonKey: model.SaveReportDisabledReasonKey);

        PpmStatusText.Text = Strings.Get(model.PpmStatusKey);
        PpmOpenButton.Visibility = model.ShowPpmOpen ? Visibility.Visible : Visibility.Collapsed;
        PpmGetButton.Visibility = model.ShowPpmGet ? Visibility.Visible : Visibility.Collapsed;
        PpmRetryButton.Content = Strings.Get("HistoryActionRetry");
        Controls.HostedButton.Apply(PpmRetryButtonHost, PpmRetryButton, model.ShowPpmRetry, enabled: true, Strings.Get("OverviewPpmRetryHelp"));
    }

    private void ApplyPrimaryAction(OverviewPageStateModel model)
    {
        if (model.PrimaryAction == OverviewPrimaryAction.None || model.PrimaryActionLabelKey is null)
        {
            Controls.HostedButton.Apply(PrimaryActionButtonHost, PrimaryActionButton, visible: false, enabled: false, string.Empty);
            return;
        }

        PrimaryActionButton.Content = Strings.Get(model.PrimaryActionLabelKey);
        string tip = !model.CanRunPrimaryAction && model.PrimaryActionDisabledReasonKey is string reasonKey
            ? Strings.Get(reasonKey)
            : model.PrimaryActionHelpKey is string helpKey
                ? Strings.Get(helpKey)
                : string.Empty;
        Controls.HostedButton.Apply(PrimaryActionButtonHost, PrimaryActionButton, visible: true, model.CanRunPrimaryAction, tip);
    }

    private static void ApplySupportButton(Border host, Button button, bool visible, bool enabled, string defaultTip, string? disabledReasonKey)
    {
        string tip = !enabled && disabledReasonKey is string reasonKey ? Strings.Get(reasonKey) : defaultTip;
        Controls.HostedButton.Apply(host, button, visible, enabled, tip);
    }

    private void OnPrimaryAction(object sender, RoutedEventArgs e)
    {
        switch (_primaryAction)
        {
            case OverviewPrimaryAction.OpenCharging:
                ((App)Application.Current).OpenPage("Charging");
                break;
            case OverviewPrimaryAction.OpenSettings:
                ((App)Application.Current).OpenPage("Settings");
                break;
            case OverviewPrimaryAction.CheckAgain:
                OnCheckAgain(sender, e);
                break;
            case OverviewPrimaryAction.CopyReport:
                OnCopyReport(sender, e);
                break;
            case OverviewPrimaryAction.ShowMakerSteps:
                ((App)Application.Current).ShowMakerSteps();
                break;
        }
    }

    private static string Brand(DeviceIdentity device)
    {
        string m = device.Manufacturer.Trim();
        if (m.Contains("dell", StringComparison.OrdinalIgnoreCase)) return "Dell";
        if (m.Contains("lenovo", StringComparison.OrdinalIgnoreCase)) return "Lenovo";
        if (m.Contains("asus", StringComparison.OrdinalIgnoreCase)) return "ASUS";
        if (m.Contains("hp", StringComparison.OrdinalIgnoreCase) || m.Contains("hewlett", StringComparison.OrdinalIgnoreCase)) return "HP";
        return Strings.Get("SupportBrandFallback");
    }

    private async void OnCheckAgain(object sender, RoutedEventArgs e)
    {
        SetBusy(true);
        try { await AppServices.CheckDeviceAsync(); }
        catch (Exception ex)
        {
            PageErrors.Note("overview page: check again", ex);
            ShowInfo(InfoBarSeverity.Error, string.Format(Strings.Get("PageRefreshFailed"), ex.Message));
        }
        finally { SetBusy(false); }
    }

    private async void OnCopyReport(object sender, RoutedEventArgs e)
    {
        SetBusy(true);
        try
        {
            string report = await Task.Run(BatteryDiagnostics.BuildReport);
            var package = new DataPackage();
            package.SetText(report);
            Clipboard.SetContent(package);
            ShowInfo(InfoBarSeverity.Success, Strings.Get("SupportReportCopied"));
        }
        catch (Exception ex)
        {
            ShowInfo(InfoBarSeverity.Error, string.Format(Strings.Get("SupportReportFailed"), ex.Message));
        }
        finally { SetBusy(false); }
    }

    private async void OnSaveReport(object sender, RoutedEventArgs e)
    {
        SetBusy(true);
        try
        {
            // WriteReport creates a new file and never overwrites: a taken name gets " (2)", " (3)" and so on.
            // With simulated battery data (tests, demos and check runs) the report stays inside the app's own data folder, never in Documents.
            string folder = Portal.Core.Services.AppDataPaths.Current.ReportsFolder(BatteryEnvironment.IsFakeBatteryEnabled);
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, "BatteryCarePortal-diagnostics.txt");
            string saved = await Task.Run(() => BatteryDiagnostics.WriteReport(path));
            ShowInfo(InfoBarSeverity.Success, string.Format(Strings.Get("SupportReportSaved"), saved));
        }
        catch (Exception ex)
        {
            ShowInfo(InfoBarSeverity.Error, string.Format(Strings.Get("SupportReportFailed"), ex.Message));
        }
        finally { SetBusy(false); }
    }

    private PowerPlanManagerLaunch? _ppm;

    // Read-only package check off the UI thread: shows Open when Power Plan Manager is installed, otherwise Get.
    private async void RefreshPowerPlans()
    {
        try
        {
            _ppm = await Task.Run(AppServices.ResolvePowerPlanManager);
        }
        catch (Exception ex)
        {
            PageErrors.Note("overview page: looking for Power Plan Manager", ex);
            _ppm = PowerPlanManagerLink.Resolve(null);
        }
        try { RefreshSupport(); }
        catch (Exception ex) { PageErrors.Note("overview page: support state", ex); }
    }

    private void OnPpmRetry(object sender, RoutedEventArgs e)
    {
        _ppm = null;
        RefreshSupport();
        RefreshPowerPlans();
    }

    private async void OnPpmOpen(object sender, RoutedEventArgs e)
    {
        PpmInfo.IsOpen = false;
        try
        {
            if (_ppm is null) return;
            bool launched = _ppm.ProtocolUri is { } protocol && await Windows.System.Launcher.LaunchUriAsync(new Uri(protocol));
            if (launched) return;
            if (_ppm.AppsFolderTarget is not { } target) ShowPpmNotOpened();
            else
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", "shell:AppsFolder\\" + target) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            PpmInfo.Message = string.Format(Strings.Get("PpmOpenFailed"), ex.Message);
            PpmInfo.IsOpen = true;
        }
    }

    private async void OnPpmGet(object sender, RoutedEventArgs e)
    {
        PpmInfo.IsOpen = false;
        try
        {
            if (!await Windows.System.Launcher.LaunchUriAsync(new Uri(PowerPlanManagerLink.StoreUri))) ShowPpmNotOpened();
        }
        catch (Exception ex)
        {
            PpmInfo.Message = string.Format(Strings.Get("PpmOpenFailed"), ex.Message);
            PpmInfo.IsOpen = true;
        }
    }

    private void ShowPpmNotOpened()
    {
        PpmInfo.Message = PageErrors.WithoutDetail("PpmOpenFailed");
        PpmInfo.IsOpen = true;
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        RefreshSupport();
    }

    private void ShowInfo(InfoBarSeverity severity, string message)
    {
        ReportInfo.Severity = severity;
        ReportInfo.Message = message;
        ReportInfo.IsOpen = true;
    }
}

