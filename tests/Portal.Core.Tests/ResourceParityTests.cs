using System.Text.RegularExpressions;
using System.Xml.Linq;
using Portal.Core.Localization;
using Xunit;

namespace Portal.Core.Tests;

public sealed class ResourceParityTests
{
    private static readonly Regex Placeholder = new(@"\{[^{}]*\}", RegexOptions.Compiled);

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "BatteryCarePortal.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("BatteryCarePortal.sln not found above " + AppContext.BaseDirectory);
    }

    private static Dictionary<string, string> Load(string path)
    {
        var doc = XDocument.Load(path);
        return doc.Root!.Elements("data")
            .ToDictionary(d => (string)d.Attribute("name")!, d => (string?)d.Element("value") ?? "");
    }

    private static string Signature(string value) =>
        string.Join("|", Placeholder.Matches(value).Select(m => m.Value).OrderBy(s => s, StringComparer.Ordinal));

    public static IEnumerable<object[]> Languages() =>
        SupportedLanguages.All.Where(l => l.Tag != SupportedLanguages.Fallback).Select(l => new object[] { l.Tag });

    private static void Check(string englishPath, string path, List<string> problems)
    {
        if (!File.Exists(path)) { problems.Add("missing file " + path); return; }
        var english = Load(englishPath);
        var other = Load(path);
        var name = Path.GetFileName(Path.GetDirectoryName(path)!) + "/" + Path.GetFileName(path);
        foreach (var key in english.Keys.Except(other.Keys)) problems.Add($"{name}: missing key {key}");
        foreach (var key in other.Keys.Except(english.Keys)) problems.Add($"{name}: extra key {key}");
        foreach (var (key, value) in other)
        {
            if (string.IsNullOrWhiteSpace(value)) { problems.Add($"{name}: empty value {key}"); continue; }
            if (english.TryGetValue(key, out var en) && Signature(en) != Signature(value))
                problems.Add($"{name}: placeholders differ in {key}");
        }
    }

    [Theory]
    [MemberData(nameof(Languages))]
    public void AppStrings_MatchEnglish(string tag)
    {
        var root = RepoRoot();
        var problems = new List<string>();
        Check(Path.Combine(root, "src", "BatteryCarePortal.App", "Strings", "en-US", "Resources.resw"),
            Path.Combine(root, "src", "BatteryCarePortal.App", "Strings", tag, "Resources.resw"), problems);
        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems.Take(10)) + $" ({problems.Count} problems)");
    }

    [Theory]
    [MemberData(nameof(Languages))]
    public void PowerFlowStrings_MatchEnglish(string tag)
    {
        var root = RepoRoot();
        var problems = new List<string>();
        Check(Path.Combine(root, "src", "Portal.Core.UI", "Strings", "PowerFlow.en-US.resw"),
            Path.Combine(root, "src", "Portal.Core.UI", "Strings", $"PowerFlow.{tag}.resw"), problems);
        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems.Take(10)) + $" ({problems.Count} problems)");
    }

    [Fact]
    public void FlagAssets_ExistForEveryFlagCode()
    {
        var root = RepoRoot();
        var flagsDir = Path.Combine(root, "src", "BatteryCarePortal.App", "Assets", "Flags");
        foreach (var code in LanguageList.AllFlagCodes)
            Assert.True(File.Exists(Path.Combine(flagsDir, code + ".png")), $"Missing flag asset: {code}.png");
    }
}
