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

/// <summary>Why the stored choice does not count now. Nothing is sent with any of them.</summary>
public enum CrashChoiceProblem
{
    None,

    /// <summary>The settings file cannot be opened now. It is read again, and then the stored choice counts.</summary>
    Locked,

    /// <summary>The choice is damaged or gone: off for this run unless the user chooses.</summary>
    Damaged,

    /// <summary>As <see cref="Damaged"/>, in the file of a newer version, which this version never changes.</summary>
    Newer,
}

/// <summary>What applies to crash reports at one moment.</summary>
/// <param name="IsOn">What applies now, and what every switch shows.</param>
/// <param name="Error">The technical reason of the last failed save.</param>
/// <param name="FileIsNewer">That save failed because the file comes from a newer version, so trying again cannot work.</param>
public sealed record CrashChoiceView(bool IsOn, CrashChoiceState State = CrashChoiceState.AsStored,
    CrashChoiceProblem Problem = CrashChoiceProblem.None, string? Error = null, bool FileIsNewer = false);

/// <summary>
/// The crash report switch, in the order that keeps the user's choice: off stops reporting first and saves afterwards,
/// on saves first and starts only when that worked. One for the whole run, so every page shows the same state.
/// While the settings file is locked nothing is sent; it is read again for a short time and at every later chance, and once
/// it can be read the stored choice counts. A click made meanwhile always wins over what is read. Safe from any thread.
/// </summary>
public sealed class CrashReportChoice
{
    /// <summary>The pauses before the tries that follow a locked file, less than two seconds together.</summary>
    public static IReadOnlyList<TimeSpan> RetryPauses { get; } =
        [TimeSpan.FromMilliseconds(250), TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(1)];

    private readonly object _gate = new();
    private readonly Action<bool> _apply;
    private readonly Action<bool> _save;
    private readonly Func<CrashChoiceRead> _read;
    private readonly Func<TimeSpan, Task> _delay;
    private volatile CrashChoiceView _view = new(IsOn: false);
    private bool _offForThisRun;

    // Counts clicks and reads that were taken in, so a read that began before either is dropped.
    private long _turn;

    /// <param name="apply">Starts or stops reporting.</param>
    /// <param name="save">Stores the choice; throws when that fails.</param>
    /// <param name="read">Reads the stored choice once, without waiting.</param>
    public CrashReportChoice(Action<bool> apply, Action<bool> save, Func<CrashChoiceRead> read, Func<TimeSpan, Task>? delay = null)
    {
        _apply = apply;
        _save = save;
        _read = read;
        _delay = delay ?? Task.Delay;
    }

    /// <summary>Raised after <see cref="View"/> changed, on the thread that changed it and outside every lock.</summary>
    public event Action? Changed;

    public CrashChoiceView View => _view;

    public CrashChoiceState State => _view.State;

    public string? Error => _view.Error;

    public bool IsOn => _view.IsOn;

    /// <summary>The stored choice could not be read, and the user has not chosen since.</summary>
    public bool Unreadable => _view.Problem != CrashChoiceProblem.None;

    /// <summary>The tries that follow a locked file; completed when none are under way.</summary>
    public Task Retrying { get; private set; } = Task.CompletedTask;

    /// <summary>The decision at the start of the app, on one read. When it throws, nothing is started.</summary>
    public void Start(Func<CrashChoiceRead> readOnce)
    {
        CrashChoiceRead read = Safely(readOnce);
        Change(() =>
        {
            if (read.Choice == StoredCrashChoice.Unreadable) Take(read);
            else Use(read.Choice);
        });
    }

    /// <summary>Reads the stored choice again; for a page that opens. A readable choice changes nothing unless the file was locked before.</summary>
    public void Refresh()
    {
        long turn;
        lock (_gate) turn = _turn;
        CrashChoiceRead read = Safely(_read);
        Change(() => { if (turn == _turn) Take(read); });
    }

    /// <summary>Call when any read of the settings file worked. Returns at once; only after a lock is the choice read again, on another thread.</summary>
    public void FileWasRead()
    {
        if (_view.Problem == CrashChoiceProblem.Locked) _ = Task.Run(Refresh);
    }

    public void Set(bool on) => Change(() =>
    {
        _turn++;
        if (!on)
        {
            _apply(false);
            _view = _view with { IsOn = false };
        }
        try
        {
            _save(on);
        }
        catch (Exception ex)
        {
            bool newer = ex is StateFileProtectedException { Status: AtomicJsonFile.ReadStatus.Newer };
            // A failed switch on does not undo an unsaved switch off.
            _view = !on || _view.State == CrashChoiceState.OffNotSaved
                ? new CrashChoiceView(IsOn: false, CrashChoiceState.OffNotSaved, Error: ex.Message, FileIsNewer: newer)
                : _view with { State = CrashChoiceState.OnNotSaved, Error = ex.Message, FileIsNewer = newer };
            return;
        }
        _offForThisRun = false;
        if (on) _apply(true);
        _view = new CrashChoiceView(on);
    });

    /// <summary>Saves an unsaved switch off again.</summary>
    public void Retry()
    {
        if (State == CrashChoiceState.OffNotSaved) Set(false);
    }

    private void Change(Action step)
    {
        bool changed;
        lock (_gate)
        {
            CrashChoiceView before = _view;
            step();
            changed = before != _view;
        }
        if (changed) Changed?.Invoke();
    }

    // In the lock.
    private void Use(StoredCrashChoice stored)
    {
        bool on = stored is StoredCrashChoice.On or StoredCrashChoice.NeverChosen;
        _apply(on);
        // A switch on that could not be saved stays said while the stored choice is off.
        _view = !on && _view.State == CrashChoiceState.OnNotSaved ? _view with { Problem = CrashChoiceProblem.None } : new CrashChoiceView(on);
    }

    // In the lock.
    private void Take(CrashChoiceRead read)
    {
        _turn++;
        // The user's own switch off stands, whatever the file says.
        if (_view.State == CrashChoiceState.OffNotSaved) return;
        bool wasLocked = _view.Problem == CrashChoiceProblem.Locked;
        // A file that was there and is gone now took the choice with it.
        bool readable = read.Choice != StoredCrashChoice.Unreadable && !(wasLocked && read.File == AtomicJsonFile.ReadStatus.Missing);
        if (readable && !_offForThisRun)
        {
            if (wasLocked) Use(read.Choice);
            return;
        }

        CrashChoiceProblem problem = read.File switch
        {
            AtomicJsonFile.ReadStatus.Locked => CrashChoiceProblem.Locked,
            AtomicJsonFile.ReadStatus.Newer => CrashChoiceProblem.Newer,
            _ => CrashChoiceProblem.Damaged,
        };
        if (problem != CrashChoiceProblem.Locked) _offForThisRun = true;
        if (!readable) _apply(false);
        _view = _view with { IsOn = false, Problem = problem };
        if (problem == CrashChoiceProblem.Locked && !wasLocked && !_offForThisRun) Retrying = Task.Run(RetryAsync);
    }

    private async Task RetryAsync()
    {
        foreach (TimeSpan pause in RetryPauses)
        {
            await _delay(pause).ConfigureAwait(false);
            if (_view.Problem != CrashChoiceProblem.Locked) return;
            Refresh();
        }
    }

    private static CrashChoiceRead Safely(Func<CrashChoiceRead> read)
    {
        try { return read(); }
        catch (Exception) { return new CrashChoiceRead(StoredCrashChoice.Unreadable, AtomicJsonFile.ReadStatus.Damaged); }
    }
}
