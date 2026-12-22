using System.Runtime.InteropServices;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Portal.Core.Services;
using Portal.Core.Tray;
using Windows.Graphics;

namespace BatteryCarePortal;

/// <summary>
/// Test-only quiet launch, switched on by a test-quiet.flag file in the app's data folder (only ever read), or by a check
/// run (--data-root, --offscreen). Windows are shown without activation and never take focus. A check run places them
/// wholly outside every display; the flag file places them on a non-primary display.
/// </summary>
internal static class TestMode
{
    public const string FlagFileName = "test-quiet.flag";

    private static readonly Lazy<bool> QuietFlag = new(() =>
    {
        try { return File.Exists(Path.Combine(AppDataPaths.Current.FlagFolder, FlagFileName)); }
        catch (Exception) { return false; }
    });

    /// <summary>A check run is always off-screen, with or without --offscreen.</summary>
    public static bool OffScreen => AppComposition.IsCheckRun;

    public static bool Quiet => OffScreen || QuietFlag.Value;

    /// <summary>The area quiet windows go to: off every display in a check run, else the first non-primary display (null when there is none).</summary>
    public static RectInt32? SecondaryWorkArea()
    {
        if (OffScreen)
        {
            int x = GetSystemMetrics(76), y = GetSystemMetrics(77);
            var desktop = new PxRect(x, y, x + GetSystemMetrics(78), y + GetSystemMetrics(79));
            PxRect area = QuietDisplay.OffScreenArea(desktop, 1600, 1200);
            return new RectInt32(area.Left, area.Top, area.Width, area.Height);
        }

        IReadOnlyList<DisplayArea> areas = DisplayArea.FindAll();
        var outer = new List<PxRect>(areas.Count);
        foreach (DisplayArea a in areas)
        {
            RectInt32 o = a.OuterBounds;
            outer.Add(new PxRect(o.X, o.Y, o.X + o.Width, o.Y + o.Height));
        }
        int index = QuietDisplay.PickNonPrimary(outer);
        return index < 0 ? null : areas[index].WorkArea;
    }

    /// <summary>
    /// Shows the window the normal way, or in quiet mode in the quiet area without activating it.
    /// With a single display and no check run a quiet window stays hidden.
    /// </summary>
    public static void Present(Window window)
    {
        if (!Quiet) { window.Activate(); return; }
        if (!MoveToSecondary(window)) return;
        window.AppWindow.Show(false);
        AppComposition.Log($"window shown without activation: {window.GetType().Name} at {window.AppWindow.Position.X},{window.AppWindow.Position.Y}");
    }

    /// <summary>Quiet mode only: centres the window, keeping its size, in the quiet area. False when there is none.</summary>
    public static bool MoveToSecondary(Window window, int? width = null, int? height = null)
    {
        if (SecondaryWorkArea() is not RectInt32 work)
        {
            System.Diagnostics.Debug.WriteLine("test-quiet: only one display, window stays hidden.");
            return false;
        }
        int w = Math.Min(width ?? window.AppWindow.Size.Width, work.Width);
        int h = Math.Min(height ?? window.AppWindow.Size.Height, work.Height);
        var (x, y) = QuietDisplay.CenterIn(new PxRect(work.X, work.Y, work.X + work.Width, work.Y + work.Height), w, h);
        window.AppWindow.MoveAndResize(new RectInt32(x, y, w, h));
        return true;
    }

    // SM_XVIRTUALSCREEN 76, SM_YVIRTUALSCREEN 77, SM_CXVIRTUALSCREEN 78, SM_CYVIRTUALSCREEN 79.
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
}
