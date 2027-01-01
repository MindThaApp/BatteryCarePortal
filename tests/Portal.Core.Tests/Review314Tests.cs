using System.Xml.Linq;
using Portal.Core.Localization;
using Xunit;

namespace Portal.Core.Tests;

public sealed class Review314Tests
{
    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "BatteryCarePortal.sln")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Could not find BatteryCarePortal repo root.");
    }

    private static string ReadAppFile(params string[] parts) =>
        File.ReadAllText(Path.Combine([FindRepoRoot(), "src", "BatteryCarePortal.App", .. parts]));

    [Fact]
    public void LanguageRestart_Run_runs_onExit_before_launch_and_recovers_on_failure()
    {
        var failedSteps = new List<string>();
        bool restarted = LanguageRestart.Run(
            dismissPrompt: () => failedSteps.Add("Dismiss"),
            onExit: () => failedSteps.Add("OnExit"),
            launch: () => { failedSteps.Add("Launch"); return false; },
            isCheckRun: false,
            exitApp: () => failedSteps.Add("Exit"),
            onLaunchFailed: () => failedSteps.Add("OnLaunchFailed"));

        Assert.False(restarted);
        Assert.Equal(["Dismiss", "OnExit", "Launch", "OnLaunchFailed"], failedSteps);

        var okSteps = new List<string>();
        bool ok = LanguageRestart.Run(
            dismissPrompt: () => okSteps.Add("Dismiss"),
            onExit: () => okSteps.Add("OnExit"),
            launch: () => { okSteps.Add("Launch"); return true; },
            isCheckRun: false,
            exitApp: () => okSteps.Add("Exit"),
            onLaunchFailed: () => okSteps.Add("OnLaunchFailed"));

        Assert.True(ok);
        Assert.Equal(["Dismiss", "OnExit", "Launch", "Exit"], okSteps);
    }

    [Fact]
    public void Language_restart_failure_is_surfaced_to_user_and_localized_in_all_20_languages()
    {
        string app = ReadAppFile("App.xaml.cs");
        string settings = ReadAppFile("Pages", "SettingsPage.xaml.cs");
        string heat = ReadAppFile("Pages", "HeatProtectionPage.xaml.cs");

        Assert.Contains("public bool ChangeLanguage(", app, StringComparison.Ordinal);
        Assert.Contains("LanguageRestartFailed", app, StringComparison.Ordinal);
        Assert.Contains("Language_RestartFailed", settings, StringComparison.Ordinal);
        Assert.DoesNotContain("ShowError(string textKey, Exception ex)", heat, StringComparison.Ordinal);

        string stringsDir = Path.Combine(FindRepoRoot(), "src", "BatteryCarePortal.App", "Strings");
        var reswFiles = Directory.GetFiles(stringsDir, "Resources.resw", SearchOption.AllDirectories);
        Assert.Equal(20, reswFiles.Length);
        foreach (string path in reswFiles)
        {
            var doc = XDocument.Load(path);
            bool hasKey = doc.Descendants("data")
                .Any(e => e.Attribute("name")?.Value == "Language_RestartFailed"
                          && !string.IsNullOrWhiteSpace(e.Element("value")?.Value));
            Assert.True(hasKey, $"Missing 'Language_RestartFailed' in {path}");
        }
    }

    [Fact]
    public void SettingsPage_closes_language_sheet_before_showing_save_error()
    {
        string text = ReadAppFile("Pages", "SettingsPage.xaml.cs");
        int langIndex = text.IndexOf("ChangeLanguage(language.Tag)", StringComparison.Ordinal);
        Assert.True(langIndex >= 0);
        int catchIndex = text.IndexOf("catch", langIndex, StringComparison.Ordinal);
        Assert.True(catchIndex > langIndex, "Expected catch block after ChangeLanguage.");
        string snippet = text.Substring(catchIndex, Math.Min(350, text.Length - catchIndex));
        int closeIndex = snippet.IndexOf("CloseSheet()", StringComparison.Ordinal);
        int applyIndex = snippet.IndexOf("ApplyStateModel()", StringComparison.Ordinal);
        Assert.True(closeIndex >= 0, "Expected CloseSheet() in language apply catch block.");
        Assert.True(applyIndex > closeIndex, "CloseSheet() must run before ApplyStateModel().");
    }

    [Fact]
    public void LanguageKeepWindow_does_not_override_enter_on_go_back_button()
    {
        string text = ReadAppFile("LanguageKeepWindow.cs");
        Assert.DoesNotContain("VirtualKey.Enter", text, StringComparison.Ordinal);
    }

    [Fact]
    public void App_pages_do_not_show_raw_exception_message_in_infobars()
    {
        Assert.DoesNotContain("Strings.Get(\"PageRefreshFailed\"), ex.Message", ReadAppFile("Pages", "PowerFlowPage.xaml.cs"), StringComparison.Ordinal);
        Assert.DoesNotContain("Strings.Get(textKey), ex.Message", ReadAppFile("Pages", "HeatProtectionPage.xaml.cs"), StringComparison.Ordinal);
        Assert.DoesNotContain("Strings.Get(\"PageRefreshFailed\"), ex.Message", ReadAppFile("Pages", "HeatProtectionPage.xaml.cs"), StringComparison.Ordinal);
        Assert.DoesNotContain("Strings.Get(\"PageRefreshFailed\"), ex.Message", ReadAppFile("Pages", "OverviewPage.xaml.cs"), StringComparison.Ordinal);
        Assert.DoesNotContain("Strings.Get(\"SettingsAboutFailed\"), ex.Message", ReadAppFile("Pages", "SettingsPage.xaml.cs"), StringComparison.Ordinal);
        Assert.DoesNotContain("Strings.Get(\"SettingsAboutFailed\"), ex.Message", ReadAppFile("WelcomePanel.xaml.cs"), StringComparison.Ordinal);
        Assert.DoesNotContain("ShowPrefsResult(InfoBarSeverity.Error, ex.Message)", ReadAppFile("WelcomePanel.xaml.cs"), StringComparison.Ordinal);
    }
}
