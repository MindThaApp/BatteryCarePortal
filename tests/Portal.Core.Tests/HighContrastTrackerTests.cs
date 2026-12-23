using System.Text.RegularExpressions;
using Portal.Core.Theming;
using Xunit;

namespace Portal.Core.Tests;

/// <summary>
/// A live High Contrast switch is noticed through more than one Windows event, and those events also come for other reasons
/// (accent, theme). The app acts once per real switch, never for the others, and never after it closed.
/// </summary>
public sealed class HighContrastTrackerTests
{
    [Theory]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    [InlineData(false, false, false)]
    [InlineData(true, true, false)]
    [InlineData(false, null, false)]
    [InlineData(true, null, false)]
    public void Only_a_really_different_state_is_a_change(bool last, bool? now, bool expected)
        => Assert.Equal(expected, HighContrastTracker.IsChange(last, now));

    [Fact]
    public void Two_events_for_one_switch_act_once_and_switching_back_acts_again()
    {
        var tracker = new HighContrastTracker(isOn: false);
        Assert.True(tracker.Observe(true));
        Assert.False(tracker.Observe(true));
        Assert.True(tracker.IsOn);
        Assert.True(tracker.Observe(false));
        Assert.False(tracker.Observe(false));
        Assert.False(tracker.IsOn);
    }

    [Fact]
    public void A_failed_read_keeps_the_known_state()
    {
        var tracker = new HighContrastTracker(isOn: false);
        Assert.True(tracker.Observe(true));
        Assert.False(tracker.Observe(null));
        Assert.True(tracker.IsOn);
        Assert.False(tracker.Observe(true));
    }

    [Fact]
    public void Nothing_acts_after_the_app_closed()
    {
        var tracker = new HighContrastTracker(isOn: false);
        tracker.Close();
        Assert.True(tracker.IsClosed);
        Assert.False(tracker.Observe(true));
        Assert.False(tracker.IsOn);
    }

    [Fact]
    public void Only_the_watcher_listens_to_windows_for_a_high_contrast_switch()
    {
        var themeWatches = new List<string>();
        foreach (string file in Directory.EnumerateFiles(Path.Combine(Root, "src"), "*.cs", SearchOption.AllDirectories)
                     .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                              && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar, StringComparison.Ordinal)))
        {
            string name = Path.GetFileName(file);
            if (name == "HighContrastWatcher.cs") continue;
            string source = File.ReadAllText(file);
            Assert.False(Regex.IsMatch(source, @"(?<!HighContrastWatcher)\.HighContrastChanged\s*[+-]="), name + " listens to Windows itself");
            for (int i = 0; i < Regex.Matches(source, @"\.ColorValuesChanged\s*\+=").Count; i++) themeWatches.Add(name);
        }
        // The one other colour watch follows the Windows theme for the caption buttons; it never re-applies the appearance.
        Assert.Equal(new[] { "AppAppearance.cs" }, themeWatches);
        string caption = AccentThemeResourcesTests.Method(App("AppAppearance.cs"), "private static void HookWindowsTheme(");
        Assert.DoesNotContain("Apply(", caption, StringComparison.Ordinal);
        Assert.DoesNotContain("ApplyMaterial", caption, StringComparison.Ordinal);
        Assert.DoesNotContain("SystemBackdrop", caption, StringComparison.Ordinal);
    }

    [Fact]
    public void The_watcher_handlers_only_post_and_the_posted_check_acts_on_a_real_change_only()
    {
        string source = App("HighContrastWatcher.cs");
        Assert.Contains("private static void OnColorValuesChanged(UISettings sender, object args) => _queue?.TryEnqueue(Check);", source, StringComparison.Ordinal);
        Assert.Contains("private static void OnHighContrastEvent(AccessibilitySettings sender, object args) => _queue?.TryEnqueue(Check);", source, StringComparison.Ordinal);
        Assert.Contains("ColorValuesChanged += OnColorValuesChanged;", source, StringComparison.Ordinal);
        Assert.Contains("HighContrastChanged += OnHighContrastEvent;", source, StringComparison.Ordinal);
        Assert.Single(Regex.Matches(source, @"\.ColorValuesChanged\s*\+="));
        Assert.Single(Regex.Matches(source, @"\.HighContrastChanged\s*\+= OnHighContrastEvent"));
        Assert.DoesNotContain("Backdrop", source, StringComparison.Ordinal);

        string check = AccentThemeResourcesTests.Method(source, "private static void Check(");
        Assert.Matches(@"if \(Tracker\.IsClosed \|\| !Tracker\.Observe\(Read\(\)\)\) return;[\s\S]*HighContrastChanged\?\.Invoke\(\);", check);

        // Each subscription has a try of its own, and a refused one is logged with its type and code.
        string start = AccentThemeResourcesTests.Method(source, "public static void Start(");
        Assert.Matches(@"try\s*\{[^}]*ColorValuesChanged \+=[^}]*\}\s*catch \(Exception \w+\)\s*\{[^}]*LogRefused\([^}]*\}\s*try\s*\{[^}]*HighContrastChanged \+=[^}]*\}\s*catch \(Exception \w+\)\s*\{[^}]*LogRefused\(", start);
        Assert.Contains("0x{e.HResult:X8}", source, StringComparison.Ordinal);
    }

    [Fact]
    public void The_window_and_the_code_drawn_controls_follow_the_watcher_and_it_stops_before_the_app_closes()
    {
        Assert.Contains("HighContrastWatcher.HighContrastChanged += () => Apply(_current);", App("AppAppearance.cs"), StringComparison.Ordinal);
        Assert.Contains("window.Closed += (_, _) => HighContrastWatcher.Stop();", App("AppAppearance.cs"), StringComparison.Ordinal);
        foreach (string[] file in new[]
                 {
                     new[] { "Controls", "BatteryRing.cs" }, new[] { "Controls", "HistoryChartView.cs" }, new[] { "Controls", "ThemeResources.cs" },
                     new[] { "Pages", "HeatProtectionPage.xaml.cs" }, new[] { "TrayFlyoutPanel.xaml.cs" },
                 })
            Assert.Contains("HighContrastWatcher.FollowWhileLoaded(", App(file), StringComparison.Ordinal);

        string exit = AccentThemeResourcesTests.Method(App("App.xaml.cs"), "public void ExitApplication(");
        int stop = exit.IndexOf("HighContrastWatcher.Stop();", StringComparison.Ordinal);
        Assert.True(stop >= 0 && stop < exit.IndexOf("Close()", StringComparison.Ordinal), "the watcher must stop before the windows close");
    }

    private static string Root => ChargingPageRecoveryActionsTests.RepoRoot();

    private static string App(params string[] parts) =>
        File.ReadAllText(Path.Combine(new[] { Root, "src", "BatteryCarePortal.App" }.Concat(parts).ToArray()));
}