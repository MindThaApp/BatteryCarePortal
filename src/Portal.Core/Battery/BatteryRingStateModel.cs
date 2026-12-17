namespace Portal.Core.Battery;

/// <summary>Semantic visual tone for the battery ring control.</summary>
public enum BatteryRingTone
{
    /// <summary>No battery percentage reading is available.</summary>
    Unknown,
    /// <summary>Battery is at or below the low threshold (20%) and not charging.</summary>
    Low,
    /// <summary>Battery is actively charging.</summary>
    Charging,
    /// <summary>Battery is above the low threshold and not charging.</summary>
    Normal,
}

/// <summary>Inputs for evaluating <see cref="BatteryRingStateModel"/>.</summary>
public sealed record BatteryRingInput(
    int? Percent,
    int? LimitPercent,
    bool IsCharging);

/// <summary>Complete visual and accessibility state for the battery ring control.</summary>
public sealed record BatteryRingState(
    BatteryRingTone Tone,
    int? ClampedPercent,
    double? LevelArcPercent,
    bool ShowLevelArc,
    double GlyphFillFraction,
    int? EffectiveLimitPercent,
    bool ShowLimitTick,
    double? GlyphLimitFraction,
    string PercentText,
    string? LimitLabel,
    string AccessibleName,
    string? ToolTip);

/// <summary>
/// Pure state model for the battery level ring control: computes tone, clamped percentage,
/// arc geometry fraction, glyph fill, limit tick visibility, and accessibility labels.
/// </summary>
public static class BatteryRingStateModel
{
    /// <summary>Battery percentage at or below which the ring switches to the low-battery tone when discharging.</summary>
    public const int LowThresholdPercent = 20;

    /// <summary>Evaluates the battery ring state from raw battery inputs.</summary>
    public static BatteryRingState Evaluate(
        BatteryRingInput input,
        Func<int, string>? formatLimit = null)
    {
        ArgumentNullException.ThrowIfNull(input);

        int? clampedPercent = input.Percent is int raw ? Math.Clamp(raw, 0, 100) : null;
        int? effectiveLimit = input.LimitPercent is int limit and >= 0 and < 100 ? limit : null;

        BatteryRingTone tone = clampedPercent is null
            ? BatteryRingTone.Unknown
            : clampedPercent <= LowThresholdPercent && !input.IsCharging
                ? BatteryRingTone.Low
                : input.IsCharging
                    ? BatteryRingTone.Charging
                    : BatteryRingTone.Normal;

        double? levelArcPercent = clampedPercent is int p and > 0
            ? BatteryRingMath.ArcPercent(p)
            : null;

        double glyphFillFraction = clampedPercent is int q ? q / 100.0 : 0.0;
        double? glyphLimitFraction = effectiveLimit is int gl ? gl / 100.0 : null;

        string percentText = clampedPercent is int pct
            ? BatteryFormat.Percent(pct, format: "0")
            : BatteryFormat.None;

        string? limitLabel = effectiveLimit is int lim && formatLimit is not null
            ? formatLimit(lim)
            : null;

        string accessibleName = !string.IsNullOrEmpty(limitLabel)
            ? $"{percentText}, {limitLabel}"
            : percentText;

        return new BatteryRingState(
            Tone: tone,
            ClampedPercent: clampedPercent,
            LevelArcPercent: levelArcPercent,
            ShowLevelArc: levelArcPercent is not null,
            GlyphFillFraction: glyphFillFraction,
            EffectiveLimitPercent: effectiveLimit,
            ShowLimitTick: effectiveLimit is not null,
            GlyphLimitFraction: glyphLimitFraction,
            PercentText: percentText,
            LimitLabel: limitLabel,
            AccessibleName: accessibleName,
            ToolTip: limitLabel);
    }
}
