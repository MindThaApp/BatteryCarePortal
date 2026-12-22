namespace Portal.Core.Theming;

public enum ThemeElementKind { Default = 0, Light = 1, Dark = 2 }

public enum EffectiveThemeKind { Light = 0, Dark = 1, HighContrast = 2 }

public readonly record struct HighContrastColors(Argb Foreground, Argb Background, Argb Highlight);

/// <summary>
/// Pure theme-resolution rules for code-built brushes: honours the element's own theme over the Windows theme,
/// overrides Light/Dark with High Contrast when active, and falls back cleanly for standard Fluent brush keys.
/// </summary>
public static class ThemeBrushPolicy
{
    private static readonly string[] HighContrastOrder = { "HighContrast" };
    private static readonly string[] LightOrder = { "Light" };
    private static readonly string[] DarkOrder = { "Dark", "Default" };

    public static EffectiveThemeKind ResolveEffectiveTheme(bool highContrast, ThemeElementKind elementTheme, bool appIsDark)
    {
        if (highContrast) return EffectiveThemeKind.HighContrast;
        return elementTheme switch
        {
            ThemeElementKind.Light => EffectiveThemeKind.Light,
            ThemeElementKind.Dark => EffectiveThemeKind.Dark,
            _ => appIsDark ? EffectiveThemeKind.Dark : EffectiveThemeKind.Light,
        };
    }

    public static IReadOnlyList<string> DictionarySearchOrder(EffectiveThemeKind effective) => effective switch
    {
        EffectiveThemeKind.HighContrast => HighContrastOrder,
        EffectiveThemeKind.Light => LightOrder,
        _ => DarkOrder,
    };

    public static bool AllowPlainResourceOverride(EffectiveThemeKind effective) =>
        effective != EffectiveThemeKind.HighContrast;

    public static ThemeElementKind ReResolveFlipTarget(bool isDark) =>
        isDark ? ThemeElementKind.Light : ThemeElementKind.Dark;

    public static Argb FallbackTextColor(EffectiveThemeKind effective, HighContrastColors highContrast) => effective switch
    {
        EffectiveThemeKind.HighContrast => highContrast.Foreground,
        EffectiveThemeKind.Light => new Argb(0xE4, 0x00, 0x00, 0x00),
        _ => new Argb(0xFF, 0xFF, 0xFF, 0xFF),
    };

    public static bool TryResolveKnownColor(string key, EffectiveThemeKind effective, HighContrastColors highContrast, out Argb color)
    {
        if (effective == EffectiveThemeKind.HighContrast)
        {
            switch (key)
            {
                case "CardBackgroundFillColorDefaultBrush":
                case "SystemFillColorCautionBackgroundBrush":
                    color = highContrast.Background;
                    return true;
                case "TextFillColorPrimaryBrush":
                case "TextFillColorSecondaryBrush":
                case "ControlStrongStrokeColorDefaultBrush":
                case "ControlStrokeColorDefaultBrush":
                case "CardStrokeColorDefaultBrush":
                case "SystemFillColorCriticalBrush":
                case "SystemFillColorSuccessBrush":
                case "SystemFillColorCautionBrush":
                    color = highContrast.Foreground;
                    return true;
                case "AccentFillColorDefaultBrush":
                    color = highContrast.Highlight;
                    return true;
                default:
                    color = default;
                    return false;
            }
        }

        bool light = effective == EffectiveThemeKind.Light;
        Argb? resolved = key switch
        {
            "TextFillColorPrimaryBrush" => light ? new Argb(0xE4, 0x00, 0x00, 0x00) : new Argb(0xFF, 0xFF, 0xFF, 0xFF),
            "TextFillColorSecondaryBrush" => light ? new Argb(0x9E, 0x00, 0x00, 0x00) : new Argb(0xC5, 0xFF, 0xFF, 0xFF),
            "ControlStrongStrokeColorDefaultBrush" => light ? new Argb(0x72, 0x00, 0x00, 0x00) : new Argb(0x8B, 0xFF, 0xFF, 0xFF),
            "ControlStrokeColorDefaultBrush" => light ? new Argb(0x0F, 0x00, 0x00, 0x00) : new Argb(0x12, 0xFF, 0xFF, 0xFF),
            "CardBackgroundFillColorDefaultBrush" => light ? new Argb(0xB3, 0xFF, 0xFF, 0xFF) : new Argb(0x0D, 0xFF, 0xFF, 0xFF),
            "CardStrokeColorDefaultBrush" => light ? new Argb(0x0F, 0x00, 0x00, 0x00) : new Argb(0x12, 0xFF, 0xFF, 0xFF),
            "SystemFillColorCriticalBrush" => light ? new Argb(0xFF, 0xC4, 0x2B, 0x1C) : new Argb(0xFF, 0xFF, 0x99, 0xA4),
            "SystemFillColorSuccessBrush" => light ? new Argb(0xFF, 0x0F, 0x7B, 0x0F) : new Argb(0xFF, 0x6C, 0xCB, 0x5F),
            "SystemFillColorCautionBrush" => light ? new Argb(0xFF, 0x9D, 0x5D, 0x00) : new Argb(0xFF, 0xFC, 0xE1, 0x00),
            "SystemFillColorCautionBackgroundBrush" => light ? new Argb(0xFF, 0xFF, 0xF4, 0xCE) : new Argb(0xFF, 0x43, 0x35, 0x19),
            _ => null,
        };
        if (resolved is { } c)
        {
            color = c;
            return true;
        }
        color = default;
        return false;
    }

    /// <summary>
    /// The colour of a name used by code-built UI, for one theme: the Fluent names above, the app's own names, and the
    /// accent. The values are written out, so nothing has to search the framework's theme dictionaries while the app runs.
    /// </summary>
    public static bool TryResolveNamed(string key, EffectiveThemeKind effective, HighContrastColors highContrast, Argb accent, out Argb color)
    {
        string? fluent = key switch
        {
            "TextPrimaryBrush" => "TextFillColorPrimaryBrush",
            "TextSecondaryBrush" => "TextFillColorSecondaryBrush",
            "CardSurfaceBrush" => "CardBackgroundFillColorDefaultBrush",
            "StatusOkBrush" => "SystemFillColorSuccessBrush",
            "StatusWarnBrush" => "SystemFillColorCautionBrush",
            _ => null,
        };
        if (fluent is not null) return TryResolveKnownColor(fluent, effective, highContrast, out color);

        switch (key)
        {
            case "AccentBrush":
            case "AccentTextBrush":
            case "AccentFillColorDefaultBrush":
                color = effective == EffectiveThemeKind.HighContrast ? highContrast.Highlight : accent;
                return true;
            case "TextTertiaryBrush":
                color = effective switch
                {
                    EffectiveThemeKind.HighContrast => highContrast.Foreground,
                    EffectiveThemeKind.Light => new Argb(0x72, 0x00, 0x00, 0x00),
                    _ => new Argb(0x8B, 0xFF, 0xFF, 0xFF),
                };
                return true;
            default:
                return TryResolveKnownColor(key, effective, highContrast, out color);
        }
    }

    /// <summary>The accent for one theme: the preset's readable colour, the Windows accent shade, or the high contrast highlight.</summary>
    public static Argb AccentColor(AccentChoice choice, EffectiveThemeKind effective, HighContrastColors highContrast, Argb windowsLightAccent, Argb windowsDarkAccent)
    {
        if (effective == EffectiveThemeKind.HighContrast) return highContrast.Highlight;
        bool dark = effective == EffectiveThemeKind.Dark;
        if (AccentPalette.Resolve(choice, dark) is Rgb preset) return Argb.From(preset);
        return dark ? windowsDarkAccent : windowsLightAccent;
    }

    public static bool TryResolveAccentFallback(
        string key,
        EffectiveThemeKind effective,
        HighContrastColors highContrast,
        Argb lightAccent,
        Argb darkAccent,
        out Argb color)
    {
        if (key != "AccentFillColorDefaultBrush")
        {
            color = default;
            return false;
        }

        color = effective switch
        {
            EffectiveThemeKind.HighContrast => highContrast.Highlight,
            EffectiveThemeKind.Light => lightAccent,
            _ => darkAccent,
        };
        return true;
    }
}
