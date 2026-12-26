using Portal.Core.Localization;
using Xunit;

namespace Portal.Core.Tests;

public sealed class LanguageKeepStateTests
{
    private static LanguageKeepInput MakeInput(
        bool hasPendingSwitch = true,
        bool isQuitting = false,
        bool isFinished = false,
        bool? keptDecision = null,
        TimeSpan? remaining = null,
        string? newLanguageName = "Deutsch",
        bool hasPreviousLanguagePrompt = true,
        string? newKeepLabel = "Behalten",
        string? previousKeepLabel = "Keep",
        string? newGoBackLabel = "Zurück",
        string? previousGoBackLabel = "Go back") =>
        new(
            HasPendingSwitch: hasPendingSwitch,
            IsQuitting: isQuitting,
            IsFinished: isFinished,
            KeptDecision: keptDecision,
            Remaining: remaining ?? TimeSpan.FromSeconds(15),
            NewLanguageName: newLanguageName,
            HasPreviousLanguagePrompt: hasPreviousLanguagePrompt,
            NewKeepLabel: newKeepLabel,
            PreviousKeepLabel: previousKeepLabel,
            NewGoBackLabel: newGoBackLabel,
            PreviousGoBackLabel: previousGoBackLabel);

    [Fact]
    public void Evaluate_ThrowsOnNullInput()
    {
        Assert.Throws<ArgumentNullException>(() => LanguageKeepState.Evaluate(null!));
    }

    [Fact]
    public void Idle_HidesWindowAndAllControls()
    {
        var state = LanguageKeepState.Evaluate(MakeInput(hasPendingSwitch: false));

        Assert.Equal(LanguageKeepStatusKind.Idle, state.Kind);
        Assert.Equal("LanguageKeep_Status_Idle", state.StatusKey);
        Assert.Equal(LanguageKeepPrimaryAction.None, state.PrimaryAction);
        Assert.False(state.IsVisible);
        Assert.False(state.IsTimerRunning);
        Assert.Equal(0, state.RemainingSeconds);
        Assert.Equal(string.Empty, state.NewLanguageName);
        Assert.False(state.ShowPreviousLanguage);
        Assert.False(state.ShowPreviousKeepLabel);
        Assert.False(state.ShowPreviousGoBackLabel);
        Assert.False(state.EnterActivatesKeep);
        Assert.False(state.EscapeReverts);
        Assert.False(state.ClosingReverts);
        Assert.Null(state.EffectiveKeptDecision);
        Assert.Equal(LanguageKeepControlState.Hidden, state.KeepButton);
        Assert.Equal(LanguageKeepControlState.Hidden, state.GoBackButton);
    }

    [Fact]
    public void Quitting_OverridesActiveSwitchAndHidesAllControls()
    {
        var state = LanguageKeepState.Evaluate(MakeInput(hasPendingSwitch: true, isQuitting: true));

        Assert.Equal(LanguageKeepStatusKind.Quitting, state.Kind);
        Assert.Equal("LanguageKeep_Status_Quitting", state.StatusKey);
        Assert.Equal(LanguageKeepPrimaryAction.None, state.PrimaryAction);
        Assert.False(state.IsVisible);
        Assert.False(state.IsTimerRunning);
        Assert.Equal(0, state.RemainingSeconds);
        Assert.False(state.EnterActivatesKeep);
        Assert.False(state.EscapeReverts);
        Assert.False(state.ClosingReverts);
        Assert.Null(state.EffectiveKeptDecision);
        Assert.Equal(LanguageKeepControlState.Hidden, state.KeepButton);
        Assert.Equal(LanguageKeepControlState.Hidden, state.GoBackButton);
    }

    [Fact]
    public void AwaitingDecision_ShowsWindowWithPrimaryKeepAndSecondaryGoBack()
    {
        var state = LanguageKeepState.Evaluate(MakeInput(
            remaining: TimeSpan.FromMilliseconds(14200),
            newLanguageName: "  Deutsch  "));

        Assert.Equal(LanguageKeepStatusKind.AwaitingDecision, state.Kind);
        Assert.Equal("LanguageKeep_Status_AwaitingDecision", state.StatusKey);
        Assert.Equal(LanguageKeepPrimaryAction.Keep, state.PrimaryAction);
        Assert.True(state.IsVisible);
        Assert.True(state.IsTimerRunning);
        Assert.Equal(15, state.RemainingSeconds);
        Assert.Equal("Deutsch", state.NewLanguageName);
        Assert.True(state.ShowPreviousLanguage);
        Assert.True(state.ShowPreviousKeepLabel);
        Assert.True(state.ShowPreviousGoBackLabel);
        Assert.True(state.EnterActivatesKeep);
        Assert.True(state.EscapeReverts);
        Assert.True(state.ClosingReverts);
        Assert.Null(state.EffectiveKeptDecision);

        Assert.True(state.KeepButton.Visible);
        Assert.True(state.KeepButton.Enabled);
        Assert.True(state.KeepButton.IsPrimary);
        Assert.Equal(LanguageKeepState.KeepLabelKey, state.KeepButton.LabelKey);
        Assert.Null(state.KeepButton.DisabledReasonKey);

        Assert.True(state.GoBackButton.Visible);
        Assert.True(state.GoBackButton.Enabled);
        Assert.False(state.GoBackButton.IsPrimary);
        Assert.Equal(LanguageKeepState.GoBackLabelKey, state.GoBackButton.LabelKey);
        Assert.Null(state.GoBackButton.DisabledReasonKey);
    }

    [Fact]
    public void AwaitingDecision_WithoutPreviousPrompt_HidesPreviousLanguageAndLabels()
    {
        var state = LanguageKeepState.Evaluate(MakeInput(hasPreviousLanguagePrompt: false));

        Assert.Equal(LanguageKeepStatusKind.AwaitingDecision, state.Kind);
        Assert.False(state.ShowPreviousLanguage);
        Assert.False(state.ShowPreviousKeepLabel);
        Assert.False(state.ShowPreviousGoBackLabel);
    }

    [Fact]
    public void AwaitingDecision_IdenticalPreviousLabels_AreSuppressed()
    {
        var state = LanguageKeepState.Evaluate(MakeInput(
            hasPreviousLanguagePrompt: true,
            newKeepLabel: "Keep",
            previousKeepLabel: "Keep",
            newGoBackLabel: "Back",
            previousGoBackLabel: "  Back  "));

        Assert.True(state.ShowPreviousLanguage);
        Assert.False(state.ShowPreviousKeepLabel);
        Assert.False(state.ShowPreviousGoBackLabel);
    }

    [Fact]
    public void AwaitingDecision_BlankPreviousLabels_AreSuppressed()
    {
        var state = LanguageKeepState.Evaluate(MakeInput(
            hasPreviousLanguagePrompt: true,
            previousKeepLabel: "   ",
            previousGoBackLabel: null));

        Assert.True(state.ShowPreviousLanguage);
        Assert.False(state.ShowPreviousKeepLabel);
        Assert.False(state.ShowPreviousGoBackLabel);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(999, 1)]
    [InlineData(1000, 1)]
    [InlineData(1001, 2)]
    [InlineData(15000, 15)]
    public void AwaitingDecision_RoundsRemainingMillisecondsUpToSeconds(int remainingMs, int expectedSeconds)
    {
        var state = LanguageKeepState.Evaluate(MakeInput(remaining: TimeSpan.FromMilliseconds(remainingMs)));

        Assert.Equal(LanguageKeepStatusKind.AwaitingDecision, state.Kind);
        Assert.Equal(expectedSeconds, state.RemainingSeconds);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(-5000)]
    public void Expired_WhenRemainingZeroOrNegative_RevertsAndDisablesControls(int remainingMs)
    {
        var state = LanguageKeepState.Evaluate(MakeInput(remaining: TimeSpan.FromMilliseconds(remainingMs)));

        Assert.Equal(LanguageKeepStatusKind.Expired, state.Kind);
        Assert.Equal("LanguageKeep_Status_Expired", state.StatusKey);
        Assert.Equal(LanguageKeepPrimaryAction.GoBack, state.PrimaryAction);
        Assert.False(state.IsVisible);
        Assert.False(state.IsTimerRunning);
        Assert.Equal(0, state.RemainingSeconds);
        Assert.Equal(false, state.EffectiveKeptDecision);
        Assert.False(state.KeepButton.Enabled);
        Assert.Equal("LanguageKeep_Disabled_Expired", state.KeepButton.DisabledReasonKey);
        Assert.False(state.GoBackButton.Enabled);
        Assert.Equal("LanguageKeep_Disabled_Expired", state.GoBackButton.DisabledReasonKey);
    }

    [Fact]
    public void Kept_RecordsPositiveDecisionAndHidesWindow()
    {
        var state = LanguageKeepState.Evaluate(MakeInput(isFinished: true, keptDecision: true));

        Assert.Equal(LanguageKeepStatusKind.Kept, state.Kind);
        Assert.Equal("LanguageKeep_Status_Kept", state.StatusKey);
        Assert.Equal(LanguageKeepPrimaryAction.None, state.PrimaryAction);
        Assert.False(state.IsVisible);
        Assert.False(state.IsTimerRunning);
        Assert.Equal(true, state.EffectiveKeptDecision);
        Assert.Equal(LanguageKeepControlState.Hidden, state.KeepButton);
        Assert.Equal(LanguageKeepControlState.Hidden, state.GoBackButton);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(null)]
    public void Reverted_WhenFinishedWithoutKeep_RecordsNegativeDecisionAndHidesWindow(bool? keptDecision)
    {
        var state = LanguageKeepState.Evaluate(MakeInput(isFinished: true, keptDecision: keptDecision));

        Assert.Equal(LanguageKeepStatusKind.Reverted, state.Kind);
        Assert.Equal("LanguageKeep_Status_Reverted", state.StatusKey);
        Assert.Equal(LanguageKeepPrimaryAction.None, state.PrimaryAction);
        Assert.False(state.IsVisible);
        Assert.False(state.IsTimerRunning);
        Assert.Equal(false, state.EffectiveKeptDecision);
        Assert.Equal(LanguageKeepControlState.Hidden, state.KeepButton);
        Assert.Equal(LanguageKeepControlState.Hidden, state.GoBackButton);
    }

    [Fact]
    public void EveryStatusKind_HasAUniqueNonEmptyStatusKey()
    {
        var states = new[]
        {
            LanguageKeepState.Evaluate(MakeInput(hasPendingSwitch: false)),
            LanguageKeepState.Evaluate(MakeInput(isQuitting: true)),
            LanguageKeepState.Evaluate(MakeInput()),
            LanguageKeepState.Evaluate(MakeInput(remaining: TimeSpan.Zero)),
            LanguageKeepState.Evaluate(MakeInput(isFinished: true, keptDecision: true)),
            LanguageKeepState.Evaluate(MakeInput(isFinished: true, keptDecision: false)),
        };

        var kinds = states.Select(s => s.Kind).ToHashSet();
        var keys = states.Select(s => s.StatusKey).ToHashSet(StringComparer.Ordinal);

        Assert.Equal(Enum.GetValues<LanguageKeepStatusKind>().Length, kinds.Count);
        Assert.Equal(kinds.Count, keys.Count);
        Assert.All(keys, k => Assert.False(string.IsNullOrWhiteSpace(k)));
    }
}
