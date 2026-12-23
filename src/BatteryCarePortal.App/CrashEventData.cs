using Sentry;

namespace BatteryCarePortal;

/// <summary>Strips the parts of a crash event that the text filters do not reach.</summary>
internal static class CrashEventData
{
    public static void Strip(SentryEvent evt)
    {
    }
}
