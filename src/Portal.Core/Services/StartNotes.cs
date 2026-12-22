namespace Portal.Core.Services;

/// <summary>
/// What went wrong while this process started (for example the notification registration), kept in memory for the
/// diagnostics report. Never throws and never changes how the app starts.
/// </summary>
public static class StartNotes
{
    private const int Max = 20;
    private static readonly List<string> Notes = new();

    public static void Add(string note)
    {
        lock (Notes)
        {
            if (Notes.Count < Max) Notes.Add(note);
        }
    }

    public static IReadOnlyList<string> All
    {
        get { lock (Notes) return Notes.ToArray(); }
    }

    /// <summary>The exception's type and HRESULT, the code that tells a missing file (0x8007007E) from other causes.</summary>
    public static string Describe(Exception ex) => $"{ex.GetType().FullName} 0x{ex.HResult:X8}";
}
