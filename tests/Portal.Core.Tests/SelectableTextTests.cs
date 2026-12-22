using System.Text.RegularExpressions;
using System.Xml.Linq;
using Xunit;

namespace Portal.Core.Tests;

/// <summary>
/// Status lines, tiles and errors on Overview, Welcome, Heat protection, Power flow and History can be selected and
/// copied. Headings stay plain (their Tab stop and heading navigation stay as they are), and no text inside a button,
/// list or drop-down is made selectable, so clicks and templates keep working.
/// </summary>
public sealed class SelectableTextTests
{
    private static readonly XNamespace X = "http://schemas.microsoft.com/winfx/2006/xaml";

    public static TheoryData<string, string> SelectableTexts => new()
    {
        { "src/BatteryCarePortal.App/Pages/OverviewPage.xaml", "LevelText" },
        { "src/BatteryCarePortal.App/Pages/OverviewPage.xaml", "StatusText" },
        { "src/BatteryCarePortal.App/Pages/OverviewPage.xaml", "RateText" },
        { "src/BatteryCarePortal.App/Pages/OverviewPage.xaml", "LimitSentence" },
        { "src/BatteryCarePortal.App/Pages/OverviewPage.xaml", "DeviceText" },
        { "src/BatteryCarePortal.App/Pages/OverviewPage.xaml", "StateText" },
        { "src/BatteryCarePortal.App/Pages/OverviewPage.xaml", "SentenceText" },
        { "src/BatteryCarePortal.App/Pages/OverviewPage.xaml", "LimitText" },
        { "src/BatteryCarePortal.App/Pages/OverviewPage.xaml", "PpmStatusText" },
        { "src/BatteryCarePortal.App/WelcomePanel.xaml", "BodyText" },
        { "src/BatteryCarePortal.App/WelcomePanel.xaml", "DeviceText" },
        { "src/BatteryCarePortal.App/WelcomePanel.xaml", "DetailText" },
        { "src/BatteryCarePortal.App/WelcomePanel.xaml", "LimitBody" },
        { "src/BatteryCarePortal.App/WelcomePanel.xaml", "LimitText" },
        { "src/BatteryCarePortal.App/WelcomePanel.xaml", "UnavailableText" },
        { "src/BatteryCarePortal.App/WelcomePanel.xaml", "PpmText" },
        { "src/BatteryCarePortal.App/WelcomePanel.xaml", "TrayText" },
        { "src/BatteryCarePortal.App/Pages/HeatProtectionPage.xaml", "StateStatusText" },
        { "src/BatteryCarePortal.App/Pages/HeatProtectionPage.xaml", "NowText" },
        { "src/BatteryCarePortal.App/Pages/HeatProtectionPage.xaml", "ThresholdValue" },
        { "src/BatteryCarePortal.App/Pages/HeatProtectionPage.xaml", "WhatText" },
        { "src/BatteryCarePortal.App/Pages/HeatProtectionPage.xaml", "NotActiveText" },
        { "src/BatteryCarePortal.App/Pages/PowerFlowPage.xaml", "StateText" },
        { "src/BatteryCarePortal.App/Pages/PowerFlowPage.xaml", "SummaryText" },
        { "src/BatteryCarePortal.App/Pages/PowerFlowPage.xaml", "LegendText" },
        { "src/BatteryCarePortal.App/Pages/HistoryPage.xaml", "NoteText" },
        { "src/Portal.Core.UI/Controls/PowerFlowView.xaml", "ChargerCaption" },
        { "src/Portal.Core.UI/Controls/PowerFlowView.xaml", "SystemCaption" },
        { "src/Portal.Core.UI/Controls/PowerFlowView.xaml", "BatteryCaption" },
    };

    [Theory]
    [MemberData(nameof(SelectableTexts))]
    public void Status_lines_tiles_and_errors_are_selectable(string file, string name)
    {
        XElement text = Load(file).Descendants().Single(e => e.Name.LocalName == "TextBlock" && (string?)e.Attribute(X + "Name") == name);
        Assert.Equal("True", (string?)text.Attribute("IsTextSelectionEnabled"));
    }

    [Theory]
    [InlineData("src/BatteryCarePortal.App/Pages/OverviewPage.xaml")]
    [InlineData("src/BatteryCarePortal.App/WelcomePanel.xaml")]
    [InlineData("src/BatteryCarePortal.App/Pages/HeatProtectionPage.xaml")]
    [InlineData("src/BatteryCarePortal.App/Pages/PowerFlowPage.xaml")]
    [InlineData("src/BatteryCarePortal.App/Pages/HistoryPage.xaml")]
    [InlineData("src/Portal.Core.UI/Controls/PowerFlowView.xaml")]
    public void Headings_buttons_lists_and_templates_are_left_alone(string file)
    {
        XDocument doc = Load(file);
        foreach (XElement text in doc.Descendants().Where(e => e.Attribute("IsTextSelectionEnabled") is not null))
        {
            Assert.Equal("TextBlock", text.Name.LocalName);
            Assert.Null(text.Attribute("AutomationProperties.HeadingLevel"));
            Assert.DoesNotContain(text.Ancestors(), a => a.Name.LocalName is "Button" or "ComboBox" or "ListView" or "ToggleSwitch"
                or "ControlTemplate" or "DataTemplate" or "HyperlinkButton" or "ToggleButton");
        }
        // No implicit selectable TextBlock style: it would reach text inside buttons and drop-downs.
        Assert.DoesNotContain(doc.Descendants(), e => e.Name.LocalName == "Setter" && (string?)e.Attribute("Property") == "IsTextSelectionEnabled");
    }

    [Theory]
    [InlineData("src/BatteryCarePortal.App/Pages/HistoryPage.xaml.cs")]
    [InlineData("src/BatteryCarePortal.App/Controls/EmptyState.cs")]
    public void Code_built_table_cells_and_empty_states_are_selectable(string file) =>
        Assert.Contains("IsTextSelectionEnabled = true", File.ReadAllText(Path.Combine(FindRepoRoot(), file)), StringComparison.Ordinal);

    [Theory]
    [InlineData("src/BatteryCarePortal.App/Pages/OverviewPage.xaml.cs")]
    [InlineData("src/BatteryCarePortal.App/Pages/ChargingPage.xaml.cs")]
    [InlineData("src/BatteryCarePortal.App/WelcomePanel.xaml.cs")]
    public void Error_bars_offer_copy_details(string file)
    {
        string source = File.ReadAllText(Path.Combine(FindRepoRoot(), file));
        Assert.Matches(new Regex(@"ErrorCopy\.Attach\("), source);
    }

    private static XDocument Load(string file) => XDocument.Load(Path.Combine(FindRepoRoot(), file));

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
