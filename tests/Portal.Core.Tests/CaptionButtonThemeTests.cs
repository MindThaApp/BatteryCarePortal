using Portal.Core.Theming;
using Xunit;

namespace Portal.Core.Tests;

/// <summary>
/// The title bar is drawn by Windows in the Windows app theme; the caption glyphs sit on it, so they follow the bar, not
/// the app's own theme, in every mix (app Light + Windows Dark, app Dark + Windows Light) and after a live switch.
/// </summary>
public sealed class CaptionButtonThemeTests
{
    private static uint Rgb(Argb c) => (uint)(c.R << 16 | c.G << 8 | c.B);

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Glyphs_are_legible_on_the_bar_in_every_theme_mix(bool windowsIsDark, bool appIsDark)
    {
        TitleBarButtonColors colors = TitleBarTheme.ForBar(windowsIsDark, appIsDark, highContrast: false)!;
        uint bar = TitleBarTheme.BarBackground(windowsIsDark);

        Assert.True(PixelContrast.Ratio(Rgb(colors.Foreground), bar) >= PixelContrast.TextMinimum);
        Assert.True(PixelContrast.Ratio(Rgb(colors.HoverForeground), bar) >= PixelContrast.TextMinimum);
        Assert.True(PixelContrast.Ratio(Rgb(colors.PressedForeground), bar) >= PixelContrast.TextMinimum);
    }

    [Fact]
    public void A_live_windows_switch_changes_the_glyphs_and_the_app_theme_alone_does_not()
    {
        Argb lightBar = TitleBarTheme.ForBar(windowsIsDark: false, appIsDark: true, highContrast: false)!.Foreground;
        Argb darkBar = TitleBarTheme.ForBar(windowsIsDark: true, appIsDark: true, highContrast: false)!.Foreground;
        Argb darkBarLightApp = TitleBarTheme.ForBar(windowsIsDark: true, appIsDark: false, highContrast: false)!.Foreground;

        Assert.NotEqual(lightBar, darkBar);
        Assert.Equal(darkBar, darkBarLightApp);
    }

    [Fact]
    public void High_contrast_keeps_the_system_colours() =>
        Assert.Null(TitleBarTheme.ForBar(windowsIsDark: true, appIsDark: false, highContrast: true));

    [Fact]
    public void The_caption_colours_are_applied_from_the_windows_theme_and_the_backdrop_is_not_replaced_on_a_theme_change()
    {
        string source = File.ReadAllText(Path.Combine(FindRepoRoot(), "src", "BatteryCarePortal.App", "AppAppearance.cs"));
        Assert.Contains("TitleBarTheme.ForBar(", source, StringComparison.Ordinal);
        Assert.Contains("ColorValuesChanged", source, StringComparison.Ordinal);
        int start = source.IndexOf("private static void OnThemeChanged", StringComparison.Ordinal);
        int end = source.IndexOf("\n    }", start, StringComparison.Ordinal);
        Assert.DoesNotContain("SystemBackdrop", source[start..end], StringComparison.Ordinal);
        Assert.DoesNotContain("ApplyMaterial", source[start..end], StringComparison.Ordinal);
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "src", "BatteryCarePortal.App"))) return dir.FullName;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Repository root not found.");
    }
}
