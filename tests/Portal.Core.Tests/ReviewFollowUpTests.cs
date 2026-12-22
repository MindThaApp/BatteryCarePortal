using System.Text.RegularExpressions;
using Portal.Core.Battery;
using Xunit;

namespace Portal.Core.Tests;

/// <summary>Tooltips that describe the action on screen, the close order of windows, and small source rules.</summary>
public sealed class ReviewFollowUpTests
{
    private static string Root => ChargingPageRecoveryActionsTests.RepoRoot();

    private static string Read(params string[] parts) => File.ReadAllText(Path.Combine([Root, "src", .. parts]));

    [Fact]
    public void A_tooltip_that_is_not_text_is_kept()
    {
        object own = new object();
        Assert.Same(own, ControlHints.For(enabled: true, disabledReason: null, own, "help").ToolTip);
        Assert.Equal("why", ControlHints.For(enabled: false, disabledReason: "why", own, "help").ToolTip);

        string page = Read("BatteryCarePortal.App", "Pages", "ChargingPage.xaml.cs");
        Assert.DoesNotContain("GetToolTip(control) as string", page, StringComparison.Ordinal);
    }

    [Fact]
    public void Each_notice_button_tooltip_describes_the_action_it_shows()
    {
        (string putBackTip, string putBackHelp) = ChargingNoticeHints.Primary(reapply: true);
        (string useAppTip, string useAppHelp) = ChargingNoticeHints.Primary(reapply: false);
        (string keepTip, string keepHelp) = ChargingNoticeHints.Secondary;
        string[] keys = { putBackTip, putBackHelp, useAppTip, useAppHelp, keepTip, keepHelp };
        Assert.Equal(keys.Length, keys.Distinct(StringComparer.Ordinal).Count());

        string resw = Read("BatteryCarePortal.App", "Strings", "en-US", "Resources.resw");
        foreach (string key in keys) Assert.Contains($"<data name=\"{key}\"", resw, StringComparison.Ordinal);

        string page = Read("BatteryCarePortal.App", "Pages", "ChargingPage.xaml.cs");
        int show = page.IndexOf("private void ShowNotice(", StringComparison.Ordinal);
        string body = page[show..page.IndexOf("\n    }", show, StringComparison.Ordinal)];
        Assert.Contains("ChargingNoticeHints.Primary(reapply: true)", body, StringComparison.Ordinal);
        Assert.Contains("ChargingNoticeHints.Primary(reapply: false)", body, StringComparison.Ordinal);
        Assert.Contains("ChargingNoticeHints.Secondary", body, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("MainWindow.xaml.cs", "public MainWindow()")]
    [InlineData("TrayFlyoutWindow.cs", "public TrayFlyoutWindow()")]
    [InlineData("WelcomeWindow.cs", "public WelcomeWindow(Window owner)")]
    [InlineData("WhatsNewWindow.cs", "private WhatsNewWindow(Window owner, WhatsNewWindowViewState state)")]
    public void Closing_open_tooltips_is_the_last_close_step_of_every_window(string file, string constructor)
    {
        string source = Read("BatteryCarePortal.App", file);
        int start = source.IndexOf(constructor, StringComparison.Ordinal);
        Assert.True(start >= 0, constructor);
        int end = source.IndexOf("\n    }", start, StringComparison.Ordinal);
        string body = source[start..end];
        int call = body.LastIndexOf("WindowTeardown.CloseOpenToolTips(Content?.XamlRoot)", StringComparison.Ordinal);
        Assert.True(call >= 0, file);
        // Registered last in the constructor, and the last call in its handler: nothing follows it.
        string after = body[(call + "WindowTeardown.CloseOpenToolTips(Content?.XamlRoot)".Length)..];
        Assert.Matches(@"^[\s;}\)]*$", after);
        Assert.Equal(1, Regex.Matches(body, @"(?<![.\w])Closed\s*\+=").Count);
    }

    [Fact]
    public void Small_source_rules()
    {
        Assert.DoesNotContain("_hwnd =WinRT", Read("BatteryCarePortal.App", "TrayFlyoutWindow.cs"), StringComparison.Ordinal);
        // UISettings is made inside the try that reads it, so a failure to create it is caught too.
        Assert.DoesNotContain("static readonly UISettings", Read("Portal.Core.UI", "ThemeBrushes.cs"), StringComparison.Ordinal);
    }
}
