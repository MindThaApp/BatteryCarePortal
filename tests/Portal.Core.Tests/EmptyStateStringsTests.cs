using System.Xml.Linq;
using Xunit;

namespace Portal.Core.Tests;

public class EmptyStateStringsTests
{
    private static string Root()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "src"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new DirectoryNotFoundException("repo root");
    }

    [Theory]
    [InlineData("OverviewTodayEmptyTitle")]
    [InlineData("OverviewTodayEmpty")]
    [InlineData("OverviewTodayEmptyAction")]
    public void OverviewEmptyStateHasText(string key)
    {
        string path = Path.Combine(Root(), "src", "BatteryCarePortal.App", "Strings", "en-US", "Resources.resw");
        var value = XDocument.Load(path).Root!.Elements("data").FirstOrDefault(d => (string?)d.Attribute("name") == key)?.Element("value")?.Value;
        Assert.False(string.IsNullOrWhiteSpace(value));
    }
}
