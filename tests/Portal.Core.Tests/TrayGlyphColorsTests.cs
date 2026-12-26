using Portal.Core.Battery;
using Portal.Core.Theming;
using Xunit;

namespace Portal.Core.Tests;

/// <summary>The tray battery is read at 16 pixels: outline, level and charge limit must each stand out from what is next to them.</summary>
public sealed class TrayGlyphColorsTests
{
    [Theory]
    [InlineData(true, "#EEEEEE")]
    [InlineData(true, "#F3F3F3")]
    [InlineData(false, "#202020")]
    [InlineData(false, "#1C1C1C")]
    [InlineData(false, "#101010")]
    public void Every_part_stands_out_from_the_taskbar_and_the_limit_from_the_level(bool lightTaskbar, string taskbar)
    {
        TrayGlyphColors c = TrayGlyphColors.For(lightTaskbar, highContrastText: null);
        Rgb bar = Rgb.ParseOr(taskbar, default);

        Assert.True(ColorMath.ContrastRatio(c.Outline, bar) >= ColorMath.AaTextRatio);
        Assert.True(ColorMath.ContrastRatio(c.Level, bar) >= ColorMath.AaLargeRatio);
        Assert.True(ColorMath.ContrastRatio(c.Limit, bar) >= ColorMath.AaLargeRatio);
        Assert.True(ColorMath.ContrastRatio(c.Limit, c.Level) >= ColorMath.AaLargeRatio);
    }

    // The taskbar's light or dark setting says nothing about the colours of a contrast theme.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_contrast_theme_gives_every_part_its_own_text_colour(bool lightTaskbar)
    {
        var text = new Rgb(0xFF, 0xFF, 0x00);
        Assert.Equal(new TrayGlyphColors(text, text, text), TrayGlyphColors.For(lightTaskbar, text));
    }

    [Fact]
    public void The_icon_is_drawn_in_these_colours_only()
    {
        string app = Path.Combine(ChargingPageRecoveryActionsTests.RepoRoot(), "src", "BatteryCarePortal.App");
        string renderer = File.ReadAllText(Path.Combine(app, "BatteryTrayIconRenderer.cs"));
        Assert.Contains("ToDrawing(colors.Outline)", renderer);
        Assert.Contains("ToDrawing(colors.Level)", renderer);
        Assert.Contains("ToDrawing(colors.Limit)", renderer);
        Assert.DoesNotContain("FromArgb(255,", renderer);
        Assert.DoesNotContain("Color.White", renderer);
    }
}
