using Portal.Core.Theming;
using Xunit;

namespace Portal.Core.Tests;

/// <summary>
/// The custom accent is written into the app's own Light and Dark theme dictionaries, each with that theme's colours, so
/// it wins over the per-theme WinUI entries in every theme combination (app theme different from the Windows theme too).
/// Nothing goes to the top level, and nothing at all in high contrast.
/// </summary>
public sealed class AccentThemeResourcesTests
{
    private sealed record Written(AccentResourceValue Value);

    private static (Dictionary<object, object> Top, Dictionary<object, object> Themes) Apply(AccentChoice choice, bool highContrast,
        Dictionary<object, object>? top = null, Dictionary<object, object>? themes = null)
    {
        top ??= new Dictionary<object, object>();
        themes ??= new Dictionary<object, object>();
        AccentThemeResources.Write(AccentThemeResources.Plan(choice, highContrast), top, themes,
            () => new Dictionary<object, object>(), v => new Written(v));
        return (top, themes);
    }

    private static AccentResourceValue Get(Dictionary<object, object> themes, string theme, string key) =>
        Assert.IsType<Written>(((IDictionary<object, object>)themes[theme])[key]).Value;

    public static TheoryData<AccentChoice> Presets() => new() { AccentChoice.Blue, AccentChoice.Teal, AccentChoice.Green, AccentChoice.Purple, AccentChoice.Orange };

    [Theory]
    [MemberData(nameof(Presets))]
    public void Light_dictionary_gets_the_light_colours_and_dark_dictionary_the_dark_colours(AccentChoice choice)
    {
        (Dictionary<object, object> top, Dictionary<object, object> themes) = Apply(choice, highContrast: false);

        Rgb light = AccentPalette.Resolve(choice, darkTheme: false)!.Value;
        Rgb dark = AccentPalette.Resolve(choice, darkTheme: true)!.Value;
        foreach (string key in new[] { "SystemAccentColor", "AccentFillColorDefaultBrush", "SystemControlHighlightAccentBrush", "AccentTextFillColorPrimaryBrush" })
        {
            Assert.Equal(light, Get(themes, "Light", key).Color);
            Assert.Equal(dark, Get(themes, "Dark", key).Color);
        }
        Assert.Equal(ColorMath.ChooseOnAccent(light), Get(themes, "Light", "TextOnAccentFillColorPrimaryBrush").Color);
        Assert.Equal(ColorMath.ChooseOnAccent(dark), Get(themes, "Dark", "TextOnAccentFillColorPrimaryBrush").Color);
        Assert.True(Get(themes, "Light", "AccentFillColorDefaultBrush").IsBrush);
        Assert.False(Get(themes, "Light", "SystemAccentColor").IsBrush);

        // Every owned key, in both themes, and nothing at the top level.
        foreach (string key in AccentThemeResources.Keys)
        {
            Assert.False(top.ContainsKey(key));
            Assert.True(((IDictionary<object, object>)themes["Light"]).ContainsKey(key), $"Light misses {key}");
            Assert.True(((IDictionary<object, object>)themes["Dark"]).ContainsKey(key), $"Dark misses {key}");
        }
        Assert.Empty(top);
    }

    [Fact]
    public void Orange_and_purple_differ_between_the_light_and_dark_dictionaries()
    {
        foreach (AccentChoice choice in new[] { AccentChoice.Orange, AccentChoice.Purple })
        {
            (_, Dictionary<object, object> themes) = Apply(choice, false);
            Assert.NotEqual(Get(themes, "Light", "AccentFillColorDefaultBrush").Color, Get(themes, "Dark", "AccentFillColorDefaultBrush").Color);
        }
    }

    [Theory]
    [MemberData(nameof(Presets))]
    public void High_contrast_writes_nothing_and_removes_earlier_overrides(AccentChoice choice)
    {
        (Dictionary<object, object> top, Dictionary<object, object> themes) = Apply(choice, highContrast: false);
        Apply(choice, highContrast: true, top, themes);

        Assert.Empty(top);
        foreach (string theme in new[] { "Light", "Dark" })
            foreach (string key in AccentThemeResources.Keys)
                Assert.False(((IDictionary<object, object>)themes[theme]).ContainsKey(key));
        Assert.False(themes.ContainsKey("HighContrast"));
    }

    [Fact]
    public void High_contrast_from_the_start_creates_no_dictionaries()
    {
        (Dictionary<object, object> top, Dictionary<object, object> themes) = Apply(AccentChoice.Orange, highContrast: true);
        Assert.Empty(top);
        Assert.Empty(themes);
        Assert.True(AccentThemeResources.Plan(AccentChoice.Orange, highContrast: true).IsEmpty);
    }

    [Fact]
    public void The_windows_accent_writes_nothing_and_clears_a_preset()
    {
        (Dictionary<object, object> top, Dictionary<object, object> themes) = Apply(AccentChoice.Orange, false);
        Apply(AccentChoice.Windows, false, top, themes);
        foreach (string theme in new[] { "Light", "Dark" })
            Assert.Empty((IDictionary<object, object>)themes[theme]);
        Assert.Empty(top);
    }

    [Fact]
    public void Leftover_top_level_overrides_from_an_older_version_are_removed_and_other_entries_kept()
    {
        var top = new Dictionary<object, object> { ["SystemAccentColor"] = "old", ["AccentFillColorDefaultBrush"] = "old", ["BcpCardRadius"] = 8 };
        var themes = new Dictionary<object, object>
        {
            ["Light"] = new Dictionary<object, object> { ["AppPageBrush"] = "mine" },
            ["HighContrast"] = new Dictionary<object, object> { ["AppPageBrush"] = "system" },
        };
        Apply(AccentChoice.Green, false, top, themes);

        Assert.Equal(new object[] { "BcpCardRadius" }, top.Keys.ToArray());
        Assert.Equal("mine", ((IDictionary<object, object>)themes["Light"])["AppPageBrush"]);
        // The high-contrast dictionary is never written.
        Assert.Single((IDictionary<object, object>)themes["HighContrast"]);
    }

    [Fact]
    public void Only_the_light_and_dark_themes_are_written()
    {
        Assert.Equal(new[] { "Light", "Dark" }, AccentThemeResources.WrittenThemes);
    }

    // ---- title bar caption buttons follow the app theme ----------------------------------------------------------------

    [Fact]
    public void Title_bar_buttons_follow_the_app_theme_and_stay_readable()
    {
        TitleBarButtonColors dark = AccentThemeResources.TitleBarColors(appIsDark: true, highContrast: false)!;
        TitleBarButtonColors light = AccentThemeResources.TitleBarColors(appIsDark: false, highContrast: false)!;

        // Light glyphs on the dark app, dark glyphs on the light app, whatever Windows uses.
        Assert.True(Luminance(dark.Foreground) > 0.8);
        Assert.True(Luminance(light.Foreground) < 0.2);
        Assert.Equal(255, dark.Foreground.A);
        Assert.Equal(255, light.Foreground.A);
        Assert.True(Luminance(dark.HoverForeground) > 0.8 && Luminance(light.HoverForeground) < 0.2);
        Assert.True(Luminance(dark.PressedForeground) > 0.8 && Luminance(light.PressedForeground) < 0.2);
        // The caption background stays the window's (transparent); hover and press add a faint tint of the glyph colour.
        Assert.Equal(0, dark.Background.A);
        Assert.Equal(0, light.Background.A);
        Assert.InRange(dark.HoverBackground.A, 1, 64);
        Assert.InRange(light.HoverBackground.A, 1, 64);
        Assert.True(dark.InactiveForeground.A is > 0 and < 255);
    }

    [Fact]
    public void High_contrast_leaves_the_title_bar_to_the_system()
    {
        Assert.Null(AccentThemeResources.TitleBarColors(appIsDark: true, highContrast: true));
        Assert.Null(AccentThemeResources.TitleBarColors(appIsDark: false, highContrast: true));
    }

    [Fact]
    public void Every_window_with_a_title_bar_gets_the_app_theme_colours()
    {
        string source = File.ReadAllText(Path.Combine(ChargingPageRecoveryActionsTests.RepoRoot(), "src", "BatteryCarePortal.App", "AppAppearance.cs"));
        Assert.Contains("AccentThemeResources.TitleBarColors(", source, StringComparison.Ordinal);
        // The main window and every extra window (welcome, What's new) take them on each apply.
        int apply = source.IndexOf("private static void Apply(AppearanceSettings settings, bool refresh)", StringComparison.Ordinal);
        int applyExtra = source.IndexOf("private static void ApplyExtra(", StringComparison.Ordinal);
        Assert.True(apply >= 0 && applyExtra >= 0);
        Assert.Contains("ApplyTitleBar(_window", source[apply..source.IndexOf("\n    }", apply, StringComparison.Ordinal)], StringComparison.Ordinal);
        Assert.Contains("ApplyTitleBar(window", source[applyExtra..source.IndexOf("\n    }", applyExtra, StringComparison.Ordinal)], StringComparison.Ordinal);
    }

    private static double Luminance(Argb c) => (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255.0;

    [Fact]
    public void The_app_writes_the_accent_only_through_the_theme_dictionaries()
    {
        string source = File.ReadAllText(Path.Combine(ChargingPageRecoveryActionsTests.RepoRoot(), "src", "BatteryCarePortal.App", "AppAppearance.cs"));
        Assert.Contains("AccentThemeResources.Write(", source, StringComparison.Ordinal);
        Assert.DoesNotContain("resources[\"SystemAccentColor\"]", source, StringComparison.Ordinal);
        Assert.DoesNotContain("resources[\"AccentFillColorDefaultBrush\"]", source, StringComparison.Ordinal);
        // WinUI's own theme dictionaries are never enumerated.
        Assert.DoesNotContain("ThemeDictionaries)", source, StringComparison.Ordinal);
        Assert.DoesNotContain("foreach (KeyValuePair<object, object>", source, StringComparison.Ordinal);
    }
}
