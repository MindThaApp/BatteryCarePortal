using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Portal.Core.UI;

namespace BatteryCarePortal.Controls;

/// <summary>A friendly empty state: a muted 48 px glyph, a strong title, one line, and an optional single button.</summary>
internal static class EmptyState
{
    public static StackPanel Create(
        string glyph,
        string title,
        string body,
        string? actionLabel = null,
        Action? action = null,
        string? actionTooltip = null,
        string? actionHelpText = null)
    {
        var panel = new StackPanel { Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center, Padding = new Thickness(0, 12, 0, 12) };
        var icon = new FontIcon
        {
            Glyph = glyph,
            FontSize = 48,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        AutomationProperties.SetAccessibilityView(icon, AccessibilityView.Raw);
        var bodyText = new TextBlock
        {
            Text = body,
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center,
            MaxWidth = 420,
            IsTextSelectionEnabled = true,
        };
        void ApplyTheme()
        {
            Brush secondary = ThemeBrushes.Get(panel, "TextFillColorSecondaryBrush");
            icon.Foreground = secondary;
            bodyText.Foreground = secondary;
        }
        ThemeBrushes.WatchThemeAndContrast(panel, ApplyTheme);

        panel.Children.Add(icon);
        panel.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(bodyText);
        if (actionLabel is not null && action is not null)
        {
            var button = new Button { Content = actionLabel, HorizontalAlignment = HorizontalAlignment.Center };
            AutomationProperties.SetName(button, actionLabel);
            string tip = actionTooltip ?? actionLabel;
            ToolTipService.SetToolTip(button, tip);
            AutomationProperties.SetHelpText(button, actionHelpText ?? tip);
            button.Click += (_, _) => action();
            panel.Children.Add(button);
        }
        return panel;
    }
}
