// Release build rules: which spellings of our folders the generated sources hold (they must all be in PathMap),
// and which output files must not ship.
// Compiled by MSBuild as inline tasks and linked into the unit tests (which define BCP_UNIT_TEST).
// Plain file parsing, so that it needs no extra assembly under either MSBuild.
#pragma warning disable
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

public static class ReleaseFileRules
{
    private const int EmbeddedPdbEntry = 17;

    // Compiling a pattern is worth it over hundreds of megabytes of binaries, but only once.
    private static Regex _forbidden;

    /// <summary>
    /// The PathMap entries "spelling=replacement" for every casing in which a folder occurs in the texts,
    /// and for the spellings given. PathMap is case-sensitive; commas and equals signs are doubled.
    /// </summary>
    public static List<string> PathMapEntries(IEnumerable<string> texts, IEnumerable<KeyValuePair<string, string>> folders)
    {
        var all = new List<string>(texts);
        var entries = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var pair in folders)
        {
            var folder = (pair.Key ?? "").TrimEnd('\\', '/');
            if (folder.Length < 4)
                continue;
            var spellings = new List<string> { folder + "\\" };
            var pattern = new Regex(
                Regex.Escape(folder).Replace(@"\\", @"[\\/]") + @"[\\/]",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            foreach (var text in all)
                foreach (Match match in pattern.Matches(text))
                    spellings.Add(match.Value);
            foreach (var spelling in spellings)
                if (seen.Add(spelling))
                    entries.Add(spelling.Replace(",", ",,").Replace("=", "==") + "=" + pair.Value);
        }
        return entries;
    }

    /// <summary>Checks one output file. Returns the problems, none when the file may ship.</summary>
    public static List<string> Check(string path, string shippedName, IEnumerable<string> forbiddenFolders, string userName)
    {
        var problems = new List<string>();
        var name = Path.GetFileName(shippedName);
        var extension = Path.GetExtension(name).ToLowerInvariant();
        if (extension == ".pdb")
        {
            problems.Add(name + ": a .pdb file is in the output");
            return problems;
        }
        if (extension != ".dll" && extension != ".exe")
            return problems;

        var forbidden = Forbidden(forbiddenFolders, userName);
        if (forbidden == null)
            return problems;
        var bytes = File.ReadAllBytes(path);
        if (Holds(bytes, forbidden))
            problems.Add(name + ": holds the user profile, user name or project folder");

        var pdb = ReadEmbeddedPdb(bytes);
        if (pdb == null)
            return problems;
        var found = Holds(pdb, forbidden);
        // Document names are stored in parts, so they have to be put together before they can be compared.
        foreach (var document in ReadDocumentNames(pdb))
            found |= forbidden.IsMatch(document);
        if (found)
            problems.Add(name + ": its debug data holds the user profile, user name or project folder");
        return problems;
    }

    /// <summary>The unpacked debug data inside a PE file, or null when there is none.</summary>
    public static byte[] ReadEmbeddedPdb(byte[] pe)
    {
        if (pe.Length < 0x40 || pe[0] != 'M' || pe[1] != 'Z')
            return null;
        var header = BitConverter.ToInt32(pe, 0x3C);
        if (header < 0 || header + 24 > pe.Length || BitConverter.ToInt32(pe, header) != 0x4550)
            return null;

        var sectionCount = BitConverter.ToUInt16(pe, header + 6);
        var optionalSize = BitConverter.ToUInt16(pe, header + 20);
        var optional = header + 24;
        var directories = optional + (BitConverter.ToUInt16(pe, optional) == 0x20B ? 112 : 96);
        if (BitConverter.ToInt32(pe, directories - 4) <= 6)
            return null;
        var address = BitConverter.ToInt32(pe, directories + 48);
        var size = BitConverter.ToInt32(pe, directories + 52);
        if (address == 0 || size == 0)
            return null;

        var offset = -1;
        for (var i = 0; i < sectionCount; i++)
        {
            var section = optional + optionalSize + i * 40;
            var start = BitConverter.ToInt32(pe, section + 12);
            var length = Math.Max(BitConverter.ToInt32(pe, section + 8), BitConverter.ToInt32(pe, section + 16));
            if (address >= start && address < start + length)
                offset = address - start + BitConverter.ToInt32(pe, section + 20);
        }
        if (offset < 0)
            throw new InvalidDataException("The debug directory lies in no section.");

        for (var entry = offset; entry + 28 <= offset + size; entry += 28)
        {
            if (BitConverter.ToInt32(pe, entry + 12) != EmbeddedPdbEntry)
                continue;
            var dataSize = BitConverter.ToInt32(pe, entry + 16);
            var data = BitConverter.ToInt32(pe, entry + 24);
            // "MPDB", the unpacked length, then deflate data.
            using (var packed = new MemoryStream(pe, data + 8, dataSize - 8))
            using (var deflate = new DeflateStream(packed, CompressionMode.Decompress))
            using (var unpacked = new MemoryStream())
            {
                deflate.CopyTo(unpacked);
                return unpacked.ToArray();
            }
        }
        return null;
    }

    public static List<string> ReadDocumentNames(byte[] pdb)
    {
        var names = new List<string>();
        var streams = Streams(pdb);
        int tables, blobs;
        if (!streams.TryGetValue("#~", out tables) || !streams.TryGetValue("#Blob", out blobs))
            return names;

        var heapSizes = pdb[tables + 6];
        var valid = BitConverter.ToUInt64(pdb, tables + 8);
        if ((valid & (1UL << 0x30)) == 0)
            return names;
        var tableCount = 0;
        for (var bit = 0; bit < 64; bit++)
            if ((valid & (1UL << bit)) != 0)
                tableCount++;
        // The document table is the first debug table, so its rows follow the row counts.
        var rows = BitConverter.ToInt32(pdb, tables + 24);
        var position = tables + 24 + tableCount * 4 + ((heapSizes & 0x40) != 0 ? 4 : 0);
        var blobSize = (heapSizes & 4) != 0 ? 4 : 2;
        var guidSize = (heapSizes & 2) != 0 ? 4 : 2;

        for (var row = 0; row < rows; row++, position += 2 * blobSize + 2 * guidSize)
        {
            var at = blobs + (blobSize == 4 ? BitConverter.ToInt32(pdb, position) : BitConverter.ToUInt16(pdb, position));
            var length = Compressed(pdb, ref at);
            var end = at + length;
            var separator = length > 0 && pdb[at] != 0 ? ((char)pdb[at]).ToString() : "";
            at++;
            var parts = new List<string>();
            while (at < end)
            {
                var part = blobs + Compressed(pdb, ref at);
                var partLength = Compressed(pdb, ref part);
                parts.Add(Encoding.UTF8.GetString(pdb, part, partLength));
            }
            names.Add(string.Join(separator, parts));
        }
        return names;
    }

    private static Dictionary<string, int> Streams(byte[] metadata)
    {
        if (BitConverter.ToInt32(metadata, 0) != 0x424A5342)
            throw new InvalidDataException("Not portable debug data.");
        var position = 16 + BitConverter.ToInt32(metadata, 12);
        var count = BitConverter.ToUInt16(metadata, position + 2);
        position += 4;
        var streams = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < count; i++)
        {
            var offset = BitConverter.ToInt32(metadata, position);
            var nameStart = position + 8;
            var nameEnd = Array.IndexOf(metadata, (byte)0, nameStart);
            streams[Encoding.ASCII.GetString(metadata, nameStart, nameEnd - nameStart)] = offset;
            position = nameStart + ((nameEnd - nameStart + 4) & ~3);
        }
        return streams;
    }

    private static int Compressed(byte[] data, ref int at)
    {
        int first = data[at++];
        if ((first & 0x80) == 0)
            return first;
        if ((first & 0xC0) == 0x80)
            return ((first & 0x3F) << 8) | data[at++];
        var value = ((first & 0x1F) << 24) | (data[at] << 16) | (data[at + 1] << 8) | data[at + 2];
        at += 3;
        return value;
    }

    // The folders in either separator (also doubled, as in JSON), and the user name as a whole part of a path.
    private static Regex Forbidden(IEnumerable<string> folders, string userName)
    {
        var patterns = new List<string>();
        foreach (var folder in folders)
        {
            var trimmed = (folder ?? "").Trim().TrimEnd('\\', '/');
            if (trimmed.Length >= 4)
                patterns.Add(Regex.Escape(trimmed).Replace(@"\\", @"[\\/]+"));
        }
        if (!string.IsNullOrWhiteSpace(userName))
            patterns.Add(@"[\\/]" + Regex.Escape(userName) + @"(?=[\\/\x00""]|$)");
        if (patterns.Count == 0)
            return null;
        var pattern = string.Join("|", patterns);
        var cached = _forbidden;
        if (cached == null || cached.ToString() != pattern)
            _forbidden = cached = new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
        return cached;
    }

    // UTF-8, and UTF-16 starting on either byte.
    private static bool Holds(byte[] data, Regex forbidden)
    {
        return forbidden.IsMatch(Encoding.UTF8.GetString(data))
            || forbidden.IsMatch(Encoding.Unicode.GetString(data))
            || (data.Length > 1 && forbidden.IsMatch(Encoding.Unicode.GetString(data, 1, data.Length - 1)));
    }
}

#if !BCP_UNIT_TEST
public class BcpPathSpellings : Microsoft.Build.Utilities.Task
{
    public Microsoft.Build.Framework.ITaskItem[] Files { get; set; }

    /// <summary>Folders to look for; the item's Replacement metadata is what each is mapped to.</summary>
    public Microsoft.Build.Framework.ITaskItem[] Folders { get; set; }

    [Microsoft.Build.Framework.Output]
    public string PathMap { get; set; }

    public override bool Execute()
    {
        var texts = new List<string>();
        foreach (var file in Files ?? new Microsoft.Build.Framework.ITaskItem[0])
            texts.Add(File.ReadAllText(file.GetMetadata("FullPath")));
        var folders = new List<KeyValuePair<string, string>>();
        foreach (var folder in Folders ?? new Microsoft.Build.Framework.ITaskItem[0])
            folders.Add(new KeyValuePair<string, string>(folder.ItemSpec, folder.GetMetadata("Replacement")));
        PathMap = string.Join(",", ReleaseFileRules.PathMapEntries(texts, folders));
        return true;
    }
}

public class BcpCheckReleaseFiles : Microsoft.Build.Utilities.Task
{
    [Microsoft.Build.Framework.Required]
    public Microsoft.Build.Framework.ITaskItem[] Files { get; set; }

    public string[] ForbiddenFolders { get; set; }

    public override bool Execute()
    {
        if (Files.Length == 0)
            Log.LogError("Release output check: there are no files to check.");
        foreach (var item in Files)
        {
            var path = item.GetMetadata("FullPath");
            var target = item.GetMetadata("TargetPath");
            var shipped = string.IsNullOrEmpty(target) ? path : target;
            foreach (var problem in ReleaseFileRules.Check(path, shipped, ForbiddenFolders ?? new string[0], Environment.UserName))
                Log.LogError("Release output check: " + problem);
        }
        return !Log.HasLoggedErrors;
    }
}
#endif
