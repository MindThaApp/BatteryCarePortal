using System.Text.RegularExpressions;
using Portal.Core.Services;
using Xunit;

namespace Portal.Core.Tests;

/// <summary>
/// A start from a notification click (or any other COM start) must not read the activation arguments before the
/// notification manager is registered: Windows App SDK then ends the process (0xc0000409). A second copy and a check run
/// never register, so they never read them on such a start; the first instance registers first, then reads.
/// </summary>
public sealed class NotificationStartOrderTests
{
    [Theory]
    [InlineData("----AppNotificationActivated:")]
    [InlineData("----AppNotificationActivated:page=Charging")]
    [InlineData("-Embedding")]
    [InlineData("/Embedding")]
    [InlineData("-EMBEDDING")]
    public void Notification_or_com_start_never_reads_activation(string arg)
    {
        Assert.False(LaunchActivation.MayReadActivation([arg]));
        Assert.False(LaunchActivation.MayReadActivation(["--check-run", "--offscreen", arg]));
    }

    [Fact]
    public void The_check_run_crash_command_line_is_a_notification_start()
    {
        // The exact arguments of the walk's crash: the marker and -Embedding after the check-run switches.
        Assert.False(LaunchActivation.MayReadActivation(["--check-run", "--offscreen", "--exit-after=25", "--data-root=C:\\x", "----AppNotificationActivated:", "-Embedding"]));
    }

    [Theory]
    [InlineData]
    [InlineData("--check-run")]
    [InlineData("--offscreen", "--exit-after=25")]
    [InlineData("Embedding")]
    public void Plain_start_may_read_activation(params string[] args) =>
        Assert.True(LaunchActivation.MayReadActivation(args));

    [Fact]
    public void Every_activation_read_is_guarded_and_the_first_instance_registers_first()
    {
        string root = FindRepoRoot();
        foreach (string file in new[] { "Program.cs", "App.xaml.cs" })
        {
            string source = File.ReadAllText(Path.Combine(root, "src", "BatteryCarePortal.App", file));
            foreach (string method in MethodsCalling(source, "GetActivatedEventArgs"))
            {
                int read = method.IndexOf("GetActivatedEventArgs", StringComparison.Ordinal);
                int guard = method.IndexOf("MayReadActivation", StringComparison.Ordinal);
                Assert.True(guard >= 0 && guard < read, $"{file}: GetActivatedEventArgs is read without a MayReadActivation check before it.");
            }
        }

        string app = File.ReadAllText(Path.Combine(root, "src", "BatteryCarePortal.App", "App.xaml.cs"));
        string launched = MethodsCalling(app, "GetActivatedEventArgs").Single();
        int register = launched.IndexOf("AppToasts.Register()", StringComparison.Ordinal);
        Assert.True(register >= 0 && register < launched.IndexOf("GetActivatedEventArgs", StringComparison.Ordinal),
            "App.xaml.cs: the first instance must register for notifications before it reads the activation arguments.");
    }

    [Fact]
    public void The_redirect_path_never_registers_or_unregisters_for_notifications()
    {
        string program = File.ReadAllText(Path.Combine(FindRepoRoot(), "src", "BatteryCarePortal.App", "Program.cs"));
        Assert.DoesNotContain("AppNotificationManager", program, StringComparison.Ordinal);
        Assert.DoesNotContain("AppToasts.Register", program, StringComparison.Ordinal);
    }

    /// <summary>The text of each method (from its signature to the next member) that calls <paramref name="call"/>.</summary>
    private static IEnumerable<string> MethodsCalling(string source, string call)
    {
        var starts = Regex.Matches(source, @"^\s*(?:(?:public|private|internal|protected|static|override|async|unsafe)\s+)+[\w<>\[\]?,\s]+\s+\w+\s*\(",
            RegexOptions.Multiline).Select(m => m.Index).Append(source.Length).ToArray();
        for (int i = 0; i + 1 < starts.Length; i++)
        {
            string method = source[starts[i]..starts[i + 1]];
            if (method.Contains(call, StringComparison.Ordinal)) yield return method;
        }
    }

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
