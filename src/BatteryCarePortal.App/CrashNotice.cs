using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace BatteryCarePortal;

/// <summary>What Settings and the welcome panel put into their info bar when the crash report choice needs words.</summary>
internal static class CrashNotice
{
    /// <summary>The sentence and, under it, the technical reason, another failed save and another failure, all selectable.</summary>
    public static FrameworkElement Text(string sentence, string? detail, string? otherSaveError = null, string? otherFailure = null)
    {
        var lines = new StackPanel { Spacing = 4, Margin = new Thickness(0, 0, 0, 12) };
        lines.Children.Add(Line(sentence));
        if (detail is { Length: > 0 }) lines.Children.Add(Line(detail));
        if (otherSaveError is { Length: > 0 }) lines.Children.Add(Line(string.Format(Strings.Get("SettingsStateSaveFailed"), otherSaveError)));
        if (otherFailure is { Length: > 0 }) lines.Children.Add(Line(otherFailure));
        return lines;
    }

    /// <summary>The label only; what the button does is in its tooltip and help text.</summary>
    public static Button ActionButton(string labelKey, string helpKey, Action run)
    {
        var button = new Button { Content = Strings.Get(labelKey) };
        ToolTipService.SetToolTip(button, Strings.Get(helpKey));
        AutomationProperties.SetHelpText(button, Strings.Get(helpKey));
        button.Click += (_, _) => run();
        return button;
    }

    /// <summary>The reason a disabled switch cannot work now, as tooltip and help text; null enables it.</summary>
    public static void EnableSwitch(ToggleSwitch toggle, string? disabledReasonKey)
    {
        Controls.HostedButton.Enable(toggle, disabledReasonKey is null, disabledReasonKey is null ? null : Strings.Get(disabledReasonKey));
    }

    private static TextBlock Line(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
}
