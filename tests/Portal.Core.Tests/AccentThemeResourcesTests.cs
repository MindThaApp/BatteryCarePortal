using System.Text.RegularExpressions;
using System.Xml.Linq;
using Portal.Core.Theming;
using Xunit;

namespace Portal.Core.Tests;

/// <summary>
/// The custom accent lives in the app's own accent dictionary, made once before the first window, with its own Light and
/// Dark brushes: it wins over the Fluent brushes in every theme combination (app theme different from the Windows theme
/// too). A later change only recolours those brushes. High contrast and the Windows accent leave the system colours. The
/// framework's dictionaries are never read or changed while the app runs. Title bar buttons follow the app theme.
/// </summary>
public sealed class AccentThemeResourcesTests
{
    private static readonly XNamespace X = "http://schemas.microsoft.com/winfx/2006/xaml";

    private static string Root => ChargingPageRecoveryActionsTests.RepoRoot();

    public static TheoryData<AccentChoice, bool> PresetsAndThemes()
    {
        var data = new TheoryData<AccentChoice, bool>();
        foreach (AccentChoice choice in new[] { AccentChoice.Blue, AccentChoice.Teal, AccentChoice.Green, AccentChoice.Purple, AccentChoice.Orange })
            foreach (bool dark in new[] { false, true }) data.Add(choice, dark);
        return data;
    }

    // ---- shades -------------------------------------------------------------------------------------------------------

    [Theory]
    [MemberData(nameof(PresetsAndThemes))]
    public void Each_theme_gets_its_own_readable_accent(AccentChoice choice, bool dark)
    {
        AccentShades shades = AccentShades.For(choice, dark)!;
        Rgb expected = AccentPalette.Resolve(choice, dark)!.Value;

        Assert.Equal(expected, shades[AccentShades.Fill(dark)]);
        Assert.Equal(expected, shades[AccentShades.Text(dark)]);
        Assert.True(ColorMath.ContrastRatio(shades.OnAccent, shades[AccentShades.Fill(dark)]) >= ColorMath.AaTextRatio);
        foreach (AccentShade shade in Enum.GetValues<AccentShade>()) _ = shades[shade];
    }

    [Fact]
    public void Orange_and_purple_differ_between_light_and_dark()
    {
        foreach (AccentChoice choice in new[] { AccentChoice.Orange, AccentChoice.Purple })
            Assert.NotEqual(AccentShades.For(choice, dark: false)![AccentShades.Fill(false)], AccentShades.For(choice, dark: true)![AccentShades.Fill(true)]);
    }

    [Fact]
    public void The_windows_accent_and_high_contrast_keep_the_system_colours()
    {
        Assert.Null(AccentShades.For(AccentChoice.Windows, dark: false));
        Assert.Null(AccentShades.For(AccentChoice.Windows, dark: true));
        Assert.False(AccentShades.UsesAppDictionary(AccentChoice.Windows, highContrast: false));
        Assert.False(AccentShades.UsesAppDictionary(AccentChoice.Orange, highContrast: true));
        Assert.True(AccentShades.UsesAppDictionary(AccentChoice.Orange, highContrast: false));
    }

    // ---- the brush table follows the WinUI version the app is built with -----------------------------------------------

    private static IEnumerable<string> Names() => AccentBrushTable.Brushes.Select(b => b.Key)
        .Append(AccentBrushTable.OnAccent).Append(AccentBrushTable.FocusedTextBorder).Concat(AccentBrushTable.Aliases.Values.SelectMany(a => a));

    [Fact]
    public void No_name_is_listed_twice()
    {
        List<string> names = Names().ToList();
        Assert.Equal(names.Count, names.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void The_list_matches_the_WinUI_package()
    {
        string? file = GenericXaml();
        Assert.True(file is not null, "generic.xaml of the Windows App SDK package the app uses was not found in the local package folder.");
        List<XElement> themes = XDocument.Load(file!).Root!.Elements().Single(e => e.Name.LocalName == "ResourceDictionary.ThemeDictionaries").Elements().ToList();
        HashSet<string> listed = Names().Concat(AccentBrushTable.NotUsed).ToHashSet(StringComparer.Ordinal);
        foreach ((string theme, bool dark) in new[] { ("Default", true), ("Light", false) })
        {
            Dictionary<string, XElement> entries = themes.Single(d => (string?)d.Attribute(X + "Key") == theme).Elements()
                .Where(e => e.Attribute(X + "Key") is not null && e.Name.LocalName != "Style")
                .GroupBy(e => (string)e.Attribute(X + "Key")!, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.Last(), StringComparer.Ordinal);
            HashSet<string> accent = entries.Keys.Where(k => ShowsAccent(entries, k, 0)).ToHashSet(StringComparer.Ordinal);
            Assert.True(accent.Count > 50, $"only {accent.Count} accent names found in {theme}");
            Assert.Equal(Array.Empty<string>(), accent.Except(listed).OrderBy(k => k, StringComparer.Ordinal).ToArray());
            Assert.Equal(Array.Empty<string>(), listed.Except(entries.Keys).OrderBy(k => k, StringComparer.Ordinal).ToArray());

            foreach (AccentBrush brush in AccentBrushTable.Brushes)
            {
                AccentShade shade = dark ? brush.Dark : brush.Light;
                Assert.Equal($"{brush.Key}: {{ThemeResource SystemAccentColor{(shade == AccentShade.Accent ? "" : shade.ToString())}}}",
                    $"{brush.Key}: {(string?)entries[brush.Key].Attribute("Color")}");
                Assert.Equal(dark ? brush.DarkOpacity : brush.LightOpacity, (double?)entries[brush.Key].Attribute("Opacity") ?? 1);
            }

            foreach ((string key, string[] aliases) in AccentBrushTable.Aliases)
                foreach (string alias in aliases) Assert.Equal($"{alias} -> {key}", $"{alias} -> {Target(entries, alias)}");
        }
    }

    private static string Target(Dictionary<string, XElement> entries, string key)
    {
        while (entries[key].Name.LocalName == "StaticResource") key = (string)entries[key].Attribute("ResourceKey")!;
        return key;
    }

    private static bool ShowsAccent(Dictionary<string, XElement> entries, string key, int depth)
    {
        if (key.StartsWith("SystemAccentColor", StringComparison.Ordinal) || key == AccentBrushTable.OnAccent) return true;
        if (depth > 12 || !entries.TryGetValue(key, out XElement? entry)) return false;
        if (entry.Name.LocalName == "StaticResource") return ShowsAccent(entries, (string)entry.Attribute("ResourceKey")!, depth + 1);
        if (entry.Name.LocalName == "Color") return false;
        return Regex.Matches(entry.ToString(), @"(?:ThemeResource|StaticResource)\s+(\w+)").Any(m => ShowsAccent(entries, m.Groups[1].Value, depth + 1));
    }

    private static string? GenericXaml()
    {
        string project = File.ReadAllText(Path.Combine(Root, "src", "Portal.Core.UI", "Portal.Core.UI.csproj"));
        string version = Regex.Match(project, "\"Microsoft\\.WindowsAppSDK\"\\s+Version=\"([^\"]+)\"").Groups[1].Value;
        string packages = Environment.GetEnvironmentVariable("NUGET_PACKAGES") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages");
        string package = Path.Combine(packages, "microsoft.windowsappsdk", version);
        string sep = Path.DirectorySeparatorChar.ToString();
        return Directory.Exists(package)
            ? Directory.EnumerateFiles(package, "generic.xaml", SearchOption.AllDirectories)
                .Where(f => f.Contains(sep + "lib" + sep + "net", StringComparison.Ordinal) && f.Contains("Microsoft.WinUI", StringComparison.Ordinal))
                .OrderByDescending(f => f, StringComparer.Ordinal).FirstOrDefault()
            : null;
    }

    // ---- the app: made once before the first window, never the framework's dictionaries --------------------------------

    [Fact]
    public void The_accent_dictionary_is_made_before_the_first_window()
    {
        string app = File.ReadAllText(Path.Combine(Root, "src", "BatteryCarePortal.App", "App.xaml.cs"));
        int prepare = app.IndexOf("AppAppearance.PrepareAccent(", StringComparison.Ordinal);
        int window = app.IndexOf("new MainWindow()", StringComparison.Ordinal);
        Assert.True(prepare >= 0 && window >= 0 && prepare < window, "The accent dictionary must exist before the main window.");
    }

    [Fact]
    public void The_app_only_recolours_its_own_brushes()
    {
        string appearance = File.ReadAllText(Path.Combine(Root, "src", "BatteryCarePortal.App", "AppAppearance.cs"));
        string accent = File.ReadAllText(Path.Combine(Root, "src", "BatteryCarePortal.App", "AppAccent.cs"));
        foreach (string source in new[] { appearance, accent })
        {
            // Never a write into, or a read from, the application's theme dictionaries while the app runs.
            Assert.DoesNotContain("Resources.ThemeDictionaries", source, StringComparison.Ordinal);
            Assert.DoesNotContain("resources.ThemeDictionaries", source, StringComparison.Ordinal);
            Assert.DoesNotContain("AccentThemeResources", source, StringComparison.Ordinal);
        }
        // The own dictionary carries its own Light and Dark parts, made in the constructor; nothing for high contrast.
        Assert.Contains("_dictionary.ThemeDictionaries[\"Dark\"]", accent, StringComparison.Ordinal);
        Assert.Contains("_dictionary.ThemeDictionaries[\"Light\"]", accent, StringComparison.Ordinal);
        Assert.DoesNotContain("HighContrast\"]", accent, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(Root, "src", "Portal.Core", "Theming", "AccentThemeResources.cs")));
    }

    [Fact]
    public void High_contrast_shows_the_selected_nav_item_in_system_colours()
    {
        // In high contrast no app brush lies over the Fluent ones, so the selected nav item uses the system highlight colours.
        foreach (AccentChoice choice in Enum.GetValues<AccentChoice>())
            Assert.False(AccentShades.UsesAppDictionary(choice, highContrast: true));
        string accent = File.ReadAllText(Path.Combine(Root, "src", "BatteryCarePortal.App", "AppAccent.cs"));
        Assert.DoesNotContain("ThemeDictionaries[\"Default\"]", accent, StringComparison.Ordinal);
        string appearance = File.ReadAllText(Path.Combine(Root, "src", "BatteryCarePortal.App", "AppAppearance.cs"));
        Assert.Contains("HighContrastChanged += (_, _) => root.DispatcherQueue?.TryEnqueue(() => Apply(_current));", appearance, StringComparison.Ordinal);

        // Nothing in the app's XAML restyles the navigation selection or pins a colour that would hide it in high contrast.
        foreach (string folder in new[] { "BatteryCarePortal.App", "Portal.Core.UI" })
            foreach (string xaml in Directory.EnumerateFiles(Path.Combine(Root, "src", folder), "*.xaml", SearchOption.AllDirectories)
                         .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                                  && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar, StringComparison.Ordinal)))
            {
                string text = File.ReadAllText(xaml);
                Assert.False(Regex.IsMatch(text, "x:Key=\"(NavigationView|SystemColor|SystemAccentColor|Accent)"), xaml + " overrides a selection colour");
            }
        string main = File.ReadAllText(Path.Combine(Root, "src", "BatteryCarePortal.App", "MainWindow.xaml"));
        string nav = main[main.IndexOf("<NavigationView ", StringComparison.Ordinal)..main.IndexOf('>', main.IndexOf("<NavigationView ", StringComparison.Ordinal))];
        Assert.DoesNotContain("Style=", nav, StringComparison.Ordinal);
        Assert.DoesNotContain("ItemContainerStyle", main, StringComparison.Ordinal);
    }

    // ---- title bar caption buttons follow the app theme ----------------------------------------------------------------

    [Fact]
    public void Title_bar_buttons_follow_the_app_theme_and_stay_readable()
    {
        TitleBarButtonColors dark = TitleBarTheme.Colors(appIsDark: true, highContrast: false)!;
        TitleBarButtonColors light = TitleBarTheme.Colors(appIsDark: false, highContrast: false)!;

        Assert.True(Luminance(dark.Foreground) > 0.8);
        Assert.True(Luminance(light.Foreground) < 0.2);
        Assert.Equal(255, dark.Foreground.A);
        Assert.Equal(255, light.Foreground.A);
        Assert.True(Luminance(dark.HoverForeground) > 0.8 && Luminance(light.HoverForeground) < 0.2);
        Assert.True(Luminance(dark.PressedForeground) > 0.8 && Luminance(light.PressedForeground) < 0.2);
        Assert.Equal(0, dark.Background.A);
        Assert.Equal(0, light.Background.A);
        Assert.InRange(dark.HoverBackground.A, 1, 64);
        Assert.InRange(light.HoverBackground.A, 1, 64);
        Assert.True(dark.InactiveForeground.A is > 0 and < 255);
    }

    [Fact]
    public void High_contrast_leaves_the_title_bar_to_the_system()
    {
        Assert.Null(TitleBarTheme.Colors(appIsDark: true, highContrast: true));
        Assert.Null(TitleBarTheme.Colors(appIsDark: false, highContrast: true));
    }

    [Fact]
    public void Every_window_with_a_title_bar_gets_the_app_theme_colours()
    {
        string source = File.ReadAllText(Path.Combine(Root, "src", "BatteryCarePortal.App", "AppAppearance.cs"));
        Assert.Contains("TitleBarTheme.Colors(", source, StringComparison.Ordinal);
        Assert.Contains("ApplyTitleBar(_window", Method(source, "private static void Apply(AppearanceSettings settings, bool refresh)"), StringComparison.Ordinal);
        Assert.Contains("ApplyTitleBar(window", Method(source, "private static void ApplyExtra("), StringComparison.Ordinal);
    }

    internal static string Method(string source, string signature)
    {
        int start = source.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start >= 0, signature + " not found");
        int end = source.IndexOf("\n    }", start, StringComparison.Ordinal);
        return source[start..end];
    }

    private static double Luminance(Argb c) => (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255.0;
}
