using System.Drawing;
using H.NotifyIcon;
using H.NotifyIcon.Core;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.AppLifecycle;
using Portal.Core.Battery;
using Portal.Core.Services;
using Portal.Core.Theming;

namespace BatteryCarePortal;

public partial class App : Application
{
    private TaskbarIcon? _trayIcon;
    private Icon? _trayGlyph;
    private MainWindow? _mainWindow;
    private TrayFlyoutWindow? _flyout;
    private ToggleMenuFlyoutItem? _limitItem;
    private bool _exiting;
    private bool _limitOffNoticeShown;

    public static App? Instance { get; private set; }

    public App()
    {
        Instance = this;
        // Contrast check of a check run only: the process acts as if Windows used this theme, while the app's own theme
        // setting stays on its root element. A normal start never sets it.
        if (ContrastCheckMode.ImitatedWindowsTheme(AppComposition.Options) is { } windows)
            RequestedTheme = windows == "dark" ? ApplicationTheme.Dark : ApplicationTheme.Light;
        InitializeComponent();
        // A check run writes the failure into its own log, so a start that ends at once can be read without a debugger.
        UnhandledException += (_, e) => AppComposition.Log($"unhandled: {e.Exception?.GetType().FullName} 0x{e.Exception?.HResult:X8} {e.Message} | {e.Exception?.StackTrace?.ReplaceLineEndings(" / ")}");
        UnhandledException += (_, e) => CrashReporting.CaptureCrash(e.Exception, "Application.UnhandledException", handled: false);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => CrashReporting.CaptureCrash(e.ExceptionObject as Exception, "AppDomain.UnhandledException", handled: false);
        TaskScheduler.UnobservedTaskException += (_, e) => CrashReporting.CaptureCrash(e.Exception, "TaskScheduler.UnobservedTaskException", handled: true);
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        AppComposition.Log("launched");
        try { CrashReporting.Apply(AppServices.Settings.LoadLastGood().SendCrashReports); } catch (Exception) { }
        // The accent dictionary exists before the first window; later accent changes only recolour its brushes.
        try { AppAppearance.PrepareAccent(AppServices.Settings.Load().Appearance.Accent); } catch (Exception) { }
        AppComposition.Log("creating the main window");
        _mainWindow = new MainWindow();
        AppComposition.Log("creating the tray flyout");
        _flyout = new TrayFlyoutWindow();
        // A check run leaves no trace on the desktop: no tray icon, no notification registration.
        if (!AppComposition.IsCheckRun) CreateTrayIcon();
        AppServices.Battery.SnapshotChanged += (_, _) => _mainWindow.DispatcherQueue.TryEnqueue(UpdateTray);
        AppServices.SupportChanged += UpdateTray;
        AppServices.ChargeStateChanged += UpdateTray;
        AppServices.ChargeWriteChanged += UpdateTray;
        try { Microsoft.Win32.SystemEvents.UserPreferenceChanged += (_, _) => _mainWindow.DispatcherQueue.TryEnqueue(UpdateTray); } catch (Exception) { }
        AppServices.ReapplyNeedsUser += ShowLimitOffNotification;
        // Every message goes to the in-app list (Overview); a Windows notification only when registered and not a check run.
        AppServices.ToastDue += toast => { if (!_exiting) AppToasts.Show(toast); };
        AppToasts.PageRequested += page => _mainWindow.DispatcherQueue.TryEnqueue(() => ShowPage(page));
        if (!AppComposition.IsCheckRun) AppToasts.Register();
        AppComposition.Log("starting services");
        AppServices.Start();
        ScheduleCheckRunExit();

        // A notification click or COM start is read only after the notification manager is registered above. A check run
        // never registers, and a failed registration leaves it unregistered: then the activation is not read (reading it
        // would end the process) and the window is shown.
        if (!AppToasts.IsRegistered && !LaunchActivation.MayReadActivation(Environment.GetCommandLineArgs().Skip(1)))
        {
            AppComposition.Log("notification or COM start without a notification registration: activation not read, window shown");
            ShowMainWindow();
            return;
        }

        // A login start (StartupTask) lives in the tray; a notification click opens its page; any other launch shows the window.
        AppActivationArguments activation = AppInstance.GetCurrent().GetActivatedEventArgs();
        if (AppToasts.PageFromActivation(activation) is { } page) ShowPage(page);
        else if (activation.Kind != ExtendedActivationKind.StartupTask) ShowMainWindow();
    }

    /// <summary>--exit-after=N (check runs): quits through the normal exit path, the documented way to end a check run besides its PID.</summary>
    private void ScheduleCheckRunExit()
    {
        if (!AppComposition.IsCheckRun) return;
        AppComposition.Log("app launched; battery source in use: " + AppComposition.Providers.SnapshotSource.GetType().FullName);
        if (ContrastCheckMode.Runs(AppComposition.Options) && _mainWindow is not null)
        {
            MainWindow window = _mainWindow;
            AppearanceSettings start = AppServices.Settings.Load().Appearance;
            window.DispatcherQueue.TryEnqueue(async () =>
            {
                await Task.Delay(3000);
                await new ContrastCheck(window, start).RunAsync(AppDataPaths.Current.Root);
                AppComposition.Log("contrast check finished");
                ExitApplication();
            });
            return;
        }
        if (AppComposition.Options.ExitAfterSeconds is not double seconds || _mainWindow is null) return;
        DispatcherQueueTimer timer = _mainWindow.DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromSeconds(seconds);
        timer.IsRepeating = false;
        timer.Tick += (_, _) =>
        {
            AppComposition.Log("exit requested by --exit-after");
            ExitApplication();
        };
        timer.Start();
    }

    /// <summary>Shows the main window on a page (the Show me links in What's new).</summary>
    public void OpenPage(string page) => ShowPage(page);

    private void ShowPage(string page)
    {
        if (!_exiting) _mainWindow?.ShowPage(page);
    }

    private void CreateTrayIcon()
    {
        var menu = new MenuFlyout();
        _limitItem = new ToggleMenuFlyoutItem { Text = Strings.Get("FlyoutLimitTitle"), IsEnabled = false };
        // Aims at the opposite of what the item showed when the user clicked it (the toggle item flips its own check first):
        // the check mark of the tray's last status read that ran while nothing wrote.
        // Off from the click until a read after the click's write came back, so it never offers a click on an old reading.
        _limitItem.Click += async (_, _) =>
        {
            bool sawOn = _limitItemState.ShownOn;
            _limitItem.IsEnabled = _limitItemState.Clicked();
            try { if (_flyout is not null) await _flyout.ToggleLimit(sawOn: sawOn); }
            catch (Exception) { }
            finally
            {
                _limitItemState.ClickEnded();
                UpdateTray();
            }
        };
        var open = new MenuFlyoutItem { Text = Strings.Get("TrayOpenApp") };
        open.Click += (_, _) => ShowMainWindow();
        var quit = new MenuFlyoutItem { Text = Strings.Get("TrayExit") };
        quit.Click += (_, _) => ExitApplication();
        menu.Items.Add(_limitItem);
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(open);
        menu.Items.Add(quit);

        _trayGlyph = BatteryTrayIconRenderer.Render(0, null, 32, lightTaskbar: TaskbarIsLight());
        _trayIcon = new TaskbarIcon
        {
            ToolTipText = Strings.Get("AppName"),
            Icon = _trayGlyph,
            ContextFlyout = menu,
            ContextMenuMode = ContextMenuMode.PopupMenu,
            MenuActivation = PopupActivationMode.RightClick,
        };
        _trayIcon.TrayIcon.MessageWindow.MouseEventReceived += (_, e) =>
        {
            if (e.MouseEvent == MouseEvent.IconLeftMouseUp) _flyout?.Toggle();
            else if (e.MouseEvent == MouseEvent.IconLeftDoubleClick) ShowMainWindow();
            else if (e.MouseEvent == MouseEvent.BalloonToolTipClicked && _limitOffNoticeShown)
            {
                _limitOffNoticeShown = false;
                _mainWindow?.DispatcherQueue.TryEnqueue(() => _mainWindow?.ShowPage("Charging"));
            }
        };
        _trayIcon.ForceCreate();
        if (_flyout is not null)
        {
            _flyout.TrayIconId = _trayIcon.TrayIcon.Id;
            _flyout.TrayIconWindow = _trayIcon.TrayIcon.MessageWindow.Handle;
        }
    }

    // The user fixes it from the Charging page; the app never raises an administrator prompt by itself. The text names the
    // cause (limit off, saved settings missing or damaged, in use, or from a newer version) and never a button.
    private void ShowLimitOffNotification(ReapplyNotice notice)
    {
        if (_exiting || _trayIcon is null) return;
        if (LimitOffNoticeText.TitleKey(notice) is not { } titleKey || LimitOffNoticeText.TextKey(notice) is not { } textKey) return;
        try
        {
            _trayIcon.ShowNotification(Strings.Get(titleKey), Strings.Get(textKey));
            _limitOffNoticeShown = true;
        }
        catch (Exception) { }
    }

    // Level from the battery reader; the tick is the charge limit the tray's own status read found (the device check's
    // reading only until that first read), drawn only when the device has one set.
    // Drawn every time from UpdateTray (the taskbar's light or dark theme may have changed), otherwise only when the
    // level or the tick changed.
    private void ShowGlyph(bool always)
    {
        if (_exiting || _trayIcon is null) return;
        BatterySnapshot snapshot = AppServices.Battery.Current;
        int? limit = AppServices.Support is { ChargeLimitAvailable: true } support ? _limitItemState.ShownLimit ?? support.CurrentLimit : null;
        if (!always && snapshot.Percent == _glyphPercent && limit == _glyphLimit) return;
        Icon glyph = BatteryTrayIconRenderer.Render(snapshot.Percent ?? 0, limit, 32, lightTaskbar: TaskbarIsLight());
        Icon? old = _trayGlyph;
        _trayGlyph = glyph;
        _glyphPercent = snapshot.Percent;
        _glyphLimit = limit;
        _trayIcon.Icon = glyph;
        old?.Dispose();
    }

    private int? _glyphPercent;
    private int? _glyphLimit;

    private void UpdateTray()
    {
        if (_exiting || _trayIcon is null) return;
        BatterySnapshot snapshot = AppServices.Battery.Current;
        ShowGlyph(always: true);
        string quick = !snapshot.Present || snapshot.Percent is not int percent
            ? Strings.Get("AppName")
            : string.Format(Strings.Get(snapshot.IsCharging ? "TrayTipCharging" : "TrayTipLevel"), percent);
        _trayIcon.ToolTipText = quick;
        if (_limitItem is not null)
        {
            // Off while a write holds the laptop (also one that has not answered) and until a read came back after it.
            _limitItemState.Writing(AppServices.Charge?.IsBusy == true);
            _limitItem.IsEnabled = _limitItemState.Capabilities(AppServices.Charge is not null, AppServices.Support is { ChargeLimitAvailable: true });
            // The check mark of the last status read that ran while nothing wrote; a click aims at the opposite.
            _limitItem.IsChecked = _limitItemState.ShownOn;
        }
        _ = UpdateTooltipAsync();
    }

    // One status read at a time: a laptop whose reads hang ties up one thread, not one per battery change.
    private readonly Portal.Core.Services.SingleFlight _tooltipFlight = new();

    /// <summary>The Charge limit item's state: enabled again as soon as every cause has gone (also after a saved-state recovery).</summary>
    private readonly Portal.Core.Tray.TrayLimitItemState _limitItemState = new();

    // Level plus the status sentence; the sentence reads the firmware state, so it is built off the UI thread, one read at
    // a time (requests meanwhile make one more read, which takes the battery state as it is then).
    private async Task UpdateTooltipAsync()
    {
        try { await _tooltipFlight.RunAsync(ReadTooltipAsync); }
        catch (Exception) { }
    }

    private async Task ReadTooltipAsync()
    {
        BatterySnapshot snapshot = AppServices.Battery.Current;
        if (AppServices.Support is null) return;
        ChargeLimitController? controller = AppServices.Charge;
        bool busy = controller?.IsBusy == true;
        // Taken right before the read: only a read that ran while nothing wrote (counted at once on the lock, not by the
        // delivered event) sets the check mark and turns the item on again; the lock's release asks for one more.
        ChargeReadWindow? read = controller?.BeginRead();
        ChargeStatusView view = await Task.Run(() => ChargeStatusView.Build(null, busy));
        if (_exiting || _trayIcon is null) return;
        if (read is ChargeReadWindow window && _limitItem is not null)
        {
            // A new controller from a device check during the read was swapped in under the same lock, so that read does not count.
            _limitItem.IsEnabled = _limitItemState.StatusRead(window, view.SavedStateUsable, view.FirmwareLimit);
            _limitItem.IsChecked = _limitItemState.ShownOn;
            ShowGlyph(always: false);
        }
        if (snapshot.Percent is not int percent || !snapshot.Present) return;
        string tip = string.Format(Strings.Get("TrayTipSentence"), percent, view.Sentence);
        _trayIcon.ToolTipText = tip.Length <= 127 ? tip : tip[..126] + "…"; // the tray tooltip holds 127 characters
    }

    // The taskbar and tray follow SystemUsesLightTheme; the glyph ink has to contrast with it. Read only.
    private static bool TaskbarIsLight()
    {
        try
        {
            using Microsoft.Win32.RegistryKey? key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("SystemUsesLightTheme") is int v && v != 0;
        }
        catch (Exception) { return false; }
    }

    public void ShowMainWindow() => _mainWindow?.ShowAndActivate();

    public void ShowWhatsNew() => _mainWindow?.ShowWhatsNew();

    public void ShowWelcome()
    {
        _mainWindow?.ShowAndActivate();
        _mainWindow?.ShowWelcome();
    }

    internal bool IsExiting => _exiting;

    // A second launch lands here on the first instance's UI thread via the instance redirection.
    public void OnRedirectedActivation(AppActivationArguments args)
    {
        string? page = AppToasts.PageFromActivation(args);
        _mainWindow?.DispatcherQueue.TryEnqueue(() =>
        {
            if (page is null) ShowMainWindow();
            else ShowPage(page);
        });
    }

    // A second copy started from a notification click or COM start did not read its activation; it only asks for the window.
    public void ShowFromSignal() => _mainWindow?.DispatcherQueue.TryEnqueue(() => { if (!_exiting) ShowMainWindow(); });

    // Runs once when the user quits: puts the steady-state charge limit back if a top-up had it off (bounded in time).
    private void OnAppExiting()
    {
        AppServices.OnExit();
        CrashReporting.Shutdown();
    }

    public void ExitApplication()
    {
        if (_exiting) return;
        _exiting = true;
        OnAppExiting();
        _trayIcon?.Dispose();
        _trayGlyph?.Dispose();
        _flyout?.Close();
        _mainWindow?.Close();
        Exit();
    }
}

