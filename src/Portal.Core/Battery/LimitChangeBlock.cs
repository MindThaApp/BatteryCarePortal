namespace Portal.Core.Battery;

/// <summary>Why this version cannot change the charge limit of a laptop that has one. Each cause has its own sentence.</summary>
public enum LimitChangeBlock
{
    None,
    /// <summary>Only the administrator helper could change it, and the helper of this version cannot (<see cref="WriteGateContext.HelperCanChangeLimits"/>).</summary>
    HelperOnly,
    /// <summary>The laptop never reports its limit, so a change could not be checked and is never made (ASUS).</summary>
    NotReported,
    /// <summary>The laptop's driver refused read after read (see <see cref="WriteRefusal.ReadRefused"/>): not a passing failure any more.</summary>
    ReadRefused,
    /// <summary>As <see cref="HelperOnly"/>, and the app's own top-up is what turned the limit off: it cannot turn it on again.</summary>
    TopUpUnfinished,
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
    /// <param name="topUpUnfinished">See <see cref="TopUpIsUnfinished"/>.</param>
    public static LimitChangeBlock Of(DeviceSupportState? support, WriteRefusal refusal = WriteRefusal.None, bool topUpUnfinished = false) => (support, refusal) switch
    {
        (DeviceSupportState.HelperOnly, _) => LimitChangeBlock.HelperOnly,
        (DeviceSupportState.NotReported, _) => LimitChangeBlock.NotReported,
        (_, WriteRefusal.HelperOnly) => topUpUnfinished ? LimitChangeBlock.TopUpUnfinished : LimitChangeBlock.HelperOnly,
        (_, WriteRefusal.ReadRefused) => LimitChangeBlock.ReadRefused,
        (_, WriteRefusal.NoReadBack) => LimitChangeBlock.NotReported,
        _ => LimitChangeBlock.None,
    };

    /// <summary>The app's own top-up is saved as not ended and the laptop reports that the limit is off.</summary>
    public static bool TopUpIsUnfinished(ChargeIntent? intent, int? limit) => intent is { Managed: true, LimitOn: true, TopUpActive: true } && limit is >= 100;

    /// <summary>
    /// "Check again" can help: the block was found out by trying (a controller exists), so a new device check asks the driver
    /// afresh. The check only reads; the start's own re-apply, while still open, may follow it. A block the device check itself
    /// found stays what it is.
    /// </summary>
    public static bool CanCheckAgain(LimitChangeBlock block, bool hasController) =>
        hasController && block is LimitChangeBlock.HelperOnly or LimitChangeBlock.TopUpUnfinished or LimitChangeBlock.ReadRefused;

    /// <summary>The cause's sentence, the same on every surface.</summary>
    public static string StatusKey(LimitChangeBlock block) => ChargeStatusSentence.ResourceKey(block switch
    {
        LimitChangeBlock.HelperOnly => ChargeStatusKind.HelperOnly,
        LimitChangeBlock.NotReported => ChargeStatusKind.NotReported,
        LimitChangeBlock.ReadRefused => ChargeStatusKind.ReadRefused,
        LimitChangeBlock.TopUpUnfinished => ChargeStatusKind.TopUpUnfinished,
        _ => throw new ArgumentOutOfRangeException(nameof(block)),
    });

    /// <summary>The backend whose maker's steps fit the running controller (a check run can stand in for another laptop).</summary>
    public static string? StepsBackendId(IChargeLimitBackend? backend) =>
        backend is FakeChargeLimitBackend { SimulatedRefusal: { } simulated } ? simulated.BackendId : backend?.Id;

    /// <summary>The steps for this laptop maker's own app.</summary>
    public static string StepsKey(string? backendId) => backendId switch
    {
        "dell-bios-custom-charge" => "MakerStepsDell",
        "hp-bios-battery-care" => "MakerStepsHp",
        "asus-atk-charge-limit" => "MakerStepsAsus",
        "lenovo-conservation" or "lenovo-thinkpad-thresholds" => "MakerStepsLenovo",
        _ => "MakerStepsOther",
    };
}
