using Portal.Core.Battery;
using Xunit;

namespace Portal.Core.Tests;

public sealed class MainWindowStateModelTests
{
    private static BatterySettings FirstRunSettings(string? whatsNewSeen = null) =>
        new()
        {
            FirstRunCompletedUtc = null,
            WhatsNewSeenVersion = whatsNewSeen ?? string.Empty,
        };

    private static BatterySettings ReturningUserSettings(string? whatsNewSeen = null) =>
        new()
        {
            FirstRunCompletedUtc = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
            WhatsNewSeenVersion = whatsNewSeen ?? string.Empty,
        };

    [Fact]
    public void ComputeLaunch_NullInput_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => MainWindowStateModel.ComputeLaunch(null!));
        Assert.Throws<ArgumentNullException>(() =>
            MainWindowStateModel.ComputeLaunch(new MainWindowLaunchInput(null!, "1.0.0", false)));
    }

    [Fact]
    public void ComputeLaunch_FirstRun_ShowsWelcomeAndMarksWhatsNewSeen()
    {
        MainWindowLaunchState state = MainWindowStateModel.ComputeLaunch(
            new MainWindowLaunchInput(FirstRunSettings(), "1.4.0", IsFakeBatteryEnabled: false));

        Assert.Equal(MainWindowLaunchOverlay.Welcome, state.LaunchOverlay);
        Assert.True(state.ShouldShowWelcomeOnLaunch);
        Assert.True(state.ShouldMarkWhatsNewSeenOnLaunch);
        Assert.False(state.WhatsNewPending);
        Assert.False(state.ShowSimulatedBadge);
        Assert.Null(state.TitleSuffixResourceKey);
        Assert.Equal(MainWindowStateModel.DefaultPageTag, state.InitialPageTag);
    }

    [Fact]
    public void ComputeLaunch_FirstRunWithEmptyVersion_DoesNotMarkWhatsNewSeen()
    {
        MainWindowLaunchState state = MainWindowStateModel.ComputeLaunch(
            new MainWindowLaunchInput(FirstRunSettings(), string.Empty, IsFakeBatteryEnabled: false));

        Assert.Equal(MainWindowLaunchOverlay.Welcome, state.LaunchOverlay);
        Assert.True(state.ShouldShowWelcomeOnLaunch);
        Assert.False(state.ShouldMarkWhatsNewSeenOnLaunch);
        Assert.False(state.WhatsNewPending);
    }

    [Fact]
    public void ComputeLaunch_ReturningUserNewVersion_QueuesWhatsNew()
    {
        MainWindowLaunchState state = MainWindowStateModel.ComputeLaunch(
            new MainWindowLaunchInput(ReturningUserSettings("1.3.0"), "1.4.0", IsFakeBatteryEnabled: false));

        Assert.Equal(MainWindowLaunchOverlay.WhatsNewPending, state.LaunchOverlay);
        Assert.False(state.ShouldShowWelcomeOnLaunch);
        Assert.False(state.ShouldMarkWhatsNewSeenOnLaunch);
        Assert.True(state.WhatsNewPending);
    }

    [Fact]
    public void ComputeLaunch_ReturningUserSameVersion_NoOverlay()
    {
        MainWindowLaunchState state = MainWindowStateModel.ComputeLaunch(
            new MainWindowLaunchInput(ReturningUserSettings("1.4.0"), "1.4.0", IsFakeBatteryEnabled: false));

        Assert.Equal(MainWindowLaunchOverlay.None, state.LaunchOverlay);
        Assert.False(state.ShouldShowWelcomeOnLaunch);
        Assert.False(state.ShouldMarkWhatsNewSeenOnLaunch);
        Assert.False(state.WhatsNewPending);
    }

    [Fact]
    public void ComputeLaunch_ReturningUserEmptyVersion_NoOverlay()
    {
        MainWindowLaunchState state = MainWindowStateModel.ComputeLaunch(
            new MainWindowLaunchInput(ReturningUserSettings("1.4.0"), string.Empty, IsFakeBatteryEnabled: false));

        Assert.Equal(MainWindowLaunchOverlay.None, state.LaunchOverlay);
        Assert.False(state.WhatsNewPending);
    }

    [Fact]
    public void ComputeLaunch_FakeBatteryEnabled_ShowsSimulatedBadgeAndTitleSuffix()
    {
        MainWindowLaunchState state = MainWindowStateModel.ComputeLaunch(
            new MainWindowLaunchInput(ReturningUserSettings("1.4.0"), "1.4.0", IsFakeBatteryEnabled: true));

        Assert.True(state.ShowSimulatedBadge);
        Assert.Equal(MainWindowStateModel.SimulatedTitleSuffixKey, state.TitleSuffixResourceKey);
    }

    [Theory]
    [InlineData("Battery Care Portal", "Simulated", false, "Battery Care Portal")]
    [InlineData("Battery Care Portal", "Simulated", true, "Battery Care Portal - Simulated")]
    [InlineData("Battery Care Portal", null, true, "Battery Care Portal")]
    [InlineData("Battery Care Portal", "", true, "Battery Care Portal")]
    public void FormatTitle_RespectsSimulatedFlagAndSuffix(string appName, string? suffix, bool fakeBattery, string expected)
    {
        Assert.Equal(expected, MainWindowStateModel.FormatTitle(appName, suffix, fakeBattery));
    }

    [Theory]
    [InlineData("1.4.0", true)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void CanMarkWhatsNewSeen_ChecksNonEmptyVersion(string? version, bool expected)
    {
        Assert.Equal(expected, MainWindowStateModel.CanMarkWhatsNewSeen(version));
    }

    [Theory]
    [InlineData(true, false, MainWindowWelcomeAction.FocusExisting)]
    [InlineData(true, true, MainWindowWelcomeAction.FocusExisting)]
    [InlineData(false, false, MainWindowWelcomeAction.WaitForSupport)]
    [InlineData(false, true, MainWindowWelcomeAction.CreateAndShow)]
    public void ResolveWelcomeAction_HandlesAllStates(bool alreadyOpen, bool supportReady, MainWindowWelcomeAction expected)
    {
        Assert.Equal(expected, MainWindowStateModel.ResolveWelcomeAction(alreadyOpen, supportReady));
    }

    [Fact]
    public void ComputeActivate_NormalModeMinimizedWithPendingWhatsNew_RestoresActivatesAndShowsWhatsNew()
    {
        MainWindowActivateDecision decision = MainWindowStateModel.ComputeActivate(
            isQuietMode: false,
            movedToSecondary: false,
            isMinimized: true,
            whatsNewPending: true,
            currentVersion: "1.4.0");

        Assert.True(decision.ShouldShowWindow);
        Assert.True(decision.ShouldActivateWindow);
        Assert.True(decision.ShouldRestoreWindow);
        Assert.True(decision.ShouldShowWhatsNew);
        Assert.True(decision.ShouldMarkWhatsNewSeen);
        Assert.False(decision.NextWhatsNewPending);
    }

    [Fact]
    public void ComputeActivate_NormalModeNotMinimizedNoPending_DoesNotRestoreOrShowWhatsNew()
    {
        MainWindowActivateDecision decision = MainWindowStateModel.ComputeActivate(
            isQuietMode: false,
            movedToSecondary: false,
            isMinimized: false,
            whatsNewPending: false,
            currentVersion: "1.4.0");

        Assert.True(decision.ShouldShowWindow);
        Assert.True(decision.ShouldActivateWindow);
        Assert.False(decision.ShouldRestoreWindow);
        Assert.False(decision.ShouldShowWhatsNew);
        Assert.False(decision.ShouldMarkWhatsNewSeen);
        Assert.False(decision.NextWhatsNewPending);
    }

    [Fact]
    public void ComputeActivate_QuietModeWithoutSecondary_SkipsShowAndPreservesWhatsNewPending()
    {
        MainWindowActivateDecision decision = MainWindowStateModel.ComputeActivate(
            isQuietMode: true,
            movedToSecondary: false,
            isMinimized: true,
            whatsNewPending: true,
            currentVersion: "1.4.0");

        Assert.False(decision.ShouldShowWindow);
        Assert.False(decision.ShouldActivateWindow);
        Assert.False(decision.ShouldRestoreWindow);
        Assert.False(decision.ShouldShowWhatsNew);
        Assert.False(decision.ShouldMarkWhatsNewSeen);
        Assert.True(decision.NextWhatsNewPending);
    }

    [Fact]
    public void ComputeActivate_QuietModeWithSecondary_ShowsWithoutActivatingAndTriggersWhatsNew()
    {
        MainWindowActivateDecision decision = MainWindowStateModel.ComputeActivate(
            isQuietMode: true,
            movedToSecondary: true,
            isMinimized: true,
            whatsNewPending: true,
            currentVersion: "1.4.0");

        Assert.True(decision.ShouldShowWindow);
        Assert.False(decision.ShouldActivateWindow);
        Assert.False(decision.ShouldRestoreWindow);
        Assert.True(decision.ShouldShowWhatsNew);
        Assert.True(decision.ShouldMarkWhatsNewSeen);
        Assert.False(decision.NextWhatsNewPending);
    }

    [Fact]
    public void ComputeActivate_PendingWhatsNewWithEmptyVersion_DoesNotMarkSeen()
    {
        MainWindowActivateDecision decision = MainWindowStateModel.ComputeActivate(
            isQuietMode: false,
            movedToSecondary: false,
            isMinimized: false,
            whatsNewPending: true,
            currentVersion: string.Empty);

        Assert.True(decision.ShouldShowWhatsNew);
        Assert.False(decision.ShouldMarkWhatsNewSeen);
        Assert.False(decision.NextWhatsNewPending);
    }

    [Fact]
    public void ComputeClose_NotExiting_CancelsAndHidesToTray()
    {
        MainWindowCloseDecision decision = MainWindowStateModel.ComputeClose(isAppExiting: false);

        Assert.Equal(MainWindowCloseAction.HideToTray, decision.Action);
        Assert.True(decision.CancelClose);
        Assert.True(decision.HideWindow);
    }

    [Fact]
    public void ComputeClose_Exiting_AllowsClose()
    {
        MainWindowCloseDecision decision = MainWindowStateModel.ComputeClose(isAppExiting: true);

        Assert.Equal(MainWindowCloseAction.AllowClose, decision.Action);
        Assert.False(decision.CancelClose);
        Assert.False(decision.HideWindow);
    }

    [Fact]
    public void PageTags_ContainsAllSixPagesInOrder()
    {
        Assert.Equal(
            new[] { "Overview", "Charging", "HeatProtection", "PowerFlow", "History", "Settings" },
            MainWindowStateModel.PageTags);
    }

    [Theory]
    [InlineData("Overview", true)]
    [InlineData("Charging", true)]
    [InlineData("HeatProtection", true)]
    [InlineData("PowerFlow", true)]
    [InlineData("History", true)]
    [InlineData("Settings", true)]
    [InlineData("overview", false)]
    [InlineData("Unknown", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void ResolvePageTag_ValidatesKnownPages(string? tag, bool expectedKnown)
    {
        Assert.Equal(expectedKnown, MainWindowStateModel.IsKnownPageTag(tag));
        Assert.Equal(expectedKnown ? tag : null, MainWindowStateModel.ResolvePageTag(tag));
    }

    [Theory]
    [InlineData(0, "Ctrl+1")]
    [InlineData(1, "Ctrl+2")]
    [InlineData(2, "Ctrl+3")]
    [InlineData(3, "Ctrl+4")]
    [InlineData(4, "Ctrl+5")]
    [InlineData(-1, null)]
    [InlineData(5, null)]
    [InlineData(99, null)]
    public void ShortcutForPrimaryIndex_ReturnsExpectedShortcutOrNull(int index, string? expected)
    {
        Assert.Equal(expected, MainWindowStateModel.ShortcutForPrimaryIndex(index));
    }

    [Theory]
    [InlineData("Overview", "Ctrl+1", "Overview (Ctrl+1)")]
    [InlineData("Settings", "Ctrl+,", "Settings (Ctrl+,)")]
    [InlineData("", "Ctrl+1", "Ctrl+1")]
    [InlineData(null, "Ctrl+1", "Ctrl+1")]
    public void FormatNavigationTooltip_FormatsLabelAndShortcut(string? label, string shortcut, string expected)
    {
        Assert.Equal(expected, MainWindowStateModel.FormatNavigationTooltip(label, shortcut));
    }
}
