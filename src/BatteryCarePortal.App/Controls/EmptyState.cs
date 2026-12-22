using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Text;

namespace BatteryCarePortal.Controls;

/// <summary>A friendly empty state: a muted 48 px glyph, a strong title, one line, and an optional single button.</summary>
internal static class EmptyState
{
    public static StackPanel Create(string glyph, string title, string body, string? actionLabel = null, Action? action = null)
    {
        var panel = new StackPanel { Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center, Padding = new Thickness(0, 12, 0, 12) };
        panel.Children.Add(new FontIcon
        {
            Glyph = glyph,
            FontSize = 48,
            HorizontalAlignment = HorizontalAlignment.Center,
            Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"],
        });
        panel.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true });
        panel.Children.Add(new TextBlock
        {
            Text = body, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, MaxWidth = 420,
            IsTextSelectionEnabled = true,
            Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"],
        });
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
