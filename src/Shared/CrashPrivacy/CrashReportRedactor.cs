using System.Buffers;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;

namespace CrashPrivacy;

/// <summary>
/// Removes personal details from every text that leaves the device without the user seeing it first (exception messages, breadcrumbs,
/// tags, extras, the log tail). One file without dependencies; <c>CrashReportRedactorTests.cs</c> travels with it.
/// <para>
/// The end of a path with spaces cannot be told, so it is not guessed: from the first path, user folder, network share, <c>file:</c>
/// address, encoded path or document name on a line, everything to the end of that line becomes one fixed tag. A relative path or a
/// bare file name has no clear start either; there the tag also takes the words before it, back to a character no name can hold
/// (<c>" : &lt; &gt; | * ?</c>). The exception type, module, method and line number travel in their own fields
/// (<see cref="RedactIdentifier"/>), so a report stays useful without the rest of a message.
/// </para>
/// <para>
/// Kept: Windows and Program Files paths that are clean up to a program file extension, build source paths (<c>/_/src/...</c>),
/// scheme and host of ordinary web addresses, type names, versions, normal sentences.
/// </para>
/// <para>
/// The input is cut to a fixed length first, every line is read once from left to right, and a failure or a run that takes too long
/// gives a fixed tag. The text itself is never returned as a fallback.
/// </para>
/// </summary>
public class CrashReportRedactor
{
    /// <summary>Goes up when the rules get stricter, so reports an older build kept on disk are not sent (use it in the cache folder name).</summary>
    public const int Version = 2;

    public const string PathToken = "<path>";
    public const string FileToken = "<file>";
    public const string DeviceToken = "<device>";
    public const string SerialToken = "<serial>";
    public const string LabelToken = "<label>";
    public const string UserToken = "<user>";
    public const string MachineToken = "<machine>";
    public const string DomainToken = "<domain>";
    public const string EmailToken = "<email>";
    public const string IpToken = "<ip>";
    public const string SecretToken = "<token>";

    /// <summary>Stands for the part of a text beyond the length limit.</summary>
    public const string CutToken = "<cut>";

    /// <summary>Stands for a whole text that could not be cleaned.</summary>
    public const string RemovedToken = "<removed>";

    public const int MaxTextLength = 16 * 1024;
    public const int MaxLogLength = 64 * 1024;

    private const int MaxNameLength = 256;
    private const int MaxRemembered = 128;

    private static readonly ConcurrentDictionary<string, string> Remembered = new(StringComparer.OrdinalIgnoreCase);

    private static readonly HashSet<string> GenericLabels = Set(
        "Local Disk", "New Volume", "Windows", "OS", "System", "System Reserved", "Recovery", "Data", "Removable Disk",
        "USB Drive", "Boot", "EFI", "ESP", "Basic data partition");

    private static readonly HashSet<string> DocumentExtensions = Set((
        "jpg jpeg jfif png gif bmp tif tiff heic heif webp avif raw cr2 cr3 nef arw dng orf rw2 raf srw psd ai indd svg ico " +
        "mp4 mov avi mkv wmv m4v 3gp mts m2ts mpg mpeg webm flv mp3 wav flac aac m4a ogg opus wma aif aiff " +
        "doc docx docm dotx xls xlsx xlsm xltx ppt pptx pptm potx pdf txt rtf odt ods odp csv md pages numbers key epub one pub vsdx mpp " +
        "dwg dxf dgn rvt ifc skp 3dm stl step stp blend " +
        "zip rar 7z tar gz vhd vhdx img iso bak eml msg pst ost kdbx sqlite db json xml ini log tmp ics vcf url lnk htm html").Split(' '));

    // A kept Windows or Program Files path ends at one of these. A document in such a folder is not kept.
    private static readonly HashSet<string> ProgramExtensions = Set("dll exe sys mui winmd pri ocx cpl drv com nls ttf ttc xbf manifest".Split(' '));

    private static readonly HashSet<string> PrivateFolders = Set(".", "..", "temp", "tmp", "systemtemp", "csc", "users", "home", "documents", "desktop", "downloads");

    // "x/y" in a normal sentence: both sides have to be one of these words, or numbers. Anything else counts as a path.
    private static readonly HashSet<string> SlashWords = Set((
        "and or he she his her him they them on off yes no true false read write input output in out i o n a start stop open close opened closed " +
        "client server host port success failure pass fail min max width height left right up down before after with without tcp udp ip " +
        "text plain html css json xml application image png jpeg svg audio video octet-stream " +
        "file folder files folders day days week month year s sec min h hr hour ms kb mb gb tb kbit mbit b kib mib gib km m").Split(' '));

    private static readonly string[] CodeRoots = ["System.", "Microsoft.", "Windows.", "WinRT.", "Sentry.", "Newtonsoft.", "Serilog.", "NLog."];
    private static readonly string[] SourceRoots = ["/_/", "/_p/", "/_n/"];
    private static readonly string[] KeptFolders = ["Windows", "Program Files (x86)", "Program Files"];
    private static readonly string[] WebSchemes = ["https://", "http://", "wss://", "ws://"];
    private static readonly string[] LocalSuffixes = ["local", "lan", "internal", "intranet", "corp", "home", "localdomain", "private", "arpa"];
    private static readonly string[] SerialWords = ["number", "no.", "no ", "nr", "#"];
    private static readonly SearchValues<char> Letters = SearchValues.Create("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ");

    private readonly int _maxTextLength;
    private readonly List<(string Word, string Token)> _names = [];

    /// <param name="userName">The Windows account name.</param>
    /// <param name="machineName">The PC name.</param>
    /// <param name="domainName">The domain or work group, when it is not the PC name.</param>
    /// <param name="profileFolder">The user's folder; its last part can differ from the account name.</param>
    /// <param name="maxTextLength">Longer texts are cut before anything else happens.</param>
    public CrashReportRedactor(string? userName, string? machineName, string? domainName = null, string? profileFolder = null, int maxTextLength = MaxTextLength)
    {
        _maxTextLength = maxTextLength;
        AddName(userName, UserToken);
        var folder = profileFolder?.Trim().TrimEnd('\\', '/');
        AddName(folder?[(folder.LastIndexOfAny(['\\', '/']) + 1)..], UserToken);
        AddName(machineName, MachineToken);
        AddName(domainName, DomainToken);
        // The longest first: "Anna Smith" before "Anna".
        _names.Sort(static (a, b) => b.Word.Length.CompareTo(a.Word.Length));
    }

    /// <summary>The names of this PC, its user and its domain.</summary>
    public static CrashReportRedactor ForThisPc() =>
        new(Read(static () => Environment.UserName), Read(static () => Environment.MachineName), Read(static () => Environment.UserDomainName),
            Read(static () => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)));

    /// <summary>One text may take this long; after that it is replaced by <see cref="RemovedToken"/>.</summary>
    public TimeSpan TimeLimit { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>Remembers a volume label the app has read, so it is replaced in reports. Generic labels are skipped.</summary>
    public static void RememberLabel(string? label)
    {
        if (label?.Trim() is { Length: >= 2 and <= MaxNameLength } name && !GenericLabels.Contains(name) && Remembered.Count < MaxRemembered)
            Remembered.TryAdd(name, LabelToken);
    }

    /// <summary>Remembers a volume or disk serial number the app has read, so it is replaced in reports.</summary>
    public static void RememberSerial(string? serial)
    {
        if (serial?.Trim() is not { Length: >= 4 and <= MaxNameLength } number || Remembered.Count >= MaxRemembered) return;
        Remembered.TryAdd(number, SerialToken);
        if (number.Length == 8 && number.All(char.IsAsciiHexDigit)) Remembered.TryAdd(number[..4] + "-" + number[4..], SerialToken);
    }

    /// <summary>Remembers a volume serial number read as a number.</summary>
    public static void RememberSerial(uint serial) => RememberSerial(serial.ToString("X8", CultureInfo.InvariantCulture));

    /// <summary>For messages, breadcrumbs, tags, extras and every other free text. Null and empty stay as they are.</summary>
    [return: NotNullIfNotNull(nameof(text))]
    public string? Redact(string? text) => Guarded(text, identifier: false, log: false);

    /// <summary>
    /// For exception types, modules, packages and methods: only paths and whole names are replaced, so a type name never changes and
    /// reports keep their grouping.
    /// </summary>
    [return: NotNullIfNotNull(nameof(text))]
    public string? RedactIdentifier(string? text) => Guarded(text, identifier: true, log: false);

    /// <summary>For a log: the same rules line by line, and of a long log the end is kept, not the start.</summary>
    [return: NotNullIfNotNull(nameof(text))]
    public string? RedactLog(string? text) => Guarded(text, identifier: false, log: true);

    [return: NotNullIfNotNull(nameof(text))]
    private string? Guarded(string? text, bool identifier, bool log)
    {
        if (string.IsNullOrEmpty(text)) return text;
        try { return Clean(text, identifier, log); }
        // Whatever went wrong, out of memory included: the text does not go out.
        catch (Exception) { return RemovedToken; }
    }

    private string Clean(string text, bool identifier, bool log)
    {
        var started = Stopwatch.GetTimestamp();
        var result = new StringBuilder(Math.Min(text.Length, MaxLogLength) + 16);
        if (log && text.Length > MaxLogLength)
        {
            var line = text.IndexOf('\n', text.Length - MaxLogLength);
            if (line < 0) return CutToken;
            result.Append(CutToken).Append('\n');
            text = text[(line + 1)..];
        }
        var cut = !log && text.Length > _maxTextLength;
        if (cut) text = text[..CutPosition(text)];
        for (var start = 0; start < text.Length;)
        {
            CheckTime();
            var end = text.AsSpan(start).IndexOfAny('\r', '\n');
            end = end < 0 ? text.Length : start + end;
            var line = text[start..end];
            var cutLine = line.Length > _maxTextLength;
            if (cutLine) line = line[..CutPosition(line)];
            if (line.Length > 0) CleanLine(line, identifier, result);
            if (cutLine) AppendCut();
            if (end < text.Length) result.Append(text[end]);
            start = end + 1;
        }
        CheckTime();
        if (cut) AppendCut();
        return result.ToString();

        void CheckTime()
        {
            if (Stopwatch.GetElapsedTime(started) >= TimeLimit) throw new TimeoutException();
        }

        void AppendCut()
        {
            if (result.Length > 0 && result[^1] != '\n') result.Append(' ');
            result.Append(CutToken);
        }
    }

    // Where a text that is too long ends: at white space (half a word could be half a name), and before a known name that starts
    // in front of that point and ends behind it. 0 when there is no such place.
    private int CutPosition(string text)
    {
        var cut = _maxTextLength;
        while (cut > 0 && !char.IsWhiteSpace(text[cut])) cut--;
        var words = _names.Select(static n => n.Word).Concat(Remembered.Keys).ToList();
        for (var moved = true; moved && cut > 0;)
        {
            moved = false;
            foreach (var word in words)
            {
                var from = Math.Max(0, cut - word.Length + 1);
                var at = text.IndexOf(word, from, Math.Min(text.Length, cut + word.Length) - from, StringComparison.OrdinalIgnoreCase);
                if (at < 0 || at >= cut) continue;
                cut = at;
                moved = true;
            }
        }
        while (cut > 0 && char.IsWhiteSpace(text[cut - 1])) cut--;
        return cut;
    }

    /// <summary>Cleans one line (no line breaks in it) into <paramref name="result"/>.</summary>
    protected virtual void CleanLine(string line, bool identifier, StringBuilder result)
    {
        var start = FindPrivate(line, identifier, out var tag);
        var head = start < 0 ? line : line[..start];
        if (!identifier)
        {
            head = MaskAfter(head, "serial", SerialToken, ref tag);
            head = MaskAfter(head, "volume label", LabelToken, ref tag);
            head = MaskAfter(head, "volume in drive", LabelToken, ref tag);
            head = MaskEmails(head);
            head = MaskBearer(head);
            head = MaskIpAddresses(head);
            head = MaskSerials(head);
        }
        foreach (var (word, token) in _names) head = MaskWord(head, word, token, identifier);
        if (!identifier)
            foreach (var (word, token) in Remembered) head = MaskWord(head, word, token, identifier: false);
        result.Append(head).Append(tag);
    }

    // ---- the first private place on a line ----

    // One pass from left to right. Returns where the private part starts (-1: nowhere) and the tag that replaces it and all that follows.
    // segment: the start of the text since the last character no name can hold, or since the last thing that is known to be harmless.
    // token: the start of the current word.
    private static int FindPrivate(string s, bool identifier, out string tag)
    {
        tag = PathToken;
        int segment = 0, token = 0;
        for (var i = 0; i < s.Length; i++)
        {
            var c = s[i];
            if (char.IsWhiteSpace(c)) { token = i + 1; continue; }
            if (IsBackslash(c)) return BackslashStart(s, i, segment);
            var wordStart = i == 0 || !char.IsLetterOrDigit(s[i - 1]);
            int end;
            switch (c)
            {
                case '"' or '<' or '>' or '|' or '*' or '?' or ':':
                    segment = token = i + 1;
                    continue;

                case '/' or '\uff0f' or '\u2215' or '\u2044':
                    if (i == token || s[i - 1] is '\'' or '=' or ',' or ';' or '(' or '[' or '{')
                    {
                        if (i + 1 == s.Length || char.IsWhiteSpace(s[i + 1])) continue; // "yes / no"
                        if (!TrySourcePath(s, i, out end)) return i;
                    }
                    else if (!TryHarmlessSlash(s, token, out end)) return SkipSpaces(s, segment);
                    segment = token = end;
                    i = end - 1;
                    continue;

                case '%' when i + 2 < s.Length && char.IsAsciiHexDigit(s[i + 1]) && char.IsAsciiHexDigit(s[i + 2]):
                case '&' when i + 2 < s.Length && s[i + 1] == '#' && (char.IsAsciiDigit(s[i + 2]) || s[i + 2] is 'x' or 'X'):
                    return token;

                case '.' when !identifier && i > token && TryDocumentName(s, token, i, out end, out var extension):
                    if (extension is not null)
                    {
                        tag = FileToken + "." + extension;
                        return SkipSpaces(s, segment);
                    }
                    i = end - 1;
                    continue;

                case 'o' or 'O' when IsOneDriveOrganisation(s, i):
                    tag = "OneDrive " + PathToken;
                    return i;

                case 'f' or 'F' when wordStart && StartsWith(s, i, "file:") && i + 5 < s.Length && !char.IsWhiteSpace(s[i + 5]):
                    return i;

                case 'h' or 'H' or 'w' or 'W' when wordStart && WebSchemeLength(s, i) is > 0 and var scheme:
                    if (!TryWebHost(s, i + scheme, out end)) return end;
                    segment = token = end;
                    i = end - 1;
                    continue;
            }
            if (!char.IsAsciiLetter(c) || i + 2 >= s.Length || s[i + 1] != ':' || !(IsBackslash(s[i + 2]) || s[i + 2] == '/')) continue;
            // "path:/home" and "app://local": no drive. The slash comes next and starts a path of its own. "openedC:\" is a drive.
            if (!wordStart && !(char.IsAsciiLetterUpper(c) && char.IsLower(s[i - 1]))) continue;
            if (!TryProgramPath(s, i, out end)) return i;
            segment = token = end;
            i = end - 1;
        }
        tag = "";
        return -1;
    }

    private static bool IsBackslash(char c) => c is '\\' or '\uff3c' or '\u29f5' or '\u2216' or '\u29f9';

    private static bool StartsWith(string s, int at, string what) => string.Compare(s, at, what, 0, what.Length, StringComparison.OrdinalIgnoreCase) == 0;

    private static int SkipSpaces(string s, int at)
    {
        while (at < s.Length && char.IsWhiteSpace(s[at])) at++;
        return at;
    }

    private static int WebSchemeLength(string s, int at)
    {
        foreach (var scheme in WebSchemes)
            if (StartsWith(s, at, scheme)) return scheme.Length;
        return 0;
    }

    // A backslash at the start of a word begins a rooted or network path. Any other one is inside a relative path, whose first folder
    // can hold spaces.
    private static int BackslashStart(string s, int at, int segment)
    {
        if (at == segment) return at;
        var before = s[at - 1];
        var rooted = before is '=' or ',' or ';' or '(' or '[' or '{'
            || char.IsWhiteSpace(before) && at + 1 < s.Length && !char.IsWhiteSpace(s[at + 1])
            || before == '\'' && (at < 2 || !char.IsLetterOrDigit(s[at - 2]));
        return rooted ? at : Math.Min(SkipSpaces(s, segment), at);
    }

    // C:\Windows\... and C:\Program Files\... up to a program file extension, with nothing on the way that leads to a user's files.
    private static bool TryProgramPath(string s, int drive, out int end)
    {
        end = 0;
        var folder = 0;
        foreach (var root in KeptFolders)
        {
            var after = drive + 3 + root.Length;
            if (after < s.Length && s[after] is '\\' or '/' && StartsWith(s, drive + 3, root)) folder = after + 1;
        }
        if (folder == 0) return false;
        for (var i = folder; i < s.Length && i - drive < 512; i++)
        {
            var c = s[i];
            if (c is '\\' or '/')
            {
                var name = s[folder..i];
                if (name.Length == 0 || PrivateFolders.Contains(name) || name.StartsWith("OneDrive", StringComparison.OrdinalIgnoreCase)) return false;
                folder = i + 1;
            }
            else if (c == '.')
            {
                var after = i + 1;
                while (after < s.Length && char.IsAsciiLetterOrDigit(s[after])) after++;
                if (after == i + 1) return false;
                if (after == s.Length || IsPathEnd(s, after))
                {
                    end = after;
                    return ProgramExtensions.Contains(s[(i + 1)..after]);
                }
                i = after - 1;
            }
            else if (!char.IsLetterOrDigit(c) && c is not (' ' or '_' or '-' or '(' or ')' or '+' or '~' or '{' or '}' or '[' or ']' or '&' or '#' or '@' or '!' or ',')) return false;
        }
        return false;
    }

    private static bool IsPathEnd(string s, int at) =>
        char.IsWhiteSpace(s[at]) || s[at] is '"' or '\'' or ',' or ';' or ')' or ']' or ':' or '|' or '>'
        || s[at] == '.' && (at + 1 == s.Length || char.IsWhiteSpace(s[at + 1]));

    // /_/src/Project/File.cs: a path the build has mapped. It has no spaces, and it is not kept when it goes through a user's folder.
    private static bool TrySourcePath(string s, int at, out int end)
    {
        end = at;
        if (!Array.Exists(SourceRoots, r => string.CompareOrdinal(s, at, r, 0, r.Length) == 0)) return false;
        var folder = at + 1;
        for (end = at + 1; end < s.Length; end++)
        {
            var c = s[end];
            if (c != '/' && (char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-' or '+' or '`')) continue;
            if (PrivateFolders.Contains(s[folder..end])) return false;
            if (c != '/') return IsPathEnd(s, end);
            folder = end + 1;
        }
        return true;
    }

    // "and/or", "24/7", "12/22/2026": known words or numbers on both sides.
    private static bool TryHarmlessSlash(string s, int token, out int end)
    {
        var start = token;
        while (start < s.Length && start - token < 4 && s[start] is '(' or '[' or '\'') start++;
        end = start;
        while (end < s.Length && end - start < 32 && (char.IsAsciiLetterOrDigit(s[end]) || s[end] is '/' or '-')) end++;
        if (end < s.Length && !char.IsWhiteSpace(s[end]) && s[end] is not ('.' or ',' or ';' or ':' or '!' or '?' or ')' or ']' or '\'' or '"' or '<' or '|')) return false;
        // A full stop inside the word: a file name.
        if (end + 1 < s.Length && s[end] == '.' && !char.IsWhiteSpace(s[end + 1])) return false;
        var parts = s[start..end].Split('/');
        return parts.Length is 2 or 3 && Array.TrueForAll(parts, IsShortNumber)
            || parts.Length == 2 && Array.TrueForAll(parts, static p => SlashWords.Contains(p) || IsShortNumber(p));
    }

    private static bool IsShortNumber(string s) => s.Length is > 0 and <= 4 && s.All(char.IsAsciiDigit);

    // A document extension at this full stop. extension is null when the word is a type or assembly name such as Newtonsoft.Json; end
    // is then the end of that word.
    private static bool TryDocumentName(string s, int token, int dot, out int end, out string? extension)
    {
        extension = null;
        end = dot + 1;
        while (end < s.Length && end - dot <= 8 && char.IsAsciiLetterOrDigit(s[end])) end++;
        if (end == dot + 1 || end < s.Length && IsWordChar(s[end])) return false;
        var found = s[(dot + 1)..end];
        if (!DocumentExtensions.Contains(found)) return false;
        for (var skipped = 0; skipped < 4 && s[token] is '\'' or '(' or '[' or '{'; skipped++) token++;
        if (char.IsAsciiLetterUpper(found[0]) && Array.Exists(CodeRoots, r => string.CompareOrdinal(s, token, r, 0, r.Length) == 0))
        {
            while (end < s.Length && (char.IsAsciiLetterOrDigit(s[end]) || s[end] is '.' or '_' or '+' or '`')) end++;
            return true;
        }
        extension = found.ToLowerInvariant();
        return true;
    }

    // "OneDrive - Contoso": the organisation. "OneDrive - sync paused" looks the same, so it goes too.
    private static bool IsOneDriveOrganisation(string s, int at)
    {
        if (!StartsWith(s, at, "OneDrive")) return false;
        at = SkipSpaces(s, at + 8);
        if (StartsWith(s, at, "for Business")) at = SkipSpaces(s, at + 12);
        return at < s.Length && s[at] is '-' or '\u2010' or '\u2011' or '\u2012' or '\u2013' or '\u2014' or '\u2212' && SkipSpaces(s, at + 1) < s.Length;
    }

    // True for a public host name with nothing behind it but a slash. Otherwise end is where the private part starts: behind the host,
    // or at the host when that is itself private (a name and password, a local name, an IP address, a company's document site).
    private static bool TryWebHost(string s, int host, out int end)
    {
        end = host;
        while (end < s.Length && (char.IsAsciiLetterOrDigit(s[end]) || s[end] is '.' or '-')) end++;
        var name = s[host..end].TrimEnd('.', '-');
        var labels = name.Split('.');
        var ordinary = name.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            || labels.Length > 1 && Array.TrueForAll(labels, static l => l.Length > 0) && labels[^1].Length > 1 && labels[^1].All(char.IsAsciiLetter)
                && !LocalSuffixes.Contains(labels[^1], StringComparer.OrdinalIgnoreCase)
                && !name.Contains("sharepoint", StringComparison.OrdinalIgnoreCase);
        if (end < s.Length && s[end] == ':')
        {
            var port = end + 1;
            while (port < s.Length && char.IsAsciiDigit(s[port])) port++;
            if (port > end + 1) end = port;
        }
        if (!ordinary || end < s.Length && s[end] == '@') { end = host; return false; }
        if (end < s.Length && s[end] == '/') end++;
        if (end == s.Length || char.IsWhiteSpace(s[end]) || s[end] is '"' or '\'' or ')' or ']' or '>' or '<' or ',' or ';' or '|') return true;
        // A colon that ends the sentence part: "https://example.com: timed out". Any other one can stand between a name and a password.
        if (s[end] != ':') return false;
        if (end + 1 == s.Length || char.IsWhiteSpace(s[end + 1])) return true;
        end = host;
        return false;
    }

    // ---- what can stand in the rest of the line ----

    private static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c == '_';

    // "Serial number: X", "volume label is X", "volume in drive C is X": all that follows goes.
    private static string MaskAfter(string s, string keyword, string token, ref string tag)
    {
        for (var from = 0; from < s.Length && (from = s.IndexOf(keyword, from, StringComparison.OrdinalIgnoreCase)) >= 0;)
        {
            var at = from + keyword.Length;
            if (from > 0 && IsWordChar(s[from - 1])) { from = at; continue; }
            at = SkipSpaces(s, at);
            var clear = false;
            if (ReferenceEquals(token, SerialToken))
                foreach (var word in SerialWords)
                    if (StartsWith(s, at, word)) { at = SkipSpaces(s, at + word.Length); clear = true; break; }
            if (keyword.EndsWith("drive", StringComparison.Ordinal) && at < s.Length && char.IsAsciiLetter(s[at])) at = SkipSpaces(s, at + 1);
            for (var more = true; more && at < s.Length;)
            {
                more = false;
                if (s[at] is ':' or '=') { at++; more = clear = true; }
                else if (StartsWith(s, at, "is ")) { at += 3; more = clear = true; }
                at = SkipSpaces(s, at);
            }
            if (clear && (at < s.Length || tag.Length > 0))
            {
                tag = "";
                return s[..at] + token;
            }
            from = at;
        }
        return s;
    }

    private static string MaskEmails(string s)
    {
        var result = new Replacer(s);
        for (var at = s.IndexOf('@'); at >= 0;)
        {
            var start = at;
            while (start > result.Copied && (char.IsLetterOrDigit(s[start - 1]) || s[start - 1] is '.' or '_' or '+' or '-')) start--;
            var end = at + 1;
            while (end < s.Length && (char.IsLetterOrDigit(s[end]) || s[end] is '.' or '-')) end++;
            var next = end;
            while (end > at + 1 && s[end - 1] is '.' or '-') end--;
            // app@1.3.6-beta2 is a release, not an address.
            var domain = s.AsSpan(at + 1, end - at - 1);
            var release = domain.Length > 0 && char.IsAsciiDigit(domain[0]) && domain[(domain.LastIndexOf('.') + 1)..].ContainsAnyExcept(Letters);
            if (start < at && domain.Length > 0 && !release)
            {
                if (start > result.Copied && s[start - 1] == '<')
                {
                    // The name in front of the address goes too: Anna Smith <anna@example.com>
                    start--;
                    if (end < s.Length && s[end] == '>') end++;
                    var name = start;
                    while (name > result.Copied && char.IsWhiteSpace(s[name - 1])) name--;
                    if (name > result.Copied && s[name - 1] == '"') name--;
                    while (name > result.Copied && s[name - 1] is not (':' or ';' or '"' or '<' or '>')) name--;
                    if (name > result.Copied && s[name - 1] == '"') name--;
                    start = Math.Min(start, SkipSpaces(s, name));
                }
                result.Replace(start, end, EmailToken);
            }
            next = Math.Max(next, end);
            at = next < s.Length ? s.IndexOf('@', next) : -1;
        }
        return result.ToString();
    }

    private static string MaskBearer(string s)
    {
        var result = new Replacer(s);
        for (var from = 0; from < s.Length && (from = s.IndexOf("bearer ", from, StringComparison.OrdinalIgnoreCase)) >= 0;)
        {
            var start = SkipSpaces(s, from + 7);
            var end = start;
            while (end < s.Length && !char.IsWhiteSpace(s[end])) end++;
            if (end > start) result.Replace(start, end, SecretToken);
            from = end;
        }
        return result.ToString();
    }

    private static string MaskIpAddresses(string s)
    {
        var result = new Replacer(s);
        for (var i = 0; i < s.Length;)
        {
            if (!(char.IsAsciiHexDigit(s[i]) || s[i] == ':') || i > 0 && (IsWordChar(s[i - 1]) || s[i - 1] == '.')) { i++; continue; }
            var end = i;
            while (end < s.Length && (char.IsAsciiHexDigit(s[end]) || s[end] is ':' or '.')) end++;
            var next = end;
            if (end == s.Length || !IsWordChar(s[end]))
            {
                while (end > i && (s[end - 1] == '.' || s[end - 1] == ':' && !(end > i + 1 && s[end - 2] == ':'))) end--;
                var length = AddressLength(s, i, end);
                if (length > 0) result.Replace(i, i + length, IpToken);
            }
            i = next;
        }
        return result.ToString();
    }

    // The length of the IPv4, IPv6 or MAC address that fills s[start..end] (a port may follow an IPv4 address), or 0.
    private static int AddressLength(string s, int start, int end)
    {
        if (end - start is < 3 or > 64) return 0;
        var text = s[start..end];
        var groups = text.Split(':');
        if (groups.Length <= 2)
        {
            var parts = groups[0].Split('.');
            if (parts.Length != 4 || !Array.TrueForAll(parts, static p => p.Length <= 3 && IsShortNumber(p) && int.Parse(p, CultureInfo.InvariantCulture) < 256)) return 0;
            // 13.0.0.0 is a version (no device has that address), and so is anything behind the word "version".
            return parts[1] == "0" && parts[2] == "0" && parts[3] == "0" || IsAfterVersionWord(s, start) ? 0 : groups[0].Length;
        }
        var address = text.Contains("::", StringComparison.Ordinal)
            ? groups.Length <= 9 && text.Any(char.IsAsciiHexDigit) && Array.TrueForAll(groups, static g => g.Length <= 4 || g.Contains('.'))
            : groups.Length == 8 && Array.TrueForAll(groups, static g => g.Length is > 0 and <= 4)
                || groups.Length == 6 && Array.TrueForAll(groups, static g => g.Length == 2);
        return address ? text.Length : 0;
    }

    private static bool IsAfterVersionWord(string s, int at)
    {
        var low = Math.Max(0, at - 12);
        while (at > low && s[at - 1] is ' ' or '=' or ':') at--;
        var before = s.AsSpan(low, at - low);
        return before.EndsWith("version", StringComparison.OrdinalIgnoreCase) || before.EndsWith("build", StringComparison.OrdinalIgnoreCase)
            || before.EndsWith(" ver", StringComparison.OrdinalIgnoreCase) || before.EndsWith(" v", StringComparison.OrdinalIgnoreCase);
    }

    // Words that are a volume serial (1A2B-3C4D, 1A2B3C4D), a Windows account number (S-1-5-21-...) or a disk (PhysicalDrive1).
    private static string MaskSerials(string s)
    {
        var result = new Replacer(s);
        for (var i = 0; i < s.Length;)
        {
            if (!IsWordChar(s[i])) { i++; continue; }
            var end = i;
            while (end < s.Length && (IsWordChar(s[end]) || s[end] == '-')) end++;
            var word = s.AsSpan(i, end - i);
            var token =
                word.StartsWith("S-1-", StringComparison.OrdinalIgnoreCase) && word.Length > 8 ? UserToken
                : word.Length == 9 && word[4] == '-' && IsHexNumber(word[..4]) && IsHexNumber(word[5..]) && word.ContainsAnyInRange('0', '9') ? SerialToken
                // Not an error code: 8007000E, C000027B.
                : word.Length == 8 && IsHexNumber(word) && word.ContainsAnyInRange('0', '9') && word.ContainsAny(Letters)
                    && !word.StartsWith("800", StringComparison.Ordinal) && !word.StartsWith("C00", StringComparison.OrdinalIgnoreCase) ? SerialToken
                : IsNumbered(word, "PhysicalDrive") || IsNumbered(word, "HarddiskVolume") || IsNumbered(word, "CdRom") ? DeviceToken
                : null;
            if (token is not null) result.Replace(i, end, token);
            i = end;
        }
        return result.ToString();

        static bool IsHexNumber(ReadOnlySpan<char> word)
        {
            foreach (var c in word)
                if (!char.IsAsciiHexDigit(c)) return false;
            return true;
        }

        static bool IsNumbered(ReadOnlySpan<char> word, string name) =>
            word.Length > name.Length && word.StartsWith(name, StringComparison.OrdinalIgnoreCase) && char.IsAsciiDigit(word[name.Length]);
    }

    // A whole word, whatever stands around it but letters and digits. In an identifier only a name on its own: an account called
    // "System" must not change System.IO.IOException.
    private static string MaskWord(string s, string word, string token, bool identifier)
    {
        var result = new Replacer(s);
        for (var from = 0; from < s.Length && (from = s.IndexOf(word, from, StringComparison.OrdinalIgnoreCase)) >= 0;)
        {
            var end = from + word.Length;
            var before = from > 0 ? s[from - 1] : ' ';
            var after = end < s.Length ? s[end] : ' ';
            if (char.IsLetterOrDigit(before) || char.IsLetterOrDigit(after) || identifier && (IsNamePart(before) || IsNamePart(after))) { from++; continue; }
            // <OwnerUser>, and a tag that is already there when the account is called "user".
            if (before == '<' && after == '>' && from > result.Copied) { from--; end++; }
            result.Replace(from, end, token);
            from = end;
        }
        return result.ToString();

        static bool IsNamePart(char c) => c is '.' or '_' or '+' or '`' or '<' or '>' or '[' or ']' or ',' or '(' or ')';
    }

    private void AddName(string? name, string token)
    {
        if (name?.Trim() is not { Length: >= 2 and <= MaxNameLength } word) return;
        Add(word);
        // The same name written with separate accents. A name with half a character in it cannot be converted.
        try { Add(word.Normalize(NormalizationForm.FormD)); Add(word.Normalize(NormalizationForm.FormC)); }
        catch (ArgumentException) { }

        void Add(string text)
        {
            if (!_names.Exists(n => n.Word.Equals(text, StringComparison.OrdinalIgnoreCase))) _names.Add((text, token));
        }
    }

    private static string? Read(Func<string> value)
    {
        try { return value(); }
        catch (Exception) { return null; }
    }

    private static HashSet<string> Set(params string[] words) => new(words, StringComparer.OrdinalIgnoreCase);

    // Copies a text from left to right with parts replaced; without a replacement it gives the same text back.
    private struct Replacer(string text)
    {
        private StringBuilder? _result;

        public int Copied { get; private set; }

        public void Replace(int start, int end, string token)
        {
            (_result ??= new StringBuilder(text.Length)).Append(text, Copied, start - Copied).Append(token);
            Copied = end;
        }

        public override readonly string ToString() =>
            _result is null ? text : new StringBuilder().Append(_result).Append(text, Copied, text.Length - Copied).ToString();
    }
}
