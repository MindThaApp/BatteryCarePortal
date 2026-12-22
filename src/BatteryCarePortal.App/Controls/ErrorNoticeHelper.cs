using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Portal.Core.Services;
using Windows.ApplicationModel.DataTransfer;

namespace BatteryCarePortal.Controls;

/// <summary>Shared clipboard and selectable InfoBar / Copy details helpers for error and status notices.</summary>
internal static class ErrorNoticeHelper
{
    private static readonly TimeSpan CopiedResetDelay = TimeSpan.FromSeconds(2);

    /// <summary>Copies <paramref name="text"/> to the clipboard and lets failures surface to the caller.</summary>
    public static void CopyToClipboard(string text)
    {
        var package = new DataPackage();
        package.SetText(text);
        Clipboard.SetContent(package);
    }

    /// <summary>Attempts to copy <paramref name="text"/> to the clipboard, returning false if the clipboard is unavailable.</summary>
    public static bool TryCopyToClipboard(string text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        try
        {
            CopyToClipboard(text);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>Creates a localized "Copy details" button wired to copy the formatted error payload.</summary>
    public static Button CreateCopyDetailsButton(Func<string> getText)
    {
        var button = new Button();
        ConfigureCopyDetailsButton(button, getText);
        return button;
    }

    /// <summary>Configures an existing button as a localized "Copy details" action.</summary>
    public static void ConfigureCopyDetailsButton(Button button, Func<string> getText)
    {
        ResetCopyDetailsButton(button);
        ToolTipService.SetToolTip(button, Strings.Get("CopyDetailsTip"));
        AutomationProperties.SetHelpText(button, Strings.Get("CopyDetailsHelp"));

        DispatcherQueueTimer? resetTimer = null;
        button.Click += (_, _) =>
        {
            string payload = getText();
            bool copied = TryCopyToClipboard(payload);
            string label = Strings.Get(copied ? "CopyDetailsCopied" : "CopyDetailsFailed");
            button.Content = label;
            AutomationProperties.SetName(button, label);

            if (button.DispatcherQueue is { } queue)
            {
                resetTimer?.Stop();
                resetTimer ??= queue.CreateTimer();
                resetTimer.Interval = CopiedResetDelay;
                resetTimer.IsRepeating = false;
                resetTimer.Tick += (_, _) => ResetCopyDetailsButton(button);
                resetTimer.Start();
            }
        };
    }

    /// <summary>Restores the default "Copy details" label and accessible name on a copy button.</summary>
    public static void ResetCopyDetailsButton(Button button)
    {
        string label = Strings.Get("CopyDetails");
        button.Content = label;
        AutomationProperties.SetName(button, label);
    }

    /// <summary>
    /// Displays <paramref name="message"/> inside <paramref name="contentText"/> within <paramref name="bar"/> so the text is
    /// selectable, and adds a single "Copy details" action button when showing an error state.
    /// </summary>
    public static void ShowInfoBar(
        InfoBar bar,
        TextBlock contentText,
        InfoBarSeverity severity,
        string message,
        bool showCopyDetails = false,
        string? title = null,
        string? details = null)
    {
        bar.Severity = severity;
        bar.Message = string.Empty;
        if (title is not null) bar.Title = title;

        contentText.IsTextSelectionEnabled = true;
        contentText.TextWrapping = TextWrapping.Wrap;
        contentText.Text = message;

        bool offerCopy = showCopyDetails || severity == InfoBarSeverity.Error;
        if (offerCopy)
        {
            string effectiveTitle = bar.Title;
            bar.ActionButton = CreateCopyDetailsButton(() =>
                ErrorDetailsFormatter.Format(effectiveTitle, message, details, AppVersion.Short));
        }
        else
        {
            bar.ActionButton = null;
        }

        bar.IsOpen = true;
    }
}
