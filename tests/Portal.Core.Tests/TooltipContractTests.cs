using System.Xml.Linq;
using Xunit;

namespace Portal.Core.Tests;

public sealed class TooltipContractTests
{
    private static readonly XNamespace PresentationNs = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XNamespace XNs = "http://schemas.microsoft.com/winfx/2006/xaml";

    [Fact]
    public void HeatProtectionPage_threshold_buttons_take_tooltips_and_uia_text_from_resources()
    {
        var root = FindRepoRoot();
        var xamlPath = Path.Combine(root, "src", "BatteryCarePortal.App", "Pages", "HeatProtectionPage.xaml");
        var doc = XDocument.Load(xamlPath);

        foreach (var (name, uid) in new[] { ("LessButton", "HeatLess"), ("MoreButton", "HeatMore") })
        {
            var button = doc.Descendants(PresentationNs + "Button")
                .Single(b => b.Attribute(XNs + "Name")?.Value == name);

            Assert.Equal(uid, button.Attribute(XNs + "Uid")?.Value);
            // Text comes from the x:Uid resources (checked per locale below); no hard-coded English in the XAML.
            Assert.Null(button.Attribute("ToolTipService.ToolTip"));
            Assert.Null(button.Attribute("AutomationProperties.Name"));
            Assert.Null(button.Attribute("AutomationProperties.HelpText"));
        }
    }

    /// <summary>A disabled control shows no tooltip of its own, so the host around the button carries the reason.</summary>
    [Theory]
    [InlineData("HeatProtectionPage", "PrimaryActionButton")]
    [InlineData("OverviewPage", "PrimaryActionButton")]
    [InlineData("OverviewPage", "CheckAgainButton")]
    [InlineData("OverviewPage", "CopyButton")]
    [InlineData("OverviewPage", "SaveButton")]
    [InlineData("SettingsPage", "ResetAppearanceButton")]
    [InlineData("ChargingPage", "ApplyValueButton")]
    [InlineData("HeatProtectionPage", "LessButton")]
    [InlineData("HeatProtectionPage", "MoreButton")]
    public void Buttons_that_can_be_off_sit_in_a_tooltip_host(string page, string name)
    {
        var pages = Path.Combine(FindRepoRoot(), "src", "BatteryCarePortal.App", "Pages");
        var doc = XDocument.Load(Path.Combine(pages, page + ".xaml"));

        var host = doc.Descendants(PresentationNs + "Button").Single(b => b.Attribute(XNs + "Name")?.Value == name).Parent!;

        Assert.Equal(PresentationNs + "Border", host.Name);
        Assert.Equal(name + "Host", host.Attribute(XNs + "Name")?.Value);
        Assert.Equal("Transparent", host.Attribute("Background")?.Value);
        // Shown, hidden and explained together with its button.
        string code = File.ReadAllText(Path.Combine(pages, page + ".xaml.cs"));
        Assert.Matches($@"(HostedButton\.Apply|ApplySupportButton)\(\s*{name}Host, {name},", code);
        Assert.Contains("HostedButton.Apply(", code, StringComparison.Ordinal);
    }

    [Fact]
    public void All_locales_define_non_empty_heat_threshold_tooltip_and_help_resources()
    {
        var root = FindRepoRoot();
        var stringsDir = Path.Combine(root, "src", "BatteryCarePortal.App", "Strings");
        var reswFiles = Directory.GetFiles(stringsDir, "Resources.resw", SearchOption.AllDirectories);
        Assert.NotEmpty(reswFiles);

        var requiredKeys = new[]
        {
            "HeatLess.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name",
            "HeatLess.[using:Microsoft.UI.Xaml.Controls]ToolTipService.ToolTip",
            "HeatLess.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.HelpText",
            "HeatMore.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name",
            "HeatMore.[using:Microsoft.UI.Xaml.Controls]ToolTipService.ToolTip",
            "HeatMore.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.HelpText",
        };

        foreach (var file in reswFiles)
        {
            var doc = XDocument.Load(file);
            var map = doc.Root!.Elements("data")
                .Where(e => e.Attribute("name") is not null)
                .ToDictionary(e => e.Attribute("name")!.Value, e => e.Element("value")?.Value ?? string.Empty);

            foreach (var key in requiredKeys)
            {
                Assert.True(map.TryGetValue(key, out var value), $"Missing '{key}' in {file}");
                Assert.False(string.IsNullOrWhiteSpace(value), $"Empty '{key}' in {file}");
            }
        }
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
