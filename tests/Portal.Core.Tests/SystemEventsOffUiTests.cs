using System.Text.RegularExpressions;
using Portal.Core.Services;
using Xunit;

namespace Portal.Core.Tests;

/// <summary>A SystemEvents handler that is added with WinUI's synchronization context never runs.</summary>
public sealed class SystemEventsOffUiTests
{
    [Fact]
    public void The_handler_is_added_without_the_threads_context_which_is_there_again_afterwards()
    {
        SynchronizationContext? before = SynchronizationContext.Current;
        var ui = new SynchronizationContext();
        try
        {
            SynchronizationContext.SetSynchronizationContext(ui);
            SynchronizationContext? during = ui;
            SystemEventsOffUi.Add(() => during = SynchronizationContext.Current);
            Assert.Null(during);
            Assert.Same(ui, SynchronizationContext.Current);

            Assert.Throws<InvalidOperationException>(() => SystemEventsOffUi.Add(() => throw new InvalidOperationException()));
            Assert.Same(ui, SynchronizationContext.Current);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(before);
        }
    }

    // These would start to change the charge limit at moments when nothing happens today. That is a decision of its own, with a
    // test on a real laptop, so they stay as they are until then.
    private static readonly string[] NotYet =
    [
        "AppServices.cs PowerModeChanged",
        "AppServices.cs SessionEnding",
    ];

    [Fact]
    public void Every_handler_is_added_off_the_ui_context()
    {
        string sep = Path.DirectorySeparatorChar.ToString();
        var direct = new List<string>();
        foreach (string file in Directory.EnumerateFiles(Path.Combine(ChargingPageRecoveryActionsTests.RepoRoot(), "src"), "*.cs", SearchOption.AllDirectories))
        {
            if (file.Contains(sep + "obj" + sep, StringComparison.Ordinal) || file.Contains(sep + "bin" + sep, StringComparison.Ordinal)) continue;
            foreach (string line in File.ReadAllLines(file))
                if (Regex.Match(line, @"SystemEvents\.(\w+)\s*\+=") is { Success: true } added && !line.Contains("SystemEventsOffUi.Add(() =>", StringComparison.Ordinal))
                    direct.Add(Path.GetFileName(file) + " " + added.Groups[1].Value);
        }
        Assert.Equal(NotYet, direct.Order(StringComparer.Ordinal));
    }
}
