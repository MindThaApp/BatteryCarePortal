namespace Portal.Core.Battery;

/// <summary>What turning the limit on does: at <paramref name="Percent"/>, or nothing until the user has chosen a value.</summary>
public readonly record struct ChargeTurnOn(int? Percent, bool NeedsChoice);

/// <summary>The limit value used when the limit is switched on without the user picking one. Pure.</summary>
public static class ChargeLimitChoice
{
    /// <summary>What a value control shows before the user chose anything. A suggestion on screen only: never written unless the user picks it.</summary>
    public const int SuggestedPercent = 80;

    /// <summary>The limit the app has for the user: the saved one while it is meant to be on, otherwise the last one the user chose here. Null when there is none.</summary>
    public static int? SavedValue(ChargeIntent? intent) =>
        intent is null ? null : intent.LimitOn ? intent.Limit : intent.WithoutStaleMarks().OwnLimit is int own and > 0 and < 100 ? own : null;

    /// <summary>
    /// What turning the limit on does on this laptop, for the text that says so before the click: the value it turns on at, or
    /// null with <c>NeedsChoice</c> when the user has to choose one first.
    /// </summary>
    public static ChargeTurnOn TurnOn(ChargeLimitCapabilities caps, ChargeLimitState state, ChargeIntent? intent) =>
        caps.Kind == ChargeLimitKind.OnOffConservation ? new(caps.ConservationPercent, NeedsChoice: false)
        : PreferredValue(caps, state, intent) is int value ? new(value, NeedsChoice: false)
        : new(null, NeedsChoice: Suggestion(caps) is not null);

    /// <summary>
    /// The value the app knows: <see cref="SavedValue"/>, otherwise the limit the laptop reports. Null when neither is known (also when the laptop cannot be read), and for a laptop that takes no value: then nothing may be
    /// written without asking the user.
    /// </summary>
    public static int? PreferredValue(ChargeLimitCapabilities caps, ChargeLimitState state, ChargeIntent? intent)
    {
        int? known = SavedValue(intent) ?? (state.Limit is int l && l < 100 ? l : null);
        return known is int value ? Nearest(caps, value) : null;
    }

    /// <summary>The value to suggest on screen for this laptop, or null when it takes no value.</summary>
    public static int? Suggestion(ChargeLimitCapabilities caps) => Nearest(caps, SuggestedPercent);

    /// <summary>The nearest limit below 100 % this laptop offers (the higher one of two as near), or null when it takes no value.</summary>
    public static int? Nearest(ChargeLimitCapabilities caps, int value)
    {
        switch (caps.Kind)
        {
            case ChargeLimitKind.ContinuousRange:
                return Math.Clamp(value, caps.MinLimit, caps.MaxLimit);
            case ChargeLimitKind.FixedValues:
                int[] offered = caps.DiscreteValues.Where(v => v < 100).ToArray();
                return offered.Length == 0 ? null : offered.OrderBy(v => Math.Abs(v - value)).ThenByDescending(v => v).First();
            default:
                return null;
        }
    }
}
