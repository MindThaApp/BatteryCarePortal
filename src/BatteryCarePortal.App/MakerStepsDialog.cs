using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Portal.Core.Battery;

namespace BatteryCarePortal;

/// <summary>
/// How to set the charge limit in the laptop maker's own app, for a laptop this version cannot change
/// (<see cref="LimitChangeBlock"/>). Text only: it opens no other program and writes nothing.
/// </summary>
internal static class MakerStepsDialog
{
    private static bool _open;

    public static async Task ShowAsync(XamlRoot? root)
    {
        // One dialog at a time: a second one in the same window throws.
        if (_open) return;
        if (root is null)
        {
            // The caller's window has no content yet: the main window shows the steps as soon as it can.
            App.Instance?.ShowMakerSteps();
            return;
        }
        _open = true;
        try
        {
            string? backend = AppServices.Support?.BlockedBy?.BackendId ?? LimitChangeBlocks.StepsBackendId(AppServices.Charge?.Backend);
            var dialog = new ContentDialog
            {
                XamlRoot = root,
                Title = Strings.Get("MakerStepsTitle"),
                Content = new ScrollViewer
                {
                    Content = new TextBlock { Text = Strings.Get(LimitChangeBlocks.StepsKey(backend)), TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true },
                },
                CloseButtonText = Strings.Get("MakerStepsClose"),
                DefaultButton = ContentDialogButton.Close,
            };
            AppComposition.Log($"maker steps shown: {LimitChangeBlocks.StepsKey(backend)}");
            await dialog.ShowAsync();
        }
        finally { _open = false; }
    }
}
