using Portal.Core.Battery;
using Xunit;

namespace Portal.Core.Tests;

public sealed class WhatsNewWindowStateModelTests
{
    private static WhatsNewRelease SampleRelease(string version = "0.4.0") => new(
        version,
        new[]
        {
            new WhatsNewCard("Power flow", "See live watt draw per component.", "PowerFlow"),
            new WhatsNewCard("Quiet mode", "Reduces tray updates when idle.", string.Empty),
        });

    [Fact]
    public void Evaluate_ThrowsOnNullInput()
    {
        Assert.Throws<ArgumentNullException>(() => WhatsNewWindowStateModel.Evaluate(null!));
    }

    [Fact]
    public void Evaluate_WhenReleaseIsNull_IsUnavailable()
    {
        WhatsNewWindowViewState state = WhatsNewWindowStateModel.Evaluate(new WhatsNewWindowInput(
            Release: null,
            IsManualOpen: true,
            WelcomeThisLaunch: false,
            LastSeenVersion: null,
            CurrentVersion: "0.4.0",
            CanNavigateToPages: true));

        Assert.Equal(WhatsNewWindowState.Unavailable, state.State);
        Assert.Equal(WhatsNewPrimaryAction.None, state.PrimaryAction);
        Assert.False(state.CanShowWindow);
        Assert.False(state.ShowCardsList);
        Assert.False(state.ShowCloseButton);
        Assert.False(state.CanClose);
        Assert.False(state.CanDismissWithEscape);
        Assert.Empty(state.DisplayVersion);
        Assert.Empty(state.Cards);
        Assert.False(string.IsNullOrWhiteSpace(state.StatusReason));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Evaluate_WhenReleaseVersionIsBlank_IsUnavailable(string version)
    {
        WhatsNewWindowViewState state = WhatsNewWindowStateModel.Evaluate(new WhatsNewWindowInput(
            Release: SampleRelease(version),
            IsManualOpen: true,
            WelcomeThisLaunch: false,
            LastSeenVersion: null,
            CurrentVersion: "0.4.0",
            CanNavigateToPages: true));

        Assert.Equal(WhatsNewWindowState.Unavailable, state.State);
        Assert.False(state.CanShowWindow);
        Assert.Empty(state.Cards);
    }

    [Fact]
    public void Evaluate_WhenReleaseHasNoValidCards_IsUnavailable()
    {
        var release = new WhatsNewRelease("0.4.0", new[]
        {
            new WhatsNewCard("", "missing title", "Overview"),
            new WhatsNewCard("missing text", "   ", "Settings"),
        });

        WhatsNewWindowViewState state = WhatsNewWindowStateModel.Evaluate(new WhatsNewWindowInput(
            Release: release,
            IsManualOpen: true,
            WelcomeThisLaunch: false,
            LastSeenVersion: null,
            CurrentVersion: "0.4.0",
            CanNavigateToPages: true));

        Assert.Equal(WhatsNewWindowState.Unavailable, state.State);
        Assert.False(state.CanShowWindow);
        Assert.Empty(state.Cards);
    }

    [Fact]
    public void Evaluate_OnAutoLaunchWithWelcome_IsSuppressedByWelcome()
    {
        WhatsNewWindowViewState state = WhatsNewWindowStateModel.Evaluate(new WhatsNewWindowInput(
            Release: SampleRelease(),
            IsManualOpen: false,
            WelcomeThisLaunch: true,
            LastSeenVersion: "0.3.0",
            CurrentVersion: "0.4.0",
            CanNavigateToPages: true));

        Assert.Equal(WhatsNewWindowState.SuppressedByWelcome, state.State);
        Assert.Equal(WhatsNewPrimaryAction.None, state.PrimaryAction);
        Assert.False(state.CanShowWindow);
        Assert.False(state.ShowCardsList);
        Assert.False(state.ShowCloseButton);
        Assert.False(state.CanClose);
        Assert.False(state.CanDismissWithEscape);
        Assert.Equal("0.4.0", state.DisplayVersion);
        Assert.Empty(state.Cards);
    }

    [Fact]
    public void Evaluate_OnAutoLaunchWhenCurrentVersionBlank_IsUnavailable()
    {
        WhatsNewWindowViewState state = WhatsNewWindowStateModel.Evaluate(new WhatsNewWindowInput(
            Release: SampleRelease(),
            IsManualOpen: false,
            WelcomeThisLaunch: false,
            LastSeenVersion: "0.3.0",
            CurrentVersion: "   ",
            CanNavigateToPages: true));

        Assert.Equal(WhatsNewWindowState.Unavailable, state.State);
        Assert.False(state.CanShowWindow);
    }

    [Fact]
    public void Evaluate_OnAutoLaunchWhenVersionAlreadySeen_IsAlreadySeen()
    {
        WhatsNewWindowViewState state = WhatsNewWindowStateModel.Evaluate(new WhatsNewWindowInput(
            Release: SampleRelease(),
            IsManualOpen: false,
            WelcomeThisLaunch: false,
            LastSeenVersion: "0.4.0",
            CurrentVersion: "0.4.0",
            CanNavigateToPages: true));

        Assert.Equal(WhatsNewWindowState.AlreadySeen, state.State);
        Assert.Equal(WhatsNewPrimaryAction.None, state.PrimaryAction);
        Assert.False(state.CanShowWindow);
        Assert.False(state.ShowCardsList);
        Assert.False(state.ShowCloseButton);
        Assert.Equal("0.4.0", state.DisplayVersion);
        Assert.Empty(state.Cards);
    }

    [Fact]
    public void Evaluate_OnAutoLaunchWhenNewVersion_IsReady()
    {
        WhatsNewWindowViewState state = WhatsNewWindowStateModel.Evaluate(new WhatsNewWindowInput(
            Release: SampleRelease(),
            IsManualOpen: false,
            WelcomeThisLaunch: false,
            LastSeenVersion: "0.3.0",
            CurrentVersion: "0.4.0",
            CanNavigateToPages: true));

        Assert.Equal(WhatsNewWindowState.Ready, state.State);
        Assert.Equal(WhatsNewPrimaryAction.Close, state.PrimaryAction);
        Assert.True(state.CanShowWindow);
        Assert.True(state.ShowCardsList);
        Assert.True(state.ShowCloseButton);
        Assert.True(state.CanClose);
        Assert.True(state.CanDismissWithEscape);
        Assert.Equal("0.4.0", state.DisplayVersion);
        Assert.Equal(2, state.Cards.Count);
    }

    [Fact]
    public void Evaluate_OnManualOpen_IgnoresWelcomeAndAlreadySeen()
    {
        WhatsNewWindowViewState state = WhatsNewWindowStateModel.Evaluate(new WhatsNewWindowInput(
            Release: SampleRelease(),
            IsManualOpen: true,
            WelcomeThisLaunch: true,
            LastSeenVersion: "0.4.0",
            CurrentVersion: "0.4.0",
            CanNavigateToPages: true));

        Assert.Equal(WhatsNewWindowState.Ready, state.State);
        Assert.True(state.CanShowWindow);
        Assert.Equal(2, state.Cards.Count);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void Evaluate_CardNavigationReflectsCanNavigateToPages(bool canNavigateToPages, bool expectedCanNavigate)
    {
        WhatsNewWindowViewState state = WhatsNewWindowStateModel.Evaluate(new WhatsNewWindowInput(
            Release: SampleRelease(),
            IsManualOpen: true,
            WelcomeThisLaunch: false,
            LastSeenVersion: null,
            CurrentVersion: "0.4.0",
            CanNavigateToPages: canNavigateToPages));

        Assert.Equal(2, state.Cards.Count);

        WhatsNewCardState linkedCard = state.Cards[0];
        Assert.Equal("Power flow", linkedCard.Title);
        Assert.Equal("PowerFlow", linkedCard.TargetPage);
        Assert.True(linkedCard.ShowNavigateLink);
        Assert.Equal(expectedCanNavigate, linkedCard.CanNavigate);

        WhatsNewCardState plainCard = state.Cards[1];
        Assert.Equal("Quiet mode", plainCard.Title);
        Assert.Equal(string.Empty, plainCard.TargetPage);
        Assert.False(plainCard.ShowNavigateLink);
        Assert.False(plainCard.CanNavigate);
    }

    [Fact]
    public void Evaluate_CapsCardsAtMaxCardsAndTrimsFields()
    {
        var cards = Enumerable.Range(1, WhatsNewLogic.MaxCards + 2)
            .Select(i => new WhatsNewCard($"  Card {i}  ", $"  Details {i}  ", i % 2 == 0 ? "  Settings  " : "   "))
            .ToArray();
        var release = new WhatsNewRelease("  0.5.0  ", cards);

        WhatsNewWindowViewState state = WhatsNewWindowStateModel.Evaluate(new WhatsNewWindowInput(
            Release: release,
            IsManualOpen: true,
            WelcomeThisLaunch: false,
            LastSeenVersion: null,
            CurrentVersion: "0.5.0",
            CanNavigateToPages: true));

        Assert.Equal(WhatsNewWindowState.Ready, state.State);
        Assert.Equal("0.5.0", state.DisplayVersion);
        Assert.Equal(WhatsNewLogic.MaxCards, state.Cards.Count);
        Assert.Equal("Card 1", state.Cards[0].Title);
        Assert.Equal("Details 1", state.Cards[0].Text);
        Assert.False(state.Cards[0].ShowNavigateLink);
        Assert.Equal("Settings", state.Cards[1].TargetPage);
        Assert.True(state.Cards[1].ShowNavigateLink);
        Assert.True(state.Cards[1].CanNavigate);
    }

    [Fact]
    public void Evaluate_EveryStateHasDistinctStatusReason()
    {
        WhatsNewWindowViewState unavailable = WhatsNewWindowStateModel.Evaluate(
            new WhatsNewWindowInput(null, true, false, null, "0.4.0", true));
        WhatsNewWindowViewState suppressed = WhatsNewWindowStateModel.Evaluate(
            new WhatsNewWindowInput(SampleRelease(), false, true, "0.3.0", "0.4.0", true));
        WhatsNewWindowViewState seen = WhatsNewWindowStateModel.Evaluate(
            new WhatsNewWindowInput(SampleRelease(), false, false, "0.4.0", "0.4.0", true));
        WhatsNewWindowViewState ready = WhatsNewWindowStateModel.Evaluate(
            new WhatsNewWindowInput(SampleRelease(), false, false, "0.3.0", "0.4.0", true));

        string[] reasons = { unavailable.StatusReason, suppressed.StatusReason, seen.StatusReason, ready.StatusReason };
        Assert.All(reasons, r => Assert.False(string.IsNullOrWhiteSpace(r)));
        Assert.Equal(reasons.Length, reasons.Distinct(StringComparer.Ordinal).Count());
    }
}
