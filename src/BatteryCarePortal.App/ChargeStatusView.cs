using Portal.Core.Battery;

namespace BatteryCarePortal;

/// <summary>The status sentence and the read-back limit for the Overview and Charging pages. Reads only.</summary>
internal sealed record ChargeStatusView(ChargeStatusKind Kind, int? Limit)
{
    /// <summary>The limit the controller read from the laptop in this read (100 when off); null without a controller.</summary>
    public int? FirmwareLimit { get; init; }

    /// <summary>The app's intent, read with the state; the Top up controls use it.</summary>
    public ChargeIntent? Intent { get; init; }

    /// <summary>
    /// The saved intent and originals can both be used. When false no charge action works, so every surface hides or
    /// disables its charge controls; <see cref="Kind"/> names the cause; the Charging page state model offers the way out.
    /// </summary>
    public bool SavedStateUsable { get; init; } = true;

    /// <summary>The saved originals can be used, so Restore laptop defaults works.</summary>
    public bool RestoreUsable { get; init; } = true;

    /// <summary>What turning the limit on does now: at which value, or that the user has to choose one first.</summary>
    public ChargeTurnOn TurnOn { get; init; }

    /// <summary>Why this version cannot change this laptop's limit, from the device check or the write gate.</summary>
    public LimitChangeBlock Block { get; init; }

    public string Sentence => Kind == ChargeStatusKind.TopUp && Intent is { } intent
        ? string.Format(Strings.Get(ChargeStatusSentence.ResourceKey(Kind)), intent.Limit, TopUpEndText(intent.TopUpUntil))
        : string.Format(Strings.Get(ChargeStatusSentence.ResourceKey(Kind)), (Kind == ChargeStatusKind.WrittenNotKnown ? Intent?.Limit : Limit) ?? 0);

    public static string TopUpEndText(DateTimeOffset? until) =>
        until is DateTimeOffset u ? u.ToLocalTime().ToString("t", System.Globalization.CultureInfo.CurrentCulture) : BatteryFormat.None;

    public static string SentenceFor(ChargeStatusKind kind, int? limit = null) =>
        string.Format(Strings.Get(ChargeStatusSentence.ResourceKey(kind)), limit ?? 0);

    /// <summary>Call off the UI thread: it reads the firmware state and the saved intent file.</summary>
    public static ChargeStatusView Build(ChargeActionStatus? lastAction, bool busy)
    {
        DeviceSupport? support = AppServices.Support;
        ChargeLimitController? controller = AppServices.Charge;

        ChargeStatusViewInput input;
        ChargeTurnOn turnOn = default;
        if (support is null)
        {
            input = new ChargeStatusViewInput { HasSupport = false };
        }
        else if (controller is null)
        {
            PendingStart pending = AppServices.PendingStart();
            input = new ChargeStatusViewInput
            {
                HasSupport = true,
                SupportState = support.State,
                BetaOptIn = support.BetaOptIn,
                SupportCurrentLimit = support.CurrentLimit,
                HasController = false,
                LimitNotBack = pending.LimitNotBack(ChargeWriteLock.Process.TopUpStarted),
                DriverCause = support.DriverCause,
                IntentState = pending.Saved,
            };
        }
        else
        {
            ChargeLimitState state = controller.ReadState();
            WriteGateResult gate = controller.EvaluateGate();
            ChargeIntent? intent = controller.LoadIntent();
            turnOn = ChargeLimitChoice.TurnOn(controller.Capabilities, state, intent);
            input = new ChargeStatusViewInput
            {
                HasSupport = true,
                SupportState = support.State,
                BetaOptIn = support.BetaOptIn,
                SupportCurrentLimit = support.CurrentLimit,
                HasController = true,
                Busy = busy,
                LastAction = lastAction,
                GateAllowed = gate.Allowed,
                GateRefusal = gate.Refusal,
                IntentState = controller.IntentState,
                OriginalsState = controller.OriginalsState,
                Intent = intent,
                LastReapplyStatus = AppServices.LastReapply?.Status,
                FirmwareLimit = state.Limit,
                BatteryPercent = AppServices.Battery.Current.Percent,
                TopUpSupported = controller.TopUpSupported,
                HasPro = false,
            };
        }

        ChargeStatusViewState viewState = ChargeStatusViewStateModel.Evaluate(input);
        return new ChargeStatusView(viewState.Kind, viewState.Limit)
        {
            FirmwareLimit = input.FirmwareLimit,
            TurnOn = turnOn,
            Block = LimitChangeBlocks.Of(support?.State, input.HasController && !input.GateAllowed ? input.GateRefusal : WriteRefusal.None,
                LimitChangeBlocks.TopUpIsUnfinished(viewState.Intent, input.FirmwareLimit)),
            Intent = viewState.Intent,
            SavedStateUsable = viewState.SavedStateUsable,
            RestoreUsable = viewState.RestoreUsable,
            CanStartTopUp = viewState.CanStartTopUp,
            CanStopTopUp = viewState.CanStopTopUp,
        };
    }

    /// <summary>
    /// Show "Top up to 100%": the backend writes without elevation, the app's limit is on and in place, and the write gate
    /// allows a change.
    /// </summary>
    public bool CanStartTopUp { get; init; }

    /// <summary>Show "Stop top-up": a top-up is saved as running, even when the write gate refuses (the click then shows why).</summary>
    public bool CanStopTopUp { get; init; }

    /// <summary>The user-facing text for a write-gate refusal.</summary>
    public static string RefusalText(WriteRefusal refusal, string fallback) =>
        ChargeStatusViewStateModel.RefusalResourceKey(refusal) is string key ? Strings.Get(key) : fallback;
}
