namespace Portal.Core.Battery;

/// <summary>Explicit display states for the What's new window.</summary>
public enum WhatsNewWindowState
{
    Ready,
    Unavailable,
    SuppressedByWelcome,
    AlreadySeen,
}

/// <summary>Primary action available in the What's new window.</summary>
public enum WhatsNewPrimaryAction
{
    None,
    Close,
}

/// <summary>Inputs used to evaluate the What's new window state.</summary>
public sealed record WhatsNewWindowInput(
    WhatsNewRelease? Release,
    bool IsManualOpen,
    bool WelcomeThisLaunch,
    string? LastSeenVersion,
    string CurrentVersion,
    bool CanNavigateToPages);

/// <summary>Per-card presentation and interaction state.</summary>
public sealed record WhatsNewCardState(
    string Title,
    string Text,
    string TargetPage,
    bool ShowNavigateLink,
    bool CanNavigate);

/// <summary>Complete evaluated state for the What's new window.</summary>
public sealed record WhatsNewWindowViewState(
    WhatsNewWindowState State,
    string StatusReason,
    WhatsNewPrimaryAction PrimaryAction,
    bool CanShowWindow,
    bool ShowCardsList,
    bool ShowCloseButton,
    bool CanClose,
    bool CanDismissWithEscape,
    string DisplayVersion,
    IReadOnlyList<WhatsNewCardState> Cards);

/// <summary>Pure state model for <c>WhatsNewWindow</c>.</summary>
public static class WhatsNewWindowStateModel
{
    public static WhatsNewWindowViewState Evaluate(WhatsNewWindowInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        string releaseVersion = input.Release?.Version?.Trim() ?? string.Empty;
        var validCards = new List<WhatsNewCardState>();
        if (input.Release?.Cards is not null)
        {
            foreach (WhatsNewCard card in input.Release.Cards)
            {
                if (validCards.Count >= WhatsNewLogic.MaxCards) break;
                string title = card.Title?.Trim() ?? string.Empty;
                string text = card.Text?.Trim() ?? string.Empty;
                if (title.Length == 0 || text.Length == 0) continue;

                string targetPage = card.Page?.Trim() ?? string.Empty;
                bool showNavigateLink = targetPage.Length > 0;
                bool canNavigate = showNavigateLink && input.CanNavigateToPages;
                validCards.Add(new WhatsNewCardState(title, text, targetPage, showNavigateLink, canNavigate));
            }
        }

        if (input.Release is null || releaseVersion.Length == 0 || validCards.Count == 0)
        {
            return new WhatsNewWindowViewState(
                State: WhatsNewWindowState.Unavailable,
                StatusReason: "No release highlights are available for this version.",
                PrimaryAction: WhatsNewPrimaryAction.None,
                CanShowWindow: false,
                ShowCardsList: false,
                ShowCloseButton: false,
                CanClose: false,
                CanDismissWithEscape: false,
                DisplayVersion: string.Empty,
                Cards: Array.Empty<WhatsNewCardState>());
        }

        if (!input.IsManualOpen)
        {
            if (input.WelcomeThisLaunch)
            {
                return new WhatsNewWindowViewState(
                    State: WhatsNewWindowState.SuppressedByWelcome,
                    StatusReason: "Deferred because the welcome flow is shown on this launch.",
                    PrimaryAction: WhatsNewPrimaryAction.None,
                    CanShowWindow: false,
                    ShowCardsList: false,
                    ShowCloseButton: false,
                    CanClose: false,
                    CanDismissWithEscape: false,
                    DisplayVersion: releaseVersion,
                    Cards: Array.Empty<WhatsNewCardState>());
            }

            string currentVersion = input.CurrentVersion?.Trim() ?? string.Empty;
            if (currentVersion.Length == 0)
            {
                return new WhatsNewWindowViewState(
                    State: WhatsNewWindowState.Unavailable,
                    StatusReason: "Current app version is unknown.",
                    PrimaryAction: WhatsNewPrimaryAction.None,
                    CanShowWindow: false,
                    ShowCardsList: false,
                    ShowCloseButton: false,
                    CanClose: false,
                    CanDismissWithEscape: false,
                    DisplayVersion: string.Empty,
                    Cards: Array.Empty<WhatsNewCardState>());
            }

            if (!WhatsNewLogic.ShouldShow(input.LastSeenVersion, currentVersion, welcomeThisLaunch: false))
            {
                return new WhatsNewWindowViewState(
                    State: WhatsNewWindowState.AlreadySeen,
                    StatusReason: "Release highlights for this version were already shown.",
                    PrimaryAction: WhatsNewPrimaryAction.None,
                    CanShowWindow: false,
                    ShowCardsList: false,
                    ShowCloseButton: false,
                    CanClose: false,
                    CanDismissWithEscape: false,
                    DisplayVersion: releaseVersion,
                    Cards: Array.Empty<WhatsNewCardState>());
            }
        }

        return new WhatsNewWindowViewState(
            State: WhatsNewWindowState.Ready,
            StatusReason: "Release highlights are ready to view.",
            PrimaryAction: WhatsNewPrimaryAction.Close,
            CanShowWindow: true,
            ShowCardsList: true,
            ShowCloseButton: true,
            CanClose: true,
            CanDismissWithEscape: true,
            DisplayVersion: releaseVersion,
            Cards: validCards);
    }
}
