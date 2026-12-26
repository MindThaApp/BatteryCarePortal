using Portal.Core.Services;

namespace Portal.Core.Battery;

/// <summary>Inputs used to evaluate the charge-status view for Overview and Charging pages.</summary>
public sealed record ChargeStatusViewInput
{
    public bool HasSupport { get; init; } = true;
    public DeviceSupportState SupportState { get; init; } = DeviceSupportState.Supported;
    public bool BetaOptIn { get; init; }
    public int? SupportCurrentLimit { get; init; }
    public bool HasController { get; init; }
    /// <summary>See <see cref="ChargeStatusInput.LimitNotBack"/>.</summary>
    public bool LimitNotBack { get; init; }
    /// <summary>See <see cref="DeviceSupport.DriverCause"/>.</summary>
    public OneStepCause DriverCause { get; init; }
    public bool Busy { get; init; }
    public ChargeActionStatus? LastAction { get; init; }
    public bool GateAllowed { get; init; }
    public WriteRefusal GateRefusal { get; init; } = WriteRefusal.None;
    public IntentFileState IntentState { get; init; } = IntentFileState.Ok;
    /// <summary>How the saved original firmware values stand.</summary>
    public IntentFileState OriginalsState { get; init; } = IntentFileState.Ok;
    public ChargeIntent? Intent { get; init; }
    public ChargeActionStatus? LastReapplyStatus { get; init; }
    public int? FirmwareLimit { get; init; }
    public int? BatteryPercent { get; init; }
    public bool TopUpSupported { get; init; }
    public bool HasPro { get; init; }
}

/// <summary>Evaluated charge-status view state, including top-up action availability.</summary>
public sealed record ChargeStatusViewState(
    ChargeStatusKind Kind,
    int? Limit,
    ChargeIntent? Intent,
    string ResourceKey,
    bool UsesTopUpFormat,
    int DisplayLimit,
    bool CanStartTopUp,
    bool CanStopTopUp)
{
    /// <summary>
    /// The saved intent and originals can both be used. When false no charge action works, so every surface hides or
    /// disables its charge controls; <see cref="Kind"/> names the cause.
    /// </summary>
    public bool SavedStateUsable { get; init; } = true;

    /// <summary>The saved originals can be used and the intent is not locked, so Restore laptop defaults can work.</summary>
    public bool RestoreUsable { get; init; } = true;
}

/// <summary>Pure state model for <c>ChargeStatusView</c>.</summary>
public static class ChargeStatusViewStateModel
{
    public static ChargeStatusViewState Evaluate(ChargeStatusViewInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        if (!input.HasSupport)
        {
            return Create(ChargeStatusKind.Unreadable, limit: null, intent: null, canStartTopUp: false, canStopTopUp: false);
        }

        if (!input.HasController)
        {
            ChargeStatusKind kind = ChargeStatusSentence.Resolve(new ChargeStatusInput
            {
                Support = input.SupportState,
                BetaOptIn = input.BetaOptIn,
                LimitNotBack = input.LimitNotBack,
                DriverCause = input.DriverCause,
                IntentState = input.IntentState,
            });
            return Create(kind, input.SupportCurrentLimit, intent: null, canStartTopUp: false, canStopTopUp: false);
        }

        bool managed = input.Intent is { Managed: true, LimitOn: true };
        var statusInput = new ChargeStatusInput
        {
            Support = input.SupportState,
            HasController = true,
            BetaOptIn = input.BetaOptIn,
            Busy = input.Busy,
            LastAction = input.LastAction,
            Refusal = input.GateAllowed ? WriteRefusal.None : input.GateRefusal,
            IntentState = input.IntentState,
            OriginalsState = input.OriginalsState,
            ManagedLimitOn = managed,
            // Only a limit that is known to have been written is put back by itself.
            NeedsReapply = input.Intent is { NeedsReapply: true, IsProven: true },
            WrittenNotKnown = managed && !input.Intent!.IsProven && input.FirmwareLimit != input.Intent.Limit,
            OffNotConfirmed = input.Intent?.OffNotConfirmed ?? false,
            ReapplyFailed = input.Intent?.ReapplyFailed ?? false,
            TopUpActive = input.Intent?.TopUpActive ?? false,
            LastReapply = input.Intent is { Managed: true } ? input.LastReapplyStatus : null,
            Limit = input.FirmwareLimit,
        };

        ChargeStatusKind resolved = ChargeStatusSentence.Resolve(statusInput);
        bool savedStateUsable = input.IntentState == IntentFileState.Ok && input.OriginalsState == IntentFileState.Ok;
        bool topUpOffered = savedStateUsable && input.GateAllowed && FeatureTiers.IsAvailable(PortalFeature.TopUp, input.HasPro);
        bool canStartTopUp = topUpOffered &&
            TopUpPolicy.CanStart(input.Intent, input.FirmwareLimit, input.BatteryPercent, input.TopUpSupported);
        bool canStopTopUp = savedStateUsable && TopUpPolicy.CanStop(input.Intent);

        return Create(resolved, input.FirmwareLimit, input.Intent, canStartTopUp, canStopTopUp) with
        {
            SavedStateUsable = savedStateUsable,
            RestoreUsable = input.OriginalsState == IntentFileState.Ok && input.IntentState != IntentFileState.Locked,
        };
    }

    /// <summary>Returns the string resource key for a write-gate refusal, or null to use a caller fallback.</summary>
    public static string? RefusalResourceKey(WriteRefusal refusal) => refusal switch
    {
        WriteRefusal.OtherOwner => "ChargeStatusPpmOwns",
        WriteRefusal.OtherOwnerUnconfirmed => "ChargeStatusPpmUnconfirmed",
        WriteRefusal.BetaOff => "ChargeStatusBetaOff",
        WriteRefusal.HelperOnly => "ChargeStatusHelperOnly",
        WriteRefusal.ReadRefused => "ChargeStatusReadRefused",
        WriteRefusal.NoReadBack => "ChargeStatusNotReported",
        WriteRefusal.NotDetected => "ChargeStatusNotDetected",
        _ => null,
    };

    private static ChargeStatusViewState Create(
        ChargeStatusKind kind,
        int? limit,
        ChargeIntent? intent,
        bool canStartTopUp,
        bool canStopTopUp)
    {
        bool usesTopUpFormat = kind == ChargeStatusKind.TopUp && intent is not null;
        int displayLimit = intent is not null && kind is ChargeStatusKind.TopUp or ChargeStatusKind.WrittenNotKnown ? intent!.Limit : limit ?? 0;
        return new ChargeStatusViewState(
            Kind: kind,
            Limit: limit,
            Intent: intent,
            ResourceKey: ChargeStatusSentence.ResourceKey(kind),
            UsesTopUpFormat: usesTopUpFormat,
            DisplayLimit: displayLimit,
            CanStartTopUp: canStartTopUp,
            CanStopTopUp: canStopTopUp);
    }
}
