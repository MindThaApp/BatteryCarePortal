using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

namespace BatteryCarePortal.Controls;

/// <summary>
/// Shows <see cref="InfoBar"/> messages inside a selectable <see cref="TextBlock"/> in <see cref="InfoBar.Content"/>
/// while keeping screen-reader live announcements active.
/// </summary>
internal static class InfoBarHelper
{
    public static void Show(InfoBar bar, InfoBarSeverity severity, string message)
    {
        bar.Severity = severity;
        bar.Message = string.Empty;
        if (bar.Content is not TextBlock tb)
        {
            tb = new TextBlock
            {
                IsTextSelectionEnabled = true,
                TextWrapping = TextWrapping.Wrap,
            };
            bar.Content = tb;
        }
        tb.Margin = string.IsNullOrEmpty(bar.Title) ? new Thickness(0, 12, 0, 12) : new Thickness(0, 0, 0, 12);
        tb.Text = message;
        Announce(bar, tb, severity, string.IsNullOrEmpty(bar.Title) ? message : $"{bar.Title}. {message}");
        bar.IsOpen = true;
    }

    public static void Announce(InfoBar bar, TextBlock tb, InfoBarSeverity severity, string announcement)
    {
        AutomationProperties.SetLiveSetting(tb, severity == InfoBarSeverity.Error ? AutomationLiveSetting.Assertive : AutomationLiveSetting.Polite);
        AutomationProperties.SetName(bar, announcement);
        FrameworkElementAutomationPeer.FromElement(tb)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }
}
