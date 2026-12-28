using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Portal.Core.Battery;

/// <summary>Where the app keeps its state files.</summary>
public static class AppStateFolder
{
    public const string SimulatedSubfolder = "simulated";

    /// <summary>With the simulated battery on, everything goes to a separate subfolder so real intent, originals and settings are never touched.</summary>
    public static string Resolve(string localFolder, bool simulated) =>
        simulated ? System.IO.Path.Combine(localFolder, SimulatedSubfolder) : localFolder;
}

/// <summary>One lock object per state-file path for the whole process, so every store instance on a file serializes with the others.</summary>
public static class AppStateFileLock
{
    private static readonly ConcurrentDictionary<string, object> Locks = new(StringComparer.OrdinalIgnoreCase);

    public static object For(string path) => Locks.GetOrAdd(System.IO.Path.GetFullPath(path), _ => new object());
}

/// <summary>
/// The one lock every firmware write in the process takes. Every <see cref="ChargeLimitController"/> uses
/// <see cref="Process"/> unless a test passes its own, so two controllers can never write at the same time.
/// </summary>
public sealed class ChargeWriteLock
{
    public static ChargeWriteLock Process { get; } = new();

    /// <summary>
    /// How long a click is good for: a numbered change whose write could not start within this time of its click (the
    /// laptop's reads hung, or another write held the laptop) writes nothing, so a limit is never written long after the click.
    /// It counts from the click to the start of the write, which includes the reads under the lock; a cold first WMI or
    /// ACPI read can take a few seconds, so this leaves room for one.
    /// </summary>
    public static readonly TimeSpan ClickValidFor = TimeSpan.FromSeconds(10);

    private readonly SemaphoreSlim _semaphore = new(1, 1);
    private readonly TimeProvider _time;
    private long _issued;
    private long _takenAt;
    private long _changes;
    private volatile bool _topUpStarted;

    public ChargeWriteLock(TimeProvider? time = null) => _time = time ?? TimeProvider.System;

    public bool IsHeld => _semaphore.CurrentCount == 0;

    /// <summary>
    /// A top-up was started in this run of the app. A top-up starts only while none is saved, so a saved one is a leftover of
    /// an earlier run until this is set, and this run's own from then on. Set before the top-up is saved and read before one
    /// is ended, both while this lock is held, so the answer is never out of date and needs no clock.
    /// </summary>
    public bool TopUpStarted => _topUpStarted;

    /// <summary>Call while holding the lock, before the top-up is saved. Never taken back.</summary>
    internal void MarkTopUpStarted() => _topUpStarted = true;

    /// <summary>
    /// Counts every take and every release, on the thread that takes or releases (not delivered later like
    /// <see cref="HeldChanged"/>): a take counts after the lock is held, a release before it is free. A read whose count is
    /// the same at its start and end, with the lock free at both, ran while nothing wrote.
    /// </summary>
    public long Changes => Interlocked.Read(ref _changes);

    /// <summary>Call right before a read of the laptop; ask the result when the read has come back.</summary>
    public ChargeReadWindow BeginRead()
    {
        long changes = Changes;
        return new ChargeReadWindow(this, changes, IsHeld);
    }

    /// <summary>How long ago the newest numbered change was clicked (monotonic clock), or null before the first click.</summary>
    public TimeSpan? SinceNewestClick
    {
        get
        {
            lock (_issueGate) return _issued == 0 ? null : _time.GetElapsedTime(_issuedAt);
        }
    }

    /// <summary>
    /// How long the lock has been held, measured from when the write took it (monotonic clock), or null when it is free.
    /// Every view gets the same age, also one opened after the write started; the next write starts from zero.
    /// </summary>
    public TimeSpan? HeldFor
    {
        get
        {
            if (!IsHeld) return null;
            long taken = Interlocked.Read(ref _takenAt);
            // Taken a moment ago and its time not written yet: it has just started.
            return taken == 0 ? TimeSpan.Zero : _time.GetElapsedTime(taken);
        }
    }

    /// <summary>
    /// The number of a new user change, taken on the click (before the change waits for anything). A numbered change
    /// writes only while its number is still the newest, checked after it holds this lock, so an older change that was
    /// held up can never write after a newer one.
    /// </summary>
    public long IssueChange()
    {
        lock (_issueGate)
        {
            _issuedAt = _time.GetTimestamp();
            return ++_issued;
        }
    }

    /// <summary>True for an unnumbered change (unattended work) and for the newest numbered one.</summary>
    public bool IsNewest(long? change)
    {
        if (change is not long number) return true;
        lock (_issueGate) return number == _issued;
    }

    /// <summary>
    /// True when the newest numbered change <paramref name="change"/> was clicked more than <see cref="ClickValidFor"/>
    /// ago (monotonic clock). Never for unattended work.
    /// </summary>
    public bool IsExpired(long? change)
    {
        if (change is not long number) return false;
        lock (_issueGate) return number == _issued && _time.GetElapsedTime(_issuedAt) > ClickValidFor;
    }

    private readonly object _issueGate = new();
    private long _issuedAt;

    /// <summary>Raised with the new held state when a write starts or ends, on the thread that took or released the lock. Handlers must not block.</summary>
    public event Action<bool>? HeldChanged;

    public bool TryEnter()
    {
        if (!_semaphore.Wait(0)) return false;
        Taken();
        RaiseHeldChanged(true);
        return true;
    }

    public async Task EnterAsync(CancellationToken cancellationToken = default)
    {
        await _semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
        Taken();
        RaiseHeldChanged(true);
    }

    // GetTimestamp is never 0 on a real clock; 0 means "not written yet".
    private void Taken()
    {
        Interlocked.Increment(ref _changes);
        Interlocked.Exchange(ref _takenAt, Math.Max(1, _time.GetTimestamp()));
    }

    public void Exit()
    {
        Interlocked.Exchange(ref _takenAt, 0);
        // Counted before the lock is free, so a reader that sees it free also sees the count.
        Interlocked.Increment(ref _changes);
        _semaphore.Release();
        RaiseHeldChanged(false);
    }

    private void RaiseHeldChanged(bool held)
    {
        try { HeldChanged?.Invoke(held); }
        catch (Exception) { }
    }
}

/// <summary>
/// One read of the laptop, marked against the write lock at its start (<see cref="ChargeWriteLock.BeginRead"/>).
/// </summary>
public readonly struct ChargeReadWindow
{
    private readonly ChargeWriteLock? _lock;
    private readonly long _changes;

    internal ChargeReadWindow(ChargeWriteLock writeLock, long changes, bool heldAtStart)
    {
        _lock = writeLock;
        _changes = changes;
        HeldAtStart = heldAtStart;
    }

    /// <summary>A write held the laptop when the read started.</summary>
    public bool HeldAtStart { get; }

    /// <summary>A write holds the laptop now.</summary>
    public bool HeldNow => _lock?.IsHeld == true;

    /// <summary>
    /// Call when the read has come back: true when the lock was free when it started and is free now, and no write took or
    /// released it meanwhile, so the read is newer than every write's end.
    /// </summary>
    public bool RanWhileNothingWrote()
    {
        if (_lock is null || HeldAtStart) return false;
        // Held state first, then the count: a write that took the lock after the start either still holds it, or its
        // release counted before the lock was free.
        if (_lock.IsHeld) return false;
        return _lock.Changes == _changes;
    }
}

/// <summary>A state file that must not be written now: locked, damaged or saved by a newer version of the app. It was left as it is.</summary>
public sealed class StateFileProtectedException : IOException
{
    public StateFileProtectedException(AtomicJsonFile.ReadStatus status) : base(status switch
    {
        AtomicJsonFile.ReadStatus.Newer => "The saved file comes from a newer version of this app, so this version does not change it. Update the app.",
        AtomicJsonFile.ReadStatus.Locked => "The saved file is in use by another program, so nothing was saved. Try again.",
        _ => "The saved file is damaged, so it was not overwritten.",
    }) => Status = status;

    public AtomicJsonFile.ReadStatus Status { get; }
}

/// <summary>
/// Reads and writes the app's own small JSON state files. A write goes to a uniquely named temp file in the same
/// folder and then replaces the target in one move, so a crash never leaves a half-written file. A file that is locked,
/// damaged or from a newer version is never overwritten, and fields this version does not know are kept.
/// </summary>
public static class AtomicJsonFile
{
    /// <summary>The "Version" this build writes and understands. A file without the field counts as version 1.</summary>
    public const int SupportedVersion = 1;

    private const string VersionField = "Version";
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public enum ReadStatus
    {
        Missing,
        Ok,
        /// <summary>The file was read, but it is not the JSON this app writes.</summary>
        Damaged,
        /// <summary>The file exists but cannot be read now (in use, or access refused). Its content is unknown.</summary>
        Locked,
        /// <summary>Saved by a newer version of the app. Read-only for this version.</summary>
        Newer,
    }

    public static ReadStatus TryRead<T>(string path, out T? value) where T : class => TryRead(path, out value, out _);

    /// <param name="root">The whole JSON object, unknown fields included; also set for <see cref="ReadStatus.Newer"/>.</param>
    internal static ReadStatus TryRead<T>(string path, out T? value, out JsonObject? root) where T : class
    {
        value = null;
        ReadStatus status = TryReadObject(path, out root);
        if (status != ReadStatus.Ok) return status;
        value = TryConvert<T>(root!);
        return value is null ? ReadStatus.Damaged : ReadStatus.Ok;
    }

    /// <summary>Null when the JSON does not fit <typeparamref name="T"/>.</summary>
    internal static T? TryConvert<T>(JsonNode? node) where T : class
    {
        try { return node?.Deserialize<T>(); }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or InvalidOperationException or ArgumentException) { return null; }
    }

    /// <summary>Larger state files are treated as damaged rather than loaded into memory.</summary>
    public const long MaxStateFileBytes = 4 * 1024 * 1024;

    /// <param name="root">Null when the file is missing, locked or not a JSON object; set, with a bad version field, for some damaged files.</param>
    internal static ReadStatus TryReadObject(string path, out JsonObject? root)
    {
        root = null;
        string text;
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists) return ReadStatus.Missing;
            if (info.Length > MaxStateFileBytes) return ReadStatus.Damaged;
            text = File.ReadAllText(path);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return ReadStatus.Missing; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ReadStatus.Locked; }

        try
        {
            if (JsonNode.Parse(text) is not JsonObject parsed) return ReadStatus.Damaged;
            // Visits every field now, so a repeated name shows up here and not in the middle of a later save.
            Visit(parsed);
            root = parsed;
            if (parsed.ContainsKey(VersionField))
            {
                if (parsed[VersionField] is not JsonValue version || version.GetValueKind() != JsonValueKind.Number) return ReadStatus.Damaged;
                double number = version.GetValue<double>();
                if (!double.IsFinite(number) || number < 1) return ReadStatus.Damaged;
                if (number > SupportedVersion) return ReadStatus.Newer;
            }
            return ReadStatus.Ok;
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException or InvalidOperationException or FormatException or OverflowException)
        {
            root = null;
            return ReadStatus.Damaged;
        }
    }

    private static void Visit(JsonNode? node)
    {
        if (node is JsonObject o) foreach ((_, JsonNode? child) in o) Visit(child);
        else if (node is JsonArray a) foreach (JsonNode? child in a) Visit(child);
    }

    /// <summary>
    /// Replaces <paramref name="path"/> (an app-owned state file) atomically and keeps the fields it holds that
    /// <typeparamref name="T"/> does not know. Throws on I/O failure, and <see cref="StateFileProtectedException"/> when the
    /// existing file is locked, damaged or newer.
    /// </summary>
    public static void Write<T>(string path, T value) where T : class
    {
        ReadStatus status = TryRead<T>(path, out _, out JsonObject? current);
        if (status is not (ReadStatus.Missing or ReadStatus.Ok)) throw new StateFileProtectedException(status);
        JsonObject next = JsonSerializer.SerializeToNode(value)!.AsObject();
        if (current is not null) KeepUnknownFields(current, next);
        Replace(path, next);
    }

    /// <summary>
    /// Copies the damaged state file at <paramref name="path"/> to a unique backup next to it (see <see cref="CopyAside"/>) and
    /// only then replaces it. Throws, with the file untouched, when the copy fails or the file is locked or newer.
    /// </summary>
    internal static void ReplaceDamaged<T>(string path, T value, DateTimeOffset now) where T : class
    {
        ReadStatus status = TryReadObject(path, out _);
        if (status is ReadStatus.Locked or ReadStatus.Newer) throw new StateFileProtectedException(status);
        if (status != ReadStatus.Missing) CopyAside(path, now);
        Replace(path, JsonSerializer.SerializeToNode(value)!.AsObject());
    }

    /// <summary>The unguarded write. Callers have checked the existing file in the same lock.</summary>
    internal static void Replace(string path, JsonObject value)
    {
        string folder = Path.GetDirectoryName(Path.GetFullPath(path))!;
        Directory.CreateDirectory(folder);
        string temp = Path.Combine(folder, $"{Path.GetFileName(path)}.{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, value, Options);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            // Only the uniquely named temp file this call created, when the move did not happen.
            try { if (File.Exists(temp)) File.Delete(temp); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>Every known field is always written, so a field only the old file has is one this version does not know.</summary>
    private static void KeepUnknownFields(JsonObject from, JsonObject to)
    {
        foreach ((string name, JsonNode? old) in from)
        {
            if (!to.TryGetPropertyValue(name, out JsonNode? known)) to[name] = old?.DeepClone();
            else if (old is JsonObject oldObject && known is JsonObject knownObject) KeepUnknownFields(oldObject, knownObject);
        }
    }

    /// <summary>
    /// Copies the app's own state file to a unique "&lt;name&gt;.corrupt-&lt;UTC time&gt;" next to it, checks the copy and returns
    /// its path. The file itself stays as it is. Never overwrites. Throws on I/O failure.
    /// </summary>
    internal static string CopyAside(string path, DateTimeOffset now)
    {
        string target = AsideName(path, now);
        File.Copy(path, target, overwrite: false);
        if (!File.ReadAllBytes(path).AsSpan().SequenceEqual(File.ReadAllBytes(target)))
            throw new IOException("The backup copy does not match the file, so the file was not changed.");
        return target;
    }

    /// <summary>
    /// Renames the app's own state file at <paramref name="path"/> to a unique "&lt;name&gt;.corrupt-&lt;UTC time&gt;" next to it
    /// and returns the new path. Never deletes and never overwrites: a taken name gets " (2)", " (3)" and so on. Throws on I/O failure.
    /// </summary>
    public static string RenameAside(string path, DateTimeOffset now)
    {
        string target = AsideName(path, now);
        // Same-folder rename; overwrite: false so a name that appeared meanwhile is never replaced.
        File.Move(path, target, overwrite: false);
        return target;
    }

    private static string AsideName(string path, DateTimeOffset now)
    {
        string stem = $"{path}.corrupt-{now.UtcDateTime.ToString("yyyyMMdd'T'HHmmss'Z'", System.Globalization.CultureInfo.InvariantCulture)}";
        string target = stem;
        for (int n = 2; File.Exists(target) || Directory.Exists(target); n++) target = $"{stem} ({n})";
        return target;
    }
}

public enum OriginalCaptureResult
{
    /// <summary>The captured values were saved now (the first write on this device).</summary>
    Saved,
    /// <summary>Originals for this backend already existed and were kept as they are.</summary>
    AlreadyCaptured,
    /// <summary>The originals file is locked, damaged or from a newer version. It is left untouched and writes are refused.</summary>
    FileUnreadable,
    /// <summary>The captured values are incomplete (for example the firmware could not be read).</summary>
    Incomplete,
    /// <summary>The file could not be written.</summary>
    WriteFailed,
}

/// <summary>
/// The firmware values found before the app's first write on this device, per backend, in an app-owned file.
/// An entry is written once and never overwritten; "Restore laptop defaults" puts these values back.
/// </summary>
public sealed class OriginalStateStore
{
    public const string FileName = "charge-originals.json";
    private readonly object _gate;

    public OriginalStateStore(string folder)
    {
        Path = System.IO.Path.Combine(folder, FileName);
        _gate = AppStateFileLock.For(Path);
    }

    public string Path { get; }

    public sealed class OriginalsFile
    {
        public int Version { get; set; } = AtomicJsonFile.SupportedVersion;
        public List<BackendOriginalState> Originals { get; set; } = new();
    }

    /// <summary>Returns the saved originals for a backend, or null. Null with any status but Missing or Ok means "unknown", not "none".</summary>
    public BackendOriginalState? Get(string backendId, out AtomicJsonFile.ReadStatus status)
    {
        lock (_gate)
        {
            status = Read(out OriginalsFile? file, out _);
            return file?.Originals.FirstOrDefault(o => o.BackendId == backendId);
        }
    }

    /// <summary>Saves <paramref name="captured"/> only when nothing is stored yet for its backend.</summary>
    /// <param name="isComplete">Whether the captured values are enough to restore from.</param>
    public OriginalCaptureResult SaveIfAbsent(BackendOriginalState captured, Func<BackendOriginalState, bool> isComplete)
    {
        lock (_gate)
        {
            AtomicJsonFile.ReadStatus status = Read(out OriginalsFile? file, out JsonObject? root);
            if (status is not (AtomicJsonFile.ReadStatus.Missing or AtomicJsonFile.ReadStatus.Ok)) return OriginalCaptureResult.FileUnreadable;
            if (file?.Originals.Any(o => o.BackendId == captured.BackendId) == true) return OriginalCaptureResult.AlreadyCaptured;
            if (!IsWellFormed(captured) || !isComplete(captured)) return OriginalCaptureResult.Incomplete;

            // Added to the JSON as it was read, so nothing already in the file is rewritten or dropped.
            root ??= NewRoot();
            root[nameof(OriginalsFile.Originals)]!.AsArray().Add(JsonSerializer.SerializeToNode(captured));
            try { AtomicJsonFile.Replace(Path, root); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return OriginalCaptureResult.WriteFailed; }
            return OriginalCaptureResult.Saved;
        }
    }

    /// <summary>
    /// When the file is damaged, or its entry for <paramref name="backendId"/> cannot be restored from: copies the file to a
    /// unique backup first, then writes it again without the unusable part. Intact entries stay, this backend's own included.
    /// Returns the backup's path, or null when the file is missing or fine. Throws, with the file untouched, when the copy
    /// fails or the file is locked or newer.
    /// </summary>
    public string? SetAsideIfUnusable(string backendId, Func<BackendOriginalState, bool> isComplete, DateTimeOffset now)
    {
        lock (_gate)
        {
            AtomicJsonFile.ReadStatus status = Read(out OriginalsFile? file, out JsonObject? root);
            if (status == AtomicJsonFile.ReadStatus.Missing) return null;
            if (status is AtomicJsonFile.ReadStatus.Locked or AtomicJsonFile.ReadStatus.Newer) throw new StateFileProtectedException(status);
            if (status == AtomicJsonFile.ReadStatus.Ok && file!.Originals.Where(o => o.BackendId == backendId).All(isComplete)) return null;

            string backup = AtomicJsonFile.CopyAside(Path, now);
            root ??= NewRoot();
            root[nameof(OriginalsFile.Version)] = AtomicJsonFile.SupportedVersion;
            var kept = new JsonArray();
            if (root[nameof(OriginalsFile.Originals)] is JsonArray entries)
            {
                foreach (JsonNode? entry in entries)
                    if (AtomicJsonFile.TryConvert<BackendOriginalState>(entry) is { } o && IsWellFormed(o) && (o.BackendId != backendId || isComplete(o))) kept.Add(entry!.DeepClone());
            }
            root[nameof(OriginalsFile.Originals)] = kept;
            AtomicJsonFile.Replace(Path, root);
            return backup;
        }
    }

    /// <summary>A file whose list is missing, or that holds an entry without a backend or values, is damaged: it is never read as "no originals".</summary>
    private AtomicJsonFile.ReadStatus Read(out OriginalsFile? file, out JsonObject? root)
    {
        AtomicJsonFile.ReadStatus status = AtomicJsonFile.TryRead(Path, out file, out root);
        if (status != AtomicJsonFile.ReadStatus.Ok) return status;
        if (root![nameof(OriginalsFile.Originals)] is JsonArray && file!.Originals.All(IsWellFormed)) return status;
        file = null;
        return AtomicJsonFile.ReadStatus.Damaged;
    }

    private static bool IsWellFormed(BackendOriginalState? o) =>
        o is { BackendId.Length: > 0, Values.Count: > 0 } && o.Values.Values.All(v => v is not null);

    private static JsonObject NewRoot() => JsonSerializer.SerializeToNode(new OriginalsFile())!.AsObject();
}

/// <summary>
/// What the app means the charge limit to be. Saved before every change, so a quit, crash or sleep can be followed by
/// putting the steady-state limit back.
/// </summary>
public sealed record ChargeIntent
{
    public int Version { get; init; } = AtomicJsonFile.SupportedVersion;
    public string BackendId { get; init; } = string.Empty;
    /// <summary>The app set the limit and owns it. False after Restore laptop defaults.</summary>
    public bool Managed { get; init; }
    /// <summary>The steady-state limit is on.</summary>
    public bool LimitOn { get; init; }
    /// <summary>The steady-state limit value (100 when off).</summary>
    public int Limit { get; init; } = 100;
    /// <summary>A temporary top-up has the limit off on purpose; the steady-state limit must come back after it.</summary>
    public bool TopUpActive { get; init; }
    public DateTimeOffset? TopUpUntil { get; init; }
    /// <summary>An unattended re-apply could not run (elevation needed, timed out, refused). The next start or the user fixes it.</summary>
    public bool NeedsReapply { get; init; }
    /// <summary>A re-apply was attempted and failed. It is never retried automatically; the user puts the limit back.</summary>
    public bool ReapplyFailed { get; init; }
    /// <summary>The user was told that this top-up could not be ended (one notification per top-up). A new top-up is a new record without it.</summary>
    public bool TopUpNoticeShown { get; init; }
    public DateTimeOffset UpdatedUtc { get; init; }

    /// <summary>
    /// The limit the laptop confirmed for this record (100: that it is off): saved only after a write that was read back, or
    /// after a reading that showed it. Null while the change was only asked for. An unattended re-apply never writes a limit without this proof.
    /// </summary>
    public int? WrittenLimit { get; init; }

    /// <summary>
    /// The last limit the user chose in this app; turning the limit off keeps it, so "on" can use it again. Never a limit
    /// another tool set. Null in files of older versions, which do not say who chose the limit.
    /// </summary>
    public int? OwnLimit { get; init; }

    /// <summary>
    /// When the user asked in this app to turn the limit off. It counts only for the save of that click, so a later save by any
    /// version ends it. Null in files of older versions, which did not note whether the laptop took it either.
    /// </summary>
    public DateTimeOffset? OffAskedUtc { get; init; }

    /// <summary>
    /// The <see cref="UpdatedUtc"/> of the save that <see cref="WrittenLimit"/> and <see cref="OwnLimit"/> belong to. An older
    /// version of the app does not know these fields: it keeps or drops them but changes <see cref="UpdatedUtc"/>, so after
    /// its save they no longer count and the record is "not known if written" again.
    /// </summary>
    public DateTimeOffset? MarkedUtc { get; init; }

    /// <summary>The laptop confirmed exactly this limit for exactly this record.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsWritten => LimitOn && IsConfirmed;

    /// <summary>The laptop confirmed what this record says, on or off.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsConfirmed => WrittenLimit == Limit && MarkedUtc == UpdatedUtc;

    /// <summary>
    /// The limit was turned off here, and nothing shows that the laptop took it: the click may have been cut off before its write
    /// (quit, crash, a read that hung). Never said about a file an older version saved. Never a reason to write.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool OffNotConfirmed => Managed && !LimitOn && OffAskedUtc == UpdatedUtc && !IsConfirmed;

    /// <summary>
    /// The app may put this limit back by itself: it is confirmed (<see cref="IsWritten"/>), or a top-up runs, so the limit
    /// is off because of the app itself. A top-up starts only while the laptop reports the app's own limit; only the very
    /// first version (November 2026) started one without looking, and its top-up is ended the same way.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsProven => LimitOn && (IsWritten || TopUpActive);

    /// <summary>Without the fields of an earlier save (see <see cref="MarkedUtc"/>), so a later save never makes them count again.</summary>
    public ChargeIntent WithoutStaleMarks() =>
        MarkedUtc == UpdatedUtc ? this : this with { WrittenLimit = null, OwnLimit = null, OffAskedUtc = null, TopUpNoticeShown = false, MarkedUtc = null };
}

public sealed class ChargeIntentStore
{
    public const string FileName = "charge-intent.json";
    private readonly object _gate;

    public ChargeIntentStore(string folder)
    {
        Path = System.IO.Path.Combine(folder, FileName);
        _gate = AppStateFileLock.For(Path);
    }

    public string Path { get; }

    public AtomicJsonFile.ReadStatus Load(out ChargeIntent? intent)
    {
        lock (_gate) return AtomicJsonFile.TryRead(Path, out intent);
    }

    /// <summary>False when the file could not be written, also because the existing one is locked, damaged or newer; it is then left as it is.</summary>
    public bool TrySave(ChargeIntent intent)
    {
        lock (_gate)
        {
            try { AtomicJsonFile.Write(Path, intent); return true; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
        }
    }

    /// <summary>
    /// Changes the saved intent in one step: <paramref name="change"/> gets what the file holds now and returns what to save,
    /// or null to leave it. False when nothing was saved.
    /// </summary>
    public bool TryUpdate(Func<ChargeIntent, ChargeIntent?> change)
    {
        lock (_gate)
        {
            return AtomicJsonFile.TryRead(Path, out ChargeIntent? intent) == AtomicJsonFile.ReadStatus.Ok
                && change(intent!) is { } next && TrySave(next);
        }
    }

    /// <summary>
    /// Renames the intent file to a unique "&lt;name&gt;.corrupt-&lt;timestamp&gt;" next to it when it is damaged or
    /// <paramref name="isUsable"/> rejects it. Never deletes and never overwrites: an existing name gets " (2)", " (3)" and so on.
    /// Returns the new path, or null when the file is missing or fine. Throws on I/O failure, and when the file is locked or
    /// from a newer version: nothing says that such a file is bad.
    /// </summary>
    public string? QuarantineIfUnusable(Func<ChargeIntent, bool> isUsable, DateTimeOffset now)
    {
        lock (_gate)
        {
            AtomicJsonFile.ReadStatus status = AtomicJsonFile.TryRead(Path, out ChargeIntent? intent);
            if (status == AtomicJsonFile.ReadStatus.Missing) return null;
            if (status is AtomicJsonFile.ReadStatus.Locked or AtomicJsonFile.ReadStatus.Newer) throw new StateFileProtectedException(status);
            if (status == AtomicJsonFile.ReadStatus.Ok && isUsable(intent!)) return null;
            return AtomicJsonFile.RenameAside(Path, now);
        }
    }
}

/// <summary>What the disk says about the user's crash report choice.</summary>
public enum StoredCrashChoice
{
    /// <summary>Never chosen: no settings file and no copy of one. Counts as on.</summary>
    NeverChosen,

    /// <summary>There is a settings file, but it does not say: empty, or from a version that stores the choice in another way. Counts as off.</summary>
    NotStated,
    On,
    Off,

    /// <summary>A choice may have been made and cannot be read now. Nothing is sent.</summary>
    Unreadable,
}

/// <summary>One look at the settings file for the crash report choice.</summary>
/// <param name="File">How the file could be read; for an unreadable choice, what to tell the user.</param>
public readonly record struct CrashChoiceRead(StoredCrashChoice Choice, AtomicJsonFile.ReadStatus File);

/// <summary>
/// Loads and saves <see cref="BatterySettings"/> in the app's own settings file. The crash report choice is read more
/// strictly than the rest: in a file whose bytes are not text everywhere it counts as unreadable, so off, because the
/// broken place may be the choice itself. Every other setting keeps the value it has in such a file.
/// </summary>
public sealed class BatterySettingsStore
{
    public const string FileName = "battery-settings.json";

    /// <summary>How long <see cref="Update"/> waits before reading a locked or damaged file a second time.</summary>
    public static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(150);

    private readonly object _gate;
    private readonly TimeProvider _time;
    private readonly Action<TimeSpan> _sleep;
    private BatterySettings? _lastGood;

    // The last look found the file locked. When it is gone at the next look, a choice went with it.
    private bool _wasLocked;

    public BatterySettingsStore(string folder, TimeProvider? time = null, Action<TimeSpan>? sleep = null)
    {
        _sleep = sleep ?? Thread.Sleep;
        Path = System.IO.Path.Combine(folder, FileName);
        _gate = AppStateFileLock.For(Path);
        _time = time ?? TimeProvider.System;
    }

    public string Path { get; }

    /// <summary>
    /// Raised after <see cref="Load()"/>, <see cref="LoadLastGood"/> or <see cref="Update"/> could look at the file (not
    /// locked), on the calling thread and outside the store's lock. Handlers must not block.
    /// </summary>
    public event Action? FileWasRead;

    /// <summary>
    /// Never throws. A missing or unreadable file gives the defaults (beta opt-in off). A file from a newer version gives the
    /// values this version understands, with the beta opt-in off. Crash reports are off in the defaults unless the file is
    /// missing on a first start (see <see cref="ReadCrashChoice"/>).
    /// </summary>
    public BatterySettings Load() => Load(out _);

    /// <summary>As <see cref="Load()"/>, with what the same read says about the crash report choice.</summary>
    public BatterySettings Load(out CrashChoiceRead crash)
    {
        BatterySettings loaded;
        lock (_gate)
        {
            AtomicJsonFile.ReadStatus status = Read(out BatterySettings? settings, out crash);
            loaded = settings ?? Defaults(status, crash);
        }
        Tell(crash);
        return loaded;
    }

    private void Tell(CrashChoiceRead crash)
    {
        if (crash.File != AtomicJsonFile.ReadStatus.Locked) FileWasRead?.Invoke();
    }

    /// <summary>Never throws. Tells a choice that was never made from one that cannot be read.</summary>
    public StoredCrashChoice ReadCrashChoice() => ReadCrash().Choice;

    /// <summary>As <see cref="ReadCrashChoice"/>, with how the file could be read. Never throws and never waits.</summary>
    public CrashChoiceRead ReadCrash()
    {
        lock (_gate)
        {
            Read(out _, out CrashChoiceRead crash);
            return crash;
        }
    }

    private CrashChoiceRead CrashChoiceIn(AtomicJsonFile.ReadStatus status, BatterySettings? settings, JsonObject? root)
    {
        if (status == AtomicJsonFile.ReadStatus.Missing)
            return new(_wasLocked || HasCopyBeside() ? StoredCrashChoice.Unreadable : StoredCrashChoice.NeverChosen, status);
        if (settings is null || root is null) return new(StoredCrashChoice.Unreadable, status);

        byte[] raw;
        try { raw = File.ReadAllBytes(Path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return new(StoredCrashChoice.Unreadable, AtomicJsonFile.ReadStatus.Locked); }
        if (!IsText(raw)) return new(StoredCrashChoice.Unreadable, status);

        if (!root.TryGetPropertyValue(nameof(BatterySettings.SendCrashReports), out JsonNode? value)) return new(StoredCrashChoice.NotStated, status);
        return new(value?.GetValueKind() switch
        {
            System.Text.Json.JsonValueKind.True => StoredCrashChoice.On,
            System.Text.Json.JsonValueKind.False => StoredCrashChoice.Off,
            _ => StoredCrashChoice.Unreadable,
        }, status);
    }

    /// <summary>
    /// False when a byte is not part of any text. The byte order marks are those <see cref="File.ReadAllText(string)"/> goes
    /// by; it puts a replacement character in place of such a byte, so a broken name passes for an unknown field.
    /// </summary>
    private static bool IsText(byte[] raw)
    {
        (System.Text.Encoding Encoding, int Mark) found = raw switch
        {
            [0xFF, 0xFE, 0x00, 0x00, ..] => (new System.Text.UTF32Encoding(bigEndian: false, byteOrderMark: true, throwOnInvalidCharacters: true), 4),
            [0x00, 0x00, 0xFE, 0xFF, ..] => (new System.Text.UTF32Encoding(bigEndian: true, byteOrderMark: true, throwOnInvalidCharacters: true), 4),
            [0xFF, 0xFE, ..] => (new System.Text.UnicodeEncoding(bigEndian: false, byteOrderMark: true, throwOnInvalidBytes: true), 2),
            [0xFE, 0xFF, ..] => (new System.Text.UnicodeEncoding(bigEndian: true, byteOrderMark: true, throwOnInvalidBytes: true), 2),
            [0xEF, 0xBB, 0xBF, ..] => (new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: true, throwOnInvalidBytes: true), 3),
            _ => (new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true), 0),
        };
        try
        {
            _ = found.Encoding.GetCharCount(raw, found.Mark, raw.Length - found.Mark);
            return true;
        }
        catch (System.Text.DecoderFallbackException) { return false; }
    }

    // A damaged or backup copy beside a missing file shows that there was a file before. A folder that cannot be listed
    // counts the same.
    private bool HasCopyBeside()
    {
        string folder = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(Path))!;
        try
        {
            return Directory.Exists(folder)
                && Directory.EnumerateFiles(folder, FileName + ".*").Any(f => !string.Equals(System.IO.Path.GetFileName(f), FileName, StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return true; }
    }

    private static BatterySettings Defaults(AtomicJsonFile.ReadStatus status, CrashChoiceRead crash)
    {
        BatterySettings settings = new BatterySettings().Normalize();
        if (status != AtomicJsonFile.ReadStatus.Missing || crash.Choice == StoredCrashChoice.Unreadable) settings.SendCrashReports = false;
        return settings;
    }

    /// <summary>
    /// For background checks. Never throws. An unreadable file gives the last settings read, or the defaults with every
    /// notification off, so a passing read error never turns notifications the user switched off back on.
    /// </summary>
    public BatterySettings LoadLastGood()
    {
        BatterySettings loaded;
        CrashChoiceRead crash;
        lock (_gate)
        {
            loaded = Read(out BatterySettings? settings, out crash) switch
            {
                AtomicJsonFile.ReadStatus.Ok => settings!,
                AtomicJsonFile.ReadStatus.Missing => Defaults(AtomicJsonFile.ReadStatus.Missing, crash),
                _ => settings ?? FallbackLastGood(crash),
            };
        }
        Tell(crash);
        return loaded;
    }

    private BatterySettings FallbackLastGood(CrashChoiceRead crash)
    {
        if (_lastGood is null) return Quiet();
        BatterySettings copy = _lastGood.Clone().Normalize();
        if (crash.Choice is StoredCrashChoice.Unreadable or StoredCrashChoice.NotStated) copy.SendCrashReports = false;
        return copy;
    }

    /// <summary>Throws when the file cannot be written, also because the existing one is locked, damaged or newer.</summary>
    public void Save(BatterySettings settings)
    {
        lock (_gate)
        {
            AtomicJsonFile.Write(Path, settings.Clone().Normalize());
            _lastGood = settings.Clone().Normalize();
            _wasLocked = false;
        }
    }

    /// <summary>
    /// Reads, changes and saves. A missing file starts from the defaults. A locked or damaged file is read once more after
    /// <see cref="RetryDelay"/>. One that is still damaged is copied to a unique "&lt;name&gt;.corrupt-&lt;time&gt;" before the
    /// defaults replace it. Throws, with the file untouched, when it is locked or newer or when it cannot be copied or written.
    /// </summary>
    public BatterySettings Update(Action<BatterySettings> change)
    {
        BatterySettings saved = ChangeAndSave(change);
        FileWasRead?.Invoke();
        return saved;
    }

    private BatterySettings ChangeAndSave(Action<BatterySettings> change)
    {
        lock (_gate)
        {
            AtomicJsonFile.ReadStatus status = ReadToChange(out BatterySettings? settings, out CrashChoiceRead crash);
            if (status is AtomicJsonFile.ReadStatus.Locked or AtomicJsonFile.ReadStatus.Damaged)
            {
                _sleep(RetryDelay);
                status = ReadToChange(out settings, out crash);
            }
            if (status is AtomicJsonFile.ReadStatus.Locked or AtomicJsonFile.ReadStatus.Newer) throw new StateFileProtectedException(status);
            // Damaged, or missing after a lock or with a copy beside it: crash reports are stored as off unless this change turns them on.
            if (status != AtomicJsonFile.ReadStatus.Ok) settings = Defaults(status, crash);

            change(settings!);
            if (status == AtomicJsonFile.ReadStatus.Damaged)
            {
                AtomicJsonFile.ReplaceDamaged(Path, settings!.Clone().Normalize(), _time.GetUtcNow());
                _lastGood = settings.Clone().Normalize();
            }
            else Save(settings!);
            return settings!.Clone().Normalize();
        }
    }

    // A lock that came between the two looks at the file says nothing about the choice, so it must not be stored as off.
    private AtomicJsonFile.ReadStatus ReadToChange(out BatterySettings? settings, out CrashChoiceRead crash)
    {
        AtomicJsonFile.ReadStatus status = Read(out settings, out crash);
        return crash.File == AtomicJsonFile.ReadStatus.Locked ? AtomicJsonFile.ReadStatus.Locked : status;
    }

    /// <summary><paramref name="settings"/> is also set for a newer file whose values this version can read. Such a file never opts in to beta writes.</summary>
    private AtomicJsonFile.ReadStatus Read(out BatterySettings? settings, out CrashChoiceRead crash)
    {
        AtomicJsonFile.ReadStatus status = AtomicJsonFile.TryRead(Path, out settings, out JsonObject? root);
        if (status == AtomicJsonFile.ReadStatus.Newer && AtomicJsonFile.TryConvert<BatterySettings>(root) is { } newer)
        {
            newer.TurnOffBetaOptIn();
            settings = newer.Normalize();
        }
        crash = CrashChoiceIn(status, settings, root);
        if (crash.File != AtomicJsonFile.ReadStatus.Missing) _wasLocked = crash.File == AtomicJsonFile.ReadStatus.Locked;
        if (settings is not null && crash.Choice is StoredCrashChoice.Unreadable or StoredCrashChoice.NotStated) settings.SendCrashReports = false;
        if (status == AtomicJsonFile.ReadStatus.Ok)
        {
            settings!.Normalize();
            _lastGood = settings.Clone();
        }
        return status;
    }

    private static BatterySettings Quiet()
    {
        var settings = new BatterySettings { NotifyWhenLimitReached = false, NotifyPlugIn = false, NotifyTopUpFinished = false, RemindersEnabled = false, SendCrashReports = false };
        return settings.Normalize();
    }
}
