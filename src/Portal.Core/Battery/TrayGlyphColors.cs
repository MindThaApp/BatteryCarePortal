using Portal.Core.Theming;

namespace Portal.Core.Battery;

/// <summary>The colours of the tray battery: its outline, the level inside, and the tick at the charge limit.</summary>
public readonly record struct TrayGlyphColors(Rgb Outline, Rgb Level, Rgb Limit)
{
    /// <param name="lightTaskbar">The taskbar is light, so the outline is dark.</param>
    /// <param name="highContrastText">The text colour of the contrast theme that is on; null when none is.</param>
    public static TrayGlyphColors For(bool lightTaskbar, Rgb? highContrastText)
    {
        // The taskbar takes the contrast theme's colours too, whatever its light or dark setting says.
        if (highContrastText is { } text) return new TrayGlyphColors(text, text, text);
        // The limit has the outline's colour: amber was hard to see on the green and on a light taskbar.
        return lightTaskbar
            ? new TrayGlyphColors(new Rgb(32, 32, 32), new Rgb(0x1A, 0x7F, 0x37), new Rgb(32, 32, 32))
            : new TrayGlyphColors(Rgb.White, new Rgb(0x22, 0x98, 0x5F), Rgb.White);
    }
}
