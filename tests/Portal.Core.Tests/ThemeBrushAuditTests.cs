using Portal.Core.Theming;
using Xunit;

namespace Portal.Core.Tests;

public sealed class ThemeBrushAuditTests
{
    private static readonly HighContrastColors SampleHighContrast = new(
        Foreground: new Argb(0xFF, 0xFF, 0xFF, 0x00),
        Background: new Argb(0xFF, 0x00, 0x00, 0x00),
        Highlight: new Argb(0xFF, 0x1A, 0xEB, 0xFF));

    [Theory]
    [InlineData(false, ThemeElementKind.Light, false, EffectiveThemeKind.Light)]
    [InlineData(false, ThemeElementKind.Dark, true, EffectiveThemeKind.Dark)]
    [InlineData(false, ThemeElementKind.Default, false, EffectiveThemeKind.Light)]
    [InlineData(false, ThemeElementKind.Default, true, EffectiveThemeKind.Dark)]
    [InlineData(false, ThemeElementKind.Dark, false, EffectiveThemeKind.Dark)]   // app-Dark / Windows-Light
    [InlineData(false, ThemeElementKind.Light, true, EffectiveThemeKind.Light)]   // app-Light / Windows-Dark
    [InlineData(true, ThemeElementKind.Light, false, EffectiveThemeKind.HighContrast)]
    [InlineData(true, ThemeElementKind.Dark, false, EffectiveThemeKind.HighContrast)]
    [InlineData(true, ThemeElementKind.Dark, true, EffectiveThemeKind.HighContrast)]
    public void ResolveEffectiveTheme_covers_Light_Dark_HighContrast_and_AppDark_WindowsLight(
        bool highContrast, ThemeElementKind elementTheme, bool appIsDark, EffectiveThemeKind expected)
    {
        Assert.Equal(expected, ThemeBrushPolicy.ResolveEffectiveTheme(highContrast, elementTheme, appIsDark));
    }

    [Fact]
    public void HighContrast_disables_plain_override_and_searches_HighContrast_dictionary()
    {
        Assert.False(ThemeBrushPolicy.AllowPlainResourceOverride(EffectiveThemeKind.HighContrast));
        Assert.True(ThemeBrushPolicy.AllowPlainResourceOverride(EffectiveThemeKind.Light));
        Assert.True(ThemeBrushPolicy.AllowPlainResourceOverride(EffectiveThemeKind.Dark));

        Assert.Equal(new[] { "HighContrast" }, ThemeBrushPolicy.DictionarySearchOrder(EffectiveThemeKind.HighContrast));
        Assert.Equal(new[] { "Light" }, ThemeBrushPolicy.DictionarySearchOrder(EffectiveThemeKind.Light));
        Assert.Equal(new[] { "Dark", "Default" }, ThemeBrushPolicy.DictionarySearchOrder(EffectiveThemeKind.Dark));
    }

    [Fact]
    public void ReResolveFlipTarget_always_picks_opposite_of_current_darkness()
    {
        Assert.Equal(ThemeElementKind.Light, ThemeBrushPolicy.ReResolveFlipTarget(isDark: true));
        Assert.Equal(ThemeElementKind.Dark, ThemeBrushPolicy.ReResolveFlipTarget(isDark: false));
    }

    [Theory]
    [InlineData("TextFillColorPrimaryBrush")]
    [InlineData("TextFillColorSecondaryBrush")]
    [InlineData("ControlStrongStrokeColorDefaultBrush")]
    [InlineData("ControlStrokeColorDefaultBrush")]
    [InlineData("CardBackgroundFillColorDefaultBrush")]
    [InlineData("CardStrokeColorDefaultBrush")]
    [InlineData("SystemFillColorCriticalBrush")]
    [InlineData("SystemFillColorSuccessBrush")]
    [InlineData("SystemFillColorCautionBrush")]
    [InlineData("SystemFillColorCautionBackgroundBrush")]
    public void Known_brushes_resolve_distinct_Light_Dark_and_HighContrast_colors(string key)
    {
        EffectiveThemeKind appDarkWindowsLight = ThemeBrushPolicy.ResolveEffectiveTheme(false, ThemeElementKind.Dark, appIsDark: false);
        EffectiveThemeKind appLight = ThemeBrushPolicy.ResolveEffectiveTheme(false, ThemeElementKind.Light, appIsDark: false);
        EffectiveThemeKind hc = ThemeBrushPolicy.ResolveEffectiveTheme(true, ThemeElementKind.Dark, appIsDark: false);

        Assert.True(ThemeBrushPolicy.TryResolveKnownColor(key, appLight, SampleHighContrast, out Argb lightColor));
        Assert.True(ThemeBrushPolicy.TryResolveKnownColor(key, appDarkWindowsLight, SampleHighContrast, out Argb darkColor));
        Assert.True(ThemeBrushPolicy.TryResolveKnownColor(key, hc, SampleHighContrast, out Argb hcColor));

        Assert.NotEqual(lightColor, darkColor);
        Assert.NotEqual(lightColor, hcColor);
        Assert.NotEqual(darkColor, hcColor);
    }

    [Fact]
    public void Accent_fallback_honours_Light_Dark_and_HighContrast_and_appDark_WindowsLight()
    {
        var lightAccent = new Argb(0xFF, 0x00, 0x5F, 0xB8);
        var darkAccent = new Argb(0xFF, 0x4C, 0xC2, 0xFF);

        EffectiveThemeKind appDarkWindowsLight = ThemeBrushPolicy.ResolveEffectiveTheme(false, ThemeElementKind.Dark, appIsDark: false);
        Assert.True(ThemeBrushPolicy.TryResolveAccentFallback("AccentFillColorDefaultBrush", appDarkWindowsLight, SampleHighContrast, lightAccent, darkAccent, out Argb resolvedDark));
        Assert.Equal(darkAccent, resolvedDark);

        EffectiveThemeKind light = ThemeBrushPolicy.ResolveEffectiveTheme(false, ThemeElementKind.Light, appIsDark: true);
        Assert.True(ThemeBrushPolicy.TryResolveAccentFallback("AccentFillColorDefaultBrush", light, SampleHighContrast, lightAccent, darkAccent, out Argb resolvedLight));
        Assert.Equal(lightAccent, resolvedLight);

        EffectiveThemeKind hc = ThemeBrushPolicy.ResolveEffectiveTheme(true, ThemeElementKind.Dark, appIsDark: false);
        Assert.True(ThemeBrushPolicy.TryResolveAccentFallback("AccentFillColorDefaultBrush", hc, SampleHighContrast, lightAccent, darkAccent, out Argb resolvedHc));
        Assert.Equal(SampleHighContrast.Highlight, resolvedHc);
    }

    [Fact]
    public void EmptyState_binds_foreground_brushes_via_ThemeResources()
    {
        string source = ReadAppFile("Controls", "EmptyState.cs");

        Assert.DoesNotContain("Application.Current.Resources", source, StringComparison.Ordinal);
        Assert.Contains("ThemeResources.Bind(", source, StringComparison.Ordinal);
        Assert.Equal(2, CountOccurrences(source, "ThemeResources.Bind("));
        Assert.Contains("\"TextFillColorSecondaryBrush\"", source, StringComparison.Ordinal);
    }

    [Fact]
    public void HistoryPage_binds_note_and_card_brushes_via_ThemeResources()
    {
        string source = ReadAppFile("Pages", "HistoryPage.xaml.cs");

        Assert.DoesNotContain("Application.Current.Resources[\"TextFillColorSecondaryBrush\"]", source, StringComparison.Ordinal);
        Assert.DoesNotContain("Application.Current.Resources[\"CardBackgroundFillColorDefaultBrush\"]", source, StringComparison.Ordinal);
        Assert.DoesNotContain("Application.Current.Resources[\"CardStrokeColorDefaultBrush\"]", source, StringComparison.Ordinal);
        Assert.Contains("ThemeResources.Bind(_note, TextBlock.ForegroundProperty, \"TextFillColorSecondaryBrush\")", source, StringComparison.Ordinal);
        Assert.Contains("ThemeResources.Bind(root, Border.BackgroundProperty, \"CardBackgroundFillColorDefaultBrush\")", source, StringComparison.Ordinal);
        Assert.Contains("ThemeResources.Bind(root, Border.BorderBrushProperty, \"CardStrokeColorDefaultBrush\")", source, StringComparison.Ordinal);
    }

    [Fact]
    public void WhatsNewWindow_binds_card_brushes_via_ThemeResources()
    {
        string source = ReadAppFile("WhatsNewWindow.cs");

        Assert.DoesNotContain("Application.Current.Resources[\"CardBackgroundFillColorDefaultBrush\"]", source, StringComparison.Ordinal);
        Assert.DoesNotContain("Application.Current.Resources[\"CardStrokeColorDefaultBrush\"]", source, StringComparison.Ordinal);
        Assert.Contains("ThemeResources.Bind(cardBorder, Border.BackgroundProperty, \"CardBackgroundFillColorDefaultBrush\")", source, StringComparison.Ordinal);
        Assert.Contains("ThemeResources.Bind(cardBorder, Border.BorderBrushProperty, \"CardStrokeColorDefaultBrush\")", source, StringComparison.Ordinal);
    }

    [Fact]
    public void HistoryChartView_binds_axis_labels_and_handles_high_contrast()
    {
        string source = ReadAppFile("Controls", "HistoryChartView.cs");

        Assert.DoesNotContain("t.Foreground = Secondary();", source, StringComparison.Ordinal);
        Assert.Contains("ThemeResources.Bind(t, TextBlock.ForegroundProperty, \"TextFillColorSecondaryBrush\")", source, StringComparison.Ordinal);
        Assert.Contains("HighContrastWatcher.FollowWhileLoaded(this, Draw);", source, StringComparison.Ordinal);
    }

    [Fact]
    public void ThemeResources_avoids_windows_theme_indexer_fallback_and_supports_Bind_and_HighContrast()
    {
        string source = ReadAppFile("Controls", "ThemeResources.cs");

        Assert.DoesNotContain("Application.Current.Resources[key]", source, StringComparison.Ordinal);
        Assert.Contains("ThemeBrushPolicy.", source, StringComparison.Ordinal);
        Assert.Contains("public static T Bind<T>(", source, StringComparison.Ordinal);
        Assert.Contains("ActualThemeChanged", source, StringComparison.Ordinal);
        Assert.Contains("HighContrastWatcher.FollowWhileLoaded(element, () => Apply(element));", source, StringComparison.Ordinal);
        Assert.Contains("IsHighContrast => HighContrastWatcher.Read() ?? false;", source, StringComparison.Ordinal);
    }

    [Fact]
    public void AppAppearance_ReResolveThemeResources_flips_away_from_IsDark_and_handles_HighContrast()
    {
        string source = ReadAppFile("AppAppearance.cs");

        Assert.Contains("ElementTheme opposite = IsDark() ? ElementTheme.Light : ElementTheme.Dark;", source, StringComparison.Ordinal);
        Assert.DoesNotContain("wanted == ElementTheme.Dark ? ElementTheme.Light : ElementTheme.Dark", source, StringComparison.Ordinal);
        Assert.Contains("HighContrastWatcher.HighContrastChanged += () => Apply(_current);", source, StringComparison.Ordinal);
    }

    [Fact]
    public void HeatProtectionPage_and_TrayFlyoutPanel_use_ThemeResources_and_handle_HighContrast()
    {
        string heat = ReadAppFile("Pages", "HeatProtectionPage.xaml.cs");
        Assert.Contains("ThemeResources.Brush(this, \"SystemFillColorCautionBrush\")", heat, StringComparison.Ordinal);
        Assert.Contains("ThemeResources.Brush(this, \"SystemFillColorCautionBackgroundBrush\")", heat, StringComparison.Ordinal);
        Assert.Contains("HighContrastWatcher.FollowWhileLoaded(this, DrawScale);", heat, StringComparison.Ordinal);

        string tray = ReadAppFile("TrayFlyoutPanel.xaml.cs");
        Assert.DoesNotContain("Application.Current.Resources.TryGetValue(\"SystemAccentColor\"", tray, StringComparison.Ordinal);
        Assert.Contains("ThemeResources.Brush(t.Card, \"AccentFillColorDefaultBrush\")", tray, StringComparison.Ordinal);
        Assert.Contains("ActualThemeChanged", tray, StringComparison.Ordinal);
        Assert.Contains("HighContrastWatcher.FollowWhileLoaded(this, () => { if (IsShown) Refresh(); });", tray, StringComparison.Ordinal);
    }

    [Fact]
    public void Text_backplate_is_off_for_the_whole_app()
    {
        string source = ReadAppFile("App.xaml.cs");
        int init = source.IndexOf("InitializeComponent();", StringComparison.Ordinal);
        int adjust = source.IndexOf("HighContrastAdjustment = ApplicationHighContrastAdjustment.None;", StringComparison.Ordinal);
        Assert.True(init >= 0);
        Assert.True(adjust > init);
    }

    private static string ReadAppFile(params string[] relativeParts)
    {
        string root = FindRepoRoot();
        string path = Path.Combine(new[] { root, "src", "BatteryCarePortal.App" }.Concat(relativeParts).ToArray());
        return File.ReadAllText(path);
    }

    private static int CountOccurrences(string text, string needle)
    {
        int count = 0;
        int index = 0;
        while ((index = text.IndexOf(needle, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += needle.Length;
        }
        return count;
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "src", "BatteryCarePortal.App")))
                return dir.FullName;
            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate BatteryCarePortal repository root.");
    }
}
