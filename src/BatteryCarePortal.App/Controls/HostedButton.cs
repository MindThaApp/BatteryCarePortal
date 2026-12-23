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
}
