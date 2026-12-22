namespace Portal.Core.Theming;

/// <summary>
/// The colours the accent brushes of one theme take for a preset accent: every shade, and the ink on an accent fill. A preset
/// has one readable colour per theme (<see cref="AccentPalette.Resolve"/>), so every shade takes it. The Windows accent has
/// no shades here: the app's accent dictionary is then left out and the system colours apply.
/// </summary>
public sealed class AccentShades
{
    private readonly Rgb _color;

    private AccentShades(Rgb color)
    {
        _color = color;
        OnAccent = ColorMath.ChooseOnAccent(color);
    }

    /// <summary>Black or white, whichever reads better on the accent fill.</summary>
    public Rgb OnAccent { get; }

    public Rgb this[AccentShade shade] => _color;

    /// <summary>The shade behind AccentFillColorDefaultBrush.</summary>
    public static AccentShade Fill(bool dark) => dark ? AccentShade.Light2 : AccentShade.Dark1;

    /// <summary>The shade behind AccentTextFillColorPrimaryBrush.</summary>
    public static AccentShade Text(bool dark) => dark ? AccentShade.Light3 : AccentShade.Dark2;

    /// <summary>The shades of a preset in one theme, or null for the Windows accent.</summary>
    public static AccentShades? For(AccentChoice choice, bool dark) =>
        AccentPalette.Resolve(choice, dark) is Rgb color ? new AccentShades(color) : null;

    /// <summary>True when the app's own accent dictionary lies over the Fluent brushes: a preset, outside high contrast.</summary>
    public static bool UsesAppDictionary(AccentChoice choice, bool highContrast) => !highContrast && AccentPalette.Base(choice) is not null;
}
