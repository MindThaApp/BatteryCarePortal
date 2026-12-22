using System.Text.RegularExpressions;
using Xunit;

namespace Portal.Core.Tests;

/// <summary>
/// The app starts where Windows has no switcher (a desktop without the shell): setting IsShownInSwitchers there throws
/// E_NOTIMPL, which ended every start on such a desktop with 0xC000027B before the first window.
/// </summary>
public sealed class ShellFreeStartTests
{
    private static string FindRepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "src", "BatteryCarePortal.App"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new DirectoryNotFoundException("repo root");
    }

    [Fact]
    public void Every_switcher_setting_is_guarded()
    {
        string app = Path.Combine(FindRepoRoot(), "src", "BatteryCarePortal.App");
        var unguarded = new List<string>();
        foreach (string file in Directory.EnumerateFiles(app, "*.cs", SearchOption.AllDirectories))
        {
            if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")) continue;
            string[] lines = File.ReadAllLines(file);
            for (int i = 0; i < lines.Length; i++)
            {
                if (!Regex.IsMatch(lines[i], @"IsShownInSwitchers\s*=")) continue;
                bool guarded = lines[i].Contains("try") && i + 1 < lines.Length && lines[i + 1].Contains("catch (NotImplementedException)");
                if (!guarded) unguarded.Add($"{Path.GetFileName(file)}:{i + 1}");
            }
        }
        Assert.Empty(unguarded);
    }
}
