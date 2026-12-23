using System.Text.RegularExpressions;
using Sentry;

namespace BatteryCarePortal;

/// <summary>
/// Strips the parts of a crash event that the text filters do not reach. The library copies everything in
/// an exception's Data into its mechanism, and Windows exceptions keep message text there, which can hold paths and
/// names. Only a well-formed HResult stays. A failure here throws, so the event is dropped.
/// </summary>
internal static class CrashEventData
{
    private static readonly Regex HResultText = new(@"^0x[0-9A-Fa-f]{8}\z", RegexOptions.CultureInvariant);
    private static readonly Regex MemberPath = new(@"^[A-Za-z0-9_.\[\]]+\z", RegexOptions.CultureInvariant);

    public static void Strip(SentryEvent evt)
    {
        evt.User = new SentryUser();
        foreach (var exception in evt.SentryExceptions ?? [])
        {
            if (exception.Mechanism is not { } mechanism)
            {
                continue;
            }

            var hresult = mechanism.Data.TryGetValue("HResult", out var value) && value is string text && HResultText.IsMatch(text)
                ? text
                : null;
            mechanism.Data.Clear();
            if (hresult is not null)
            {
                mechanism.Data["HResult"] = hresult;
            }

            mechanism.Description = null;
            mechanism.HelpLink = null;
            mechanism.Meta.Clear();
            if (mechanism.Source is { } source && !MemberPath.IsMatch(source))
            {
                mechanism.Source = null;
            }
        }
    }
}
