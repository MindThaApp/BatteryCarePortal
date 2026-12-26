using Microsoft.UI;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using System.Runtime.CompilerServices;
using Portal.Core.Services;
using Portal.Core.Theming;
using Portal.Core.UI;
using Windows.UI;

namespace BatteryCarePortal;

/// <summary>
/// Applies the saved appearance (theme, accent, material, corners, density, motion, text size) to the main window and the app resources.
/// Everything is applied live; nothing here writes a file. High contrast keeps the system colours and a solid window.
/// </summary>
internal static class AppAppearance
{
    private const string CompactDensity = "ms-appx:///Microsoft.UI.Xaml/DensityStyles/Compact.xaml";

    private static readonly string[] CornerKeys = { "ControlCornerRadius", "OverlayCornerRadius", "BcpCardRadius" };

    private static Window? _window;
    private static FrameworkElement? _root;
    private static AppearanceSettings _current = new();
    private static ResourceDictionary? _density;
    private static bool _flipping;
    private static bool _textWalkQueued;
    private static readonly ConditionalWeakTable<TextBlock, TextBase> TextBases = new();

    private sealed class TextBase { public double Base; public double Applied; }
    private static readonly List<(Window Window, FrameworkElement Root)> Extras = new();

    /// <summary>Gives a secondary window (welcome, What's new) the same theme, material and corners as the main window.</summary>
    public static void AttachExtra(Window window, FrameworkElement root)
    {
        Extras.Add((window, root));
        HookTextSize(root);
        root.ActualThemeChanged += (_, _) => OnThemeChanged(window, root);
        window.Closed +=(_, _) => Extras.RemoveAll(e => e.Window == window);
        ApplyExtra(window, root, _current, IsHighContrast());
    }

    // The theme changed (Windows under "System", or the app's own choice): only the caption buttons follow. The accent
    // brushes have their own Light and Dark parts, and the backdrop is never touched here (a new backdrop made during a
    // theme change can crash WinUI).
    private static void OnThemeChanged(Window window, FrameworkElement root)
    {
        if (_flipping) return;
        ApplyTitleBar(window, IsDarkFor(root, _current.Theme), IsHighContrast());
    }

    private static AppAccent? _accent;

    /// <summary>Makes the app's accent dictionary with the saved accent. Called once, before the first window.</summary>
    public static void PrepareAccent(AccentChoice choice) => ApplyAccent(choice, IsHighContrast());

    private static ElementTheme ThemeOf(ThemeChoice theme) => theme switch
    {
        ThemeChoice.Light => ElementTheme.Light,
        ThemeChoice.Dark => ElementTheme.Dark,
        _ => ElementTheme.Default,
    };

    private static void ApplyExtra(Window window, FrameworkElement root, AppearanceSettings settings, bool highContrast)
    {
        root.FlowDirection = Strings.IsRightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        root.RequestedTheme = ThemeOf(settings.Theme);
        ApplyMaterial(window, settings.Material, highContrast);
        ApplyTitleBar(window, IsDarkFor(root, settings.Theme), highContrast);
    }

    private static bool _contrastHooked;

    /// <summary>True when the app's effective theme is dark (used before elements enter the visual tree).</summary>
    internal static bool IsDarkTheme => IsDark();

    /// <summary>The accent the app uses now, for colours of code-built UI.</summary>
    internal static AccentChoice CurrentAccent => _current.Accent;

    /// <summary>Remembers the window and applies the settings before it is shown.</summary>
    public static void Attach(Window window, FrameworkElement root, AppearanceSettings settings)
    {
        _window = window;
        _root = root;
        ThemeBrushes.Accent = () => _current.Accent;
        ThemeBrushes.AppIsDark = IsDark;
        root.FlowDirection = Strings.IsRightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        HookTextSize(root);
        root.ActualThemeChanged += (_, _) => OnThemeChanged(window, root);
        if (!_contrastHooked)
        {
            _contrastHooked = true;
            HighContrastWatcher.HighContrastChanged += () => Apply(_current);
            // Closed comes only when the window really goes; closing to the tray hides it instead.
            window.Closed += (_, _) => HighContrastWatcher.Stop();
            HighContrastWatcher.Start(root.DispatcherQueue);
        }
        Apply(settings, refresh: false);
    }

    public static void Apply(AppearanceSettings settings) => Apply(settings, refresh: true);

    private static void Apply(AppearanceSettings settings, bool refresh)
    {
        _current = settings;
        if (_window is null || _root is null) return;
        bool highContrast = IsHighContrast();

        _root.RequestedTheme = settings.Theme switch
        {
            ThemeChoice.Light => ElementTheme.Light,
            ThemeChoice.Dark => ElementTheme.Dark,
            _ => ElementTheme.Default,
        };

        ApplyAccent(settings.Accent, highContrast);
        ApplyCorners(settings.Corners);
        ApplyDensity(settings.Density);
        ApplyMaterial(_window, settings.Material, highContrast);
        ApplyTitleBar(_window, IsDark(), highContrast);
        foreach ((Window w, FrameworkElement r) in Extras.ToArray()) ApplyExtra(w, r, settings, highContrast);
        UiMotion.Mode = settings.Motion switch
        {
            MotionChoice.Reduced => UiMotionMode.Reduced,
            MotionChoice.Off => UiMotionMode.Off,
            _ => UiMotionMode.FollowWindows,
        };

        if (refresh) ReResolveThemeResources();
        ScaleAllText();
    }

    // WinUI has no layout transform, so the in-app text step is applied as a local FontSize on every TextBlock in the open windows.
    // The size each TextBlock had before is remembered, so Standard puts it back. Text in pop-ups (combo drop-downs, dialogs) is not covered.
    private static void HookTextSize(FrameworkElement root) => root.LayoutUpdated += (_, _) =>
    {
        if (_textWalkQueued || CurrentFactor == 1.0) return;
        _textWalkQueued = true;
        root.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            _textWalkQueued = false;
            ScaleText(root, CurrentFactor);
        });
    };

    // Screenshot runs in simulated-battery mode may ask for any factor; null means the saved text-size step.
    private static double? _factorOverride;
    public static double EffectiveTextFactor => CurrentFactor;
    private static double CurrentFactor => _factorOverride ?? TextSize.Factor(_current.TextSize);

    public static void OverrideTextFactor(double factor)
    {
        _factorOverride = factor;
        ScaleAllText();
    }

    private static void ScaleAllText()
    {
        if (_root is not null) ScaleText(_root, CurrentFactor);
        foreach ((Window _, FrameworkElement r) in Extras.ToArray()) ScaleText(r, CurrentFactor);
    }

    public static void ScaleText(DependencyObject element, TextSizeChoice choice) => ScaleText(element, TextSize.Factor(choice));

    /// <summary>Sets the font size of every TextBlock under <paramref name="element"/> to its own base size times the text-size step.</summary>
    public static void ScaleText(DependencyObject element, double factor)
    {
        if (element is TextBlock tb)
        {
            if (!TextBases.TryGetValue(tb, out TextBase? b))
            {
                b = new TextBase { Base = tb.FontSize, Applied = tb.FontSize };
                TextBases.Add(tb, b);
            }
            else if (Math.Abs(tb.FontSize - b.Applied) > 0.01)
            {
                b.Base = tb.FontSize;
            }
            double wanted = Math.Round(b.Base * factor, 1);
            if (Math.Abs(tb.FontSize - wanted) > 0.01) tb.FontSize = wanted;
            b.Applied = wanted;
        }
        int count = VisualTreeHelper.GetChildrenCount(element);
        for (int i = 0; i < count; i++) ScaleText(VisualTreeHelper.GetChild(element, i), factor);
    }

    private static bool IsDark()
    {
        if (_root is null) return false;
        if (_current.Theme != ThemeChoice.System) return _current.Theme == ThemeChoice.Dark;
        return _root.ActualTheme switch
        {
            ElementTheme.Dark => true,
            ElementTheme.Light => false,
            _ => Application.Current.RequestedTheme == ApplicationTheme.Dark,
        };
    }

    private static bool IsHighContrast()
    {
        try { return new Windows.UI.ViewManagement.AccessibilitySettings().HighContrast; }
        catch { return false; }
    }

    // The app's own accent dictionary (made once, before the first window) is recoloured; it carries its own Light and Dark
    // brushes, so the accent also wins when the app theme differs from the Windows theme. High contrast and the Windows
    // accent take it out, so the system colours show.
    private static void ApplyAccent(AccentChoice choice, bool highContrast)
    {
        try { (_accent ??= new AppAccent()).Apply(choice, highContrast); }
        catch (Exception) { }
    }

    // The window keeps the system title bar, which Windows draws in the Windows app theme; the caption glyphs sit on it, so
    // they follow the Windows theme, not the app's own theme. A Windows theme change while the app runs re-applies them.
    private static void ApplyTitleBar(Window? window, bool appIsDark, bool highContrast)
    {
        if (window is null) return;
        HookWindowsTheme();
        try
        {
            if (!Microsoft.UI.Windowing.AppWindowTitleBar.IsCustomizationSupported()) return;
            Microsoft.UI.Windowing.AppWindowTitleBar bar = window.AppWindow.TitleBar;
            TitleBarButtonColors? colors = TitleBarTheme.ForBar(WindowsIsDark, appIsDark, highContrast);
            static Color? C(Argb? c) => c is { } v ? Color.FromArgb(v.A, v.R, v.G, v.B) : null;
            bar.ButtonForegroundColor = C(colors?.Foreground);
            bar.ButtonHoverForegroundColor = C(colors?.HoverForeground);
            bar.ButtonPressedForegroundColor = C(colors?.PressedForeground);
            bar.ButtonInactiveForegroundColor = C(colors?.InactiveForeground);
            bar.ButtonBackgroundColor = C(colors?.Background);
            bar.ButtonHoverBackgroundColor = C(colors?.HoverBackground);
            bar.ButtonPressedBackgroundColor = C(colors?.PressedBackground);
            bar.ButtonInactiveBackgroundColor = C(colors?.InactiveBackground);
        }
        catch (Exception)
        {
            // Cosmetic: the system colours stay when the title bar cannot be customised.
        }
    }

    private static readonly Windows.UI.ViewManagement.UISettings WindowsColors = new();
    private static bool _windowsThemeHooked;

    /// <summary>
    /// True when Windows uses the dark app theme, which the system title bar follows. A contrast check that imitates a
    /// Windows theme uses that one. Read live, so a theme switch while the app runs is seen.
    /// </summary>
    internal static bool WindowsIsDark
    {
        get
        {
            if (ContrastCheckMode.ImitatedWindowsTheme(AppComposition.Options) is { } imitated) return imitated == "dark";
            try
            {
                Color background = WindowsColors.GetColorValue(Windows.UI.ViewManagement.UIColorType.Background);
                return background.R + background.G + background.B < 3 * 128;
            }
            catch (Exception) { return Application.Current.RequestedTheme == ApplicationTheme.Dark; }
        }
    }

    // Windows theme switch (Settings > Personalisation > Colours): only the caption glyphs follow; the backdrop is not touched.
    private static void HookWindowsTheme()
    {
        if (_windowsThemeHooked || _window is null) return;
        _windowsThemeHooked = true;
        try
        {
            WindowsColors.ColorValuesChanged += (_, _) => _window?.DispatcherQueue.TryEnqueue(() =>
            {
                bool highContrast = IsHighContrast();
                ApplyTitleBar(_window, IsDark(), highContrast);
                foreach ((Window w, FrameworkElement r) in Extras.ToArray()) ApplyTitleBar(w, IsDarkFor(r, _current.Theme), highContrast);
            });
        }
        catch (Exception) { }
    }

    private static bool IsDarkFor(FrameworkElement root, ThemeChoice theme) => theme switch
    {
        ThemeChoice.Dark => true,
        ThemeChoice.Light => false,
        _ => root.ActualTheme == ElementTheme.Dark
            || (root.ActualTheme == ElementTheme.Default && Application.Current.RequestedTheme == ApplicationTheme.Dark),
    };

    private static void ApplyCorners(CornerChoice choice)
    {
        ResourceDictionary resources = Application.Current.Resources;
        foreach (string key in CornerKeys) resources.Remove(key);
        (double control, double overlay, double card) = choice switch
        {
            CornerChoice.Square => (0d, 0d, 0d),
            CornerChoice.ExtraRound => (8d, 12d, 16d),
            _ => (4d, 8d, 8d),
        };
        resources["ControlCornerRadius"] = new CornerRadius(control);
        resources["OverlayCornerRadius"] = new CornerRadius(overlay);
        resources["BcpCardRadius"] = new CornerRadius(card);
    }

    private static void ApplyDensity(DensityChoice choice)
    {
        var merged = Application.Current.Resources.MergedDictionaries;
        if (choice == DensityChoice.Compact)
        {
            if (_density is not null) return;
            try
            {
                _density = new ResourceDictionary { Source = new Uri(CompactDensity) };
                merged.Add(_density);
            }
            catch (Exception)
            {
                _density = null;
            }
        }
        else if (_density is not null)
        {
            merged.Remove(_density);
            _density = null;
        }
    }

    // Mica and acrylic need transparency effects; where the system has them off or the OS lacks them, the window stays solid.
    // The window keeps its backdrop object while it is of the wanted kind: only another material or high contrast changes it.
    private static void ApplyMaterial(Window? window, MaterialChoice choice, bool highContrast)
    {
        if (window is null) return;
        try
        {
            BackdropKind current = window.SystemBackdrop switch
            {
                MicaBackdrop => BackdropKind.Mica,
                DesktopAcrylicBackdrop => BackdropKind.Acrylic,
                _ => BackdropKind.None,
            };
            BackdropKind requested = BackdropDecision.Requested(choice, MicaController.IsSupported(), DesktopAcrylicController.IsSupported());
            switch (BackdropDecision.Decide(current, requested, highContrast))
            {
                case BackdropAction.Replace:
                    window.SystemBackdrop = requested == BackdropKind.Mica ? new MicaBackdrop() : new DesktopAcrylicBackdrop();
                    break;
                case BackdropAction.Clear:
                    window.SystemBackdrop = null;
                    break;
            }
        }
        catch (Exception)
        {
            try { window.SystemBackdrop = null; } catch (Exception) { }
        }
    }

    // Theme resources keep the value they resolved at load; flipping the root theme and back makes every element look them up again.
    private static void ReResolveThemeResources()
    {
        if (_root is null) return;
        _flipping = true;
        try
        {
            ElementTheme opposite = IsDark() ? ElementTheme.Light : ElementTheme.Dark;
            ElementTheme wanted = _root.RequestedTheme;
            _root.RequestedTheme = opposite;
            _root.RequestedTheme = wanted;
            foreach ((Window _, FrameworkElement r) in Extras.ToArray())
            {
                ElementTheme w = r.RequestedTheme;
                r.RequestedTheme = opposite;
                r.RequestedTheme = w;
            }
        }
        finally { _flipping = false; }
    }
}
