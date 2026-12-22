using Microsoft.Windows.AppLifecycle;
using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;
using Portal.Core.Battery;

namespace BatteryCarePortal;

/// <summary>Windows notifications for the battery events. Silent; a click opens the page the notification is about.</summary>
internal static class AppToasts
{
    private const string PageArgument = "page";
    private static readonly HashSet<string> Pages = new(StringComparer.Ordinal) { "Overview", "Charging" };
    private static bool _registered;

    /// <summary>
    /// Every message, kept inside the app (Overview shows it): it never depends on Windows notifications being allowed,
    /// registered or supported, and check runs fill it too.
    /// </summary>
    public static AppMessageLog Messages { get; } = new();

    /// <summary>Raised with the page to open when the user clicks a notification (any thread).</summary>
    public static event Action<string>? PageRequested;

    /// <summary>The notification manager is registered in this process, so a notification start's activation may be read.</summary>
    public static bool IsRegistered => _registered;

    /// <summary>Call once at launch, before reading the activation arguments. Calling it again does nothing.</summary>
    public static void Register()
    {
        if (_registered) return;
        try
        {
            if (!AppNotificationManager.IsSupported())
            {
                Note("notifications: not supported on this system; messages show inside the app only");
                return;
            }
            AppNotificationManager.Default.NotificationInvoked += (_, args) => OpenFrom(args);
            AppNotificationManager.Default.Register();
            _registered = true;
        }
        catch (Exception ex)
        {
            // Never raised from start-up: the app runs without Windows notifications and shows its messages inside.
            // The type and code go to the diagnostics report (0x8007007E: a runtime file is missing).
            Note($"notifications: registration failed: {Portal.Core.Services.StartNotes.Describe(ex)}");
        }
    }

    private static void Note(string note)
    {
        Portal.Core.Services.StartNotes.Add(note);
        AppComposition.Log(note);
    }

    /// <summary>The page a notification launch asks for, or null when this launch did not come from a notification.</summary>
    public static string? PageFromActivation(AppActivationArguments activation) =>
        activation.Kind == ExtendedActivationKind.AppNotification && activation.Data is AppNotificationActivatedEventArgs args
            ? PageFrom(args)
            : null;

    public static void Show(BatteryToast toast)
    {
        (string title, string text, string page) = Content(toast);
        // Inside the app always (a warning arrives here also with its notification setting off); the setting decides only
        // whether Windows shows a notification too.
        Messages.Add(new AppMessage(DateTimeOffset.Now, title, text, page, Warning: toast.IsWarning));
        if (!toast.ShowsNotification || !_registered || AppComposition.IsCheckRun) return;
        try
        {
            AppNotification notification = new AppNotificationBuilder()
                .AddArgument(PageArgument, page)
                .AddText(title)
                .AddText(text)
                .MuteAudio()
                .BuildNotification();
            notification.Tag = toast.Kind.ToString();
            notification.Group = "battery";
            AppNotificationManager.Default.Show(notification);
        }
        catch (Exception ex) { Note($"notifications: showing one failed: {Portal.Core.Services.StartNotes.Describe(ex)}"); }
    }

    private static DateTime _lastFailureUtc = DateTime.MinValue;

    /// <summary>A failed action the user could not see (tray menu with the pop-up hidden). Same sentence as the pop-up; at most one per 10 s; a click opens the Charging page.</summary>
    public static void ShowFailure(string text)
    {
        Messages.Add(new AppMessage(DateTimeOffset.Now, Strings.Get("AppName"), text, "Charging", Warning: true));
        if (!_registered || AppComposition.IsCheckRun || (DateTime.UtcNow - _lastFailureUtc).TotalSeconds < 10) return;
        _lastFailureUtc = DateTime.UtcNow;
        try
        {
            AppNotification notification = new AppNotificationBuilder()
                .AddArgument(PageArgument, "Charging")
                .AddText(Strings.Get("AppName"))
                .AddText(text)
                .MuteAudio()
                .BuildNotification();
            notification.Tag = "ChargeActionFailed";
            notification.Group = "battery";
            AppNotificationManager.Default.Show(notification);
        }
        catch (Exception ex) { Note($"notifications: showing one failed: {Portal.Core.Services.StartNotes.Describe(ex)}"); }
    }

    private static (string Title, string Text, string Page) Content(BatteryToast t) => t.Kind switch
    {
        BatteryToastKind.LimitReached => (Fmt("ToastLimitReachedTitle", t.Percent), Strings.Get("ToastLimitReachedText"), "Charging"),
        BatteryToastKind.Unplug => (Fmt("ToastUnplugTitle", t.Percent), Strings.Get("ToastUnplugText"), "Charging"),
        BatteryToastKind.PlugIn => (Fmt("ToastPlugInTitle", t.Percent), Strings.Get("ToastPlugInText"), "Overview"),
        _ when t.TooHot => (Strings.Get("ToastTopUpHotTitle"), Fmt("ToastTopUpHotText", t.Limit ?? 0), "Charging"),
        _ when t.Full => (Strings.Get("ToastTopUpFullTitle"), Fmt("ToastTopUpFullText", t.Limit ?? 0), "Charging"),
        _ => (Strings.Get("ToastTopUpEndedTitle"), Fmt("ToastTopUpEndedText", t.Limit ?? 0, t.Percent), "Charging"),
    };

    private static string Fmt(string key, params object[] args) => string.Format(Strings.Get(key), args);

    private static void OpenFrom(AppNotificationActivatedEventArgs args)
    {
        if (PageFrom(args) is { } page) PageRequested?.Invoke(page);
    }

    private static string? PageFrom(AppNotificationActivatedEventArgs args) =>
        args.Arguments.TryGetValue(PageArgument, out string? page) && Pages.Contains(page) ? page : null;
}
