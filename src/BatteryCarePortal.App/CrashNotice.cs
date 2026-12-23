using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace BatteryCarePortal;

/// <summary>What Settings and the welcome panel put into their info bar when the crash report choice needs words.</summary>
internal static class CrashNotice
{
    /// <summary>The sentence and, under it, the technical reason, both selectable.</summary>
    public static FrameworkElement Text(string sentence, string? detail)
    {
        var lines = new StackPanel { Spacing = 4, Margin = new Thickness(0, 0, 0, 12) };
        lines.Children.Add(Line(sentence));
        if (detail is { Length: > 0 }) lines.Children.Add(Line(detail));
        return lines;
    }

    public static Button TryAgain(Action retry)
    {
        var button = new Button { Content = Strings.Get("CrashTryAgain") };
        ToolTipService.SetToolTip(button, Strings.Get("CrashTryAgainHelp"));
        AutomationProperties.SetHelpText(button, Strings.Get("CrashTryAgainHelp"));
        button.Click += (_, _) => retry();
        return button;
    }

    private static TextBlock Line(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
}
