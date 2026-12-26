namespace Portal.Core.Battery;

/// <summary>The three reminders the welcome's one switch stands for.</summary>
public readonly record struct ReminderSwitches(bool LimitReached, bool PlugIn, bool TopUpFinished)
{
    public bool Any => LimitReached || PlugIn || TopUpFinished;
}

/// <summary>
/// Pure: the welcome's reminders switch. It starts from the stored reminders and saves only a change made there. The reminders are
/// on from the install on, so the recommended settings have nothing to turn on: a reminder that is off was switched off by the user.
/// </summary>
public sealed class WelcomeReminderChoice(ReminderSwitches stored)
{
    private bool? _picked;

    public static WelcomeReminderChoice From(BatterySettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return new(new ReminderSwitches(settings.NotifyWhenLimitReached, settings.NotifyPlugIn, settings.NotifyTopUpFinished));
    }

    public bool IsOn => _picked ?? stored.Any;

    public void Switch(bool on) => _picked = on;

    /// <summary>
    /// What to save after a click on the switch, and with the recommended settings; null when it was not touched. Off and on again
    /// gives back the reminders that were on, not all three.
    /// </summary>
    public ReminderSwitches? ToSave
    {
        get
        {
            if (_picked is not bool on) return null;
            if (!on) return new ReminderSwitches(false, false, false);
            return stored.Any ? stored : new ReminderSwitches(true, true, true);
        }
    }
}
