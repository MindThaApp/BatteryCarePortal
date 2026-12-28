using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Text;

namespace BatteryCarePortal.Controls;

/// <summary>A friendly empty state: a muted 48 px glyph, a strong title, one line, and an optional single button. An empty line is left out.</summary>
internal static class EmptyState
{
    public static StackPanel Create(string glyph, string title, string body, string? actionLabel = null, Action? action = null)
    {
        var panel = new StackPanel { Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center, Padding = new Thickness(0, 12, 0, 12) };
        var icon = new FontIcon { Glyph = glyph, FontSize = 48, HorizontalAlignment = HorizontalAlignment.Center };
        AutomationProperties.SetAccessibilityView(icon, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        panel.Children.Add(ThemeResources.Bind(
            icon,
            IconElement.ForegroundProperty,
            "TextFillColorSecondaryBrush"));
        panel.Children.Add(new TextBlock { Text = title, IsTextSelectionEnabled = true, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, TextWrapping = TextWrapping.Wrap });
        if (body.Length > 0) panel.Children.Add(ThemeResources.Bind(
            new TextBlock { Text = body, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true, TextAlignment = TextAlignment.Center, MaxWidth = 420 },
            TextBlock.ForegroundProperty,
            "TextFillColorSecondaryBrush"));
        if (actionLabel is not null && action is not null)
        {
            var button = new Button { Content = actionLabel, HorizontalAlignment = HorizontalAlignment.Center };
            AutomationProperties.SetName(button, actionLabel);
            button.Click += (_, _) => action();
            panel.Children.Add(button);
        }
        return panel;
    }
}
