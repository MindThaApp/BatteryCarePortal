namespace Portal.Core.Battery;

/// <summary>The limit value used when the limit is switched on without the user picking one. Pure.</summary>
public static class ChargeLimitChoice
{
    /// <summary>What a value control shows before the user chose anything. A suggestion on screen only: never written unless the user picks it.</summary>
    public const int SuggestedPercent = 80;

    /// <summary>
    /// The value the app knows: the saved limit while it is meant to be on, otherwise the limit the laptop reports. Null when
    /// neither is known (also when the laptop cannot be read), and for a laptop that takes no value: then nothing may be
    /// written without asking the user.
    /// </summary>
    public static int? PreferredValue(ChargeLimitCapabilities caps, ChargeLimitState state, ChargeIntent? intent)
    {
        int? known = intent is { LimitOn: true } ? intent.Limit : state.Limit is int l && l < 100 ? l : null;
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
