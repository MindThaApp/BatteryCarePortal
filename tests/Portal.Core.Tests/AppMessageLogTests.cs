using Portal.Core.Battery;
using Xunit;

namespace Portal.Core.Tests;

/// <summary>Battery messages are kept inside the app, so they never depend on Windows notifications.</summary>
public sealed class AppMessageLogTests
{
    private static AppMessage Message(string title) => new(DateTimeOffset.Now, title, "text", "Charging", Warning: false);

    [Fact]
    public void The_newest_message_is_open_until_closed_and_a_newer_one_opens_again()
    {
        var log = new AppMessageLog();
        AppMessage first = Message("Limit reached");
        log.Add(first);
        Assert.Same(first, log.Open);

        log.Close(first);
        Assert.Null(log.Open);
        Assert.Same(first, Assert.Single(log.Recent));

        AppMessage second = Message("Unplug");
        log.Add(second);
        Assert.Same(second, log.Open);
        Assert.Equal(new[] { second, first }, log.Recent);
    }

    [Fact]
    public void It_keeps_at_most_its_capacity_newest_first()
    {
        var log = new AppMessageLog();
        for (int i = 0; i < AppMessageLog.Capacity + 5; i++) log.Add(Message($"m{i}"));

        Assert.Equal(AppMessageLog.Capacity, log.Recent.Count);
        Assert.Equal($"m{AppMessageLog.Capacity + 4}", log.Recent[0].Title);
    }

    [Fact]
    public void Every_change_is_announced()
    {
        var log = new AppMessageLog();
        int changes = 0;
        log.Changed += () => changes++;
        AppMessage m = Message("x");
        log.Add(m);
        log.Close(m);
        Assert.Equal(2, changes);
    }

    [Fact]
    public void Every_battery_message_reaches_the_in_app_log_before_any_windows_notification()
    {
        string dir = AppContext.BaseDirectory;
        while (!Directory.Exists(Path.Combine(dir, "src", "BatteryCarePortal.App"))) dir = Path.GetDirectoryName(dir)!;
        string toasts = File.ReadAllText(Path.Combine(dir, "src", "BatteryCarePortal.App", "AppToasts.cs"));

        // Show and ShowFailure add to the in-app log first, also when notifications are not registered.
        foreach (string method in new[] { "public static void Show(BatteryToast toast)", "public static void ShowFailure(string text)" })
        {
            int start = toasts.IndexOf(method, StringComparison.Ordinal);
            Assert.True(start >= 0, method);
            int add = toasts.IndexOf("Messages.Add(", start, StringComparison.Ordinal);
            int registered = toasts.IndexOf("_registered", start, StringComparison.Ordinal);
            Assert.True(add > start && add < registered, $"{method}: the in-app log is filled before the registration check");
        }
    }
}
