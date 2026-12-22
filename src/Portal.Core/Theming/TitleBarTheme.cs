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

/// <summary>The caption buttons follow the app's theme, not the Windows theme, so they stay visible when the two differ.</summary>
public static class TitleBarTheme
{
    /// <summary>Caption button colours for the app's theme, or null in high contrast (the system colours stay).</summary>
    public static TitleBarButtonColors? Colors(bool appIsDark, bool highContrast)
    {
        if (highContrast) return null;
        Rgb glyph = appIsDark ? Rgb.White : new Rgb(0x1A, 0x1A, 0x1A);
        Argb transparent = new(0, 0, 0, 0);
        return new TitleBarButtonColors(
            Foreground: Argb.From(glyph),
            HoverForeground: Argb.From(glyph),
            PressedForeground: Argb.From(glyph),
            InactiveForeground: Argb.From(glyph, (byte)0x99),
            Background: transparent,
            HoverBackground: Argb.From(glyph, (byte)(appIsDark ? 0x14 : 0x0A)),
            PressedBackground: Argb.From(glyph, (byte)(appIsDark ? 0x0A : 0x06)),
            InactiveBackground: transparent);
    }
}
