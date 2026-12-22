using System.Text.RegularExpressions;
using Xunit;

namespace Portal.Core.Tests;

/// <summary>
/// A tooltip still open when a window closes crashes Microsoft.UI.Xaml while the tree shuts down. Every window closes its
/// open tooltips in its own Closed handler, unconditionally, through the shared helper.
/// </summary>
public sealed class WindowCloseToolTipTests
{
    private static string Root => ChargingPageRecoveryActionsTests.RepoRoot();

    [Fact]
    public void The_shared_helper_closes_open_tooltips()
    {
        string source = File.ReadAllText(Path.Combine(Root, "src", "Portal.Core.UI", "WindowTeardown.cs"));
        int start = source.IndexOf("public static void CloseOpenToolTips(", StringComparison.Ordinal);
        Assert.True(start >= 0, "Missing WindowTeardown.CloseOpenToolTips");
        string body = source[start..source.IndexOf("\n    }", start, StringComparison.Ordinal)];
        Assert.Contains("GetOpenPopupsForXamlRoot", body, StringComparison.Ordinal);
        Assert.Contains("is ToolTip", body, StringComparison.Ordinal);
        Assert.Contains("IsOpen = false", body, StringComparison.Ordinal);
    }

    [Fact]
    public void Every_window_closes_its_open_tooltips_when_it_closes()
    {
        var windows = new List<string>();
        foreach (string file in Directory.EnumerateFiles(Path.Combine(Root, "src"), "*.cs", SearchOption.AllDirectories))
        {
            string sep = Path.DirectorySeparatorChar.ToString();
            if (file.Contains(sep + "obj" + sep) || file.Contains(sep + "bin" + sep)) continue;
            string source = File.ReadAllText(file);
            foreach (Match m in Regex.Matches(source, @"\bclass\s+(\w+)\s*:\s*(?:Microsoft\.UI\.Xaml\.)?Window\b"))
            {
                windows.Add(m.Groups[1].Value);
                // In the window's own Closed handler, as a top-level statement (never inside a condition).
                bool wired = Regex.Matches(source, @"(?<![.\w])Closed\s*\+=\s*\(_, _\)\s*=>\s*(?<body>\{[\s\S]*?\n\s*\};|[^;]*;)")
                    .Any(h => Regex.IsMatch(h.Groups["body"].Value, @"^\s*\{?[^{}]*?WindowTeardown\.CloseOpenToolTips\(Content\?\.XamlRoot\)"));
                Assert.True(wired, $"{m.Groups[1].Value} does not close its open tooltips in Closed.");
            }
        }
        Assert.Contains("MainWindow", windows);
        Assert.Contains("TrayFlyoutWindow", windows);
        Assert.Contains("WelcomeWindow", windows);
        Assert.Contains("WhatsNewWindow", windows);
    }
}
