using System.Xml.Linq;
using Portal.Core.Localization;
using Xunit;

namespace Portal.Core.Tests;

// The language sheet in Settings > Language: every shipped locale is in it by its own name, one honest line per state, one Apply.
public sealed class LanguageSheetModelTests
{
    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "BatteryCarePortal.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("BatteryCarePortal.sln not found above " + AppContext.BaseDirectory);
    }

    private static string AppFile(params string[] parts) =>
        Path.Combine([RepoRoot(), "src", "BatteryCarePortal.App", .. parts]);

    private static Dictionary<string, string> Strings(string locale) =>
        XDocument.Load(AppFile("Strings", locale, "Resources.resw")).Root!.Elements("data")
            .ToDictionary(d => (string)d.Attribute("name")!, d => (string)d.Element("value")!, StringComparer.Ordinal);

    private static IEnumerable<string> ShippedLocales() =>
        Directory.EnumerateDirectories(AppFile("Strings")).Select(Path.GetFileName).OfType<string>();

    [Fact]
    public void EveryShippedLocale_IsInTheSheet_WithItsNativeName_AndItsResourcesLoad()
    {
        var rows = LanguageSheetState.Rows("en-US").OfType<LanguageInfo>().ToList();
        var locales = ShippedLocales().ToList();
        Assert.Equal(20, locales.Count);
        foreach (var locale in locales)
        {
            var row = rows.SingleOrDefault(r => r.Tag.Equals(locale, StringComparison.OrdinalIgnoreCase));
            Assert.NotNull(row);
            Assert.False(string.IsNullOrWhiteSpace(row!.NativeName), locale + " has no native name");
            if (!locale.StartsWith("en", StringComparison.Ordinal)) Assert.NotEqual(row.EnglishName, row.NativeName);
            var strings = Strings(locale);
            foreach (var key in new[] { "Language_Sheet_Title", "Language_Sheet_Open", "Language_Sheet_Open_Tip", "Language_Sheet_Current", "Language_Sheet_Choice", "Language_Sheet_Blocked", "Language_ApplyButton" })
                Assert.True(strings.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v), $"{locale}: {key}");
            Assert.Contains("{0}", strings["Language_Sheet_Choice"]);
        }
        Assert.Equal(locales.Count, rows.Count);
    }

    [Fact]
    public void TheUsersLanguageComesFirst_ThenEnglish_ThenTheRestAToZ()
    {
        var rows = LanguageSheetState.Rows("de-DE");
        Assert.Equal("de-DE", rows[0]!.Tag);
        Assert.Equal("en-US", rows[1]!.Tag);
        Assert.Null(rows[2]);
        var rest = rows.Skip(3).OfType<LanguageInfo>().Select(r => r.NativeName).ToList();
        Assert.Equal(rest.OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase), rest);
    }

    [Fact]
    public void NothingChosen_ShowsTheCurrentLanguage_AndNoApply()
    {
        var s = LanguageSheetState.Evaluate(new("de-DE", null, "de-DE", false));
        Assert.Equal(LanguageSheetKind.Current, s.Kind);
        Assert.Equal("Deutsch", s.Current.NativeName);
        Assert.Null(s.Chosen);
        Assert.Equal("Language_Sheet_Current", s.StatusKey);
        Assert.False(s.ApplyVisible);
        Assert.False(s.ApplyEnabled);
    }

    [Fact]
    public void ChoosingTheLanguageInUse_IsNotAChoice()
    {
        var s = LanguageSheetState.Evaluate(new("de-DE", "de-DE", null, false));
        Assert.Equal(LanguageSheetKind.Current, s.Kind);
        Assert.Null(s.Chosen);
    }

    [Fact]
    public void AnotherLanguage_ShowsTheRestartLine_AndAnEnabledApply()
    {
        var s = LanguageSheetState.Evaluate(new("en-US", "ja-JP", "en-US", false));
        Assert.Equal(LanguageSheetKind.ChoiceWaiting, s.Kind);
        Assert.Equal("日本語", s.Chosen!.NativeName);
        Assert.Equal("Language_Sheet_Choice", s.StatusKey);
        Assert.True(s.ApplyVisible);
        Assert.True(s.ApplyEnabled);
        Assert.Null(s.ApplyDisabledReasonKey);
    }

    [Fact]
    public void ANewerSettingsFile_BlocksTheSwitch_WithItsOwnLine()
    {
        var s = LanguageSheetState.Evaluate(new("en-US", "fr-FR", null, true));
        Assert.Equal(LanguageSheetKind.Blocked, s.Kind);
        Assert.Equal("Language_Sheet_Blocked", s.StatusKey);
        Assert.False(s.ApplyEnabled);
        Assert.Equal("Language_Sheet_Blocked", s.ApplyDisabledReasonKey);
        var idle = LanguageSheetState.Evaluate(new("en-US", null, null, true));
        Assert.Equal(LanguageSheetKind.Blocked, idle.Kind);
        Assert.False(idle.ApplyVisible);
    }

    [Fact]
    public void AnUnknownTag_FallsBackToTheWindowsLanguage_ThenEnglish()
    {
        Assert.Equal("fr-FR", LanguageSheetState.Evaluate(new("xx-XX", null, "fr-FR", false)).Current.Tag);
        Assert.Equal("en-US", LanguageSheetState.Evaluate(new("xx-XX", null, "yy-YY", false)).Current.Tag);
        Assert.Equal("en-US", LanguageSheetState.Evaluate(new("", null, null, false)).Current.Tag);
    }

    [Fact]
    public void TheStatusLines_AreDifferentForEveryState()
    {
        var keys = new[]
        {
            LanguageSheetState.Evaluate(new("en-US", null, null, false)).StatusKey,
            LanguageSheetState.Evaluate(new("en-US", "fr-FR", null, false)).StatusKey,
            LanguageSheetState.Evaluate(new("en-US", "fr-FR", null, true)).StatusKey,
        };
        Assert.Equal(3, keys.Distinct().Count());
    }

    [Fact]
    public void TheSettingsPage_UsesTheSheet_AndItsModel()
    {
        var code = File.ReadAllText(AppFile("Pages", "SettingsPage.xaml.cs"));
        Assert.Contains("LanguageSheetState.Evaluate", code, StringComparison.Ordinal);
        Assert.Contains("SheetHost.Children.Add(card)", code, StringComparison.Ordinal);
        Assert.DoesNotContain("new Flyout", code, StringComparison.Ordinal);
        Assert.Contains("SettingsLanguageApplyButton", code, StringComparison.Ordinal);
        Assert.Contains("SettingsLanguageSheetLine", code, StringComparison.Ordinal);
        var line = code.IndexOf("var line = new TextBlock", StringComparison.Ordinal);
        Assert.Contains("IsTextSelectionEnabled = true", code[line..code.IndexOf(';', line)], StringComparison.Ordinal);
        Assert.Contains("Strings.IsRightToLeft ? FlowDirection.RightToLeft", code, StringComparison.Ordinal);
        Assert.Contains("HostedButton.Apply(applyHost, apply, state.ApplyVisible, state.ApplyEnabled, tip)", code, StringComparison.Ordinal);
    }

    [Fact]
    public void TheSettingsPage_TrapsTabFocusInTheLanguageSheet_AndDisablesContentBehindIt()
    {
        var presentationNs = (XNamespace)"http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        var xNs = (XNamespace)"http://schemas.microsoft.com/winfx/2006/xaml";
        var doc = XDocument.Load(AppFile("Pages", "SettingsPage.xaml"));

        var sheetHost = doc.Descendants(presentationNs + "Grid")
            .Single(g => g.Attribute(xNs + "Name")?.Value == "SheetHost");
        Assert.Equal("Cycle", sheetHost.Attribute("TabFocusNavigation")?.Value);

        var scroll = doc.Descendants(presentationNs + "ScrollViewer")
            .Single(s => s.Attribute(xNs + "Name")?.Value == "ContentScroll");
        Assert.NotNull(scroll);

        var code = File.ReadAllText(AppFile("Pages", "SettingsPage.xaml.cs"));
        var openIdx = code.IndexOf("void OpenSheet()", StringComparison.Ordinal);
        var closeIdx = code.IndexOf("void CloseSheet()", StringComparison.Ordinal);
        Assert.True(openIdx >= 0 && closeIdx >= 0);

        var openBody = code[openIdx..code.IndexOf('}', openIdx)];
        Assert.Contains("ContentScroll.IsEnabled = false;", openBody, StringComparison.Ordinal);

        var closeBody = code[closeIdx..code.IndexOf('}', closeIdx)];
        var restoreIdx = closeBody.IndexOf("ContentScroll.IsEnabled = true;", StringComparison.Ordinal);
        var focusIdx = closeBody.IndexOf("change.Focus(FocusState.Programmatic);", StringComparison.Ordinal);
        Assert.True(restoreIdx >= 0, "CloseSheet must re-enable ContentScroll.");
        Assert.True(focusIdx > restoreIdx, "ContentScroll must be re-enabled before restoring focus to change.");
    }
}
