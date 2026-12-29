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
    public void LanguageRestart_Run_returns_bool_and_stays_open_when_launch_fails()
    {
        var steps = new List<string>();
        bool restarted = LanguageRestart.Run(
            dismissPrompt: () => steps.Add("Dismiss"),
            onExit: () => steps.Add("OnExit"),
            launch: () => { steps.Add("Launch"); return false; },
            isCheckRun: false,
            exitApp: () => steps.Add("Exit"));

        Assert.False(restarted);
        Assert.Equal(["Dismiss", "OnExit", "Launch"], steps);
    }

    [Fact]
    public void SettingsPage_closes_language_sheet_before_showing_save_error()
    {
        string text = ReadAppFile("Pages", "SettingsPage.xaml.cs");
        int catchIndex = text.IndexOf("App.Instance?.ChangeLanguage(language.Tag)", StringComparison.Ordinal);
        Assert.True(catchIndex >= 0);
        string snippet = text.Substring(catchIndex, Math.Min(450, text.Length - catchIndex));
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
