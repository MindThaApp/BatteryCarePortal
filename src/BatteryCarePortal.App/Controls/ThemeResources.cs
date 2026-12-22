using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Portal.Core.Theming;
using Windows.Foundation;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace BatteryCarePortal.Controls;

/// <summary>
/// Looks brushes up for an element's own theme and high-contrast state, and keeps code-built element properties bound
/// across Loaded, ActualThemeChanged, and HighContrastChanged.
/// </summary>
internal static class ThemeResources
{
    private static readonly AccessibilitySettings Access = new();
    private static readonly UISettings Ui = new();

    public static bool IsHighContrast
    {
        get
        {
            try { return Access.HighContrast; }
            catch (Exception) { return false; }
        }
    }

    /// <summary>Sets <paramref name="property"/> to the named brush now, and re-applies on Loaded, ActualThemeChanged, and HighContrastChanged.</summary>
    public static T Bind<T>(T element, DependencyProperty property, string key) where T : FrameworkElement
    {
        void Apply(FrameworkElement target) => target.SetValue(property, Brush(target, key));

        bool contrastHooked = false;
        TypedEventHandler<AccessibilitySettings, object> onContrast = (_, _) =>
            element.DispatcherQueue?.TryEnqueue(() => Apply(element));

        void HookContrast()
        {
            if (contrastHooked) return;
            try { Access.HighContrastChanged += onContrast; contrastHooked = true; }
            catch (COMException) { }
        }

        void UnhookContrast()
        {
            if (!contrastHooked) return;
            try { Access.HighContrastChanged -= onContrast; }
            catch (COMException) { }
            contrastHooked = false;
        }

        Apply(element);
        element.Loaded += (s, _) =>
        {
            HookContrast();
            Apply((FrameworkElement)s);
        };
        element.Unloaded += (_, _) => UnhookContrast();
        element.ActualThemeChanged += (s, _) => Apply((FrameworkElement)s);
        return element;
    }

    public static Brush Brush(FrameworkElement element, string key, Brush fallback) =>
        Resolve(element, key) ?? fallback;

    public static Brush Brush(FrameworkElement element, string key)
    {
        if (Resolve(element, key) is { } brush) return brush;
        EffectiveThemeKind effective = CurrentEffectiveTheme(element);
        return new SolidColorBrush(ToWinUiColor(ThemeBrushPolicy.FallbackTextColor(effective, ReadHighContrastColors())));
    }

    // Named colours the app owns, for the element's own theme (not the Windows theme): the framework's theme dictionaries
    // are never searched, because they answer with the Windows theme when the app theme differs from it.
    private static Brush? Resolve(FrameworkElement element, string key)
    {
        EffectiveThemeKind effective = CurrentEffectiveTheme(element);
        HighContrastColors hc = effective == EffectiveThemeKind.HighContrast ? ReadHighContrastColors() : default;
        Argb accent = ThemeBrushPolicy.AccentColor(
            AppAppearance.CurrentAccent,
            effective,
            hc,
            ReadUiColor(UIColorType.AccentDark1, new Argb(0xFF, 0x00, 0x5F, 0xB8)),
            ReadUiColor(UIColorType.AccentLight2, new Argb(0xFF, 0x4C, 0xC2, 0xFF)));
        return ThemeBrushPolicy.TryResolveNamed(key, effective, hc, accent, out Argb color)
            ? new SolidColorBrush(ToWinUiColor(color))
            : null;
    }

    private static EffectiveThemeKind CurrentEffectiveTheme(FrameworkElement element) =>
        ThemeBrushPolicy.ResolveEffectiveTheme(IsHighContrast, ToElementKind(element.ActualTheme), AppAppearance.IsDarkTheme);

    private static ThemeElementKind ToElementKind(ElementTheme theme) => theme switch
    {
        ElementTheme.Light => ThemeElementKind.Light,
        ElementTheme.Dark => ThemeElementKind.Dark,
        _ => ThemeElementKind.Default,
    };

    private static HighContrastColors ReadHighContrastColors() => new(
        ReadUiColor(UIColorType.Foreground, new Argb(0xFF, 0xFF, 0xFF, 0xFF)),
        ReadUiColor(UIColorType.Background, new Argb(0xFF, 0x00, 0x00, 0x00)),
        ReadHighlightColor(new Argb(0xFF, 0x1A, 0xEB, 0xFF)));

    private static Argb ReadHighlightColor(Argb fallback)
    {
        try
        {
            Color c = Ui.UIElementColor(UIElementType.Highlight);
            return new Argb(c.A, c.R, c.G, c.B);
        }
        catch (Exception)
        {
            return ReadUiColor(UIColorType.Accent, fallback);
        }
    }

    private static Argb ReadUiColor(UIColorType type, Argb fallback)
    {
        try
        {
            Color c = Ui.GetColorValue(type);
            return new Argb(c.A, c.R, c.G, c.B);
        }
        catch (Exception)
        {
            return fallback;
        }
    }

    private static Color ToWinUiColor(Argb c) => Color.FromArgb(c.A, c.R, c.G, c.B);
}
