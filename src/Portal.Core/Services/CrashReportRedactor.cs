using System.Text;
using System.Text.RegularExpressions;

namespace Portal.Core.Services;

/// <summary>
/// Takes the personal parts out of crash-report and breadcrumb text before it leaves the PC. The user profile folder becomes
/// <c>%USERPROFILE%</c>, the app's own folder <c>&lt;app&gt;</c>; in every other path, folder and file names become
/// <c>&lt;folder&gt;</c> and <c>&lt;file&gt;.ext</c> (the Windows and Program Files folders stay whole); a network path's server
/// and share become <c>&lt;server&gt;</c> and <c>&lt;share&gt;</c>; the user name and the PC name become <c>&lt;user&gt;</c> and
/// <c>&lt;machine&gt;</c> wherever they still appear as words. Running it again over its own output changes nothing.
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

    private const string DocumentExtensions =
        "pdf|docx?|xlsx?|pptx?|txt|rtf|csv|odt|ods|jpe?g|png|gif|bmp|heic|tiff?|webp|svg|mp3|mp4|mkv|avi|mov|wav|flac|zip|7z|rar|log|bak|tmp";

    private static readonly Regex BareFileName = new(
        @"(?<![\w<%\\/.\-])[\w\-]+(?:\.[\w\-]+)*\.(?<ext>" + DocumentExtensions + @")(?![\w])",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    private readonly (string Prefix, string Token)[] _prefixes;
    private readonly string[] _keptRoots;
    private readonly Regex? _user;
    private readonly Regex? _machine;

    public CrashReportRedactor(string? userProfile, string? userName, string? machineName, string? appDirectory = null, IEnumerable<string>? keptRoots = null)
    {
        var prefixes = new List<(string, string)>();
        AddPrefix(prefixes, appDirectory, AppToken);
        AddPrefix(prefixes, userProfile, ProfileToken);
        _prefixes = [.. prefixes.OrderByDescending(static p => p.Item1.Length)];
        _keptRoots = [.. (keptRoots ?? []).Where(static r => !string.IsNullOrWhiteSpace(r)).Select(static r => r.TrimEnd('\\', '/'))];
        _user = WordPattern(userName);
        _machine = WordPattern(machineName);
    }

    public static CrashReportRedactor ForThisPc(string? appDirectory) =>
        new(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), Environment.UserName, Environment.MachineName, appDirectory,
            [
                Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            ]);

    /// <summary>The text with every personal part replaced (null and empty stay as they are).</summary>
    public string? Redact(string? text)
    {
        if (string.IsNullOrEmpty(text)) return text;

        string result = ReplacePrefixes(text);
        result = RedactPaths(result);
        result = RedactQuotedFileNames(result);
        result = BareFileName.Replace(result, m => FileToken + "." + m.Groups["ext"].Value);
        // The machine name first: it may hold the user name ("JDOE-LAPTOP").
        if (_machine is not null) result = _machine.Replace(result, MachineToken);
        if (_user is not null) result = _user.Replace(result, UserToken);
        return result;
    }

    private static void AddPrefix(List<(string, string)> prefixes, string? folder, string token)
    {
        if (string.IsNullOrWhiteSpace(folder)) return;
        string trimmed = folder.Trim().TrimEnd('\\', '/');
        // A drive root ("C:") would swallow every path on the drive.
        if (trimmed.Length < 4) return;

        string plain = trimmed.Replace('/', '\\');
        foreach (string form in new[] { plain, plain.Replace('\\', '/'), plain.Replace("\\", "\\\\", StringComparison.Ordinal) }.Distinct(StringComparer.Ordinal))
            prefixes.Add((form, token));
    }

    private static Regex? WordPattern(string? word)
    {
        string? trimmed = word?.Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed.Length < 2) return null;
        // A whole word only, and never inside our own placeholders.
        return new Regex(@"(?<![\w<%])" + Regex.Escape(trimmed) + @"(?![\w>%])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    private string ReplacePrefixes(string text)
    {
        foreach ((string prefix, string token) in _prefixes)
        {
            StringBuilder? builder = null;
            int copied = 0, search = 0, index;
            while (search < text.Length && (index = text.IndexOf(prefix, search, StringComparison.OrdinalIgnoreCase)) >= 0)
            {
                int end = index + prefix.Length;
                // C:\Users\ann is not C:\Users\anna (nor C:\Users\ann.old).
                bool bounded = end >= text.Length || !ContinuesName(text, end);
                bool startsFresh = index == 0 || !IsNameChar(text[index - 1]);
                if (bounded && startsFresh)
                {
                    builder ??= new StringBuilder(text.Length);
                    builder.Append(text, copied, index - copied).Append(token);
                    copied = search = end;
                }
                else search = index + 1;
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

    // An apostrophe between two letters or digits ("Bob's review.docx", "Bob’s review.docx") is part of a name; one that closes a quote is not.
    private static bool IsNameApostrophe(string text, int p) =>
        text[p] is '\'' or '\u2019' && p > 0 && p + 1 < text.Length && char.IsLetterOrDigit(text[p - 1]) && char.IsLetterOrDigit(text[p + 1]);

    // Characters no path name holds (or that end one in running text).
    private static bool IsTerminator(char c) => c is ':' or '*' or '?' or '"' or '<' or '>' or '|' or '\r' or '\n' or '\t' or '\'' or '\0';

    private string RedactPaths(string text)
    {
        StringBuilder? builder = null;
        int copied = 0;
        int i = 0;
        while (i < text.Length)
        {
            if (TryRoot(text, i, out int rootLength, out RootKind kind))
            {
                int end = ScanPath(text, i + rootLength, out List<(string Separator, string Name)> segments);
                string original = text[i..end];
                string redacted = RedactOne(text.Substring(i, rootLength), kind, segments, original);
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

        if (builder is null) return text;
        builder.Append(text, copied, text.Length - copied);
        return builder.ToString();
    }

    private enum RootKind
    {
        Profile,
        Drive,
        Unc,
    }

    private static bool TryRoot(string text, int i, out int length, out RootKind kind)
    {
        length = 0;
        kind = RootKind.Drive;
        char previous = i > 0 ? text[i - 1] : ' ';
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

        if (text[i] == '\\' && i + 2 < text.Length && text[i + 1] == '\\' && char.IsLetterOrDigit(text[i + 2])
            && !IsSeparator(previous) && !char.IsLetterOrDigit(previous) && previous != ':')
        {
            length = 0;
            kind = RootKind.Unc;
            return true;
        }

        return false;
    }

    private static int ScanPath(string text, int start, out List<(string Separator, string Name)> segments)
    {
        segments = [];
        int p = start;
        while (p < text.Length)
        {
            int separatorStart = p;
            while (p < text.Length && IsSeparator(text[p])) p++;
            if (p == separatorStart) break;

            string separator = text[separatorStart..p];
            int nameStart = p;
            while (p < text.Length && !IsSeparator(text[p]) && (!IsTerminator(text[p]) || IsNameApostrophe(text, p)))
                p++;

            if (p < text.Length && IsSeparator(text[p]))
            {
                segments.Add((separator, text[nameStart..p]));
                continue;
            }

            string name = text[nameStart..p];
            // A drive letter that starts the next path ("setup to E:\Backup") is not part of this name.
            if (p + 1 < text.Length && text[p] == ':' && IsSeparator(text[p + 1]) && name.Length >= 2 && name[^1] != ' ' && name[^2] == ' ' && char.IsAsciiLetter(name[^1]))
            {
                name = name[..^2];
                p -= 2;
            }

            int cut = LastNameLength(name);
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
        Match first = KnownEndingInText().Match(name);
        int cut = name.Length;
        if (first.Success)
        {
            int end = first.Index + first.Length;
            cut = KnownEndingInText().IsMatch(name.AsSpan(end).ToString()) ? name.Length : end;
        }

        while (cut > 0 && name[cut - 1] is '.' or ',' or ';') cut--;
        return cut;
    }

    private string RedactQuotedFileNames(string text) =>
        QuotedFileName().Replace(text, static m =>
        {
            string name = m.Groups["name"].Value;
            return name.IndexOfAny(['\\', '/', '<', '>']) >= 0
                ? m.Value
                : m.Groups["q"].Value + FileToken + "." + m.Groups["ext"].Value + m.Groups["q"].Value;
        });

    [GeneratedRegex(@"(?<![\p{L}\p{N}])(?<q>['""])(?<name>(?:[^'""\r\n\\/<>|]|(?<=[\p{L}\p{N}])['\u2019](?=[\p{L}\p{N}]))+?)\.(?<ext>(?:docx?|xlsx?|xlsm|pptx?|pdf|txt|rtf|csv|tsv|json|xml|md|odt|ods|odp|png|jpe?g|gif|bmp|webp|svg|heic|tiff?|ico|mp3|wav|flac|m4a|ogg|mp4|mkv|avi|mov|wmv|zip|rar|7z|tar|gz|log|ini|cfg|conf|yaml|yml|db|sqlite|bak|tmp|exe|dll|msi|bat|cmd|ps1|lnk|url|pow)(?![\p{L}\p{N}]))\k<q>(?![\p{L}\p{N}])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex QuotedFileName();

    [GeneratedRegex(@"\.(?:docx?|xlsx?|xlsm|pptx?|pdf|txt|rtf|csv|tsv|json|xml|md|odt|ods|odp|png|jpe?g|gif|bmp|webp|svg|heic|tiff?|ico|mp3|wav|flac|m4a|ogg|mp4|mkv|avi|mov|wmv|zip|rar|7z|tar|gz|log|ini|cfg|conf|yaml|yml|db|sqlite|bak|tmp|exe|dll|msi|bat|cmd|ps1|lnk|url|pow|cs|xaml|vb|fs|js|ts|py|java|kt|h|hpp|c|cpp|resw|resx|config|sln|csproj|props|targets|dmp|etl|msix|appx|pdb)(?=$|[\s,;)\]]|\.(?:\s|$))", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex KnownEndingInText();

    private string RedactOne(string root, RootKind kind, List<(string Separator, string Name)> segments, string original)
    {
        if (kind == RootKind.Drive && IsKept(original)) return original;

        var builder = new StringBuilder(original.Length).Append(root);
        for (int index = 0; index < segments.Count; index++)
        {
            (string separator, string name) = segments[index];
            builder.Append(separator);
            bool last = index == segments.Count - 1;
            if (kind == RootKind.Unc && index < 2)
            {
                builder.Append(name.Length == 0 || IsPlaceholder(name) ? name : index == 0 ? ServerToken : ShareToken);
                continue;
            }

            if (kind == RootKind.Drive && index == 1 && segments[0].Name.Equals("Users", StringComparison.OrdinalIgnoreCase))
            {
                builder.Append(name.Length == 0 || IsPlaceholder(name) || IsSharedProfile(name) ? name : UserToken);
                continue;
            }

            if (kind == RootKind.Drive && index == 0 && !last && name.Equals("Users", StringComparison.OrdinalIgnoreCase))
            {
                builder.Append(name);
                continue;
            }

            builder.Append(RedactName(name, last));
        }

        return builder.ToString();
    }

    private static bool IsSharedProfile(string name) =>
        name.Equals("Public", StringComparison.OrdinalIgnoreCase) || name.Equals("Default", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("Default User", StringComparison.OrdinalIgnoreCase) || name.Equals("All Users", StringComparison.OrdinalIgnoreCase);

    private bool IsKept(string path)
    {
        foreach (string root in _keptRoots)
            if (path.StartsWith(root, StringComparison.OrdinalIgnoreCase) && (path.Length == root.Length || IsSeparator(path[root.Length])))
                return true;
        return false;
    }

    private static bool IsPlaceholder(string name) => name.Length > 2 && name[0] == '<' && name[^1] == '>';

    private static string RedactName(string name, bool last)
    {
        if (name.Length == 0 || IsPlaceholder(name)) return name;
        if (!last) return FolderToken;
        int dot = name.LastIndexOf('.');
        if (dot >= 0 && dot < name.Length - 1 && KnownEndingInText().Match(name[dot..]) is { Success: true, Index: 0 } ending && ending.Length == name.Length - dot)
            return FileToken + name[dot..];
        return NameToken;
    }
}
