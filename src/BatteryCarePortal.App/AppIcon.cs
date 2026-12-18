using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using WinRT.Interop;

namespace BatteryCarePortal;

internal static class AppIcon
{
    public static void Apply(Window window)
    {
        try
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Assets", "batterycareportal.ico");
            if (!File.Exists(path)) return;
            window.AppWindow.SetIcon(path);
            var hwnd = WindowNative.GetWindowHandle(window);
            if (hwnd == 0) return;
            const uint IMAGE_ICON = 1;
            const uint LR_LOADFROMFILE = 0x0010;
            const uint LR_DEFAULTSIZE = 0x0040;
            const uint WM_SETICON = 0x0080;
            var small = LoadImage(0, path, IMAGE_ICON, 16, 16, LR_LOADFROMFILE);
            var big = LoadImage(0, path, IMAGE_ICON, 0, 0, LR_LOADFROMFILE | LR_DEFAULTSIZE);
            if (small != 0) SendMessage(hwnd, WM_SETICON, 0, small);
            if (big != 0) SendMessage(hwnd, WM_SETICON, 1, big);
        }
        catch (Exception) { }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint LoadImage(nint hInst, string name, uint type, int cx, int cy, uint fuLoad);

    [DllImport("user32.dll")]
    private static extern nint SendMessage(nint hWnd, uint msg, nint wParam, nint lParam);
}
