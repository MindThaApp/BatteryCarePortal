using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;

namespace BatteryCarePortal.Controls;

/// <summary>
/// Gives an InfoBar a "Copy details" action while it shows an error, so the whole message (with any error code) can be
/// copied; the bar's own text cannot be selected. Other severities keep the bar's own action, or none.
/// </summary>
internal static class ErrorCopy
{
    public static void Attach(InfoBar bar)
    {
        bar.RegisterPropertyChangedCallback(InfoBar.SeverityProperty, (_, _) => Update(bar));
        bar.RegisterPropertyChangedCallback(InfoBar.IsOpenProperty, (_, _) => Update(bar));
        Update(bar);
    }

    private static void Update(InfoBar bar)
    {
        bool error = bar.IsOpen && bar.Severity == InfoBarSeverity.Error;
        if (error && bar.ActionButton is not { Tag: nameof(ErrorCopy) })
        {
            var button = new Button { Content = Strings.Get("CopyDetails"), Tag = nameof(ErrorCopy), HorizontalAlignment = HorizontalAlignment.Left };
            string tip = Strings.Get("CopyDetailsTip");
            ToolTipService.SetToolTip(button, tip);
            AutomationProperties.SetHelpText(button, tip);
            button.Click += (_, _) => Copy(bar);
            bar.ActionButton = button;
        }
        else if (!error && bar.ActionButton is { Tag: nameof(ErrorCopy) })
        {
            bar.ActionButton = null;
        }
    }

    private static void Copy(InfoBar bar)
    {
        string text = string.Join(Environment.NewLine, new[] { bar.Title, bar.Message }.Where(s => !string.IsNullOrWhiteSpace(s)));
        try
        {
            var package = new DataPackage();
            package.SetText(text);
            Clipboard.SetContent(package);
        }
        catch (Exception) { }
    }
}
