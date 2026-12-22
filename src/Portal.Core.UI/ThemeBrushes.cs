using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Portal.Core.Theming;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace Portal.Core.UI;

/// <summary>
/// Theme brushes for elements built in code: named colours the app owns, for the element's actual theme (and high
/// contrast). The framework's theme dictionaries are never searched, because they answer with the Windows theme, which
/// differs from the element's when the user picked Light or Dark in the app.
/// </summary>
public static class ThemeBrushes
{
    private static UISettings? _ui;
    private static readonly Brush Fallback = new SolidColorBrush(Microsoft.UI.Colors.Gray);

    /// <summary>The app's accent choice; set by the app at start and whenever it changes.</summary>
    public static Func<AccentChoice> Accent { get; set; } = () => AccentChoice.Windows;

    /// <summary>True when the app's own theme is dark; used only when no element theme is known.</summary>
    public static Func<bool> AppIsDark { get; set; } = () => false;

    /// <summary>Looks the key up for an explicit theme, for code that has just changed a window's theme.</summary>
    public static Brush Get(ElementTheme theme, string key) => Get(key, theme);

    public static Brush Get(FrameworkElement? scope, string key) => Get(key, scope?.ActualTheme ?? ElementTheme.Default);

    private static Brush Get(string key, ElementTheme elementTheme)
    {
        bool highContrast = HighContrast();
        EffectiveThemeKind effective = ThemeBrushPolicy.ResolveEffectiveTheme(highContrast, elementTheme switch
        {
            ElementTheme.Light => ThemeElementKind.Light,
            ElementTheme.Dark => ThemeElementKind.Dark,
            _ => ThemeElementKind.Default,
        }, AppIsDark());
        HighContrastColors hc = highContrast
            ? new HighContrastColors(Read(UIColorType.Foreground, new Argb(0xFF, 0xFF, 0xFF, 0xFF)), Read(UIColorType.Background, new Argb(0xFF, 0, 0, 0)), Highlight())
            : default;
        Argb accent = ThemeBrushPolicy.AccentColor(Accent(), effective, hc,
            Read(UIColorType.AccentDark1, new Argb(0xFF, 0x00, 0x5F, 0xB8)), Read(UIColorType.AccentLight2, new Argb(0xFF, 0x4C, 0xC2, 0xFF)));
        return ThemeBrushPolicy.TryResolveNamed(key, effective, hc, accent, out Argb c)
            ? new SolidColorBrush(Color.FromArgb(c.A, c.R, c.G, c.B))
            : Fallback;
    }

    private static bool HighContrast()
    {
        try { return new AccessibilitySettings().HighContrast; }
        catch { return false; }
    }

    private static Argb Highlight()
    {
        try
        {
            Color c = (_ui ??= new UISettings()).UIElementColor(UIElementType.Highlight);
            return new Argb(c.A, c.R, c.G, c.B);
        }
        catch (Exception) { return Read(UIColorType.Accent, new Argb(0xFF, 0x1A, 0xEB, 0xFF)); }
    }

    private static Argb Read(UIColorType type, Argb fallback)
    {
        try
        {
            Color c = (_ui ??= new UISettings()).GetColorValue(type);
            return new Argb(c.A, c.R, c.G, c.B);
        }
        catch (Exception) { return fallback; }
    }
}
