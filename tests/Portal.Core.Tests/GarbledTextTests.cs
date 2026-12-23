using System.Text;
using System.Xml.Linq;
using Xunit;

namespace Portal.Core.Tests;

/// <summary>No text in a language file is garbled: UTF-8 once read as Windows-1252 ("20\u00E2\u20AC\u201C100%"), or U+FFFD.</summary>
public class GarbledTextTests
{
    private static readonly Encoding Windows1252 =
        CodePagesEncodingProvider.Instance.GetEncoding(1252, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback)!;

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    [Fact]
    public void No_language_file_holds_garbled_text()
    {
        string strings = Path.Combine(Root(), "src", "BatteryCarePortal.App", "Strings");
        string[] files = Directory.GetFiles(strings, "*.resw", SearchOption.AllDirectories);
        Assert.NotEmpty(files);

        string[] garbled = files
            .SelectMany(file => XDocument.Load(file).Root!.Elements("data")
                .Where(data => IsGarbled(data.Element("value")?.Value ?? string.Empty))
                .Select(data => Path.GetRelativePath(strings, file) + ": " + (string?)data.Attribute("name")))
            .ToArray();
        Assert.Empty(garbled);
    }

    [Theory]
    [InlineData("20\u2013100%")]
    [InlineData("Caf\u00E9 \u2026")]
    [InlineData("Gr\u00F6\u00DFe")]
    [InlineData("\u201EGro\u00DF\u201C")]
    [InlineData("\u0395\u03BB\u03BB\u03AC\u03B4\u03B1")]
    [InlineData("\u6771\u4EAC")]
    public void Garbling_is_found_and_good_text_is_not(string good)
    {
        Assert.False(IsGarbled(good));
        // 0x81, 0x8D, 0x8F, 0x90 and 0x9D have no character of their own there; they come out as control characters.
        string garbled = CodePagesEncodingProvider.Instance.GetEncoding(1252)!.GetString(Encoding.UTF8.GetBytes(good));
        Assert.True(IsGarbled(garbled), garbled);
        Assert.True(IsGarbled(good + "\uFFFD"));
    }

    private static bool IsGarbled(string text)
    {
        if (text.Contains('\uFFFD')) return true;
        for (int start = 0; start < text.Length; start++)
        {
            if (text[start] < 0x80) continue;
            for (int length = 2; length <= 4 && start + length <= text.Length; length++)
                if (IsOneCharacterInUtf8(text.Substring(start, length))) return true;
        }

        return false;
    }

    // The characters, as Windows-1252 bytes, are exactly one UTF-8 character.
    private static bool IsOneCharacterInUtf8(string part)
    {
        string decoded;
        try { decoded = Utf8.GetString(Windows1252.GetBytes(part)); }
        catch (ArgumentException) { return false; }

        Rune[] runes = decoded.EnumerateRunes().ToArray();
        // A closing quote after a sharp s, or a fixed space after a capital E with an accent, also reads as one: letters no language here uses.
        return runes.Length == 1 && runes[0].Value is not ((>= 0x0250 and <= 0x02FF) or (>= 0x0700 and <= 0x08FF));
    }

    private static string Root()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "src"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new DirectoryNotFoundException("repo root");
    }
}
