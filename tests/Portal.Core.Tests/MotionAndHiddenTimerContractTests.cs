using Xunit;

namespace Portal.Core.Tests;

public sealed class MotionAndHiddenTimerContractTests
{
    private static string ReadSource(params string[] parts)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "src", "BatteryCarePortal.App")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return File.ReadAllText(Path.Combine([dir!.FullName, .. parts]));
    }

    [Fact]
    public void WelcomePanel_ReturnsNoneWhenWindowsAnimationsAreOffAndSubscribesUiSettings()
    {
        var src = ReadSource("src", "BatteryCarePortal.App", "WelcomePanel.xaml.cs");
        Assert.Contains("if (!windowsAnimations) return PageMotion.None;", src, StringComparison.Ordinal);
        Assert.DoesNotContain("if (!windowsAnimations) return PageMotion.FadeQuick;", src, StringComparison.Ordinal);
        Assert.Contains("SharedUiSettings.AnimationsEnabledChanged += OnAnimationsEnabledChanged;", src, StringComparison.Ordinal);
        Assert.Contains("SharedUiSettings.AnimationsEnabledChanged -= OnAnimationsEnabledChanged;", src, StringComparison.Ordinal);
    }

    [Fact]
    public void FlowRiver_FollowsSystemAnimationsSettingAndStopsShimmerWhenOff()
    {
        var src = ReadSource("src", "Portal.Core.UI", "Controls", "FlowRiver.cs");
        Assert.Contains("SharedUiSettings.AnimationsEnabled", src, StringComparison.Ordinal);
        Assert.Contains("SharedUiSettings.AnimationsEnabledChanged += OnAnimationsEnabledChanged;", src, StringComparison.Ordinal);
        Assert.Contains("SharedUiSettings.AnimationsEnabledChanged -= OnAnimationsEnabledChanged;", src, StringComparison.Ordinal);
        Assert.Contains("_tween?.Stop();", src, StringComparison.Ordinal);
    }

    [Fact]
    public void HistoryPage_PausesRefreshTimerWhileHostIsHiddenAndRefreshesOnRestore()
    {
        var src = ReadSource("src", "BatteryCarePortal.App", "Pages", "HistoryPage.xaml.cs");
        Assert.Contains("IsHostVisible", src, StringComparison.Ordinal);
        Assert.Contains("root.Changed += OnRootChanged;", src, StringComparison.Ordinal);
        Assert.Contains("_hookedRoot.Changed -= OnRootChanged;", src, StringComparison.Ordinal);
        Assert.Contains("_timer.Stop();", src, StringComparison.Ordinal);
        Assert.Contains("_ = RefreshAsync();", src, StringComparison.Ordinal);
    }
}
