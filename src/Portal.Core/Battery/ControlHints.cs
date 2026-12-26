namespace Portal.Core.Battery;

/// <summary>The tooltip (text or any tooltip content) and screen-reader help text a control shows right now.</summary>
public readonly record struct ControlHint(object? ToolTip, string HelpText);

/// <summary>
/// One rule for every control a page enables and disables from its state: a disabled control says why (tooltip and help
/// text), and an enabled one gets its own tooltip and help text back. Applied at every refresh, so nothing is left over
/// from an earlier state.
/// </summary>
public static class ControlHints
{
    /// <param name="defaultToolTip">The control's own tooltip (text or tooltip content), or null when it has none.</param>
    /// <param name="defaultHelpText">The control's own help text, or null when it has none.</param>
    public static ControlHint For(bool enabled, string? disabledReason, object? defaultToolTip, string? defaultHelpText) =>
        !enabled && !string.IsNullOrEmpty(disabledReason)
            ? new ControlHint(disabledReason, disabledReason)
            : new ControlHint(defaultToolTip, defaultHelpText ?? string.Empty);
}

/// <summary>The tooltip and help text keys of the notice buttons, for the action each one shows.</summary>
public static class ChargingNoticeHints
{
    /// <summary>The main button: "Put it back" after a failed re-apply, else "Use the app's setting".</summary>
    public static (string ToolTipKey, string HelpKey) Primary(bool reapply) => reapply
        ? ("ChargeNoticePutBackTip", "ChargeNoticePutBackHelp")
        : ("ChargeNoticeUseAppTip", "ChargeNoticeUseAppHelp");

    /// <summary>"Turn on again": the saved limit was asked for, but it is not known whether it was ever set.</summary>
    public static (string ToolTipKey, string HelpKey) TurnOnAgain => ("ChargeNoticeTurnOnAgainTip", "ChargeNoticeTurnOnAgainHelp");

    /// <summary>"Turn off now": the limit was turned off here, and the laptop still reports one.</summary>
    public static (string ToolTipKey, string HelpKey) TurnOffNow => ("ChargeNoticeTurnOffNowTip", "ChargeNoticeTurnOffNowHelp");

    /// <summary>The other button: "Keep the laptop's setting".</summary>
    public static (string ToolTipKey, string HelpKey) Secondary => ("ChargeNoticeKeepLaptopTip", "ChargeNoticeKeepLaptopHelp");
}
