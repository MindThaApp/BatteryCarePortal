namespace Portal.Core.Theming;

/// <summary>The kind of system backdrop a window has.</summary>
public enum BackdropKind { None, Mica, Acrylic }

/// <summary>What to do with a window's backdrop.</summary>
public enum BackdropAction { Keep, Replace, Clear }

/// <summary>
/// A window keeps its backdrop object while it is of the wanted kind. It is replaced only when the user picks another
/// material, and cleared for a solid window or in high contrast. A theme change is never a reason to replace it: a new
/// backdrop made while the theme changes can crash WinUI.
/// </summary>
public static class BackdropDecision
{
    /// <summary>The backdrop kind for a material on this system.</summary>
    public static BackdropKind Requested(MaterialChoice material, bool micaSupported, bool acrylicSupported) => material switch
    {
        MaterialChoice.Mica when micaSupported => BackdropKind.Mica,
        MaterialChoice.Acrylic when acrylicSupported => BackdropKind.Acrylic,
        _ => BackdropKind.None,
    };

    public static BackdropAction Decide(BackdropKind current, BackdropKind requested, bool highContrast)
    {
        BackdropKind wanted = highContrast ? BackdropKind.None : requested;
        if (wanted == current) return BackdropAction.Keep;
        return wanted == BackdropKind.None ? BackdropAction.Clear : BackdropAction.Replace;
    }
}
