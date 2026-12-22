using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Portal.Core.Theming;
using Windows.UI;

namespace BatteryCarePortal;

/// <summary>
/// The app's own accent brushes for Light and Dark, in one resource dictionary that lies over the Fluent ones. It is made
/// once, before the first window. A change of accent sets the colour of these brushes, so everything that uses them changes
/// at once. The framework's dictionaries are never read or changed. There is no high contrast part: for high contrast and
/// for the Windows accent the dictionary is taken out, so the system colours show.
/// </summary>
internal sealed class AppAccent
{
    // ControlStrokeColorDefault of the Fluent themes: the thin border on the other sides of a focused text box.
    private static readonly Color DarkStroke = Color.FromArgb(0x12, 0xFF, 0xFF, 0xFF);
    private static readonly Color LightStroke = Color.FromArgb(0x0F, 0x00, 0x00, 0x00);

    private sealed class ThemeBrushes
    {
        public readonly ResourceDictionary Dictionary = new();
        public readonly Dictionary<string, SolidColorBrush> Solid = new(StringComparer.Ordinal);
        public readonly GradientStop FocusLine = new() { Offset = 1 };
    }

    private readonly ThemeBrushes _dark = Build(dark: true);
    private readonly ThemeBrushes _light = Build(dark: false);
    private readonly ResourceDictionary _dictionary = new();
    private bool _shown;

    public AppAccent()
    {
        _dictionary.ThemeDictionaries["Dark"] = _dark.Dictionary;
        _dictionary.ThemeDictionaries["Light"] = _light.Dictionary;
    }

    /// <summary>True while the dictionary lies over the Fluent brushes.</summary>
    public bool Shown => _shown;

    /// <summary>Fills the brushes of both themes for a preset, and adds or takes out the dictionary. Returns true when it was added or taken out.</summary>
    public bool Apply(AccentChoice choice, bool highContrast)
    {
        if (AccentShades.For(choice, dark: true) is { } dark) Fill(_dark, dark, dark: true);
        if (AccentShades.For(choice, dark: false) is { } light) Fill(_light, light, dark: false);

        bool show = AccentShades.UsesAppDictionary(choice, highContrast);
        if (show == _shown) return false;
        IList<ResourceDictionary> merged = Application.Current.Resources.MergedDictionaries;
        if (show) merged.Add(_dictionary);
        else merged.Remove(_dictionary);
        _shown = show;
        return true;
    }

    private static ThemeBrushes Build(bool dark)
    {
        var theme = new ThemeBrushes();
        foreach (AccentBrush brush in AccentBrushTable.Brushes)
            theme.Solid[brush.Key] = new SolidColorBrush { Opacity = dark ? brush.DarkOpacity : brush.LightOpacity };
        theme.Solid[AccentBrushTable.OnAccent] = new SolidColorBrush();
        foreach ((string key, SolidColorBrush brush) in theme.Solid) AddWithAliases(theme.Dictionary, key, brush);

        // The line under a focused text box: the accent at the bottom, the usual thin border on the other sides.
        var border = new LinearGradientBrush
        {
            MappingMode = BrushMappingMode.Absolute,
            StartPoint = new Windows.Foundation.Point(0, 0),
            EndPoint = new Windows.Foundation.Point(0, 2),
            RelativeTransform = new ScaleTransform { ScaleY = -1, CenterY = 0.5 },
        };
        border.GradientStops.Add(theme.FocusLine);
        border.GradientStops.Add(new GradientStop { Offset = 1, Color = dark ? DarkStroke : LightStroke });
        AddWithAliases(theme.Dictionary, AccentBrushTable.FocusedTextBorder, border);
        return theme;
    }

    private static void AddWithAliases(ResourceDictionary own, string key, Brush brush)
    {
        own[key] = brush;
        if (!AccentBrushTable.Aliases.TryGetValue(key, out string[]? aliases)) return;
        foreach (string alias in aliases) own[alias] = brush;
    }

    private static void Fill(ThemeBrushes theme, AccentShades shades, bool dark)
    {
        foreach (AccentBrush brush in AccentBrushTable.Brushes)
            theme.Solid[brush.Key].Color = Opaque(shades[dark ? brush.Dark : brush.Light]);
        theme.Solid[AccentBrushTable.OnAccent].Color = Opaque(shades.OnAccent);
        theme.FocusLine.Color = Opaque(shades[AccentShades.Fill(dark)]);
        foreach (AccentShade shade in Enum.GetValues<AccentShade>())
            theme.Dictionary[shade == AccentShade.Accent ? "SystemAccentColor" : "SystemAccentColor" + shade] = Opaque(shades[shade]);
    }

    private static Color Opaque(Rgb c) => Color.FromArgb(255, c.R, c.G, c.B);
}
