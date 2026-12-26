using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace BatteryCarePortal.Controls;

/// <summary>
/// A button inside a transparent <see cref="Border"/> that holds its tooltip: a disabled button shows none of its own, so
/// the reason why it is off would be lost. Host and button are shown and hidden together.
/// </summary>
internal static class HostedButton
{
    public static void Apply(Border host, Button button, bool visible, bool enabled, string tip)
    {
        button.IsEnabled = enabled;
        ToolTipService.SetToolTip(button, null);
        ToolTipService.SetToolTip(host, tip.Length > 0 ? tip : null);
        AutomationProperties.SetHelpText(button, tip);
        button.Visibility = host.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>The host around a control takes part in the layout only while the control is shown.</summary>
    public static void FollowVisibility(Control control)
    {
        if (control.Parent is not Border host) return;
        host.Visibility = control.Visibility;
        control.RegisterPropertyChangedCallback(UIElement.VisibilityProperty, (_, _) => host.Visibility = control.Visibility);
    }

    private static readonly ConditionalWeakTable<Control, string> OwnHelp = new();

    /// <summary>
    /// Turns a control on or off; while it is off the card (or host) around it shows the reason as its tooltip. The
    /// control's own tooltip and help text are back when it is on.
    /// </summary>
    public static void Enable(Control control, bool enabled, string? disabledReason)
    {
        string? reason = enabled || string.IsNullOrEmpty(disabledReason) ? null : disabledReason;
        control.IsEnabled = enabled;
        string own = OwnHelp.GetValue(control, AutomationProperties.GetHelpText);
        AutomationProperties.SetHelpText(control, reason ?? own);
        DependencyObject? at = control.Parent;
        while (at is FrameworkElement above and not Border) at = above.Parent;
        if (at is Border card) ToolTipService.SetToolTip(card, reason);
    }
}
