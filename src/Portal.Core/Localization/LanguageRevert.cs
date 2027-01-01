using Portal.Core.Battery;

namespace Portal.Core.Localization;

public enum RevertAction { None, AskToKeep, RevertNow }

public sealed record RevertDecision(RevertAction Action, TimeSpan Remaining);

/// <summary>The keep-this-language prompt wording in one language. Countdown is a template with {0} for the seconds.</summary>
public sealed class LanguagePromptText
{
    public string Title { get; set; } = "";
    public string Body { get; set; } = "";
    public string Countdown { get; set; } = "";
    public string Keep { get; set; } = "";
    public string GoBack { get; set; } = "";

    public string CountdownFor(int seconds) => Countdown.Replace("{0}", seconds.ToString(System.Globalization.CultureInfo.InvariantCulture));
}

/// <summary>
/// After a language switch the user has 30 seconds to confirm it. The switch is stored as the language to go back to
/// plus the time of the switch, so a crash, a closed window or a slow start all end in the previous language.
/// </summary>
public static class LanguageRevert
{
    public static readonly TimeSpan Window = TimeSpan.FromSeconds(30);

    public static void Begin(BatterySettings settings, string newTag, DateTimeOffset now, LanguagePromptText? previousText = null)
    {
        // Chosen before the last switch was confirmed: the way back still leads to the language the user could read.
        if (settings.PendingLanguageRevert is { } readable)
        {
            if (string.Equals(readable, newTag, StringComparison.OrdinalIgnoreCase))
            {
                Revert(settings);
                return;
            }
        }
        else
        {
            settings.PendingLanguageRevert = settings.Language ?? "";
            settings.PendingLanguageRevertText = previousText;
        }
        settings.PendingLanguageRevertAt = now;
        settings.Language = newTag;
    }

    /// <summary>Keep: the new language stays.</summary>
    public static void Confirm(BatterySettings settings)
    {
        settings.PendingLanguageRevert = null;
        settings.PendingLanguageRevertAt = null;
        settings.PendingLanguageRevertText = null;
    }

    /// <summary>Go back (or time out): the previous language returns.</summary>
    public static void Revert(BatterySettings settings)
    {
        if (settings.PendingLanguageRevert is { } previous) settings.Language = previous;
        Confirm(settings);
    }

    /// <summary>
    /// At startup, and while the prompt counts down. A pending switch older than the window, with no timestamp, or
    /// stamped in the future (clock change) is reverted.
    /// </summary>
    public static RevertDecision Evaluate(BatterySettings settings, DateTimeOffset now)
    {
        if (settings.PendingLanguageRevert is null) return new(RevertAction.None, TimeSpan.Zero);
        if (settings.PendingLanguageRevertAt is not { } at) return new(RevertAction.RevertNow, TimeSpan.Zero);
        var elapsed = now - at;
        if (elapsed < TimeSpan.Zero || elapsed >= Window) return new(RevertAction.RevertNow, TimeSpan.Zero);
        return new(RevertAction.AskToKeep, Window - elapsed);
    }
}

/// <summary>Ends the app like any normal exit before launching the restarted copy after a language change.</summary>
public static class LanguageRestart
{
    /// <summary>
    /// A restart nobody asked for just now (the question was not answered) waits while the limit is being changed or a
    /// top-up runs, because every exit ends a top-up.
    /// </summary>
    public static bool MayRunUnattended(bool chargeBusy, bool topUpRunning) => !chargeBusy && !topUpRunning;

    public static bool Run(Action dismissPrompt, Action onExit, Func<bool> launch, bool isCheckRun, Action exitApp, Action? onLaunchFailed = null)
    {
        dismissPrompt();
        // First what every exit does for the charge limit: the restart may end this process at once.
        onExit();
        // A check run only ends: the new copy would not have its switches, and would run on the real data.
        if (!isCheckRun && !launch())
        {
            onLaunchFailed?.Invoke();
            return false;
        }
        exitApp();
        return true;
    }
}
