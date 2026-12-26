using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using Xunit;

namespace Portal.Core.Tests;

public sealed class ReleaseFileRulesTests : IDisposable
{
    private const string Project = @"X:\Some Root, a=b\project";
    private const string User = "Some Person";

    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"bcp-rules-{Guid.NewGuid():N}");

    public ReleaseFileRulesTests() => Directory.CreateDirectory(_folder);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void Every_casing_found_in_the_generated_sources_is_mapped()
    {
        var entries = ReleaseFileRules.PathMapEntries(
            [
                "#pragma checksum \"" + Project.ToUpperInvariant() + "\\App.xaml\"",
                "#line 3 \"" + Project.ToLowerInvariant() + "\\App.xaml\"\n#line 4 \"x:/some root, A=B/Project/a.cs\"",
                "#line 5 \"" + Project + "-other\\a.cs\"",
            ],
            [new(Project + "\\", "/_/")]);

        Assert.Equal(
            [
                @"X:\Some Root,, a==b\project\=/_/",
                @"X:\SOME ROOT,, A==B\PROJECT\=/_/",
                @"x:\some root,, a==b\project\=/_/",
                "x:/some root,, A==B/Project/=/_/",
            ],
            entries);
    }

    [Fact]
    public void A_dll_with_mapped_paths_may_ship() =>
        Assert.Empty(Check("Own.dll", Image("Own.pdb", "/_/src/App.cs")));

    [Theory]
    [InlineData(@"x:\SOME ROOT, A=B\Project\App.cs")]
    [InlineData(@"Y:\Users\some person\App.cs")]
    public void Debug_data_with_a_local_path_is_refused(string document) =>
        Assert.Single(Check("Own.dll", Image("Own.pdb", document)));

    [Fact]
    public void Plain_bytes_with_the_user_name_as_a_path_part_are_refused() =>
        Assert.Single(Check("Own.exe", Image(@"Y:\Users\SOME PERSON\Own.pdb", "/_/a.cs")));

    [Fact]
    public void The_user_name_inside_a_longer_name_is_not_a_path_part() =>
        Assert.Empty(Check("Own.dll", Image("Own.pdb", "/_/Some Personal/Some Person.cs")));

    [Fact]
    public void A_pdb_in_the_output_is_refused() =>
        Assert.Single(Check("Own.pdb", [1, 2, 3]));

    private List<string> Check(string name, byte[] content)
    {
        var path = Path.Combine(_folder, name);
        File.WriteAllBytes(path, content);
        return ReleaseFileRules.Check(path, name, [Project + "\\"], User);
    }

    private static byte[] Image(string codeViewPath, string document)
    {
        var metadata = new MetadataBuilder();
        metadata.AddDocument(metadata.GetOrAddDocumentName(document), default, default, default);
        var pdb = new BlobBuilder();
        new PortablePdbBuilder(metadata, new MetadataBuilder().GetRowCounts(), default).Serialize(pdb);

        var debug = new DebugDirectoryBuilder();
        debug.AddCodeViewEntry(codeViewPath, new BlobContentId(Guid.NewGuid(), 1), 0x0100);
        debug.AddEmbeddedPortablePdbEntry(pdb, 0x0100);

        var image = new BlobBuilder();
        new ManagedPEBuilder(
            new PEHeaderBuilder(imageCharacteristics: Characteristics.Dll | Characteristics.ExecutableImage),
            new MetadataRootBuilder(new MetadataBuilder()),
            new BlobBuilder(),
            debugDirectoryBuilder: debug).Serialize(image);
        return image.ToArray();
    }
}
