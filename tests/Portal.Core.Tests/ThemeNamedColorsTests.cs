using System.Text.RegularExpressions;
using Portal.Core.Theming;
using Xunit;

namespace Portal.Core.Tests;

/// <summary>
/// Code-built UI takes named colours the app owns, for the element's own theme. The framework's theme dictionaries are
/// never searched (they answer with the Windows theme, so text became unreadable when the app theme differed from it).
/// </summary>
public sealed class ThemeNamedColorsTests
{
    private static readonly HighContrastColors Hc = new(new Argb(0xFF, 0xFF, 0xFF, 0x00), new Argb(0xFF, 0x00, 0x00, 0x00), new Argb(0xFF, 0x1A, 0xEB, 0xFF));
    private static readonly Argb WindowsLightAccent = new(0xFF, 0x00, 0x5F, 0xB8);
    private static readonly Argb WindowsDarkAccent = new(0xFF, 0x4C, 0xC2, 0xFF);
    private static readonly Rgb LightPage = new(0xF3, 0xF3, 0xF3);
    private static readonly Rgb DarkPage = new(0x20, 0x20, 0x20);

    public static TheoryData<string> AppKeys() => new()
    {
        "TextPrimaryBrush", "TextSecondaryBrush", "TextTertiaryBrush", "CardSurfaceBrush", "StatusOkBrush", "StatusWarnBrush",
        "AccentBrush", "AccentTextBrush", "TextFillColorPrimaryBrush", "TextFillColorSecondaryBrush", "CardBackgroundFillColorDefaultBrush",
        "CardStrokeColorDefaultBrush", "ControlStrongStrokeColorDefaultBrush", "ControlStrokeColorDefaultBrush", "SystemFillColorCautionBrush",
        "SystemFillColorCautionBackgroundBrush", "SystemFillColorCriticalBrush", "SystemFillColorSuccessBrush", "AccentFillColorDefaultBrush",
    };

    [Theory]
    [MemberData(nameof(AppKeys))]
    public void Every_named_colour_resolves_in_every_theme(string key)
    {
        foreach (EffectiveThemeKind theme in Enum.GetValues<EffectiveThemeKind>())
            Assert.True(ThemeBrushPolicy.TryResolveNamed(key, theme, Hc, WindowsLightAccent, out _), $"{key} in {theme}");
    }

    [Theory]
    [InlineData("TextFillColorPrimaryBrush")]
    [InlineData("TextFillColorSecondaryBrush")]
    [InlineData("TextPrimaryBrush")]
    [InlineData("TextSecondaryBrush")]
    public void App_dark_over_windows_light_gives_light_text(string key)
    {
        // The window's element theme is Dark while Windows (and Application.RequestedTheme) is Light.
        EffectiveThemeKind theme = ThemeBrushPolicy.ResolveEffectiveTheme(false, ThemeElementKind.Dark, appIsDark: true);
        Assert.Equal(EffectiveThemeKind.Dark, theme);
        Assert.True(ThemeBrushPolicy.TryResolveNamed(key, theme, Hc, WindowsDarkAccent, out Argb text));
        Assert.True(ColorMath.ContrastRatio(ColorMath.Composite(text, DarkPage), DarkPage) >= ColorMath.AaTextRatio, key);
    }

    [Theory]
    [InlineData("TextFillColorPrimaryBrush")]
    [InlineData("TextFillColorSecondaryBrush")]
    [InlineData("TextPrimaryBrush")]
    [InlineData("TextSecondaryBrush")]
    public void App_light_over_windows_dark_gives_dark_text(string key)
    {
        EffectiveThemeKind theme = ThemeBrushPolicy.ResolveEffectiveTheme(false, ThemeElementKind.Light, appIsDark: false);
        Assert.Equal(EffectiveThemeKind.Light, theme);
        Assert.True(ThemeBrushPolicy.TryResolveNamed(key, theme, Hc, WindowsLightAccent, out Argb text));
        Assert.True(ColorMath.ContrastRatio(ColorMath.Composite(text, LightPage), LightPage) >= ColorMath.AaTextRatio, key);
    }

    [Fact]
    public void High_contrast_uses_the_system_colours()
    {
        Assert.True(ThemeBrushPolicy.TryResolveNamed("TextPrimaryBrush", EffectiveThemeKind.HighContrast, Hc, WindowsLightAccent, out Argb text));
        Assert.Equal(Hc.Foreground, text);
        Assert.True(ThemeBrushPolicy.TryResolveNamed("CardSurfaceBrush", EffectiveThemeKind.HighContrast, Hc, WindowsLightAccent, out Argb card));
        Assert.Equal(Hc.Background, card);
        Assert.True(ThemeBrushPolicy.TryResolveNamed("AccentBrush", EffectiveThemeKind.HighContrast, Hc, WindowsLightAccent, out Argb accent));
        Assert.Equal(Hc.Highlight, accent);
    }

    [Fact]
    public void The_accent_follows_the_app_choice_per_theme()
    {
        foreach (EffectiveThemeKind theme in new[] { EffectiveThemeKind.Light, EffectiveThemeKind.Dark })
        {
            bool dark = theme == EffectiveThemeKind.Dark;
            Rgb orange = AccentPalette.Resolve(AccentChoice.Orange, dark)!.Value;
            Assert.Equal(Argb.From(orange), ThemeBrushPolicy.AccentColor(AccentChoice.Orange, theme, Hc, WindowsLightAccent, WindowsDarkAccent));
            Assert.Equal(dark ? WindowsDarkAccent : WindowsLightAccent, ThemeBrushPolicy.AccentColor(AccentChoice.Windows, theme, Hc, WindowsLightAccent, WindowsDarkAccent));
        }
        Assert.Equal(Hc.Highlight, ThemeBrushPolicy.AccentColor(AccentChoice.Orange, EffectiveThemeKind.HighContrast, Hc, WindowsLightAccent, WindowsDarkAccent));
    }

    [Fact]
    public void Code_built_brushes_never_search_the_framework_dictionaries()
    {
        string root = ChargingPageRecoveryActionsTests.RepoRoot();
        foreach (string file in new[]
                 {
                     Path.Combine(root, "src", "BatteryCarePortal.App", "Controls", "ThemeResources.cs"),
                     Path.Combine(root, "src", "Portal.Core.UI", "ThemeBrushes.cs"),
                 })
        {
            string source = File.ReadAllText(file);
            Assert.DoesNotContain("ThemeDictionaries", source, StringComparison.Ordinal);
            Assert.DoesNotContain("MergedDictionaries", source, StringComparison.Ordinal);
            Assert.DoesNotContain("Application.Current.Resources", source, StringComparison.Ordinal);
            Assert.DoesNotContain("Application.Current.RequestedTheme", source, StringComparison.Ordinal);
            Assert.Contains("ThemeBrushPolicy.TryResolveNamed(", source, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Xaml_marks_never_use_the_accent_fill_that_is_the_window_colour_in_high_contrast()
    {
        // In high contrast WinUI's AccentFillColorDefaultBrush is the window colour: a selected mark drawn with it vanishes.
        string root = ChargingPageRecoveryActionsTests.RepoRoot();
        foreach (string file in Directory.EnumerateFiles(Path.Combine(root, "src"), "*.xaml", SearchOption.AllDirectories)
                     .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                                 && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar, StringComparison.Ordinal)))
        {
            string text = File.ReadAllText(file);
            Assert.DoesNotContain("{ThemeResource AccentFillColorDefaultBrush}", text, StringComparison.Ordinal);
            if (!text.Contains("BcpAccentMarkBrush", StringComparison.Ordinal)) continue;
            Match hc = Regex.Match(text, "<ResourceDictionary x:Key=\"HighContrast\">(.*?)</ResourceDictionary>", RegexOptions.Singleline);
            Assert.True(hc.Success, file + " has no high contrast colour for BcpAccentMarkBrush");
            Assert.Contains("BcpAccentMarkBrush\" Color=\"{ThemeResource SystemColorHighlightColor}\"", hc.Groups[1].Value, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Nothing_sets_the_application_theme_from_the_app_setting()
    {
        string root = ChargingPageRecoveryActionsTests.RepoRoot();
        foreach (string file in Directory.EnumerateFiles(Path.Combine(root, "src"), "*.*", SearchOption.AllDirectories)
                     .Where(f => (f.EndsWith(".cs", StringComparison.Ordinal) || f.EndsWith(".xaml", StringComparison.Ordinal))
                                 && !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                                 && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar, StringComparison.Ordinal)))
        {
            string text = File.ReadAllText(file);
            Assert.False(Regex.IsMatch(text, @"(Application\.Current|App\.Current|this)\.RequestedTheme\s*=[^=]"), file);
            if (file.EndsWith("App.xaml", StringComparison.Ordinal)) Assert.DoesNotContain("RequestedTheme", text, StringComparison.Ordinal);
        }
    }
}
