using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Portal.Core.Services;
using Portal.Core.Theming;
using Windows.UI.ViewManagement;

namespace BatteryCarePortal;

/// <summary>
/// The app's one watch for High Contrast being switched while it runs. Windows' own High Contrast event is refused
/// (0x80070490) or stays silent in some unpackaged starts, so the colour event is the main trigger and that one an extra.
/// Both only post a check to the UI thread; the check reads the state again and raises <see cref="HighContrastChanged"/>
/// once per real switch.
/// </summary>
internal static class HighContrastWatcher
{
    // Kept in fields: the events stop when these objects are collected.
    private static UISettings? _colours;
    private static AccessibilitySettings? _access;
    private static volatile DispatcherQueue? _queue;
    private static readonly HighContrastTracker Tracker = new(Read() ?? false);

    /// <summary>High Contrast was switched on or off. Raised on the UI thread, never after <see cref="Stop"/>.</summary>
    public static event Action? HighContrastChanged;

    /// <summary>Starts listening. Call once, on the UI thread.</summary>
    public static void Start(DispatcherQueue queue)
    {
        if (_queue is not null || Tracker.IsClosed) return;
        _queue = queue;
        try
        {
            _colours = new UISettings();
            _colours.ColorValuesChanged += OnColorValuesChanged;
        }
        catch (Exception e)
        {
            LogRefused("ColorValuesChanged", e);
        }
        try
        {
            _access = new AccessibilitySettings();
            _access.HighContrastChanged += OnHighContrastEvent;
        }
        catch (Exception e)
        {
            LogRefused("HighContrastChanged", e);
        }
    }

    /// <summary>The app is closing: nothing is posted any more, and a check that is already posted does nothing.</summary>
    public static void Stop()
    {
        Tracker.Close();
        _queue = null;
    }

    /// <summary>The state now, read from Windows each time; null when it cannot be read.</summary>
    public static bool? Read()
    {
        try { return new AccessibilitySettings().HighContrast; }
        catch (Exception) { return null; }
    }

    /// <summary>Runs <paramref name="redraw"/> after every switch while <paramref name="element"/> is in the tree.</summary>
    public static void FollowWhileLoaded(FrameworkElement element, Action redraw)
    {
        // Removed first, so a second Loaded without an Unloaded does not add it twice.
        element.Loaded += (_, _) => { HighContrastChanged -= redraw; HighContrastChanged += redraw; };
        element.Unloaded += (_, _) => HighContrastChanged -= redraw;
    }

    // Windows may raise these on any thread, in the middle of its own colour change: only post.
    private static void OnColorValuesChanged(UISettings sender, object args) => _queue?.TryEnqueue(Check);

    private static void OnHighContrastEvent(AccessibilitySettings sender, object args) => _queue?.TryEnqueue(Check);

    private static void Check()
    {
        if (Tracker.IsClosed || !Tracker.Observe(Read())) return;
        AppComposition.Log($"high contrast switched {(Tracker.IsOn ? "on" : "off")}");
        HighContrastChanged?.Invoke();
    }

    // Start runs once, so each refusal is noted once. The notes are part of the diagnostics report of every start.
    private static void LogRefused(string name, Exception e)
    {
        string note = $"high contrast: {name} refused: {e.GetType().FullName} 0x{e.HResult:X8}";
        StartNotes.Add(note);
        AppComposition.Log(note);
    }
}