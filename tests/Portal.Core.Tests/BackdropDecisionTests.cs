using Portal.Core.Theming;
using Xunit;

namespace Portal.Core.Tests;

/// <summary>
/// A window's backdrop is replaced only when the user picks another material or high contrast toggles. A theme change never
/// touches it (replacing Mica inside the theme-changed handler crashes WinUI at start with app Dark over Windows Light).
/// </summary>
public sealed class BackdropDecisionTests
{
    [Theory]
    [InlineData(BackdropKind.Mica, BackdropKind.Mica, false, BackdropAction.Keep)]
    [InlineData(BackdropKind.Acrylic, BackdropKind.Acrylic, false, BackdropAction.Keep)]
    [InlineData(BackdropKind.None, BackdropKind.None, false, BackdropAction.Keep)]
    [InlineData(BackdropKind.None, BackdropKind.Mica, false, BackdropAction.Replace)]
    [InlineData(BackdropKind.Mica, BackdropKind.Acrylic, false, BackdropAction.Replace)]
    [InlineData(BackdropKind.Acrylic, BackdropKind.Mica, false, BackdropAction.Replace)]
    [InlineData(BackdropKind.Mica, BackdropKind.None, false, BackdropAction.Clear)]
    [InlineData(BackdropKind.Mica, BackdropKind.Mica, true, BackdropAction.Clear)]
    [InlineData(BackdropKind.Acrylic, BackdropKind.Mica, true, BackdropAction.Clear)]
    [InlineData(BackdropKind.None, BackdropKind.Mica, true, BackdropAction.Keep)]
    public void Only_a_different_material_or_high_contrast_changes_the_backdrop(BackdropKind current, BackdropKind requested, bool highContrast, BackdropAction expected)
        => Assert.Equal(expected, BackdropDecision.Decide(current, requested, highContrast));

    [Theory]
    [InlineData(MaterialChoice.Mica, true, true, BackdropKind.Mica)]
    [InlineData(MaterialChoice.Mica, false, true, BackdropKind.None)]
    [InlineData(MaterialChoice.Acrylic, true, true, BackdropKind.Acrylic)]
    [InlineData(MaterialChoice.Acrylic, true, false, BackdropKind.None)]
    [InlineData(MaterialChoice.Solid, true, true, BackdropKind.None)]
    public void The_requested_kind_follows_the_material_and_what_the_system_supports(MaterialChoice material, bool mica, bool acrylic, BackdropKind expected)
        => Assert.Equal(expected, BackdropDecision.Requested(material, micaSupported: mica, acrylicSupported: acrylic));

    [Fact]
    public void A_theme_change_never_touches_the_backdrop()
    {
        string source = File.ReadAllText(Path.Combine(ChargingPageRecoveryActionsTests.RepoRoot(), "src", "BatteryCarePortal.App", "AppAppearance.cs"));
        string onTheme = AccentThemeResourcesTests.Method(source, "private static void OnThemeChanged(");
        Assert.DoesNotContain("ApplyMaterial", onTheme, StringComparison.Ordinal);
        Assert.DoesNotContain("Apply(_current", onTheme, StringComparison.Ordinal);
        Assert.DoesNotContain("ApplyExtra", onTheme, StringComparison.Ordinal);
        Assert.DoesNotContain("SystemBackdrop", onTheme, StringComparison.Ordinal);

        string material = AccentThemeResourcesTests.Method(source, "private static void ApplyMaterial(");
        Assert.Contains("BackdropDecision.Decide(", material, StringComparison.Ordinal);
    }

    [Fact]
    public void The_tray_flyout_sets_its_backdrop_only_when_it_has_none()
    {
        string source = File.ReadAllText(Path.Combine(ChargingPageRecoveryActionsTests.RepoRoot(), "src", "BatteryCarePortal.App", "TrayFlyoutWindow.cs"));
        Assert.DoesNotContain("ThemeChanged", source, StringComparison.Ordinal);
        Assert.Contains("else if (SystemBackdrop is null && !_solid) ApplyBackdrop();", source, StringComparison.Ordinal);
    }
}
