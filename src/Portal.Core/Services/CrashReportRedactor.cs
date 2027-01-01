using System.Text;
using System.Text.RegularExpressions;

namespace Portal.Core.Services;

/// <summary>
/// Takes the personal parts out of crash-report text before it leaves the PC (messages, exception messages, stack frame paths,
/// breadcrumbs, extra data, log text):
/// <list type="bullet">
/// <item>the user profile folder becomes <c>%USERPROFILE%</c>, the app's own folder <c>&lt;app&gt;</c>;</item>
/// <item>in every other path, file and folder names become <c>&lt;folder&gt;</c> and <c>&lt;file&gt;.ext</c> (only the extension
/// stays), except well-known folders (Documents, AppData, Temp…) and the Windows and Program Files folders, which stay as they are;
/// a network path's server and share become <c>&lt;server&gt;</c> and <c>&lt;share&gt;</c>, another profile's name <c>&lt;user&gt;</c>;</item>
/// <item>a path without a drive (<c>Taxes\2026\return.pdf</c>, <c>COMPANY\name</c>) and a document name in plain text have no clear start, so
/// the words before them go too, back to a character no name can hold: lose the words, not the name;</item>
/// <item>the user name and the machine name, wherever they still appear as words, become <c>&lt;user&gt;</c> and <c>&lt;machine&gt;</c>.</item>
/// </list>
/// Running it again over its own output changes nothing.
/// </summary>
public sealed partial class CrashReportRedactor
{
    public const string ProfileToken = "%USERPROFILE%";
    public const string AppToken = "<app>";
    public const string UserToken = "<user>";
    public const string MachineToken = "<machine>";
    public const string FolderToken = "<folder>";
    public const string FileToken = "<file>";
    public const string NameToken = "<name>";
    public const string ServerToken = "<server>";
    public const string ShareToken = "<share>";

    // Folder names that say nothing about the user and help reading a report.
    private static readonly HashSet<string> KnownFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Desktop", "Documents", "Downloads", "Pictures", "Music", "Videos", "Favorites", "Links", "Contacts", "Searches",
        "Saved Games", "3D Objects", "OneDrive", "AppData", "Local", "LocalLow", "Roaming", "Temp", "Tmp", "Packages",
        "Microsoft", "Windows", "WindowsApps", "Recent", "Start Menu", "Programs", "Startup", "Explorer", "INetCache",
        "LocalState", "LocalCache", "Cache", "Logs",
        "Data", "CrashReports", "Outbox", "Users", "Public",
        "ProgramData", "Program Files", "Program Files (x86)", "System32", "SysWOW64",
    };

    // Profiles that belong to no one in particular.
    private static readonly HashSet<string> SharedProfiles = new(StringComparer.OrdinalIgnoreCase) { "Public", "Default", "Default User", "All Users" };

    private readonly (string Prefix, string Token)[] _prefixes;
    private readonly string[] _keptRoots;
    private readonly Regex? _user;
    private readonly Regex? _machine;

    /// <param name="userProfile">The profile folder (<c>C:\Users\name</c>).</param>
    /// <param name="userName">The Windows user name.</param>
    /// <param name="machineName">The PC's name.</param>
    /// <param name="appDirectory">The app's own folder (shown as <c>&lt;app&gt;</c>, its files as they are).</param>
    /// <param name="keptRoots">Folders whose paths stay whole (the Windows and Program Files folders).</param>
    public CrashReportRedactor(string? userProfile, string? userName, string? machineName, string? appDirectory = null, IEnumerable<string>? keptRoots = null)
    {
        var prefixes = new List<(string, string)>();
        AddPrefix(prefixes, appDirectory, AppToken);
        AddPrefix(prefixes, userProfile, ProfileToken);
        // The longest first: an app folder inside the profile is the app's, not the profile's.
        _prefixes = [.. prefixes.OrderByDescending(static p => p.Item1.Length)];
        _keptRoots = [.. (keptRoots ?? []).Where(static r => !string.IsNullOrWhiteSpace(r)).Select(static r => r.TrimEnd('\\', '/'))];
        // The profile folder can hold another name than the account ("anna" and "Anna Smith").
        var profile = userProfile?.Trim().TrimEnd('\\', '/');
        _user = WordPattern(userName, profile?[(profile.LastIndexOfAny(['\\', '/']) + 1)..]);
        _machine = WordPattern(machineName);
    }

    /// <summary>For this PC: its profile, user name and machine name; the Windows and Program Files folders stay whole.</summary>
    public static CrashReportRedactor ForThisPc(string? appDirectory) =>
        new(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), Environment.UserName, Environment.MachineName, appDirectory,
            [
                Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            ]);

    /// <summary>The text with every personal part replaced (null and empty stay as they are).</summary>
    [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull(nameof(text))]
    public string? Redact(string? text) => RedactBareFileNames(RedactNames(RedactNetwork(text)));

    /// <summary>
    /// <see cref="Redact"/> without the network details and secrets: for type and function names, versions and the like, where a
    /// number with dots or a word before a colon is neither.
    /// </summary>
    [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull(nameof(text))]
    public string? RedactNames(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return text;
        }

        var result = ReplacePrefixes(text);
        result = RedactPaths(result);
        result = RedactQuotedFileNames(result);
        // The PC name first: it may hold the user name ("ANNA-LAPTOP").
        if (_machine is not null)
        {
            result = _machine.Replace(result, MachineToken);
        }

        if (_user is not null)
        {
            result = _user.Replace(result, UserToken);
        }

        return RedactRelativePaths(result);
    }

    /// <summary>
    /// For the crash files kept on this PC: only the profile folder (<c>%USERPROFILE%</c>), the user name and the machine name are
    /// replaced; other paths stay readable.
    /// </summary>
    [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull(nameof(text))]
    public string? RedactIdentity(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return text;
        }

        var result = ReplacePrefixes(RedactNetwork(text));
        // A profile seen by another spelling (an 8.3 short name, another account).
        result = OtherProfile().Replace(result, m => SharedProfiles.Contains(m.Groups[2].Value) || IsPlaceholder(m.Groups[2].Value) ? m.Value : m.Groups[1].Value + UserToken);
        // The PC name first: it may hold the user name ("ANNA-LAPTOP").
        if (_machine is not null)
        {
            result = _machine.Replace(result, MachineToken);
        }

        if (_user is not null)
        {
            result = _user.Replace(result, UserToken);
        }

        return result;
    }

    [GeneratedRegex(@"(?<![\w%])([A-Za-z]:[\\/]+Users[\\/]+)([^\\/:*?""<>|\s',;]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex OtherProfile();

    public const string UrlToken = "<url>";
    public const string EmailToken = "<email>";
    public const string IpToken = "<ip>";
    public const string MacToken = "<mac>";
    public const string HostToken = "<host>";
    public const string SecretToken = "<secret>";
    public const string SidToken = "<sid>";

    /// <summary>
    /// Takes network details and secrets out of text (part of <see cref="Redact"/> and <see cref="RedactIdentity"/>): web addresses
    /// become <c>&lt;url&gt;</c>, e-mail addresses <c>&lt;email&gt;</c>, IP addresses <c>&lt;ip&gt;</c>, MAC addresses <c>&lt;mac&gt;</c>,
    /// Windows account numbers <c>&lt;sid&gt;</c>,
    /// local host names (<c>.local</c>, <c>.lan</c>, <c>.home</c>…) <c>&lt;host&gt;</c>, and the value after a password, token, key or
    /// bearer word <c>&lt;secret&gt;</c>. Version numbers (1.0.11.0, 10.0.26100.1) stay: an address starting below 10 only goes when it
    /// reads as one (a port after it, or <c>//</c> or <c>@</c> before it).
    /// </summary>
    [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull(nameof(text))]
    public static string? RedactNetwork(string? text)
    {
        if (string.IsNullOrEmpty(text)) return text;
        string result = AccountSid().Replace(text, SidToken);
        result = FileUrl().Replace(result, UrlToken);
        result = Url().Replace(result, UrlToken);
        result = Email().Replace(result, EmailToken);
        result = Bearer().Replace(result, "Bearer " + SecretToken);
        result = BasicAuthHeader().Replace(result, m => m.Groups["key"].Value + m.Groups["sep"].Value + m.Groups["q"].Value + "Basic " + SecretToken);
        result = Jwt().Replace(result, SecretToken);
        result = SecretValue().Replace(result, m => m.Groups["key"].Value + m.Groups["sep"].Value + m.Groups["q"].Value + SecretToken);
        result = HostAndPort().Replace(result, HostToken);
        result = Mac().Replace(result, MacToken);
        result = MappedIpv4().Replace(result, IpToken);
        result = Ipv6().Replace(result, m => m.Value.Contains("::", StringComparison.Ordinal) || m.Value.Count(static c => c == ':') >= 5 ? IpToken : m.Value);
        result = Ipv4().Replace(result, m =>
        {
            bool low = int.Parse(m.Groups["first"].Value, System.Globalization.CultureInfo.InvariantCulture) < 10;
            if (!low) return IpToken;
            int end = m.Index + m.Length;
            bool port = end + 1 < result.Length && result[end] == ':' && char.IsAsciiDigit(result[end + 1]);
            bool before = m.Index > 0 && (result[m.Index - 1] == '@' || (m.Index > 1 && result[m.Index - 1] == '/' && result[m.Index - 2] == '/'));
            return port || before ? IpToken : m.Value;
        });
        return LocalHost().Replace(result, HostToken);
    }

    // An account of a person or a PC. The short ones, such as S-1-5-18, are the same on every PC and stay.
    [GeneratedRegex(@"\bS-1-\d+(?:-\d+){3,}", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AccountSid();

    // A file on a server ("file://nas/...", "//nas/..."): its names can hold spaces, so the rest of the line goes. One on a drive is a path.
    [GeneratedRegex(@"(?:(?<![\w+.-])file://(?!/*[A-Za-z]:|/*%USERPROFILE%|/*<)|(?<![\w+.-])(?:smb|s?ftps?|nfs|afp|davs?)://|(?<![\w:/\\>%])//(?=[\p{L}\p{N}]))(?:[^\r\n'""<>|]|(?<=\w)'(?=\w))+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex FileUrl();

    // Any address with a scheme, except the app's own parts and pages.
    [GeneratedRegex(@"(?<![\w+.-])(?!(?:ms-[a-z-]+|pack|file)://)[A-Za-z][A-Za-z0-9+.-]+://[^\s'""<>)\]]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Url();

    // "No such host is known. (homeassistant:8123)"
    [GeneratedRegex(@"(?<=\()(?=[^():]*\p{L})[\w.-]+(?=:[0-9]{1,5}\))", RegexOptions.CultureInvariant)]
    private static partial Regex HostAndPort();

    [GeneratedRegex(@"(?<![\w:.])(?:[0-9A-Fa-f]{0,4}:){2,7}(?:[0-9]{1,3}\.){3}[0-9]{1,3}(?![\w:]|\.\w)", RegexOptions.CultureInvariant)]
    private static partial Regex MappedIpv4();

    [GeneratedRegex(@"[\w.%+-]+@(?:[\w-]+\.)*[\w-]{2,}", RegexOptions.CultureInvariant)]
    private static partial Regex Email();

    [GeneratedRegex(@"\bBearer\s+(?!<secret>)[A-Za-z0-9._~+/=-]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Bearer();

    [GeneratedRegex(@"(?<key>\b(?:authorization|proxy-authorization)\b)(?<sep>""?\s*[:=]\s*)(?<q>""?)basic\s+(?!<secret>)[^\s""',;&<>}\]]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BasicAuthHeader();

    [GeneratedRegex(@"\beyJ[A-Za-z0-9_-]{5,}\.[A-Za-z0-9_-]{5,}\.[A-Za-z0-9_-]+", RegexOptions.CultureInvariant)]
    private static partial Regex Jwt();

    [GeneratedRegex(@"(?<key>\b(?:password|passwd|pwd|passphrase|secret|client[_-]?secret|token|access[_-]?token|refresh[_-]?token|api[_-]?key|apikey|auth[_-]?key|authorization|cookie|session[_-]?id|pin|cloud[_-]?password)\b)(?<sep>""?\s*[:=]\s*)(?<q>""?)(?!<secret>)[^\s""',;&<>}\]]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SecretValue();

    [GeneratedRegex(@"\b[0-9A-Fa-f]{2}([:-])(?:[0-9A-Fa-f]{2}\1){4}[0-9A-Fa-f]{2}\b", RegexOptions.CultureInvariant)]
    private static partial Regex Mac();

    [GeneratedRegex(@"(?<![\w:.])(?:[0-9A-Fa-f]{0,4}:){2,7}[0-9A-Fa-f]{0,4}(?:%\w+)?(?![\w:]|\.\w)", RegexOptions.CultureInvariant)]
    private static partial Regex Ipv6();

    [GeneratedRegex(@"(?<![\w.]|[Vv]ersion[= ])(?<first>25[0-5]|2[0-4][0-9]|1?[0-9]?[0-9])(?:\.(?:25[0-5]|2[0-4][0-9]|1?[0-9]?[0-9])){3}(?![\w.]*[0-9])", RegexOptions.CultureInvariant)]
    private static partial Regex Ipv4();

    [GeneratedRegex(@"\b[A-Za-z0-9](?:[A-Za-z0-9-]{0,62})(?:\.[A-Za-z0-9-]+)*\.(?:local|lan|home|internal|localdomain|home\.arpa|fritz\.box|duckdns\.org|nabu\.casa|ui\.nabu\.casa)\b", RegexOptions.CultureInvariant)]
    private static partial Regex LocalHost();

    private static void AddPrefix(List<(string, string)> prefixes, string? folder, string token)
    {
        if (string.IsNullOrWhiteSpace(folder))
        {
            return;
        }

        var trimmed = folder.Trim().TrimEnd('\\', '/');
        // A drive root ("C:") would swallow every path on the drive.
        if (trimmed.Length < 4)
        {
            return;
        }

        // As written, with forward slashes (file: URIs) and with doubled backslashes (JSON text).
        var plain = trimmed.Replace('/', '\\');
        foreach (var form in new[] { plain, plain.Replace('\\', '/'), plain.Replace("\\", "\\\\", StringComparison.Ordinal) }.Distinct(StringComparer.Ordinal))
        {
            prefixes.Add((form, token));
        }
    }

    private static Regex? WordPattern(params string?[] words)
    {
        var names = words.Select(static w => w?.Trim() ?? string.Empty).Where(static w => w.Length >= 2 && !SharedProfiles.Contains(w))
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderByDescending(static w => w.Length).Select(Regex.Escape).ToList();
        // A whole word only, and never inside our own placeholders (<user>, %USERPROFILE%).
        return names.Count == 0 ? null : new Regex(@"(?<![\w<%])(?:" + string.Join('|', names) + @")(?![\w>%])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
    }

    private string ReplacePrefixes(string text)
    {
        foreach (var (prefix, token) in _prefixes)
        {
            StringBuilder? builder = null;
            var copied = 0;
            var search = 0;
            int index;
            while (search < text.Length && (index = text.IndexOf(prefix, search, StringComparison.OrdinalIgnoreCase)) >= 0)
            {
                var end = index + prefix.Length;
                // C:\Users\ann is not C:\Users\anna (nor C:\Users\ann.old).
                var bounded = end >= text.Length || !ContinuesName(text, end);
                var startsFresh = index == 0 || !IsNameChar(text[index - 1]);
                if (bounded && startsFresh)
                {
                    builder ??= new StringBuilder(text.Length);
                    builder.Append(text, copied, index - copied).Append(token);
                    copied = end;
                    search = end;
                }
                else
                {
                    search = index + 1;
                }
            }

            if (builder is not null)
            {
                builder.Append(text, copied, text.Length - copied);
                text = builder.ToString();
            }
        }

        return text;
    }

    private static bool IsNameChar(char c) => char.IsLetterOrDigit(c) || c is '_' or '-' or '~';

    private static bool ContinuesName(string text, int at) =>
        IsNameChar(text[at]) || (text[at] == '.' && at + 1 < text.Length && IsNameChar(text[at + 1]));

    private static bool IsSeparator(char c) => c is '\\' or '/';

    // An apostrophe between two letters or digits ("Bob's review.docx") is part of a name; one that closes a quote ("...docx' is") is not.
    private static bool IsNameApostrophe(string text, int p) =>
        text[p] == '\'' && p > 0 && p + 1 < text.Length && char.IsLetterOrDigit(text[p - 1]) && char.IsLetterOrDigit(text[p + 1]);

    // Characters no path name holds (or that end one in running text).
    private static bool IsTerminator(char c) => c is ':' or '*' or '?' or '"' or '<' or '>' or '|' or '\r' or '\n' or '\t' or '\'' or '\0';

    private string RedactPaths(string text)
    {
        StringBuilder? builder = null;
        var copied = 0;
        var i = 0;
        while (i < text.Length)
        {
            if (KeptLength(text, i) is > 0 and var kept)
            {
                i += kept;
                continue;
            }

            if (TryRoot(text, i, out var rootLength, out var kind))
            {
                var end = ScanPath(text, i + rootLength, out var segments);
                var original = text[i..end];
                var redacted = RedactOne(text.Substring(i, rootLength), kind, segments, original);
                if (!string.Equals(redacted, original, StringComparison.Ordinal))
                {
                    builder ??= new StringBuilder(text.Length);
                    builder.Append(text, copied, i - copied).Append(redacted);
                    copied = end;
                }

                i = Math.Max(end, i + 1);
                continue;
            }

            i++;
        }

        if (builder is null)
        {
            return text;
        }

        builder.Append(text, copied, text.Length - copied);
        return builder.ToString();
    }

    private enum RootKind
    {
        Profile,
        Drive,
        Unc,
        Relative,
    }

    private static bool TryRoot(string text, int i, out int length, out RootKind kind)
    {
        length = 0;
        kind = RootKind.Drive;
        var previous = i > 0 ? text[i - 1] : ' ';
        if (text.AsSpan(i).StartsWith(ProfileToken, StringComparison.Ordinal))
        {
            length = ProfileToken.Length;
            kind = RootKind.Profile;
            return i + length < text.Length && IsSeparator(text[i + length]);
        }

        if (char.IsAsciiLetter(text[i]) && i + 2 < text.Length && text[i + 1] == ':' && IsSeparator(text[i + 2])
            && !char.IsLetterOrDigit(previous) && previous is not '%' and not '_')
        {
            length = 2;
            kind = RootKind.Drive;
            return true;
        }

        if (text[i] == '\\' && i + 2 < text.Length && text[i + 1] == '\\' && char.IsLetterOrDigit(text[i + 2]) && !IsSeparator(previous) && !char.IsLetterOrDigit(previous) && previous != ':')
        {
            length = 0;
            kind = RootKind.Unc;
            return true;
        }

        return false;
    }

    // Reads separators and names from start; the last name ends at its extension or the first space. Returns the end.
    private static int ScanPath(string text, int start, out List<(string Separator, string Name)> segments)
    {
        segments = [];
        var p = start;
        while (p < text.Length)
        {
            var separatorStart = p;
            while (p < text.Length && IsSeparator(text[p]))
            {
                p++;
            }

            if (p == separatorStart)
            {
                break;
            }

            var separator = text[separatorStart..p];
            var nameStart = p;
            while (p < text.Length && !IsSeparator(text[p]) && (!IsTerminator(text[p]) || IsNameApostrophe(text, p)))
            {
                p++;
            }

            if (p < text.Length && IsSeparator(text[p]))
            {
                segments.Add((separator, text[nameStart..p]));
                continue;
            }

            var name = text[nameStart..p];
            // A drive letter that starts the next path ("setup to E:\Backup") is not part of this name.
            if (p + 1 < text.Length && text[p] == ':' && IsSeparator(text[p + 1]) && name.Length >= 2 && name[^1] != ' ' && name[^2] == ' ' && char.IsAsciiLetter(name[^1]))
            {
                name = name[..^2];
                p -= 2;
            }

            var cut = LastNameLength(name);
            segments.Add((separator, name[..cut]));
            p = nameStart + cut;
            break;
        }

        return p;
    }

    // Before a space only a known file ending ends a name ("My File.txt because it moved" -> "My File.txt"). If another known ending follows
    // later in the text, or there is no known ending, where the name stops is uncertain: the whole tail is the name (lose the words, not the name).
    private static int LastNameLength(string name)
    {
        var first = KnownEndingInText().Match(name);
        var cut = name.Length;
        if (first.Success)
        {
            var end = first.Index + first.Length;
            cut = KnownEndingInText().IsMatch(name.AsSpan(end).ToString()) ? name.Length : end;
        }

        while (cut > 0 && name[cut - 1] is '.' or ',' or ';')
        {
            cut--;
        }

        return cut;
    }

    // A file name in quotes with no path before it ('Bob's review.docx', "Plain review.docx"): the name goes, the extension stays. The
    // closing quote is the one that is not followed by a letter or digit, so an apostrophe inside the name does not end it. Only
    // common document, picture, audio, video, archive and data extensions count, so a quoted type or module name ('Foo.Bar') is left alone.
    private string RedactQuotedFileNames(string text) =>
        QuotedFileName().Replace(text, static m =>
        {
            var name = m.Groups["name"].Value;
            return name.IndexOfAny(['\\', '/', '<', '>']) >= 0 || IsProgramPart(name, m.Groups["ext"].Value) || OwnFiles.Contains(name + "." + m.Groups["ext"].Value)
                ? m.Value
                : m.Groups["q"].Value + FileToken + "." + m.Groups["ext"].Value + m.Groups["q"].Value;
        });

    [GeneratedRegex(@"(?<![\p{L}\p{N}])(?<q>['""])(?<name>[^\r\n]+?)\.(?<ext>(?:docx?|xlsx?|xlsm|pptx?|pdf|txt|rtf|csv|tsv|json|xml|md|odt|ods|odp|png|jpe?g|gif|bmp|webp|svg|heic|tiff?|ico|mp3|wav|flac|m4a|ogg|mp4|mkv|avi|mov|wmv|zip|rar|7z|tar|gz|log|ini|cfg|conf|yaml|yml|db|sqlite|bak|tmp|dat|exe|msi|bat|cmd|ps1|lnk|url|pow)(?![\p{L}\p{N}]))\k<q>(?![\p{L}\p{N}])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex QuotedFileName();

    [GeneratedRegex(@"\.(?:docx?|xlsx?|xlsm|pptx?|pdf|txt|rtf|csv|tsv|json|xml|md|odt|ods|odp|png|jpe?g|gif|bmp|webp|svg|heic|tiff?|ico|mp3|wav|flac|m4a|ogg|mp4|mkv|avi|mov|wmv|zip|rar|7z|tar|gz|log|ini|cfg|conf|yaml|yml|db|sqlite|bak|tmp|exe|dll|msi|bat|cmd|ps1|lnk|url|pow|cs|xaml|vb|fs|js|ts|py|java|kt|h|hpp|c|cpp|resw|resx|config|sln|csproj|props|targets|dmp|etl|msix|appx|pdb)(?=$|[\s,;)\]]|\.(?:\s|$))", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex KnownEndingInText();

    // The start of the words a name without a clear start can hold: back to a character no name holds.
    private static int NameStart(string text, int from, int end)
    {
        var start = end;
        // No name is longer than this.
        from = Math.Max(from, end - 300);
        while (start > from)
        {
            // The user's own name can be a part of it: "Eva and <user> list.pdf".
            var known = text.AsSpan(from, start - from);
            var step = known.EndsWith(UserToken, StringComparison.Ordinal) ? UserToken.Length : known.EndsWith(MachineToken, StringComparison.Ordinal) ? MachineToken.Length : 1;
            if (step == 1 && IsTerminator(text[start - 1]) && !IsNameApostrophe(text, start - 1))
            {
                break;
            }

            start -= step;
        }

        while (start < end && !char.IsLetterOrDigit(text[start]) && text[start] is not ('<' or '_' or '%' or '~' or '$' or '#' or '\\'))
        {
            start++;
        }

        return start;
    }

    // Registry keys and system name spaces: they name no file of the user, and they help reading a report.
    [GeneratedRegex(@"^(?:HK[A-Z_]+|SOFTWARE|SYSTEM|ROOT)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SystemRoot();

    // Every backslash that is not part of a path with a drive, a profile or a server: a relative path, or a domain and a user.
    private string RedactRelativePaths(string text)
    {
        if (!text.Contains('\\'))
        {
            return text;
        }

        var builder = new StringBuilder(text.Length);
        var copied = 0;
        var i = 0;
        while (i < text.Length)
        {
            // Done by RedactPaths before.
            var kept = KeptLength(text, i);
            if (TryRoot(text, i, out var rootLength, out _) || kept > 0)
            {
                i = kept > 0 ? i + kept : Math.Max(ScanPath(text, i + rootLength, out _), i + 1);
                builder.Append(text, copied, i - copied);
                copied = i;
                continue;
            }

            if (text[i] != '\\')
            {
                i++;
                continue;
            }

            var next = i;
            while (next < text.Length && IsSeparator(text[next]))
            {
                next++;
            }

            var wordStart = i;
            while (wordStart > copied && !char.IsWhiteSpace(text[wordStart - 1]) && !IsTerminator(text[wordStart - 1]))
            {
                wordStart--;
            }

            var inApp = text.AsSpan(0, i).EndsWith(AppToken, StringComparison.Ordinal);
            var whole = next;
            if (inApp || SystemRoot().IsMatch(text.AsSpan(wordStart, i - wordStart)))
            {
                while (whole < text.Length && ((!char.IsWhiteSpace(text[whole]) && !IsTerminator(text[whole])) || (!inApp && text.AsSpan(whole).StartsWith(@" NT\"))))
                {
                    whole++;
                }
            }

            // "<app>\..\.." is somewhere else.
            if (whole > next && !text.AsSpan(i, whole - i).Contains("..", StringComparison.Ordinal))
            {
                next = whole;
                builder.Append(text, copied, next - copied);
                copied = i = next;
                continue;
            }

            if (next == text.Length || char.IsWhiteSpace(text[next]) || IsTerminator(text[next]) || TryRoot(text, next, out _, out _))
            {
                // "Clients\" alone, or a placeholder behind it: only what stands before it can be a name.
                var alone = NameStart(text, copied, i);
                if (alone < i && wordStart < i)
                {
                    builder.Append(text, copied, alone - copied).Append(FolderToken);
                    copied = i;
                }

                i = next;
                continue;
            }

            var start = NameStart(text, copied, i);
            // C:\Users\<user>\Desktop: a part that is done already.
            if (text.AsSpan(start, i - start) is UserToken or MachineToken)
            {
                start = i;
            }

            var end = ScanPath(text, i, out var segments);
            builder.Append(text, copied, start - copied).Append(RedactOne(start < i ? FolderToken : string.Empty, RootKind.Relative, segments, string.Empty));
            copied = i = Math.Max(end, next);
        }

        return builder.Append(text, copied, text.Length - copied).ToString();
    }

    // Files every copy of the app has.
    private static readonly HashSet<string> OwnFiles = new(StringComparer.OrdinalIgnoreCase) { "settings.json", "appsettings.json" };

    // "Could not save settings.json", but not "Eva settings.json": only behind a word that asks for a file, or alone.
    private static bool StandsAlone(ReadOnlySpan<char> before)
    {
        before = before.TrimEnd();
        return before.IsEmpty || FileWords.Contains(before[(before.LastIndexOfAny(' ', '\t') + 1)..].ToString());
    }

    private static readonly HashSet<string> FileWords = new(StringComparer.OrdinalIgnoreCase)
        { "save", "read", "load", "open", "write", "find", "parse", "replace", "delete", "move", "copy", "file", "of", "in", "from", "to" };

    private static readonly string[] CodeRoots = ["System.", "Microsoft.", "Windows.", "WinRT.", "Sentry.", "Newtonsoft."];

    // "Newtonsoft.Json" is a part of the program, not a file.
    private static bool IsProgramPart(string name, string ending) =>
        char.IsAsciiLetterUpper(ending[0]) && !name.Contains(' ') && CodeRoots.Any(root => (name + ".").StartsWith(root, StringComparison.Ordinal));

    // A document name in plain text, without quotes or a folder ("Could not open Anna Smith.pdf"). Where it starts can't be told.
    [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull(nameof(text))]
    private static string? RedactBareFileNames(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return text;
        }

        StringBuilder? builder = null;
        var copied = 0;
        foreach (Match m in DocumentEnding().Matches(text))
        {
            var start = NameStart(text, copied, m.Index);
            // Behind a backslash it is part of a path that stays as it is, up to the first space.
            var slash = text.LastIndexOf('\\', m.Index, m.Index - start + 1);
            if (slash >= start)
            {
                while (slash < m.Index && !char.IsWhiteSpace(text[slash]))
                {
                    slash++;
                }

                start = slash;
                while (start < m.Index && char.IsWhiteSpace(text[start]))
                {
                    start++;
                }
            }

            var name = text.AsSpan(start, m.Index - start);
            // "/_/" starts a path of the build.
            if (name.IsEmpty || name.Contains("/_/", StringComparison.Ordinal))
            {
                continue;
            }

            var wordStart = name.LastIndexOfAny(' ', '\t') + 1;
            var word = name[wordStart..].TrimStart("([{").ToString();
            if (IsProgramPart(word, m.Value[1..]) || (OwnFiles.Contains(word + m.Value) && StandsAlone(name[..wordStart])))
            {
                continue;
            }

            builder ??= new StringBuilder(text.Length);
            builder.Append(text, copied, start - copied).Append(FileToken).Append(m.Value);
            copied = m.Index + m.Length;
        }

        text = builder is null ? text : builder.Append(text, copied, text.Length - copied).ToString();
        return ShortName().Replace(text, NameToken);
    }

    [GeneratedRegex(@"\.(?:docx?|docm|xlsx?|xlsm|pptx?|pdf|txt|rtf|csv|tsv|json|xml|html?|md|odt|ods|odp|png|jpe?g|gif|bmp|webp|svg|heic|tiff?|ico|mp3|wav|flac|m4a|ogg|mp4|mkv|avi|mov|wmv|zip|rar|7z|tar|gz|log|ini|cfg|conf|ya?ml|db|sqlite|bak|tmp|dat|lnk|url|pow|eml|msg|pst|ics|vcf)(?![\p{L}\p{N}_])(?!\.[\p{L}\p{N}])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DocumentEnding();

    // The short form Windows gives a long name: "ANNASM~1".
    [GeneratedRegex(@"(?<![\w\\/~])[\w$]{1,8}~[0-9]{1,6}(?![\w~])", RegexOptions.CultureInvariant)]
    private static partial Regex ShortName();

    private string RedactOne(string root, RootKind kind, List<(string Separator, string Name)> segments, string original)
    {
        if (kind == RootKind.Drive && IsKept(original))
        {
            return original;
        }

        var builder = new StringBuilder(original.Length).Append(root);
        for (var index = 0; index < segments.Count; index++)
        {
            var (separator, name) = segments[index];
            builder.Append(separator);
            var last = index == segments.Count - 1;
            if (kind == RootKind.Unc && index < 2)
            {
                builder.Append(name.Length == 0 ? name : index == 0 ? ServerToken : ShareToken);
                continue;
            }

            // X:\Users\<someone>: a profile seen by another name (8.3 short name, another account).
            if (kind is RootKind.Drive or RootKind.Relative && index == 1 && segments[0].Name.Equals("Users", StringComparison.OrdinalIgnoreCase))
            {
                builder.Append(name.Length == 0 || SharedProfiles.Contains(name) || IsPlaceholder(name) ? name : UserToken);
                continue;
            }

            builder.Append(RedactName(name, last));
        }

        return builder.ToString();
    }

    private static readonly string[] KeptSpacedFolders =
        ["Common Files", "Microsoft Office", "NVIDIA Corporation", "Windows NT", "Windows Defender", "Internet Explorer", "Windows Kits", "Reference Assemblies"];

    private bool IsKept(string path) => _keptRoots.Any(root => path.Equals(root, StringComparison.OrdinalIgnoreCase));

    // The length of a path in a kept folder that starts here (0 = none). It ends at the first space, comma or semicolon. What follows is text like any other.
    private int KeptLength(string text, int i)
    {
        if (i > 0 && (char.IsLetterOrDigit(text[i - 1]) || text[i - 1] is '%' or '_'))
        {
            return 0;
        }

        foreach (var root in _keptRoots)
        {
            var p = i + root.Length;
            if (p >= text.Length || !IsSeparator(text[p]) || string.Compare(text, i, root, 0, root.Length, StringComparison.OrdinalIgnoreCase) != 0)
            {
                continue;
            }

            while (p < text.Length && IsSeparator(text[p]))
            {
                while (p < text.Length && IsSeparator(text[p]))
                {
                    p++;
                }

                var name = p;
                while (p < text.Length && !IsSeparator(text[p]) && !IsTerminator(text[p]) && !char.IsWhiteSpace(text[p]) && text[p] is not (',' or ';'))
                {
                    p++;
                }

                // Only these folders have a space in their name; elsewhere a space ends the path.
                if (p < text.Length && text[p] == ' ' && KeptSpacedFolders.FirstOrDefault(f => string.Compare(text, name, f, 0, f.Length, StringComparison.OrdinalIgnoreCase) == 0
                        && name + f.Length < text.Length && IsSeparator(text[name + f.Length])) is { } folder)
                {
                    p = name + folder.Length;
                }
            }

            // "C:\Program Files\App\..\..\Users\..." is somewhere else.
            return text.AsSpan(i, p - i).Contains("..", StringComparison.Ordinal) ? 0 : p - i;
        }

        return 0;
    }

    private static bool IsPlaceholder(string name) => name.Length > 2 && name[0] == '<' && name[^1] == '>';

    private static string RedactName(string name, bool last)
    {
        if (name.Length == 0 || IsPlaceholder(name) || KnownFolders.Contains(name))
        {
            return name;
        }

        // "OneDrive - Contoso" names the employer.
        if (name.StartsWith("OneDrive", StringComparison.OrdinalIgnoreCase) && (name.Length == 8 || name[8] is ' ' or '-'))
        {
            return "OneDrive";
        }

        if (!last)
        {
            return FolderToken;
        }

        var dot = name.LastIndexOf('.');
        if (dot >= 0 && dot < name.Length - 1 && KnownEndingInText().Match(name[dot..]) is { Success: true, Index: 0 } ending && ending.Length == name.Length - dot)
        {
            return FileToken + name[dot..];
        }

        return NameToken;
    }
}
