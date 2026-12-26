using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;

namespace BatteryCarePortal.Controls;

/// <summary>
/// Gives an InfoBar a "Copy details" action while it shows an error, so the whole message (with any error code) can be
/// copied with one press, and lets the text of every bar be selected. A button the page set itself always stays.
/// </summary>
internal static class ErrorCopy
{
    public static void Attach(InfoBar bar)
    {
        bar.RegisterPropertyChangedCallback(InfoBar.SeverityProperty, (_, _) => Update(bar));
        bar.RegisterPropertyChangedCallback(InfoBar.IsOpenProperty, (_, _) => Update(bar));
        bar.RegisterPropertyChangedCallback(InfoBar.MessageProperty, (_, _) => Update(bar));
        bar.RegisterPropertyChangedCallback(InfoBar.ActionButtonProperty, (_, _) => Update(bar));
        bar.Loaded += (_, _) => MakeSelectable(bar);
        Update(bar);
    }

    // The text stays in Title and Message, so a screen reader still announces the bar when it opens.
    private static void MakeSelectable(InfoBar bar)
    {
        bar.ApplyTemplate();
        foreach (TextBlock text in TextsIn(bar))
        {
            if (text.Name is not ("Title" or "Message")) continue;
            text.IsTextSelectionEnabled = true;
            if (text.Name == "Title") text.IsTabStop = false;
        }
    }

    private static IEnumerable<TextBlock> TextsIn(DependencyObject parent)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(parent, i);
            if (child is TextBlock text) yield return text;
            else foreach (TextBlock inner in TextsIn(child)) yield return inner;
        }
    }

    private static void Update(InfoBar bar)
    {
        bool error = bar.IsOpen && bar.Severity == InfoBarSeverity.Error && !string.IsNullOrWhiteSpace(bar.Message);
        if (error && bar.ActionButton is null)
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
            // Without the Windows user name that a path in an error carries.
            package.SetText(Portal.Core.Services.CrashReportRedactor.ForThisPc(AppContext.BaseDirectory).Redact(text) ?? text);
            Clipboard.SetContent(package);
        }
        catch (Exception) { }
    }
}
