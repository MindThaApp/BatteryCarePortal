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

    /// <summary>A text whose detail comes last, without one: Windows answered no and gave no reason.</summary>
    public static string WithoutDetail(string key) => string.Format(Strings.Get(key), string.Empty).TrimEnd();
}
