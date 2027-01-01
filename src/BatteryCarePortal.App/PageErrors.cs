using Portal.Core.Services;

namespace BatteryCarePortal;

/// <summary>A page or panel that could not show or read something: kept for the diagnostics report, each cause once.</summary>
internal static class PageErrors
{
    public static void Note(string where, Exception ex)
    {
        string note = $"{where} failed: {StartNotes.Describe(ex)}";
        if (StartNotes.All.Contains(note)) return;
        StartNotes.Add(note);
        AppComposition.Log(note);
    }

    /// <summary>A localized cause-and-action description for <paramref name="ex"/>, never raw <c>Exception.Message</c>.</summary>
    public static string Describe(Exception ex) => ErrorWording.Describe(ex, Strings.Get);

    /// <summary>Formats <paramref name="key"/> with the localized description of <paramref name="ex"/>.</summary>
    public static string Format(string key, Exception ex) => string.Format(Strings.Get(key), Describe(ex));

    /// <summary>A text whose detail comes last, without one: Windows answered no and gave no reason.</summary>
    public static string WithoutDetail(string key) => string.Format(Strings.Get(key), string.Empty).TrimEnd();
}
