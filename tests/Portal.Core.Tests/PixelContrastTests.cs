using Portal.Core.Services;
using Portal.Core.Theming;
using Xunit;

namespace Portal.Core.Tests;

/// <summary>The contrast check reads real pixels; these rules decide what counts as ink and surface. Test-only mode switches.</summary>
public sealed class PixelContrastTests
{
    private static readonly Func<string, string?> NoEnvironment = _ => null;

    // 10 x 4 image: background, with a run of ink pixels in the second row
    private static byte[] Image((byte R, byte G, byte B, byte A) back, (byte R, byte G, byte B, byte A) ink, int inkPixels)
    {
        var data = new byte[10 * 4 * 4];
        for (int i = 0; i < 40; i++)
        {
            var c = i >= 10 && i < 10 + inkPixels ? ink : back;
            (data[i * 4], data[i * 4 + 1], data[i * 4 + 2], data[i * 4 + 3]) = (c.B, c.G, c.R, c.A);
        }
        return data;
    }

    [Fact]
    public void Black_text_on_a_dark_page_is_reported_with_its_real_colours()
    {
        PixelReading reading = PixelContrast.Read(Image((0x20, 0x20, 0x20, 255), (0, 0, 0, 255), 6), 10, 4, 0, 0, 10, 4, 0xFFFFFF)!.Value;
        Assert.Equal(0x202020u, reading.Background);
        Assert.Equal(0x000000u, reading.Ink);
        Assert.True(reading.Ratio < PixelContrast.LargeMinimum);
    }

    [Fact]
    public void Transparent_areas_take_the_page_colour_below()
    {
        PixelReading reading = PixelContrast.Read(Image((0, 0, 0, 0), (255, 255, 255, 255), 6), 10, 4, 0, 0, 10, 4, 0x202020)!.Value;
        Assert.Equal(0x202020u, reading.Background);
        Assert.Equal(0xFFFFFFu, reading.Ink);
        Assert.True(reading.Ratio > 15);
    }

    [Theory]
    [InlineData(0xB45309u, 0xF4E6DCu, 0xFFFFFFFFu, 0xFFFFFFu)] // thin white letters on amber: the full white counts
    [InlineData(0xFDFDFDu, 0x949494u, 0x9E000000u, 0x606060u)] // a half transparent ink
    [InlineData(0x202020u, 0x000000u, 0xFFFFFFFFu, 0x000000u)] // black drawn where white was asked for: the pixels count
    [InlineData(0x202020u, 0x303030u, 0xFFFFFFFFu, 0x303030u)] // hardly drawn: the pixels count
    [InlineData(0xF3F3F3u, 0xFF8080u, 0xFF000000u, 0xFF8080u)] // another colour: the pixels count
    public void The_ink_asked_for_counts_only_when_the_pixels_show_it(uint surface, uint pixels, uint wanted, uint expected)
    {
        var reading = new PixelReading(surface, pixels, PixelContrast.Ratio(pixels, surface));
        Assert.Equal(expected, PixelContrast.WithFullInk(reading, wanted).Ink);
    }

    [Fact]
    public void One_stray_pixel_is_not_ink() =>
        Assert.Equal(1.0, PixelContrast.Read(Image((0x20, 0x20, 0x20, 255), (255, 255, 255, 255), 1), 10, 4, 0, 0, 10, 4, 0)!.Value.Ratio, 3);

    [Fact]
    public void A_box_outside_the_image_gives_nothing() =>
        Assert.Null(PixelContrast.Read(new byte[160], 10, 4, 20, 0, 5, 4, 0));

    [Theory]
    [InlineData(0xFBFBFBu, true, true)] // light box on a dark page
    [InlineData(0x2B2B2Bu, true, false)]
    [InlineData(0x2B2B2Bu, false, true)] // dark box on a light page
    [InlineData(0xF3F3F3u, false, false)]
    [InlineData(0xB79BFFu, true, false)] // an accent fill is not judged
    [InlineData(0x6B3FD1u, false, false)]
    public void Grey_surfaces_of_the_other_theme_are_found(uint colour, bool dark, bool expected) =>
        Assert.Equal(expected, PixelContrast.IsOtherThemeSurface(colour, dark));

    [Fact]
    public void The_ratio_matches_the_app_colour_maths()
    {
        Assert.Equal(21.0, PixelContrast.Ratio(0x000000, 0xFFFFFF), 2);
        Assert.Equal(ColorMath.ContrastRatio(new Rgb(0x20, 0x20, 0x20), new Rgb(0xC5, 0xC5, 0xC5)), PixelContrast.Ratio(0x202020, 0xC5C5C5), 6);
    }

    // ---- test-only: a normal start never enters the contrast check ----------------------------------------------------

    [Fact]
    public void A_normal_start_never_enters_the_contrast_check()
    {
        LaunchOptions normal = LaunchGuard.Parse([], NoEnvironment);
        Assert.False(normal.CheckRun);
        Assert.False(normal.ContrastCheck);
        Assert.Null(normal.WindowsTheme);
        Assert.Null(ContrastCheckMode.ImitatedWindowsTheme(normal));
        Assert.False(ContrastCheckMode.Runs(normal));
    }

    [Theory]
    [InlineData("--contrast-check")]
    [InlineData("--windows-theme=light")]
    [InlineData("--windows-theme=dark")]
    public void The_check_switches_are_check_run_switches_that_need_a_data_root(string arg)
    {
        LaunchOptions options = LaunchGuard.Parse([arg], NoEnvironment);
        Assert.True(options.CheckRun);
        Assert.NotNull(LaunchGuard.Refusal(options, packaged: true, null, @"C:\Users\someone\AppData\Local"));
        LaunchOptions withRoot = LaunchGuard.Parse([arg, @"--data-root=D:\checks\run"], NoEnvironment);
        Assert.Null(LaunchGuard.Refusal(withRoot, packaged: true, null, @"C:\Users\someone\AppData\Local"));
    }

    [Fact]
    public void The_check_reads_its_switches_only_in_a_check_run()
    {
        LaunchOptions check = LaunchGuard.Parse(["--check-run", @"--data-root=D:\checks\run", "--contrast-check", "--windows-theme=Light"], NoEnvironment);
        Assert.True(ContrastCheckMode.Runs(check));
        Assert.Equal("light", check.WindowsTheme);
        Assert.Equal("light", ContrastCheckMode.ImitatedWindowsTheme(check));

        Assert.Null(LaunchGuard.Parse(["--windows-theme=blue"], NoEnvironment).WindowsTheme);
        // A link can never start it, whatever the link text holds.
        LaunchOptions link = LaunchGuard.Parse(["battery-care-portal:x", "--contrast-check", "--windows-theme=dark"], NoEnvironment);
        Assert.False(link.ContrastCheck);
        Assert.Null(link.WindowsTheme);
        Assert.False(ContrastCheckMode.Runs(link));
        // Without a check run (no switch at all) nothing is imitated.
        Assert.Null(ContrastCheckMode.ImitatedWindowsTheme(new LaunchOptions { WindowsTheme = "dark", CheckRun = false }));
    }

    [Fact]
    public void Only_the_check_mode_sets_the_application_theme()
    {
        string app = File.ReadAllText(Path.Combine(ChargingPageRecoveryActionsTests.RepoRoot(), "src", "BatteryCarePortal.App", "App.xaml.cs"));
        int set = app.IndexOf("RequestedTheme =", StringComparison.Ordinal);
        Assert.True(set >= 0);
        Assert.Equal(set, app.LastIndexOf("RequestedTheme =", StringComparison.Ordinal));
        Assert.Contains("ContrastCheckMode.ImitatedWindowsTheme(", app, StringComparison.Ordinal);
    }
}
