using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Portal.Core.UI;

/// <summary>Steps every window runs when it closes.</summary>
public static class WindowTeardown
{
    /// <summary>
    /// Closes every open tooltip of a window that is closing, while its tree is still alive. A tooltip left open until the
    /// XAML core shuts down keeps its input handlers on a root that is already gone, and its destructor then ends the
    /// process with an access violation in Microsoft.UI.Xaml.dll. Call it in the window's Closed handler, unconditionally.
    /// </summary>
    public static void CloseOpenToolTips(XamlRoot? xamlRoot)
    {
        if (xamlRoot is null) return;
        try
        {
            var popups = VisualTreeHelper.GetOpenPopupsForXamlRoot(xamlRoot);
            for (int i = popups.Count - 1; i >= 0; i--)
            {
                if (popups[i].Child is ToolTip { IsOpen: true } tip) tip.IsOpen = false;
            }
        }
        catch (Exception)
        {
            // The window is closing either way; nothing else to do.
        }
    }
}
