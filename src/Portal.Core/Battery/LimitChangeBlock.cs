namespace Portal.Core.Battery;

/// <summary>Why this version cannot change the charge limit of a laptop that has one. Each cause has its own sentence.</summary>
public enum LimitChangeBlock
{
    None,
    /// <summary>Only the administrator helper could change it, and the helper of this version cannot (<see cref="WriteGateContext.HelperCanChangeLimits"/>).</summary>
    HelperOnly,
    /// <summary>The laptop never reports its limit, so a change could not be checked and is never made (ASUS).</summary>
    NotReported,
}

/// <summary>
/// What every surface (Charging page, tray flyout, tray menu, welcome, Overview) shows for a <see cref="LimitChangeBlock"/>:
/// one sentence with the cause and one action that works, the steps for the laptop maker's own app. No switch, no "Turn on".
/// </summary>
public static class LimitChangeBlocks
{
    public const string ActionLabelKey = "ChargeActionMakerSteps";
    public const string ActionTooltipKey = "ChargeActionMakerStepsTip";

    /// <summary>From the device check (no controller then), or from the write gate of the running controller.</summary>
    public static LimitChangeBlock Of(DeviceSupportState? support, WriteRefusal refusal = WriteRefusal.None) => (support, refusal) switch
    {
        (DeviceSupportState.HelperOnly, _) => LimitChangeBlock.HelperOnly,
        (DeviceSupportState.NotReported, _) => LimitChangeBlock.NotReported,
        (_, WriteRefusal.HelperOnly) => LimitChangeBlock.HelperOnly,
        (_, WriteRefusal.NoReadBack) => LimitChangeBlock.NotReported,
        _ => LimitChangeBlock.None,
    };

    /// <summary>The cause's sentence, the same on every surface.</summary>
    public static string StatusKey(LimitChangeBlock block) => ChargeStatusSentence.ResourceKey(block switch
    {
        LimitChangeBlock.HelperOnly => ChargeStatusKind.HelperOnly,
        LimitChangeBlock.NotReported => ChargeStatusKind.NotReported,
        _ => throw new ArgumentOutOfRangeException(nameof(block)),
    });

    /// <summary>The steps for this laptop maker's own app or BIOS setup.</summary>
    public static string StepsKey(string? backendId) => backendId switch
    {
        "dell-bios-custom-charge" => "MakerStepsDell",
        "hp-bios-battery-care" => "MakerStepsHp",
        "asus-atk-charge-limit" => "MakerStepsAsus",
        "lenovo-conservation" or "lenovo-thinkpad-thresholds" => "MakerStepsLenovo",
        _ => "MakerStepsOther",
    };
}
