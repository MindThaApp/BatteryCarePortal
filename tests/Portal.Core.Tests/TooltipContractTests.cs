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

    [Fact]
    public void All_locales_define_non_empty_a11y_and_tooltip_resources_for_interactive_controls()
    {
        var root = FindRepoRoot();
        var stringsDir = Path.Combine(root, "src", "BatteryCarePortal.App", "Strings");
        var reswFiles = Directory.GetFiles(stringsDir, "Resources.resw", SearchOption.AllDirectories);
        Assert.NotEmpty(reswFiles);

        var requiredKeys = new[]
        {
            "WelcomePage0.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name",
            "WelcomePage1.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name",
            "WelcomePage2.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name",
            "WelcomeBusyRing.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name",
            "WelcomeBusyRing.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.HelpText",
            "WelcomeCrashLink.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name",
            "WelcomeStartupTip", "WelcomeStartupHelp",
            "WelcomeRemindersTip", "WelcomeRemindersHelp",
            "WelcomeCrashSwitchTip", "WelcomeCrashSwitchHelp",
            "FlyoutTopUpTip", "FlyoutTopUpHelp",
            "FlyoutStopTopUpTip", "FlyoutStopTopUpHelp",
            "FlyoutLimitTip", "FlyoutLimitHelp",
            "TrayShowTileHelp", "TrayTileReorderTip", "TrayTileReorderHelp",
            "OverviewTodayEmptyActionTip", "OverviewTodayEmptyActionHelp",
            "OverviewBatteryRingHelp",
            "ChargeBusyRing.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name",
            "ChargeBusyRing.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.HelpText",
            "ChargeBusyRingName", "ChargeBusyRingHelp",
            "ChargeLimitSwitch.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name",
            "ChargeLimitSwitch.[using:Microsoft.UI.Xaml.Controls]ToolTipService.ToolTip",
            "ChargeLimitSwitch.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.HelpText",
            "ChargeValueSlider.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name",
            "ChargeValueSlider.[using:Microsoft.UI.Xaml.Controls]ToolTipService.ToolTip",
            "ChargeValueSlider.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.HelpText",
            "ChargeValueCombo.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name",
            "ChargeValueCombo.[using:Microsoft.UI.Xaml.Controls]ToolTipService.ToolTip",
            "ChargeValueCombo.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.HelpText",
            "HeatEndTopUpSwitch.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name",
            "HeatEndTopUpSwitch.[using:Microsoft.UI.Xaml.Controls]ToolTipService.ToolTip",
            "HeatEndTopUpSwitch.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.HelpText",
            "HeatScale.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name",
            "HeatScale.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.HelpText",
            "HeatScaleHelp",
            "HistoryRangeButtons.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name",
            "HistoryRangeButtons.[using:Microsoft.UI.Xaml.Controls]ToolTipService.ToolTip",
            "HistoryRangeButtons.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.HelpText",
            "HistoryChartHelp",
            "HistoryShowTableNamed", "HistoryShowChartNamed",
            "HistoryShowTableHelp", "HistoryShowChartHelp",
            "AppearanceThemeCombo.[using:Microsoft.UI.Xaml.Controls]ToolTipService.ToolTip",
            "AppearanceThemeCombo.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.HelpText",
            "AppearanceAccentCombo.[using:Microsoft.UI.Xaml.Controls]ToolTipService.ToolTip",
            "AppearanceAccentCombo.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.HelpText",
            "AppearanceMaterialCombo.[using:Microsoft.UI.Xaml.Controls]ToolTipService.ToolTip",
            "AppearanceMaterialCombo.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.HelpText",
            "AppearanceCornersCombo.[using:Microsoft.UI.Xaml.Controls]ToolTipService.ToolTip",
            "AppearanceCornersCombo.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.HelpText",
            "AppearanceDensityCombo.[using:Microsoft.UI.Xaml.Controls]ToolTipService.ToolTip",
            "AppearanceDensityCombo.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.HelpText",
            "AppearanceMotionCombo.[using:Microsoft.UI.Xaml.Controls]ToolTipService.ToolTip",
            "AppearanceMotionCombo.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.HelpText",
            "AppearanceTextSizeCombo.[using:Microsoft.UI.Xaml.Controls]ToolTipService.ToolTip",
            "AppearanceTextSizeCombo.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.HelpText",
            "SettingsNotifyLimit.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name",
            "SettingsNotifyLimit.[using:Microsoft.UI.Xaml.Controls]ToolTipService.ToolTip",
            "SettingsNotifyLimit.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.HelpText",
            "SettingsNotifyPlugInTip", "SettingsNotifyPlugInHelp",
            "SettingsNotifyTopUp.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name",
            "SettingsNotifyTopUp.[using:Microsoft.UI.Xaml.Controls]ToolTipService.ToolTip",
            "SettingsNotifyTopUp.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.HelpText",
            "SettingsBetaSwitch.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name",
            "SettingsBetaSwitch.[using:Microsoft.UI.Xaml.Controls]ToolTipService.ToolTip",
            "SettingsBetaSwitch.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.HelpText",
            "SettingsCrashSwitch.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name",
            "SettingsCrashSwitch.[using:Microsoft.UI.Xaml.Controls]ToolTipService.ToolTip",
            "SettingsCrashSwitch.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.HelpText",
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

    [Fact]
    public void Xaml_uia_contracts_hold_for_names_tabstops_and_selectable_status_text()
    {
        var root = FindRepoRoot();
        var appDir = Path.Combine(root, "src", "BatteryCarePortal.App");

        // No hardcoded English AutomationProperties.Name in any XAML file.
        foreach (var xamlFile in Directory.GetFiles(appDir, "*.xaml", SearchOption.AllDirectories)
            .Where(p => !p.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") &&
                        !p.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")))
        {
            var doc = XDocument.Load(xamlFile);
            foreach (var el in doc.Descendants())
                Assert.Null(el.Attribute("AutomationProperties.Name"));
        }

        // WelcomePanel ScrollViewers carry x:Uid and do not force IsTabStop="True" in XAML.
        var welcomeDoc = XDocument.Load(Path.Combine(appDir, "WelcomePanel.xaml"));
        foreach (var name in new[] { "Page0", "Page1", "Page2" })
        {
            var sv = welcomeDoc.Descendants(PresentationNs + "ScrollViewer")
                .Single(s => s.Attribute(XNs + "Name")?.Value == name);
            Assert.NotNull(sv.Attribute(XNs + "Uid"));
            Assert.Null(sv.Attribute("IsTabStop"));
        }
        var welcomeBusy = welcomeDoc.Descendants(PresentationNs + "ProgressRing")
            .Single(r => r.Attribute(XNs + "Name")?.Value == "BusyRing");
        Assert.Equal("WelcomeBusyRing", welcomeBusy.Attribute(XNs + "Uid")?.Value);

        // ChargingPage BusyRing & selectable status text.
        var chargingDoc = XDocument.Load(Path.Combine(appDir, "Pages", "ChargingPage.xaml"));
        var chargeBusy = chargingDoc.Descendants(PresentationNs + "ProgressRing")
            .Single(r => r.Attribute(XNs + "Name")?.Value == "BusyRing");
        Assert.Equal("ChargeBusyRing", chargeBusy.Attribute(XNs + "Uid")?.Value);
        AssertSelectable(chargingDoc, "UnavailableText", "ReadBackText", "NoticeMessageText", "CapabilityText", "TopUpText");

        // HistoryPage RangeButtons has x:Uid.
        var historyDoc = XDocument.Load(Path.Combine(appDir, "Pages", "HistoryPage.xaml"));
        var range = historyDoc.Descendants(PresentationNs + "RadioButtons")
            .Single(r => r.Attribute(XNs + "Name")?.Value == "RangeButtons");
        Assert.Equal("HistoryRangeButtons", range.Attribute(XNs + "Uid")?.Value);
        AssertSelectable(historyDoc, "NoteText");

        // OverviewPage, HeatProtectionPage, PowerFlowPage, TrayFlyoutPanel selectable status/reading text.
        AssertSelectable(XDocument.Load(Path.Combine(appDir, "Pages", "OverviewPage.xaml")),
            "LevelText", "StatusText", "RateText", "LimitSentence", "DeviceText", "StateText", "SentenceText", "LimitText");
        AssertSelectable(XDocument.Load(Path.Combine(appDir, "Pages", "HeatProtectionPage.xaml")),
            "NowText", "WhatText", "NotActiveText");
        AssertSelectable(XDocument.Load(Path.Combine(appDir, "Pages", "PowerFlowPage.xaml")),
            "StateText", "SummaryText", "LegendText");
        AssertSelectable(XDocument.Load(Path.Combine(appDir, "TrayFlyoutPanel.xaml")),
            "HeaderText", "DeviceText");
        AssertSelectable(welcomeDoc, "DetailText", "LimitText", "UnavailableText", "PpmText", "StartupDetail", "FreeText");

        // No code-behind assigns a non-empty InfoBar.Message directly (all InfoBars use InfoBarHelper.Show for selectable content).
        foreach (var csFile in Directory.GetFiles(appDir, "*.cs", SearchOption.AllDirectories)
            .Where(p => !p.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") &&
                        !p.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")))
        {
            if (Path.GetFileName(csFile) == "InfoBarHelper.cs") continue;
            foreach (string line in File.ReadLines(csFile))
            {
                if (line.Contains("Info.Message =", StringComparison.Ordinal))
                    Assert.Contains("string.Empty", line);
            }
        }

        // PowerFlowView is keyboard-focusable and sets HelpText.
        string pfSource = File.ReadAllText(Path.Combine(root, "src", "Portal.Core.UI", "Controls", "PowerFlowView.xaml.cs"));
        Assert.Contains("IsTabStop = true", pfSource);
        Assert.Contains("AutomationProperties.SetHelpText", pfSource);

        // ThemeResources skips Known() when High Contrast is active.
        string themeSource = File.ReadAllText(Path.Combine(appDir, "Controls", "ThemeResources.cs"));
        Assert.Contains("IsHighContrast()", themeSource);
    }

    private static void AssertSelectable(XDocument doc, params string[] names)
    {
        foreach (string name in names)
        {
            var tb = doc.Descendants(PresentationNs + "TextBlock")
                .Single(t => t.Attribute(XNs + "Name")?.Value == name);
            Assert.Equal("True", tb.Attribute("IsTextSelectionEnabled")?.Value);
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
