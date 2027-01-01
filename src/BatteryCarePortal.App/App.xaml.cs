using System.Drawing;
using H.NotifyIcon;
using H.NotifyIcon.Core;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.Windows.AppLifecycle;
using Portal.Core.Battery;
using Portal.Core.Services;
using Portal.Core.Theming;
using Portal.Core.Localization;

namespace BatteryCarePortal;

public partial class App : Application
{
    private TaskbarIcon? _trayIcon;
    private Icon? _trayGlyph;
    private MainWindow? _mainWindow;
    private TrayFlyoutWindow? _flyout;
    // The menu holds one of the two: the checked one while the item shows on.
    private MenuFlyout? _trayMenu;
    private ToggleMenuFlyoutItem? _limitItemOn;
    private ToggleMenuFlyoutItem? _limitItemOff;
    private MenuFlyoutItem? _limitItemChoose;
    private MenuFlyoutItem? _limitItemSteps;
    private MenuFlyoutItem? _limitItemCheckAgain;
    private int? _limitItemTurnsOnAt;
    private LanguageKeepWindow? _keepWindow;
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
        // High Contrast fills and labels are paired system colours here, so the text backplate (a box behind every label) is not needed.
        // Set in code after InitializeComponent: the App.xaml attribute alone failed in PC Power and Stream.
        HighContrastAdjustment = ApplicationHighContrastAdjustment.None;
        // A check run writes the failure into its own log, so a start that ends at once can be read without a debugger.
        UnhandledException += (_, e) => AppComposition.Log($"unhandled: {e.Exception?.GetType().FullName} 0x{e.Exception?.HResult:X8} {e.Message} | {e.Exception?.StackTrace?.ReplaceLineEndings(" / ")}");
        UnhandledException += (_, e) => CrashReporting.CaptureCrash(e.Exception, "Application.UnhandledException", handled: false);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => CrashReporting.CaptureCrash(e.ExceptionObject as Exception, "AppDomain.UnhandledException", handled: false);
        TaskScheduler.UnobservedTaskException += (_, e) => CrashReporting.CaptureCrash(e.Exception, "TaskScheduler.UnobservedTaskException", handled: true);
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        AppComposition.Log("launched");
        // One read, before anything saves settings: it decides about crash reports and gives the accent.
        BatterySettings? stored = null;
        try
        {
            AppServices.CrashChoice.Start(() =>
            {
                stored = AppServices.Settings.Load(out CrashChoiceRead crash);
                return crash;
            });
        }
        catch (Exception) { }
        // The accent dictionary exists before the first window; later accent changes only recolour its brushes.
        try { if (stored is not null) AppAppearance.PrepareAccent(stored.Appearance.Accent); } catch (Exception) { }
        ApplyLanguage(stored);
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
        // Only when the taskbar turned light or dark: this event comes in bursts, and a busy Explorer makes each new picture slow.
        DispatcherQueue queue = _mainWindow.DispatcherQueue;
        try { SystemEventsOffUi.Add(() => Microsoft.Win32.SystemEvents.UserPreferenceChanged += (_, _) => queue.TryEnqueue(() => ShowGlyph(always: false))); } catch (Exception) { }
        AppServices.ReapplyNeedsUser += ShowLimitOffNotification;
        // Every message goes to the in-app list (Overview); a Windows notification only when registered and not a check run.
        AppServices.ToastDue += toast => { if (!_exiting) AppToasts.Show(toast); };
        AppToasts.PageRequested += page => _mainWindow.DispatcherQueue.TryEnqueue(() => ShowPage(page));
        if (!AppComposition.IsCheckRun) AppToasts.Register();
        AppComposition.Log("starting services");
        AppServices.Start();
        ScheduleCheckRunExit();
        OpenFlyoutForCheck();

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
        ShowKeepLanguagePrompt();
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

    /// <summary>
    /// --open-tray-flyout (check runs on the simulated battery only): a check run has no tray icon, so the flyout opens by
    /// itself after the first device check, off-screen and without taking the focus like every check-run window.
    /// </summary>
    private void OpenFlyoutForCheck()
    {
        if (_mainWindow is null || !TrayFlyoutCheckMode.Opens(AppComposition.Options, AppComposition.IsCheckRun && AppComposition.Providers.RealProviderTypesLoaded.Count == 0)) return;
        _mainWindow.DispatcherQueue.TryEnqueue(async () =>
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(3));
                if (_exiting || _flyout is null) return;
                _flyout.Toggle();
                AppComposition.Log($"tray flyout opened for a check: visible {_flyout.AppWindow.IsVisible}, {_flyout.AppWindow.Size.Width} x {_flyout.AppWindow.Size.Height}");
                await Task.Delay(TimeSpan.FromSeconds(2));
                if (!_exiting) AppComposition.Log("tray flyout state: " + _flyout.StateForCheck);
            }
            catch (Exception ex) { AppComposition.Log($"tray flyout check failed: {StartNotes.Describe(ex)} {ex.Message}"); }
        });
    }

    /// <summary>Shows the main window on a page (the Show me links in What's new).</summary>
    public void OpenPage(string page) => ShowPage(page);

    public void ShowMakerSteps()
    {
        if (!_exiting) _mainWindow?.ShowMakerSteps();
    }

    /// <summary>"Check again" of the tray and the flyout: a device check. It reads; the start's own re-apply, while still open, may follow it.</summary>
    public async void CheckAgain()
    {
        if (_exiting) return;
        try { await AppServices.CheckDeviceAsync(); }
        catch (Exception ex) { AppComposition.Log($"tray: check again failed: {StartNotes.Describe(ex)}"); }
    }

    private void ShowPage(string page)
    {
        if (!_exiting) _mainWindow?.ShowPage(page);
    }

    private void CreateTrayIcon()
    {
        var menu = new MenuFlyout();
        // The tray library copies these items into a native menu each time it opens (PopupMenu mode) and runs only an item's
        // Command, never its Click event.
        // The open menu keeps the check mark it was drawn with, also when a read changes the state behind it: a checked and
        // an unchecked item, one of them in the menu, each aim at the opposite of the check mark the user saw.
        _limitItemOn = LimitItem(sawOn: true, turnsOnAt: null);
        _limitItemOff = LimitItem(sawOn: false, turnsOnAt: null);
        _limitItemChoose = new MenuFlyoutItem { Text = Strings.Get("TrayMenuChooseLimit"), Command = MenuCommand(() => ShowPage("Charging")) };
        _limitItemSteps = new MenuFlyoutItem { Text = Strings.Get("TrayMenuMakerSteps"), Command = MenuCommand(ShowMakerSteps) };
        _limitItemCheckAgain = new MenuFlyoutItem { Text = Strings.Get("ChargeActionCheckAgain"), Command = MenuCommand(CheckAgain) };
        _trayMenu = menu;
        var open = new MenuFlyoutItem { Text = Strings.Get("TrayOpenApp"), Command = MenuCommand(ShowMainWindow) };
        // After the menu's own message has been handled: exiting removes the tray icon that is showing the menu.
        var quit = new MenuFlyoutItem { Text = Strings.Get("TrayExit"), Command = MenuCommand(() => _mainWindow?.DispatcherQueue.TryEnqueue(ExitApplication)) };
        menu.Items.Add(_limitItemOff);
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(open);
        menu.Items.Add(quit);

        _trayGlyph = BatteryTrayIconRenderer.Render(0, null, 32, TrayColors());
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

    private static XamlUICommand MenuCommand(Action action)
    {
        var command = new XamlUICommand();
        command.ExecuteRequested += (_, _) => action();
        return command;
    }

    // Like the check mark, the value an open menu names stays the one its click turns on at: another value is another item.
    private ToggleMenuFlyoutItem LimitItem(bool sawOn, int? turnsOnAt) => new()
    {
        Text = turnsOnAt is int at ? string.Format(Strings.Get("TrayMenuLimitTurnsOnAt"), at) : Strings.Get("FlyoutLimitTitle"),
        IsChecked = sawOn,
        IsEnabled = false,
        Command = MenuCommand(() => OnLimitItemClicked(sawOn, turnsOnAt)),
    };

    // Off from the click until a read after the click's write came back, so it never offers a click on an old reading.
    private async void OnLimitItemClicked(bool sawOn, int? turnsOnAt)
    {
        ShowLimitItem(_limitItemState.Clicked());
        try { if (_flyout is not null) await _flyout.ToggleLimit(sawOn, turnsOnAt); }
        catch (Exception ex) { AppComposition.Log($"tray: limit toggle failed: {StartNotes.Describe(ex)}"); }
        finally
        {
            _limitItemState.ClickEnded();
            UpdateTray();
        }
    }

    // The check mark is the one of the tray's last status read that ran while nothing wrote.
    private void ShowLimitItem(bool enabled)
    {
        if (_trayMenu is null || _limitItemOn is null || _limitItemOff is null || _limitItemChoose is null || _limitItemSteps is null || _limitItemCheckAgain is null) return;
        if (_limitItemTurnsOnAt != _limitItemState.TurnsOnAt)
        {
            _limitItemTurnsOnAt = _limitItemState.TurnsOnAt;
            _limitItemOff = LimitItem(sawOn: false, _limitItemTurnsOnAt);
        }
        _limitItemOn.IsEnabled = enabled;
        _limitItemOff.IsEnabled = enabled;
        MenuFlyoutItem item = _limitItemState.Kind switch
        {
            Portal.Core.Tray.TrayLimitItemKind.On => _limitItemOn,
            Portal.Core.Tray.TrayLimitItemKind.Choose => _limitItemChoose,
            Portal.Core.Tray.TrayLimitItemKind.MakerSteps => _limitItemSteps,
            _ => _limitItemOff,
        };
        if (!ReferenceEquals(_trayMenu.Items[0], item)) _trayMenu.Items[0] = item;
        // Below the maker's steps, only where a new device check can help.
        _limitItemCheckAgain.IsEnabled = _limitItemState.CanCheckAgain;
        bool shown = _trayMenu.Items.Contains(_limitItemCheckAgain);
        if (_limitItemState.OffersCheckAgain && !shown) _trayMenu.Items.Insert(1, _limitItemCheckAgain);
        else if (!_limitItemState.OffersCheckAgain && shown) _trayMenu.Items.Remove(_limitItemCheckAgain);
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
            if (notice == ReapplyNotice.TopUpUnfinished) AppServices.TopUpNoticeWasShown();
        }
        catch (Exception) { }
    }

    // Level from the battery reader; the tick is the charge limit the menu item's check mark stands for, so both always
    // say the same (none before the tray's first status read; the last known one while a read fails).
    // Drawn every time from UpdateTray (the taskbar's theme may have changed), otherwise only when the
    // level, the tick or the taskbar's theme changed.
    private void ShowGlyph(bool always)
    {
        if (_exiting || _trayIcon is null) return;
        BatterySnapshot snapshot = AppServices.Battery.Current;
        int? limit = AppServices.Support is { ChargeLimitAvailable: true } ? _limitItemState.ShownLimit : null;
        TrayGlyphColors colors = TrayColors();
        if (!always && snapshot.Percent == _glyphPercent && limit == _glyphLimit && colors == _glyphColors) return;
        Icon glyph = BatteryTrayIconRenderer.Render(snapshot.Percent ?? 0, limit, 32, colors);
        Icon? old = _trayGlyph;
        _trayGlyph = glyph;
        _glyphPercent = snapshot.Percent;
        _glyphLimit = limit;
        _glyphColors = colors;
        _trayIcon.Icon = glyph;
        old?.Dispose();
    }

    private int? _glyphPercent;
    private int? _glyphLimit;
    private TrayGlyphColors? _glyphColors;

    private void UpdateTray()
    {
        if (_exiting || _trayIcon is null) return;
        BatterySnapshot snapshot = AppServices.Battery.Current;
        ShowGlyph(always: true);
        string quick = !snapshot.Present || snapshot.Percent is not int percent
            ? Strings.Get("AppName")
            : string.Format(Strings.Get(snapshot.IsCharging ? "TrayTipCharging" : "TrayTipLevel"), percent);
        _trayIcon.ToolTipText = quick;
        // Off while a write holds the laptop (also one that has not answered) and until a read came back after it.
        _limitItemState.Writing(AppServices.Charge?.IsBusy == true);
        _limitItemState.CheckAnswer(AppServices.CheckNotAnswered);
        ShowLimitItem(_limitItemState.Capabilities(AppServices.Charge is not null, AppServices.Support is { ChargeLimitAvailable: true },
            LimitChangeBlocks.Of(AppServices.Support?.State)));
        // No read while the check hangs: it may hang too, and the cause is known.
        if (_limitItemState.StatusKey is string hangs)
        {
            if (snapshot.Present && snapshot.Percent is int level) ShowTooltip(level, Strings.Get(hangs));
            return;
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
        if (read is ChargeReadWindow window)
        {
            // A new controller from a device check during the read was swapped in under the same lock, so that read does not count.
            ShowLimitItem(_limitItemState.StatusRead(window, view.SavedStateUsable, view.FirmwareLimit, view.TurnOn, view.Block));
            ShowGlyph(always: false);
            if (view.FirmwareLimit is null) ReadAgainLater();
            else
            {
                _readAgainSchedule.ReadWorked();
                _readAgain?.Stop();
                // A change that was only asked for and that the laptop reports now is known to be done. Saves that, writes nothing.
                if (view.Intent is { Managed: true, IsConfirmed: false } asked && asked.Limit == view.FirmwareLimit)
                    _ = Task.Run(() => { try { controller!.ConfirmFromReading(asked, view.FirmwareLimit, window); } catch (Exception ex) { LogConfirmError(ex); } });
            }
        }
        if (snapshot.Percent is not int percent || !snapshot.Present) return;
        ChargeStatusKind kind = Portal.Core.Tray.TrayLimitItemState.TooltipKind(view.Kind, view.FirmwareLimit);
        // A read that was already under way when the check stopped answering does not replace that line.
        ShowTooltip(percent, _limitItemState.StatusKey is string hangs ? Strings.Get(hangs)
            : kind == view.Kind ? view.Sentence : ChargeStatusView.SentenceFor(kind));
    }

    private void ShowTooltip(int percent, string sentence)
    {
        if (_trayIcon is null) return;
        string tip = string.Format(Strings.Get("TrayTipSentence"), percent, sentence);
        _trayIcon.ToolTipText = tip.Length <= 127 ? tip : tip[..126] + "…"; // the tray tooltip holds 127 characters
    }

    // Kept for the diagnostics report (also in a normal start) and the check-run log; each cause once.
    private static void LogConfirmError(Exception ex)
    {
        string note = $"tray: saving that the laptop reports the charge limit failed: {StartNotes.Describe(ex)}";
        if (StartNotes.All.Contains(note)) return;
        StartNotes.Add(note);
        AppComposition.Log(note);
    }

    // After a failed read the item is off until a read works; a battery that rests at its limit may not change for hours,
    // so the tray reads the laptop again by itself, with longer pauses the longer it fails. Reads only.
    private void ReadAgainLater()
    {
        if (_mainWindow is null || _readAgainSchedule.ReadFailed() is not TimeSpan pause) return;
        if (_readAgain is null)
        {
            _readAgain = _mainWindow.DispatcherQueue.CreateTimer();
            _readAgain.IsRepeating = false;
            _readAgain.Tick += (_, _) => { if (_readAgainSchedule.Fired()) UpdateTray(); };
        }
        _readAgain.Interval = pause;
        _readAgain.Start();
    }

    private readonly Portal.Core.Tray.ReadAgainSchedule _readAgainSchedule = new();
    private DispatcherQueueTimer? _readAgain;

    // The taskbar and tray follow SystemUsesLightTheme; the glyph ink has to contrast with it. Read only.
    private static TrayGlyphColors TrayColors() =>
        TrayGlyphColors.For(TaskbarIsLight(), HighContrastWatcher.Read() == true ? Controls.ThemeResources.HighContrastText : null);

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

    // Before any window: a language nobody confirmed in time goes back first. Settings that can't be read or saved now keep
    // their file as it is; the way back is then taken again at the next start.
    private void ApplyLanguage(BatterySettings? stored)
    {
        try
        {
            if (stored is not null && LanguageRevert.Evaluate(stored, DateTimeOffset.Now).Action == RevertAction.RevertNow)
            {
                LanguageRevert.Revert(stored);
                AppServices.Settings.Update(s =>
                {
                    if (LanguageRevert.Evaluate(s, DateTimeOffset.Now).Action == RevertAction.RevertNow) LanguageRevert.Revert(s);
                });
            }
        }
        catch (Exception) { }
        _unconfirmed = stored?.PendingLanguageRevert is not null ? stored : null;
        try { Strings.Apply(stored?.Language); } catch (Exception) { }
        Portal.Core.UI.Localization.Resolver = Strings.TryGet;
    }

    // The settings read at the start, while their language is not confirmed yet.
    private BatterySettings? _unconfirmed;

    // Only while a switch waits for its answer: a file that is damaged by now holds none, and is left as it is. Throws while the
    // settings can't be read or saved.
    private static void UpdatePendingLanguage(Action<BatterySettings> change)
    {
        BatterySettings stored = AppServices.Settings.Load(out CrashChoiceRead read);
        if (read.File == AtomicJsonFile.ReadStatus.Locked) throw new IOException("The settings can't be read now.");
        if (stored.PendingLanguageRevert is not null) AppServices.Settings.Update(change);
    }

    public bool LanguageRestartFailed { get; private set; }

    /// <summary>Throws, with nothing changed, when the settings can't be saved. Returns false if relaunch failed.</summary>
    public bool ChangeLanguage(string tag)
    {
        string newName = SupportedLanguages.All.FirstOrDefault(l => l.Tag == tag)?.NativeName ?? tag;
        var oldText = new LanguagePromptText
        {
            Title = Strings.Get("Language_Keep_Title"),
            Body = Strings.Format("Language_Keep_Body", newName),
            Countdown = Strings.Get("Language_Keep_Countdown"),
            Keep = Strings.Get("Language_Keep_Button"),
            GoBack = Strings.Get("Language_GoBack_Button"),
        };
        AppServices.Settings.Update(s => LanguageRevert.Begin(s, tag, DateTimeOffset.Now, oldText));
        return RestartForLanguage();
    }

    private void ShowKeepLanguagePrompt()
    {
        if (TestMode.Quiet) return;
        if (_unconfirmed is not { } atStart) return;
        BatterySettings settings = AppServices.Settings.Load(out CrashChoiceRead read);
        // In use by another program just now: the question is asked all the same.
        if (read.File == AtomicJsonFile.ReadStatus.Locked) settings = atStart;
        if (settings.PendingLanguageRevert is null) return;
        // The time to answer starts when the question can be read, however long the start took.
        DateTimeOffset shown = DateTimeOffset.Now;
        settings.PendingLanguageRevertAt = shown;
        try { UpdatePendingLanguage(s => s.PendingLanguageRevertAt = shown); }
        catch (Exception ex) { AppComposition.Log($"language prompt timestamp save failed: {StartNotes.Describe(ex)}"); }
        RevertDecision decision = LanguageRevert.Evaluate(settings, shown);
        _keepWindow = new LanguageKeepWindow(settings,
            keep: () =>
            {
                _keepWindow?.Quit();
                _keepWindow = null;
                _ = KeepLanguageAsync();
            },
            goBack: () =>
            {
                // Not saved: the next start goes back by itself once the time is over, and asks again before that.
                try { UpdatePendingLanguage(LanguageRevert.Revert); }
                catch (Exception ex) { AppComposition.Log($"language revert save failed: {StartNotes.Describe(ex)}"); }
                if (!RestartForLanguage()) _mainWindow?.ShowPage("settings");
            },
            timedOut: () =>
            {
                try { UpdatePendingLanguage(LanguageRevert.Revert); }
                catch (Exception ex) { AppComposition.Log($"language timeout revert save failed: {StartNotes.Describe(ex)}"); }
                _keepWindow?.Quit();
                _keepWindow = null;
                _ = RestartWhenChargingAllowsAsync();
            });
        _keepWindow.ShowPrompt(decision.Remaining);
    }

    // Tried again while another program holds the settings file, or the language kept here would go back at the next start.
    private async Task KeepLanguageAsync()
    {
        string? lastError = null;
        while (!_exiting)
        {
            try { UpdatePendingLanguage(LanguageRevert.Confirm); return; }
            catch (Exception ex)
            {
                string described = StartNotes.Describe(ex);
                if (described != lastError)
                {
                    lastError = described;
                    AppComposition.Log($"language confirm save failed: {described}");
                }
            }
            await Task.Delay(TimeSpan.FromSeconds(5));
        }
    }

    // Nobody answered: the language goes back with a restart, but not in the middle of a top-up or a change of the limit.
    private async Task RestartWhenChargingAllowsAsync()
    {
        while (!_exiting && !LanguageRestart.MayRunUnattended(AppServices.Charge?.IsBusy == true, AppServices.PendingStart().TopUpRunning))
            await Task.Delay(TimeSpan.FromSeconds(5));
        if (!_exiting) RestartForLanguage();
    }

    private bool RestartForLanguage()
    {
        bool restarted = LanguageRestart.Run(
            dismissPrompt: () => { _keepWindow?.Quit(); _keepWindow = null; },
            onExit: AppServices.OnExit,
            launch: () => AppRestart.Launch(AppRestart.LanguageSwitchedArg),
            isCheckRun: AppComposition.IsCheckRun,
            exitApp: ExitApplication,
            onLaunchFailed: AppServices.ResumeAfterCancelledExit);
        if (!restarted)
        {
            LanguageRestartFailed = true;
            AppComposition.Log("language restart launch failed; staying open");
        }
        return restarted;
    }

    public void ExitApplication()
    {
        if (_exiting) return;
        _exiting = true;
        HighContrastWatcher.Stop();
        _readAgainSchedule.Close();
        _readAgain?.Stop();
        OnAppExiting();
        _keepWindow?.Quit();
        _trayIcon?.Dispose();
        _trayGlyph?.Dispose();
        _flyout?.Close();
        _mainWindow?.Close();
        Exit();
    }
}

