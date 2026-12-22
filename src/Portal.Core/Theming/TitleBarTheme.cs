namespace Portal.Core.Theming;

/// <summary>Caption button colours for the app's own theme.</summary>
public sealed record TitleBarButtonColors(
    Argb Foreground,
    Argb HoverForeground,
    Argb PressedForeground,
    Argb InactiveForeground,
    Argb Background,
    Argb HoverBackground,
    Argb PressedBackground,
    Argb InactiveBackground);

/// <summary>The caption buttons follow the bar they sit on (the Windows theme), so they stay visible when the app theme differs.</summary>
public static class TitleBarTheme
{
    /// <summary>
    /// Caption button colours for the bar they sit on. The window keeps the system title bar, which Windows draws in the
    /// Windows app theme, so the glyphs follow the Windows theme; the app's own theme (<paramref name="appIsDark"/>) only
    /// colours the page below and never the glyphs. Null in high contrast (the system colours stay).
    /// </summary>
    public static TitleBarButtonColors? ForBar(bool windowsIsDark, bool appIsDark, bool highContrast) => Colors(windowsIsDark, highContrast);

    /// <summary>The system title bar's colour in the Windows app theme (RGB), for checking the glyphs against it.</summary>
    public static uint BarBackground(bool windowsIsDark) => windowsIsDark ? 0x202020u : 0xF3F3F3u;

    /// <summary>Caption button colours for a dark or light bar, or null in high contrast (the system colours stay).</summary>
    public static TitleBarButtonColors? Colors(bool barIsDark, bool highContrast)
    {
        if (highContrast) return null;
        Rgb glyph = barIsDark ? Rgb.White : new Rgb(0x1A, 0x1A, 0x1A);
        Argb transparent = new(0, 0, 0, 0);
        return new TitleBarButtonColors(
            Foreground: Argb.From(glyph),
            HoverForeground: Argb.From(glyph),
            PressedForeground: Argb.From(glyph),
            InactiveForeground: Argb.From(glyph, (byte)0x99),
            Background: transparent,
            HoverBackground: Argb.From(glyph, (byte)(barIsDark ? 0x14 : 0x0A)),
            PressedBackground: Argb.From(glyph, (byte)(barIsDark ? 0x0A : 0x06)),
            InactiveBackground: transparent);
    }
}
