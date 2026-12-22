namespace Portal.Core.Services;

/// <summary>Whether this start may read its activation arguments from Windows App SDK.</summary>
public static class LaunchActivation
{
    /// <summary>
    /// False for a start from a notification click or any other COM start (the command line carries
    /// <c>----AppNotificationActivated:</c>, <c>-Embedding</c> or <c>/Embedding</c>). Reading the activation arguments of
    /// such a start in a process that has not registered the notification manager ends the process (0xc0000409); a second
    /// copy and a check run never register, so they never read them, and such a start is never a link either.
    /// </summary>
    public static bool MayReadActivation(IEnumerable<string> args) => !args.Any(a =>
    {
        string t = a.Trim();
        return t.StartsWith("----AppNotificationActivated:", StringComparison.OrdinalIgnoreCase)
            || t.Equals("-Embedding", StringComparison.OrdinalIgnoreCase)
            || t.Equals("/Embedding", StringComparison.OrdinalIgnoreCase);
    });
}
