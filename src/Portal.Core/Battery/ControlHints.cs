namespace Portal.Core.Battery;

/// <summary>The tooltip and screen-reader help text a control shows right now.</summary>
public readonly record struct ControlHint(string? ToolTip, string HelpText);

/// <summary>
/// One rule for every control a page enables and disables from its state: a disabled control says why (tooltip and help
/// text), and an enabled one gets its own tooltip and help text back. Applied at every refresh, so nothing is left over
/// from an earlier state.
/// </summary>
public static class ControlHints
{
    /// <param name="defaultToolTip">The control's own tooltip (from its resources), or null when it has none.</param>
    /// <param name="defaultHelpText">The control's own help text, or null when it has none.</param>
    public static ControlHint For(bool enabled, string? disabledReason, string? defaultToolTip, string? defaultHelpText) =>
        !enabled && !string.IsNullOrEmpty(disabledReason)
            ? new ControlHint(disabledReason, disabledReason)
            : new ControlHint(defaultToolTip, defaultHelpText ?? string.Empty);
}
