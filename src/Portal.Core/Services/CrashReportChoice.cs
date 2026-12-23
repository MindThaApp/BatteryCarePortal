using Portal.Core.Battery;

namespace Portal.Core.Services;

/// <summary>Whether what the user last chose for crash reports is what is stored.</summary>
public enum CrashChoiceState
{
    AsStored,

    /// <summary>Switched off, but the choice could not be saved: reports are off until the app closes.</summary>
    OffNotSaved,

    /// <summary>Switched on, but the choice could not be saved: reports stay off.</summary>
    OnNotSaved,
}

/// <summary>
/// The crash report switch, in the order that keeps the user's choice: off stops reporting first and saves afterwards,
/// on saves first and starts only when that worked. One for the whole run, so every page shows the same state.
/// </summary>
public sealed class CrashReportChoice(Action<bool> apply, Action<bool> save)
{
    public CrashChoiceState State { get; private set; }

    /// <summary>The technical reason of the last failed save.</summary>
    public string? Error { get; private set; }

    /// <summary>The stored choice could not be read in this run and the user has not chosen since.</summary>
    public bool Unreadable { get; private set; }

    /// <summary>What the switch shows, given the stored value.</summary>
    public bool Shown(bool stored) => State != CrashChoiceState.OffNotSaved && !Unreadable && stored;

    /// <summary>Takes in what was read from disk. A choice that cannot be read stops reporting; nothing is stored.</summary>
    public void Note(StoredCrashChoice stored)
    {
        if (stored != StoredCrashChoice.Unreadable) return;
        apply(false);
        Unreadable = true;
    }

    public void Set(bool on)
    {
        if (!on) apply(false);
        try
        {
            save(on);
        }
        catch (Exception ex)
        {
            Error = ex.Message;
            // A failed switch on does not undo an unsaved switch off.
            if (!on) State = CrashChoiceState.OffNotSaved;
            else if (State != CrashChoiceState.OffNotSaved) State = CrashChoiceState.OnNotSaved;
            return;
        }
        State = CrashChoiceState.AsStored;
        Unreadable = false;
        Error = null;
        if (on) apply(true);
    }

    /// <summary>Saves an unsaved switch off again.</summary>
    public void Retry()
    {
        if (State == CrashChoiceState.OffNotSaved) Set(false);
    }
}
