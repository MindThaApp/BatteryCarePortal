using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.UI.ViewManagement;

namespace Portal.Core.UI;

/// <summary>
/// Theme brushes for elements built in code. Application.Current.Resources answers for the app's theme, which differs
/// from the window's when the user picked Light or Dark in the app; this looks the key up in the theme dictionary that
/// matches the element's actual theme (and high contrast).
/// </summary>
public static class ThemeBrushes
{
    private static readonly AccessibilitySettings Access = new();
    private static readonly Brush Fallback = new SolidColorBrush(Microsoft.UI.Colors.Gray);

    /// <summary>Looks the key up for an explicit theme, for code that has just changed a window's theme.</summary>
    public static Brush Get(ElementTheme theme, string key) => Get(null, key, theme);

    public static Brush Get(FrameworkElement? scope, string key) => Get(scope, key, scope?.ActualTheme ?? ElementTheme.Default);

    public static Brush Get(FrameworkElement? scope, string key, Brush fallback) => TryGet(scope, key) ?? fallback;

    public static Brush? TryGet(FrameworkElement? scope, string key) => TryGet(scope, key, scope?.ActualTheme ?? ElementTheme.Default);

    /// <summary>True when Windows High Contrast is active.</summary>
    public static bool IsHighContrast()
    {
        try { return Access.HighContrast; }
        catch { return false; }
    }

    /// <summary>Runs <paramref name="update"/> on load, theme change, and High Contrast changes while the element is loaded.</summary>
    public static void WatchThemeAndContrast(FrameworkElement element, Action update)
    {
        TypedEventHandler<AccessibilitySettings, object> onContrast =
            (_, _) => element.DispatcherQueue?.TryEnqueue(() => update());

        element.ActualThemeChanged += (_, _) => update();
        element.Loaded += (_, _) =>
        {
            try { Access.HighContrastChanged += onContrast; } catch (COMException) { }
            update();
        };
        element.Unloaded += (_, _) =>
        {
            try { Access.HighContrastChanged -= onContrast; } catch (COMException) { }
        };
    }

    private static Brush Get(FrameworkElement? scope, string key, ElementTheme elementTheme) =>
        TryGet(scope, key, elementTheme) ?? Fallback;

    private static Brush? TryGet(FrameworkElement? scope, string key, ElementTheme elementTheme)
    {
        string[] themes = IsHighContrast() ? ["HighContrast"]
            : elementTheme switch
            {
                ElementTheme.Light => ["Light"],
                ElementTheme.Dark => ["Dark", "Default"],
                _ => Application.Current.RequestedTheme == ApplicationTheme.Light ? ["Light"] : ["Dark", "Default"],
            };
        foreach (string theme in themes)
            if (Find(Application.Current.Resources, theme, key, 0) is Brush b) return b;
        return Application.Current.Resources.TryGetValue(key, out object? v) && v is Brush any ? any : null;
    }

    private static object? Find(ResourceDictionary rd, string theme, string key, int depth)
    {
        if (depth > 8) return null;
        if (rd.ThemeDictionaries.TryGetValue(theme, out object? td) && td is ResourceDictionary t && t.TryGetValue(key, out object? v)) return v;
        for (int i = rd.MergedDictionaries.Count - 1; i >= 0; i--)
            if (Find(rd.MergedDictionaries[i], theme, key, depth + 1) is object found) return found;
        return null;
    }
}
