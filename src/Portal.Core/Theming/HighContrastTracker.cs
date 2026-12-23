namespace Portal.Core.Theming;

/// <summary>
/// Decides whether a Windows colour event was a real High Contrast switch. Several events come for one switch, and the same
/// events come for accent and theme changes. Used on the UI thread only.
/// </summary>
public sealed class HighContrastTracker
{
    public HighContrastTracker(bool isOn) => IsOn = isOn;

    /// <summary>The last state that was read.</summary>
    public bool IsOn { get; private set; }

    public bool IsClosed { get; private set; }

    /// <summary>A failed read (null) is never a change.</summary>
    public static bool IsChange(bool last, bool? now) => now is { } state && state != last;

    /// <summary>Takes the state read now. True once per real switch; false after <see cref="Close"/>.</summary>
    public bool Observe(bool? now)
    {
        if (IsClosed || !IsChange(IsOn, now)) return false;
        IsOn = !IsOn;
        return true;
    }

    /// <summary>The app is closing: no later event counts.</summary>
    public void Close() => IsClosed = true;
}