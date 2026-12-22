using System.Xml.Linq;
using Xunit;

namespace Portal.Core.Tests;

public sealed class SelectableTextContractTests
{
    private static readonly XNamespace PresentationNs = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XNamespace XNs = "http://schemas.microsoft.com/winfx/2006/xaml";

    public static IEnumerable<object[]> StatusTextBlocks()
    {
        // MainWindow
        yield return ["MainWindow.xaml", "Uid", "OverviewSimulated"];

        // TrayFlyoutPanel
        yield return ["TrayFlyoutPanel.xaml", "Name", "HeaderText"];
        yield return ["TrayFlyoutPanel.xaml", "Name", "DeviceText"];

        // WelcomePanel
        yield return ["WelcomePanel.xaml", "Name", "DetailText"];
        yield return ["WelcomePanel.xaml", "Name", "LimitValue"];
        yield return ["WelcomePanel.xaml", "Name", "LimitValueCaption"];
        yield return ["WelcomePanel.xaml", "Name", "LimitText"];
        yield return ["WelcomePanel.xaml", "Name", "UnavailableText"];
        yield return ["WelcomePanel.xaml", "Name", "PpmText"];
        yield return ["WelcomePanel.xaml", "Name", "CrashFlyoutTitle"];
        yield return ["WelcomePanel.xaml", "Name", "CrashSentText"];
        yield return ["WelcomePanel.xaml", "Name", "CrashNotSentText"];
        yield return ["WelcomePanel.xaml", "Name", "CrashRetentionText"];
        yield return ["WelcomePanel.xaml", "Name", "StartupDetail"];
        yield return ["WelcomePanel.xaml", "Name", "FreeText"];

        // OverviewPage
        yield return ["Pages/OverviewPage.xaml", "Name", "LevelText"];
        yield return ["Pages/OverviewPage.xaml", "Name", "StatusText"];
        yield return ["Pages/OverviewPage.xaml", "Name", "RateText"];
        yield return ["Pages/OverviewPage.xaml", "Name", "SimulatedText"];
        yield return ["Pages/OverviewPage.xaml", "Name", "LimitSentence"];
        yield return ["Pages/OverviewPage.xaml", "Name", "DeviceText"];
        yield return ["Pages/OverviewPage.xaml", "Name", "StateText"];
        yield return ["Pages/OverviewPage.xaml", "Name", "SentenceText"];
        yield return ["Pages/OverviewPage.xaml", "Name", "LimitText"];

        // ChargingPage
        yield return ["Pages/ChargingPage.xaml", "Name", "UnavailableText"];
        yield return ["Pages/ChargingPage.xaml", "Uid", "ChargeBetaChip"];
        yield return ["Pages/ChargingPage.xaml", "Name", "CapabilityText"];
        yield return ["Pages/ChargingPage.xaml", "Name", "ReadBackText"];
        yield return ["Pages/ChargingPage.xaml", "Name", "TopUpText"];
        yield return ["Pages/ChargingPage.xaml", "Uid", "ChargeResetText"];

        // HeatProtectionPage
        yield return ["Pages/HeatProtectionPage.xaml", "Uid", "OverviewSimulated"];
        yield return ["Pages/HeatProtectionPage.xaml", "Name", "NowText"];
        yield return ["Pages/HeatProtectionPage.xaml", "Name", "NotActiveText"];

        // PowerFlowPage
        yield return ["Pages/PowerFlowPage.xaml", "Name", "StateText"];
        yield return ["Pages/PowerFlowPage.xaml", "Uid", "OverviewSimulated"];
        yield return ["Pages/PowerFlowPage.xaml", "Name", "SummaryText"];

        // HistoryPage
        yield return ["Pages/HistoryPage.xaml", "Uid", "OverviewSimulated"];
        yield return ["Pages/HistoryPage.xaml", "Name", "NoteText"];

        // SettingsPage
        yield return ["Pages/SettingsPage.xaml", "Uid", "SettingsNotificationsNote"];
        yield return ["Pages/SettingsPage.xaml", "Uid", "SettingsBetaWarning"];
        yield return ["Pages/SettingsPage.xaml", "Uid", "SettingsBetaReadOnly"];
        yield return ["Pages/SettingsPage.xaml", "Uid", "SettingsCrashNote"];
        yield return ["Pages/SettingsPage.xaml", "Name", "AboutLicence"];
    }

    [Theory]
    [MemberData(nameof(StatusTextBlocks))]
    public void Status_TextBlock_in_Xaml_enables_text_selection(string relativePath, string attrType, string identifier)
    {
        var appDir = AppDir();
        var doc = XDocument.Load(Path.Combine(appDir, relativePath));
        var styleSelectable = ReadSelectableStyles(doc);

        var target = doc.Descendants(PresentationNs + "TextBlock")
            .FirstOrDefault(tb => tb.Attribute(XNs + attrType)?.Value == identifier);

        Assert.NotNull(target);
        Assert.True(IsSelectable(target!, styleSelectable),
            $"{relativePath} TextBlock '{identifier}' must enable IsTextSelectionEnabled=\"True\".");
    }

    [Fact]
    public void Code_built_status_and_error_TextBlocks_enable_text_selection()
    {
        var appDir = AppDir();

        var trayCs = File.ReadAllText(Path.Combine(appDir, "TrayFlyoutPanel.xaml.cs"));
        Assert.Contains("_failedText", trayCs);
        Assert.Contains("_failedText.IsTextSelectionEnabled = true", trayCs);

        var trayXaml = XDocument.Load(Path.Combine(appDir, "TrayFlyoutPanel.xaml"));
        var trayStyles = ReadSelectableStyles(trayXaml);
        Assert.True(trayStyles.GetValueOrDefault("TrayTileTitle"));
        Assert.True(trayStyles.GetValueOrDefault("TrayTileValue"));
        Assert.True(trayStyles.GetValueOrDefault("TrayTileCaption"));

        var historyCs = File.ReadAllText(Path.Combine(appDir, "Pages", "HistoryPage.xaml.cs"));
        Assert.Contains("_message = new() { TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true }", historyCs);
        Assert.Contains("_note = new()", historyCs);
        Assert.Contains("IsTextSelectionEnabled = true", historyCs);

        var overviewXaml = XDocument.Load(Path.Combine(appDir, "Pages", "OverviewPage.xaml"));
        var todayList = overviewXaml.Descendants(PresentationNs + "ItemsControl")
            .Single(i => i.Attribute(XNs + "Name")?.Value == "TodayList");
        var todayTemplateTb = todayList.Descendants(PresentationNs + "TextBlock").FirstOrDefault();
        Assert.NotNull(todayTemplateTb);
        Assert.Equal("True", todayTemplateTb!.Attribute("IsTextSelectionEnabled")?.Value);

        var chargingCs = File.ReadAllText(Path.Combine(appDir, "Pages", "ChargingPage.xaml.cs"));
        Assert.Contains("ChargeRestoreConfirmText", chargingCs);
        Assert.Contains("IsTextSelectionEnabled = true", chargingCs);

        var settingsCs = File.ReadAllText(Path.Combine(appDir, "Pages", "SettingsPage.xaml.cs"));
        Assert.Contains("SettingsBetaConfirmText", settingsCs);
        Assert.Contains("IsTextSelectionEnabled = true", settingsCs);
    }

    [Theory]
    [InlineData("Pages/ChargingPage.xaml", "NoticeInfo")]
    [InlineData("Pages/ChargingPage.xaml", "StatusInfo")]
    [InlineData("Pages/OverviewPage.xaml", "ReportInfo")]
    [InlineData("Pages/OverviewPage.xaml", "PpmInfo")]
    [InlineData("Pages/SettingsPage.xaml", "StatusInfo")]
    [InlineData("WelcomePanel.xaml", "ResultInfo")]
    [InlineData("WelcomePanel.xaml", "PrefsInfo")]
    public void InfoBar_hosts_selectable_TextBlock_in_content(string relativePath, string infoBarName)
    {
        var appDir = AppDir();
        var doc = XDocument.Load(Path.Combine(appDir, relativePath));
        var infoBar = doc.Descendants(PresentationNs + "InfoBar")
            .Single(b => b.Attribute(XNs + "Name")?.Value == infoBarName);

        var contentTb = infoBar.Element(PresentationNs + "InfoBar.Content")?
            .Descendants(PresentationNs + "TextBlock")
            .FirstOrDefault();

        Assert.NotNull(contentTb);
        Assert.Equal("True", contentTb!.Attribute("IsTextSelectionEnabled")?.Value);
    }

    [Fact]
    public void No_TextBlock_inside_interactive_button_or_menu_item_sets_IsTextSelectionEnabled()
    {
        var appDir = AppDir();
        var forbiddenAncestors = new HashSet<string>
        {
            "Button", "ToggleButton", "HyperlinkButton", "NavigationViewItem", "ComboBoxItem", "ToggleSwitch"
        };

        foreach (var file in Directory.GetFiles(appDir, "*.xaml", SearchOption.AllDirectories))
        {
            var doc = XDocument.Load(file);
            foreach (var tb in doc.Descendants(PresentationNs + "TextBlock"))
            {
                if (tb.Attribute("IsTextSelectionEnabled")?.Value != "True")
                    continue;

                var badAncestor = tb.Ancestors()
                    .TakeWhile(a => !(a.Name.Namespace == PresentationNs && (a.Name.LocalName == "Flyout" || a.Name.LocalName == "FlyoutBase.AttachedFlyout")))
                    .FirstOrDefault(a => a.Name.Namespace == PresentationNs && forbiddenAncestors.Contains(a.Name.LocalName));
                Assert.Null(badAncestor);
            }
        }
    }

    [Fact]
    public void Error_surfaces_wire_copy_details_helper_and_resources_define_all_copy_strings()
    {
        var appDir = AppDir();
        foreach (var file in new[]
        {
            Path.Combine(appDir, "Pages", "OverviewPage.xaml.cs"),
            Path.Combine(appDir, "Pages", "ChargingPage.xaml.cs"),
            Path.Combine(appDir, "Pages", "SettingsPage.xaml.cs"),
            Path.Combine(appDir, "WelcomePanel.xaml.cs"),
            Path.Combine(appDir, "TrayFlyoutPanel.xaml.cs"),
        })
        {
            var text = File.ReadAllText(file);
            Assert.Contains("ErrorNoticeHelper", text);
        }

        var stringsDir = Path.Combine(appDir, "Strings");
        var reswFiles = Directory.GetFiles(stringsDir, "Resources.resw", SearchOption.AllDirectories);
        Assert.NotEmpty(reswFiles);

        var requiredKeys = new[]
        {
            "CopyDetails",
            "CopyDetailsTip",
            "CopyDetailsHelp",
            "CopyDetailsCopied",
            "CopyDetailsFailed",
        };

        foreach (var resw in reswFiles)
        {
            var doc = XDocument.Load(resw);
            var map = doc.Root!.Elements("data")
                .Where(e => e.Attribute("name") is not null)
                .ToDictionary(e => e.Attribute("name")!.Value, e => e.Element("value")?.Value ?? string.Empty);

            foreach (var key in requiredKeys)
            {
                Assert.True(map.TryGetValue(key, out var value), $"Missing '{key}' in {resw}");
                Assert.False(string.IsNullOrWhiteSpace(value), $"Empty '{key}' in {resw}");
            }
        }
    }

    private static Dictionary<string, bool> ReadSelectableStyles(XDocument doc)
    {
        var result = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (var style in doc.Descendants(PresentationNs + "Style"))
        {
            if (style.Attribute("TargetType")?.Value != "TextBlock") continue;
            var key = style.Attribute(XNs + "Key")?.Value;
            if (string.IsNullOrEmpty(key)) continue;
            bool selectable = style.Elements(PresentationNs + "Setter")
                .Any(s => s.Attribute("Property")?.Value == "IsTextSelectionEnabled" && s.Attribute("Value")?.Value == "True");
            if (!selectable && style.Attribute("BasedOn")?.Value is { } basedOn)
            {
                var baseKey = ExtractStaticResourceKey(basedOn);
                if (baseKey is not null && result.TryGetValue(baseKey, out var baseVal))
                    selectable = baseVal;
            }
            result[key] = selectable;
        }
        return result;
    }

    private static bool IsSelectable(XElement tb, Dictionary<string, bool> styles)
    {
        if (tb.Attribute("IsTextSelectionEnabled")?.Value == "True")
            return true;
        if (tb.Attribute("Style")?.Value is { } styleAttr && ExtractStaticResourceKey(styleAttr) is { } key)
            return styles.TryGetValue(key, out var v) && v;
        return false;
    }

    private static string? ExtractStaticResourceKey(string value)
    {
        const string prefix = "{StaticResource ";
        if (!value.StartsWith(prefix, StringComparison.Ordinal) || !value.EndsWith("}", StringComparison.Ordinal))
            return null;
        return value.Substring(prefix.Length, value.Length - prefix.Length - 1).Trim();
    }

    private static string AppDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "src", "BatteryCarePortal.App");
            if (Directory.Exists(candidate))
                return candidate;
            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate BatteryCarePortal.App directory.");
    }
}
