using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using BatteryCarePortal.Pages;
using Portal.Core.Battery;
using WinRT.Interop;

namespace BatteryCarePortal;

public sealed partial class MainWindow : Window
{
    private static readonly Dictionary<string, Type> PageTypes = new()
    {
        ["Overview"] = typeof(OverviewPage),
        ["Charging"] = typeof(ChargingPage),
        ["HeatProtection"] = typeof(HeatProtectionPage),
        ["PowerFlow"] = typeof(PowerFlowPage),
        ["History"] = typeof(HistoryPage),
        ["Settings"] = typeof(SettingsPage),
    };

    private WelcomeWindow? _welcome;
    private bool _whatsNewPending;
    private readonly Portal.Core.Services.ShowOnceReady _makerSteps;

    public MainWindow()
    {
        AppIcon.Apply(this);
        InitializeComponent();
        _makerSteps = new(() => Root.IsLoaded && Root.XamlRoot is not null, OpenMakerSteps);
        Root.Loaded += (_, _) => _makerSteps.BecameReady();
        try { AppAppearance.Attach(this, Root, AppServices.Settings.Load().Appearance); } catch (Exception) { }
        AddNavigationShortcuts();
        BatterySettings stored = AppServices.Settings.Load();
        MainWindowLaunchState launch = MainWindowStateModel.ComputeLaunch(
            new MainWindowLaunchInput(stored, AppVersion.Short, BatteryEnvironment.IsFakeBatteryEnabled));
        string? simulatedSuffix = launch.TitleSuffixResourceKey is null ? null : Strings.Get(launch.TitleSuffixResourceKey);
        Title = MainWindowStateModel.FormatTitle(Strings.Get("AppName"), simulatedSuffix, launch.ShowSimulatedBadge);
        SimulatedBadge.Visibility = launch.ShowSimulatedBadge ? Visibility.Visible : Visibility.Collapsed;
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1000, 700));
        // Closing the window keeps the app in the tray; Quit in the tray menu exits.
        AppWindow.Closing += (_, e) =>
        {
            MainWindowCloseDecision close = MainWindowStateModel.ComputeClose(App.Instance?.IsExiting == true);
            if (!close.CancelClose) return;
            e.Cancel = true;
            if (close.HideWindow) AppWindow.Hide();
        };
        Nav.SelectedItem = Nav.MenuItems[0];
        // One screen at launch: the welcome on a new install, else What's new after an update (opened when the window is first shown).
        _whatsNewPending = launch.WhatsNewPending;
        if (launch.ShouldMarkWhatsNewSeenOnLaunch) MarkWhatsNewSeen();
        if (launch.ShouldShowWelcomeOnLaunch) ShowWelcome();
        // Registered last, so it is the last step of every close: an open tooltip left to the XAML shutdown crashes the process.
        Closed += (_, _) => Portal.Core.UI.WindowTeardown.CloseOpenToolTips(Content?.XamlRoot);
    }

    private static void MarkWhatsNewSeen()
    {
        string version = AppVersion.Short;
        if (!MainWindowStateModel.CanMarkWhatsNewSeen(version)) return;
        try { AppServices.Settings.Update(s => s.WhatsNewSeenVersion = version); }
        catch (Exception) { }
    }

    /// <summary>Opens What's new for the running version (from About, or once after an update).</summary>
    public void ShowWhatsNew() => WhatsNewWindow.TryShow(this, AppVersion.Short);

    // Ctrl+, opens Settings, Ctrl+1..5 the top-level pages in pane order; each key shows in the item's tooltip.
    private void AddNavigationShortcuts()
    {
        const Windows.System.VirtualKey comma = (Windows.System.VirtualKey)188;
        void Add(Windows.System.VirtualKey key, NavigationViewItem item, string shortcut)
        {
            var accelerator = new KeyboardAccelerator { Key = key, Modifiers = Windows.System.VirtualKeyModifiers.Control };
            accelerator.Invoked += (_, args) =>
            {
                args.Handled = true;
                Nav.SelectedItem = item;
            };
            Root.KeyboardAccelerators.Add(accelerator);
            ToolTipService.SetToolTip(item, MainWindowStateModel.FormatNavigationTooltip(item.Content?.ToString(), shortcut));
        }

        for (int i = 0; i < Nav.MenuItems.Count && i < MainWindowStateModel.MaxPrimaryShortcuts; i++)
            if (Nav.MenuItems[i] is NavigationViewItem item && MainWindowStateModel.ShortcutForPrimaryIndex(i) is { } shortcut)
                Add(Windows.System.VirtualKey.Number1 + i, item, shortcut);
        if (Nav.FooterMenuItems.OfType<NavigationViewItem>().FirstOrDefault() is { } settings)
            Add(comma, settings, MainWindowStateModel.SettingsShortcut);
    }

    /// <summary>Opens the welcome window once the device check has finished. The main window stays usable.</summary>
    public void ShowWelcome()
    {
        _whatsNewPending = false;
        switch (MainWindowStateModel.ResolveWelcomeAction(_welcome is not null, AppServices.Support is not null))
        {
            case MainWindowWelcomeAction.FocusExisting:
                if (_welcome is not null) TestMode.Present(_welcome);
                return;
            case MainWindowWelcomeAction.WaitForSupport:
                void Ready()
                {
                    AppServices.SupportChanged -= Ready;
                    DispatcherQueue.TryEnqueue(ShowWelcome);
                }
                AppServices.SupportChanged += Ready;
                return;
            case MainWindowWelcomeAction.CreateAndShow:
                _welcome = new WelcomeWindow(this);
                _welcome.Closed += (_, _) => _welcome = null;
                TestMode.Present(_welcome);
                return;
        }
    }

    public void ShowAndActivate()
    {
        bool quiet = TestMode.Quiet;
        bool movedToSecondary = quiet && TestMode.MoveToSecondary(this);
        bool isMinimized = !quiet && AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized };
        MainWindowActivateDecision decision = MainWindowStateModel.ComputeActivate(
            quiet,
            movedToSecondary,
            isMinimized,
            _whatsNewPending,
            AppVersion.Short);

        if (!decision.ShouldShowWindow) return;

        if (quiet)
        {
            AppWindow.Show(false);
        }
        else
        {
            AppWindow.Show();
            if (decision.ShouldRestoreWindow && AppWindow.Presenter is OverlappedPresenter presenter)
                presenter.Restore();
            if (decision.ShouldActivateWindow) Activate();
        }

        _whatsNewPending = decision.NextWhatsNewPending;
        if (decision.ShouldMarkWhatsNewSeen) MarkWhatsNewSeen();
        if (decision.ShouldShowWhatsNew) DispatcherQueue.TryEnqueue(ShowWhatsNew);
    }

    /// <summary>The open welcome window, for the contrast check of a check run.</summary>
    internal WelcomeWindow? WelcomeForCheck => _welcome;

    /// <summary>The page shown in the content frame, for the item count of the contrast check.</summary>
    internal FrameworkElement? PageForCheck => ContentFrame.Content as FrameworkElement;

    public void ShowPage(string tag)
    {
        ShowAndActivate();
        if (MainWindowStateModel.ResolvePageTag(tag) is not { } resolved) return;
        if (Nav.MenuItems.Concat(Nav.FooterMenuItems).OfType<NavigationViewItem>().FirstOrDefault(i => (i.Tag as string) == resolved) is { } item)
            Nav.SelectedItem = item;
    }

    /// <summary>The laptop maker's steps over the Charging page, which names the cause.</summary>
    public void ShowMakerSteps()
    {
        ShowPage("Charging");
        // After the window has been shown: a dialog needs a loaded root. A window opened for the first time loads it later.
        DispatcherQueue.TryEnqueue(_makerSteps.Request);
    }

    private async void OpenMakerSteps()
    {
        try { await MakerStepsDialog.ShowAsync(Root.XamlRoot); }
        catch (Exception ex) { AppComposition.Log($"maker steps failed: {Portal.Core.Services.StartNotes.Describe(ex)}"); }
    }

    private void OnSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (MainWindowStateModel.ResolvePageTag(args.SelectedItemContainer?.Tag as string) is { } tag && PageTypes.TryGetValue(tag, out Type? page))
            ContentFrame.Navigate(page);
    }
}
