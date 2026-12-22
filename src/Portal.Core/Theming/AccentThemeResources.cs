namespace Portal.Core.Theming;

/// <summary>One accent resource: its key, colour and opacity, and whether WinUI looks it up as a brush or a colour.</summary>
public sealed record AccentResourceValue(string Key, Rgb Color, double Opacity, bool IsBrush);

/// <summary>The accent resources for the app's Light and Dark theme dictionaries; empty for the Windows accent or high contrast.</summary>
public sealed record AccentThemePlan(IReadOnlyList<AccentResourceValue> Light, IReadOnlyList<AccentResourceValue> Dark)
{
    public static AccentThemePlan Empty { get; } = new(Array.Empty<AccentResourceValue>(), Array.Empty<AccentResourceValue>());

    public bool IsEmpty => Light.Count == 0 && Dark.Count == 0;

    public IReadOnlyList<AccentResourceValue> For(string theme) => theme == AccentThemeResources.DarkTheme ? Dark : Light;
}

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

/// <summary>
/// The custom accent, written into the app's own "Light" and "Dark" theme dictionaries with each theme's colours. A value
/// at the top level of the app resources loses to WinUI's per-theme entries whenever the app theme differs from the Windows
/// theme; a theme dictionary of the app wins in both. Nothing is written at the top level, and nothing in high contrast,
/// where the system colours stay. Only the fixed keys listed here are ever looked up or removed.
/// </summary>
public static class AccentThemeResources
{
    public const string LightTheme = "Light";
    public const string DarkTheme = "Dark";

    /// <summary>The only theme dictionaries written. High contrast is never one of them.</summary>
    public static IReadOnlyList<string> WrittenThemes { get; } = [LightTheme, DarkTheme];

    /// <summary>Every key this class owns, in both theme dictionaries.</summary>
    public static IReadOnlyList<string> Keys { get; } =
    [
        "SystemAccentColor", "SystemAccentColorLight1", "SystemAccentColorLight2", "SystemAccentColorLight3",
        "SystemAccentColorDark1", "SystemAccentColorDark2", "SystemAccentColorDark3", "AccentFillColorDefault",
        "AccentFillColorDefaultBrush", "AccentFillColorSecondaryBrush", "AccentFillColorTertiaryBrush",
        "AccentFillColorSelectedTextBackgroundBrush", "SystemControlHighlightAccentBrush",
        "AccentTextFillColorPrimaryBrush", "AccentTextFillColorSecondaryBrush", "AccentTextFillColorTertiaryBrush",
        "TextOnAccentFillColorPrimaryBrush", "TextOnAccentFillColorSelectedTextBrush",
    ];

    public static AccentThemePlan Plan(AccentChoice choice, bool highContrast)
    {
        if (highContrast) return AccentThemePlan.Empty;
        if (AccentPalette.Resolve(choice, darkTheme: false) is not Rgb light || AccentPalette.Resolve(choice, darkTheme: true) is not Rgb dark)
            return AccentThemePlan.Empty;
        return new AccentThemePlan(Values(light), Values(dark));
    }

    private static IReadOnlyList<AccentResourceValue> Values(Rgb accent)
    {
        Rgb on = ColorMath.ChooseOnAccent(accent);
        Rgb Tint(double amount) => ColorMath.Mix(accent, amount > 0 ? Rgb.White : Rgb.Black, Math.Abs(amount));
        static AccentResourceValue Color(string key, Rgb c) => new(key, c, 1, IsBrush: false);
        static AccentResourceValue Brush(string key, Rgb c, double opacity = 1) => new(key, c, opacity, IsBrush: true);
        return
        [
            Color("SystemAccentColor", accent),
            Color("SystemAccentColorLight1", Tint(0.15)),
            Color("SystemAccentColorLight2", Tint(0.30)),
            Color("SystemAccentColorLight3", Tint(0.45)),
            Color("SystemAccentColorDark1", Tint(-0.15)),
            Color("SystemAccentColorDark2", Tint(-0.30)),
            Color("SystemAccentColorDark3", Tint(-0.45)),
            Color("AccentFillColorDefault", accent),
            Brush("AccentFillColorDefaultBrush", accent),
            Brush("AccentFillColorSecondaryBrush", accent, 0.9),
            Brush("AccentFillColorTertiaryBrush", accent, 0.8),
            Brush("AccentFillColorSelectedTextBackgroundBrush", accent),
            Brush("SystemControlHighlightAccentBrush", accent),
            Brush("AccentTextFillColorPrimaryBrush", accent),
            Brush("AccentTextFillColorSecondaryBrush", accent),
            Brush("AccentTextFillColorTertiaryBrush", accent, 0.8),
            Brush("TextOnAccentFillColorPrimaryBrush", on),
            Brush("TextOnAccentFillColorSelectedTextBrush", on),
        ];
    }

    /// <summary>
    /// Writes <paramref name="plan"/>: removes this class's keys from the top level (left by older versions) and from the
    /// app's Light and Dark theme dictionaries, then adds the plan's values there. A theme dictionary is created only when
    /// there is something to write. Other entries and the high-contrast dictionary are never touched.
    /// </summary>
    public static void Write(AccentThemePlan plan, IDictionary<object, object> topLevel, IDictionary<object, object> themeDictionaries,
        Func<IDictionary<object, object>> newThemeDictionary, Func<AccentResourceValue, object> createValue)
    {
        ArgumentNullException.ThrowIfNull(plan);
        foreach (string key in Keys) topLevel.Remove(key);
        foreach (string theme in WrittenThemes)
        {
            IDictionary<object, object>? dictionary =
                themeDictionaries.TryGetValue(theme, out object? existing) ? existing as IDictionary<object, object> : null;
            if (dictionary is null)
            {
                if (plan.IsEmpty) continue;
                dictionary = newThemeDictionary();
                themeDictionaries[theme] = dictionary;
            }
            foreach (string key in Keys) dictionary.Remove(key);
            foreach (AccentResourceValue value in plan.For(theme)) dictionary[value.Key] = createValue(value);
        }
    }

    /// <summary>Caption button colours that follow the app's theme (not the Windows theme), or null in high contrast.</summary>
    public static TitleBarButtonColors? TitleBarColors(bool appIsDark, bool highContrast)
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
