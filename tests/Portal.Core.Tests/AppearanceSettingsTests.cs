using Portal.Core.Battery;
using Portal.Core.Theming;
using Xunit;

namespace Portal.Core.Tests;

public class AppearanceSettingsTests
{
    [Fact]
    public void Defaults_follow_the_design_guide()
    {
        var a = new BatterySettings().Normalize().Appearance;
        Assert.Equal(ThemeChoice.System, a.Theme);
        Assert.Equal(AccentChoice.Windows, a.Accent);
        Assert.Equal(MaterialChoice.Mica, a.Material);
        Assert.Equal(CornerChoice.Rounded, a.Corners);
        Assert.Equal(DensityChoice.Standard, a.Density);
        Assert.Equal(MotionChoice.FollowWindows, a.Motion);
        Assert.Equal(TextSizeChoice.Standard, a.TextSize);
        Assert.True(a.IsDefault);
    }

    [Fact]
    public void Unknown_values_fall_back_to_the_defaults()
    {
        var a = new AppearanceSettings
        {
            Theme = (ThemeChoice)99, Accent = (AccentChoice)(-1), Material = (MaterialChoice)7,
            Corners = (CornerChoice)42, Density = (DensityChoice)5, Motion = (MotionChoice)9, TextSize = (TextSizeChoice)8,
        }.Normalize();
        Assert.True(a.IsDefault);
    }

    [Fact]
    public void A_settings_file_without_appearance_gets_the_defaults()
    {
        BatterySettings s = System.Text.Json.JsonSerializer.Deserialize<BatterySettings>("{\"Limit\":80,\"Appearance\":null}")!.Normalize();
        Assert.True(s.Appearance.IsDefault);
    }

    [Fact]
    public void Appearance_round_trips_through_the_store()
    {
        string folder = Path.Combine(Path.GetTempPath(), "bcp-appearance-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var store = new BatterySettingsStore(folder);
            store.Update(s =>
            {
                s.Appearance.Theme = ThemeChoice.Dark;
                s.Appearance.Accent = AccentChoice.Teal;
                s.Appearance.Material = MaterialChoice.Solid;
                s.Appearance.Corners = CornerChoice.ExtraRound;
                s.Appearance.Density = DensityChoice.Compact;
                s.Appearance.Motion = MotionChoice.Off;
                s.Appearance.TextSize = TextSizeChoice.Largest;
            });
            AppearanceSettings a = new BatterySettingsStore(folder).Load().Appearance;
            Assert.Equal(ThemeChoice.Dark, a.Theme);
            Assert.Equal(AccentChoice.Teal, a.Accent);
            Assert.Equal(MaterialChoice.Solid, a.Material);
            Assert.Equal(CornerChoice.ExtraRound, a.Corners);
            Assert.Equal(DensityChoice.Compact, a.Density);
            Assert.Equal(MotionChoice.Off, a.Motion);
            Assert.Equal(TextSizeChoice.Largest, a.TextSize);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void Text_size_steps_scale_the_font_and_reset_clears_them()
    {
        Assert.Equal(12, TextSize.Scale(12, TextSizeChoice.Standard));
        Assert.Equal(13.8, TextSize.Scale(12, TextSizeChoice.Larger));
        Assert.Equal(15.6, TextSize.Scale(12, TextSizeChoice.Largest));
        var a = new AppearanceSettings { TextSize = TextSizeChoice.Larger };
        Assert.False(a.IsDefault);
        a.Reset();
        Assert.True(a.IsDefault);
    }

    [Theory]
    [InlineData(AccentChoice.Blue)]
    [InlineData(AccentChoice.Teal)]
    [InlineData(AccentChoice.Green)]
    [InlineData(AccentChoice.Purple)]
    [InlineData(AccentChoice.Orange)]
    public void Light_theme_accent_reaches_text_contrast_on_white(AccentChoice choice)
    {
        Rgb accent = AccentPalette.Resolve(choice, darkTheme: false)!.Value;
        Assert.True(ColorMath.ContrastRatio(accent, Rgb.White) >= 4.5);
    }

    [Fact]
    public void Windows_accent_has_no_override()
    {
        Assert.Null(AccentPalette.Resolve(AccentChoice.Windows, darkTheme: false));
    }

    [Theory]
    [InlineData(0x00, 0x78, 0xD4, false)]
    [InlineData(0x00, 0x78, 0xD4, true)]
    [InlineData(0xFF, 0xF7, 0x00, false)]
    [InlineData(0xFF, 0xF7, 0x00, true)]
    [InlineData(0x00, 0x18, 0x40, false)]
    [InlineData(0x00, 0x18, 0x40, true)]
    [InlineData(0xFF, 0xFF, 0xFF, false)]
    [InlineData(0xFF, 0xFF, 0xFF, true)]
    [InlineData(0x00, 0x00, 0x00, false)]
    [InlineData(0x00, 0x00, 0x00, true)]
    public void Active_tray_tile_selection_preserves_contrast_for_secondary_and_critical_text(byte r, byte g, byte b, bool darkTheme)
    {
        var accent = new Rgb(r, g, b);
        (double opacity, Rgb border) = AccentPalette.ResolveTileSelection(accent, darkTheme);

        Rgb surface = darkTheme ? new Rgb(0x2D, 0x2D, 0x2D) : new Rgb(0xFC, 0xFC, 0xFC);
        Rgb bg = ColorMath.Composite(Argb.From(accent, opacity), surface);
        Rgb secondary = darkTheme
            ? ColorMath.Composite(new Argb(0xC5, 0xFF, 0xFF, 0xFF), surface)
            : ColorMath.Composite(new Argb(0x9E, 0, 0, 0), surface);
        Rgb critical = darkTheme ? new Rgb(0xFF, 0x99, 0xA4) : new Rgb(0xC4, 0x2B, 0x1C);

        Assert.True(opacity is >= 0.04 and <= 0.18);
        Assert.True(ColorMath.ContrastRatio(secondary, bg) >= ColorMath.AaTextRatio);
        Assert.True(ColorMath.ContrastRatio(critical, bg) >= ColorMath.AaTextRatio);
        Assert.True(ColorMath.ContrastRatio(border, surface) >= ColorMath.AaLargeRatio);
    }
}
