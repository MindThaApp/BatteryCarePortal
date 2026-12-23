namespace Portal.Core.Battery;

public enum FirstRunStep
{
    Welcome,
    DeviceCheck,
    ChargeLimit,
    PowerPlanManagerNote,
    StartWithWindows,
    Notifications,
    /// <summary>A separate, off-by-default choice for anonymous crash reports. Only the slot exists; a later change wires it.</summary>
    CrashReports,
    Finish,
}

/// <summary>What the device-check page tells the user to do next.</summary>
public enum FirstRunNextAction
{
    /// <summary>Supported: the charge-limit page follows and offers to turn the limit on.</summary>
    OfferChargeLimit,
    /// <summary>Supported, but Power Plan Manager owns charging: one app writes the limit, so nothing is offered.</summary>
    PowerPlanManagerOwnsCharging,
    /// <summary>A verified model whose maker's driver or interface was not found.</summary>
    InstallMakerDriver,
    /// <summary>A verified model whose maker's driver did not answer: nothing to install.</summary>
    DriverNotAnswering,
    /// <summary>A verified model whose check could not be completed: nothing to install.</summary>
    CheckIncomplete,
    /// <summary>On the test list: the Settings page has the opt-in to help test.</summary>
    ConsiderBetaTesting,
    /// <summary>This version cannot change this laptop's limit (<see cref="LimitChangeBlock.HelperOnly"/>): the maker's own app does.</summary>
    UseMakerApp,
    /// <summary>The laptop never reports its limit (<see cref="LimitChangeBlock.NotReported"/>), so the app never changes it.</summary>
    LimitNotReported,
    /// <summary>No usable interface: reminders only.</summary>
    UseReminders,
    /// <summary>No battery: nothing to care for.</summary>
    NothingToDo,
}

public sealed record FirstRunPlan(FirstRunNextAction Action, IReadOnlyList<FirstRunStep> Steps)
{
    /// <summary>True only for the one page that may start a firmware change, and only when the user presses its button.</summary>
    public bool OffersChargeLimit => Steps.Contains(FirstRunStep.ChargeLimit);
}

/// <summary>Pure: which first-run pages and next action each device state gets, and whether the flow shows at all.</summary>
public static class FirstRunLogic
{
    /// <summary>Shown once: until the user has finished or skipped it.</summary>
    public static bool ShouldShow(BatterySettings settings) => settings.FirstRunCompletedUtc is null;

    public static FirstRunPlan For(DeviceSupportState state, PowerPlanManagerStatus powerPlanManager,
        OneStepCause cause = OneStepCause.DriverMissing)
    {
        FirstRunNextAction action = state switch
        {
            DeviceSupportState.Supported when powerPlanManager.OwnsCharging => FirstRunNextAction.PowerPlanManagerOwnsCharging,
            DeviceSupportState.Supported => FirstRunNextAction.OfferChargeLimit,
            DeviceSupportState.OneStepMissing when cause == OneStepCause.DriverNotAnswering => FirstRunNextAction.DriverNotAnswering,
            DeviceSupportState.OneStepMissing when cause == OneStepCause.CheckIncomplete => FirstRunNextAction.CheckIncomplete,
            DeviceSupportState.OneStepMissing => FirstRunNextAction.InstallMakerDriver,
            DeviceSupportState.OnTestList => FirstRunNextAction.ConsiderBetaTesting,
            DeviceSupportState.HelperOnly => FirstRunNextAction.UseMakerApp,
            DeviceSupportState.NotReported => FirstRunNextAction.LimitNotReported,
            DeviceSupportState.MonitorMode => FirstRunNextAction.UseReminders,
            _ => FirstRunNextAction.NothingToDo,
        };

        var steps = new List<FirstRunStep> { FirstRunStep.Welcome, FirstRunStep.DeviceCheck };
        switch (action)
        {
            case FirstRunNextAction.OfferChargeLimit:
                steps.Add(FirstRunStep.ChargeLimit);
                break;
            case FirstRunNextAction.PowerPlanManagerOwnsCharging:
                steps.Add(FirstRunStep.PowerPlanManagerNote);
                break;
        }
        if (action != FirstRunNextAction.NothingToDo)
        {
            steps.Add(FirstRunStep.StartWithWindows);
            steps.Add(FirstRunStep.Notifications);
        }
        steps.Add(FirstRunStep.CrashReports);
        steps.Add(FirstRunStep.Finish);
        return new FirstRunPlan(action, steps);
    }
}
