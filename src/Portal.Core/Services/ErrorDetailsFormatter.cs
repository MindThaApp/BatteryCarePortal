using Portal.Core.Battery;

namespace Portal.Core.Services;

/// <summary>Formats error details for clipboard copy and identifies error charge-status states.</summary>
public static class ErrorDetailsFormatter
{
    /// <summary>Builds a clean, non-empty clipboard summary for an error without duplicating text already in the message.</summary>
    public static string Format(string? title, string? message, string? details = null, string? appVersion = null)
    {
        var lines = new List<string>();
        var trimmedTitle = title?.Trim();
        var trimmedMessage = message?.Trim();
        var trimmedDetails = details?.Trim();
        var trimmedVersion = appVersion?.Trim();

        if (!string.IsNullOrEmpty(trimmedTitle) &&
            !string.Equals(trimmedTitle, trimmedMessage, StringComparison.Ordinal))
        {
            lines.Add(trimmedTitle);
        }

        if (!string.IsNullOrEmpty(trimmedMessage))
        {
            lines.Add(trimmedMessage);
        }

        if (!string.IsNullOrEmpty(trimmedDetails) &&
            (string.IsNullOrEmpty(trimmedMessage) ||
             !trimmedMessage.Contains(trimmedDetails, StringComparison.Ordinal)))
        {
            lines.Add(trimmedDetails);
        }

        if (lines.Count > 0 && !string.IsNullOrEmpty(trimmedVersion))
        {
            lines.Add($"Battery Care Portal {trimmedVersion}");
        }

        return string.Join(Environment.NewLine, lines);
    }

    /// <summary>Formats an exception's type and message without stack traces or local build paths.</summary>
    public static string ExceptionDetails(Exception ex) => $"{ex.GetType().Name}: {ex.Message}";

    /// <summary>True when a <see cref="ChargeStatusKind"/> represents a persistent error or read-back failure.</summary>
    public static bool IsErrorStatus(ChargeStatusKind kind) => kind is
        ChargeStatusKind.StateFileUnusable or
        ChargeStatusKind.ReadBackMismatch or
        ChargeStatusKind.ReapplyFailed or
        ChargeStatusKind.Unreadable;
}
