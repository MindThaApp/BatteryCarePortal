using System.Diagnostics;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text;
using System.Xml.Linq;
using Xunit;

namespace Portal.Core.Tests;

public sealed class PackagingHardeningTests
{
    private static readonly string[] ForbiddenGlobalLeakTokens =
    [
        string.Concat(".", "cla", "ude"),
        "worktrees",
        string.Concat("scratch", "pad"),
        @"C:\Dev\" + "Projects",
        "Portal Apps",
    ];

    private static readonly string[] OwnManagedDllNames =
    [
        "BatteryCarePortal.App.dll",
        "Portal.Core.dll",
        "Portal.Core.UI.dll",
    ];

    private static readonly string[] OwnManagedPdbNames =
    [
        "BatteryCarePortal.App.pdb",
        "Portal.Core.pdb",
        "Portal.Core.UI.pdb",
    ];

    [Fact]
    public void Directory_Build_props_and_targets_enforce_determinism_PathMap_and_Release_NoPdb()
    {
        var root = FindRepoRoot();
        var propsPath = Path.Combine(root, "Directory.Build.props");
        var targetsPath = Path.Combine(root, "Directory.Build.targets");
        Assert.True(File.Exists(propsPath), $"Missing {propsPath}");
        Assert.True(File.Exists(targetsPath), $"Missing {targetsPath}");

        var doc = XDocument.Load(propsPath);
        var props = doc.Root!;
        Assert.Equal("Project", props.Name.LocalName);

        Assert.Equal("true", GetPropertyValues(props, "Deterministic").Distinct().Single());
        Assert.Equal("false", GetPropertyValues(props, "EnableSourceLink").Distinct().Single());
        Assert.Equal("false", GetPropertyValues(props, "EmbedUntrackedSources").Distinct().Single());
        Assert.Equal("false", GetPropertyValues(props, "IncludeSourceRevisionInInformationalVersion").Distinct().Single());

        var noPdbValues = GetPropertyValues(props, "NoPdb").ToList();
        Assert.Contains("true", noPdbValues);
        Assert.Contains("false", noPdbValues);

        var releaseNoPdbGroup = props.Elements("PropertyGroup")
            .FirstOrDefault(pg => ((string?)pg.Attribute("Condition") ?? "").Contains("'$(NoPdb)' == 'true'", StringComparison.Ordinal));
        Assert.NotNull(releaseNoPdbGroup);
        Assert.Equal("embedded", (string?)releaseNoPdbGroup!.Element("DebugType"));
        Assert.Equal("true", (string?)releaseNoPdbGroup.Element("DebugSymbols"));
        Assert.Equal("false", (string?)releaseNoPdbGroup.Element("CopyOutputSymbolsToPublishDirectory"));
        Assert.Equal("false", (string?)releaseNoPdbGroup.Element("CopyOutputSymbolsToOutputDirectory"));

        var rawProps = File.ReadAllText(propsPath);
        Assert.Contains("$(MSBuildThisFileDirectory)", rawProps, StringComparison.Ordinal);
        Assert.Contains("_RepoRootTail", rawProps, StringComparison.Ordinal);
        Assert.Contains("_RepoRootCasings", rawProps, StringComparison.Ordinal);
        Assert.Contains(@"C:\Dev\=/_d/", rawProps, StringComparison.Ordinal);
        Assert.Contains(@"c:\dev\=/_d/", rawProps, StringComparison.Ordinal);
        Assert.Contains(@"C:\DEV\=/_d/", rawProps, StringComparison.Ordinal);
        Assert.Contains(@"c:\Dev\=/_d/", rawProps, StringComparison.Ordinal);
        Assert.Contains(@"$(USERPROFILE)", rawProps, StringComparison.Ordinal);
        Assert.Contains(@".nuget\packages\", rawProps, StringComparison.Ordinal);
        Assert.Contains("$(NUGET_PACKAGES)", rawProps, StringComparison.Ordinal);
        Assert.Contains("$(LOCALAPPDATA)", rawProps, StringComparison.Ordinal);

        var targetsRaw = File.ReadAllText(targetsPath);
        var targetsDoc = XDocument.Parse(targetsRaw);
        var targetsRoot = targetsDoc.Root!;
        Assert.Equal("Project", targetsRoot.Name.LocalName);

        var usingTask = targetsRoot.Elements("UsingTask")
            .FirstOrDefault(e => string.Equals((string?)e.Attribute("TaskName"), "BcpCanonicalCasePath", StringComparison.Ordinal));
        Assert.NotNull(usingTask);
        Assert.Equal("RoslynCodeTaskFactory", (string?)usingTask!.Attribute("TaskFactory"));

        var target = targetsRoot.Elements("Target")
            .FirstOrDefault(t => string.Equals((string?)t.Attribute("Name"), "_BcpPathMapOnDiskCasing", StringComparison.Ordinal));
        Assert.NotNull(target);
        Assert.Equal("CoreCompile", (string?)target!.Attribute("BeforeTargets"));
        Assert.Contains("$(_OnDiskTail)", targetsRaw, StringComparison.Ordinal);
        Assert.Contains("PathMap", targetsRaw, StringComparison.Ordinal);

        var spellings = Assert.Single(target.Elements("BcpPathSpellings"));
        Assert.Equal("@(_BcpGeneratedSource)", (string?)spellings.Attribute("Files"));
        Assert.Contains(@"$(IntermediateOutputPath)**\*.cs", targetsRaw, StringComparison.Ordinal);
        Assert.Contains("<PathMap>$(_BcpSpellingsPathMap),$(PathMap)</PathMap>", targetsRaw, StringComparison.Ordinal);
        Assert.Contains("$(_RepoRootDirKey)=/_/", rawProps, StringComparison.Ordinal);
        Assert.DoesNotContain("$(_RepoRootDir)=/_/</", rawProps, StringComparison.Ordinal);
    }

    [Fact]
    public void BatteryCarePortal_App_csproj_scrubs_Sentry_ProjectDirectory_and_strips_Release_symbols()
    {
        var root = FindRepoRoot();
        var csprojPath = Path.Combine(root, "src", "BatteryCarePortal.App", "BatteryCarePortal.App.csproj");
        var doc = XDocument.Load(csprojPath);
        var proj = doc.Root!;

        Assert.Equal("false", GetPropertyValues(proj, "SentryImplicitUsings").Single());
        Assert.Equal("false", GetPropertyValues(proj, "SentryNative").Single());
        Assert.Equal("true", GetPropertyValues(proj, "SentryDisableSourceGenerator").Single());

        var targets = proj.Elements("Target").ToDictionary(t => (string)t.Attribute("Name")!, t => t, StringComparer.Ordinal);
        Assert.True(targets.ContainsKey("BcpDropSentryAttributes"));
        Assert.True(targets.TryGetValue("_ScrubSentryProjectDirectoryAttribute", out var scrubTarget));
        Assert.Contains("'$(NoPdb)' == 'true'", (string?)scrubTarget!.Attribute("Condition") ?? "", StringComparison.Ordinal);
        Assert.True(targets.TryGetValue("_StripReleaseAppxSymbols", out var appxStripTarget));
        Assert.Contains("'$(NoPdb)' == 'true'", (string?)appxStripTarget!.Attribute("Condition") ?? "", StringComparison.Ordinal);
        Assert.True(targets.TryGetValue("_StripReleaseOutputSymbols", out var outStripTarget));
        Assert.Contains("'$(NoPdb)' == 'true'", (string?)outStripTarget!.Attribute("Condition") ?? "", StringComparison.Ordinal);
        foreach (var check in new[] { "_BcpCheckPublishOutput", "_BcpCheckPackagePayload" })
        {
            Assert.True(targets.TryGetValue(check, out var checkTarget), check);
            Assert.Equal("'$(NoPdb)' == 'true'", (string?)checkTarget!.Attribute("Condition"));
            var task = Assert.Single(checkTarget.Elements("BcpCheckReleaseFiles"));
            Assert.Equal("$(USERPROFILE);$(_RepoRootDir)", (string?)task.Attribute("ForbiddenFolders"));
        }
    }

    [Fact]
    public void Scratch_Debug_build_preserves_pdbs_with_zero_local_path_leaks()
    {
        if (!OperatingSystem.IsWindows())
            return;

        var root = FindRepoRoot();
        var mainRoot = FindMainCheckoutRoot(root);
        var scratch = Path.Combine(Path.GetTempPath(), $"bcp-pack-dbg-{Guid.NewGuid():N}");
        Directory.CreateDirectory(scratch);
        try
        {
            var coreCsproj = Path.Combine(root, "src", "Portal.Core", "Portal.Core.csproj");
            var (exit, output, error) = RunProcess(
                "dotnet",
                [
                    "build",
                    coreCsproj,
                    "-c", "Debug",
                    "-o", scratch,
                    "-m:1",
                    "-nr:false",
                    "-v", "q",
                    "-nologo",
                ],
                root);
            Assert.True(exit == 0, $"Debug build failed:\n{output}\n{error}");

            var pdbPath = Path.Combine(scratch, "Portal.Core.pdb");
            var dllPath = Path.Combine(scratch, "Portal.Core.dll");
            Assert.True(File.Exists(pdbPath), "Debug build must preserve Portal.Core.pdb.");
            Assert.True(File.Exists(dllPath), "Debug build must emit Portal.Core.dll.");

            var pdbBytes = File.ReadAllBytes(pdbPath);
            Assert.True(pdbBytes.Length > 0);
            var pdbDocs = ReadPortablePdbDocuments(pdbBytes);
            Assert.NotEmpty(pdbDocs);
            Assert.Contains(pdbDocs, doc => doc.StartsWith("/_/", StringComparison.Ordinal));

            var needles = BuildLocalPathNeedles(root, mainRoot);
            var hits = ScanFilesForLeaks(scratch, [pdbPath, dllPath], needles, checkEmbeddedPdbs: false);
            foreach (var doc in pdbDocs)
            {
                foreach (var needle in needles)
                {
                    if (doc.Contains(needle, StringComparison.OrdinalIgnoreCase))
                        hits.Add($"Portal.Core.pdb [Document] :: {doc}");
                }
            }
            Assert.True(hits.Count == 0, $"Debug PDB/DLL path leak(s): {string.Join(" | ", hits.Take(10))}");
        }
        finally
        {
            TryDeleteDirectory(scratch);
        }
    }

    [Fact]
    public void Scratch_Release_publish_has_zero_leaks_when_the_repo_path_casing_changes_between_builds()
    {
        if (!OperatingSystem.IsWindows())
            return;

        var root = FindRepoRoot();
        var mainRoot = FindMainCheckoutRoot(root);
        var variants = GetCasingVariants(root);
        var problems = new List<string>();
        var first = true;
        foreach (var (label, spelled) in variants)
        {
            Assert.True(Directory.Exists(spelled), $"Respelled root does not exist: {spelled}");
            var hits = RunScratchReleasePublishLeakScan(spelled, mainRoot, rebuild: first);
            first = false;
            if (hits.Count > 0)
                problems.Add($"[{label}] {string.Join(" | ", hits.Take(5))}");
        }
        Assert.True(problems.Count == 0, "Release publish leak(s): " + string.Join(" || ", problems));
    }

    // A project in the temp folder lies under the user profile, wherever this checkout is. The first build leaves
    // generated files spelled in upper case; the publish that follows is spelled in lower case and does not clean them.
    [Fact]
    public void Scratch_Release_publish_of_a_copy_in_the_temp_folder_has_zero_leaks_after_a_respelled_build()
    {
        if (!OperatingSystem.IsWindows())
            return;

        var root = FindRepoRoot();
        var copy = Path.Combine(Path.GetTempPath(), $"bcp-pack-src-{Guid.NewGuid():N}");
        try
        {
            CopySources(root, copy);
            var upper = copy.ToUpperInvariant();
            var (exit, output, error) = RunProcess(
                "dotnet",
                [
                    "msbuild",
                    Path.Combine(upper, "src", "BatteryCarePortal.App", "BatteryCarePortal.App.csproj"),
                    "-restore",
                    "-t:Rebuild",
                    "-p:Configuration=Release",
                    "-p:_IsPublishing=true",
                    "-p:Platform=x64",
                    "-p:NoPdb=true",
                    "-p:Deterministic=true",
                    "-m:1",
                    "-nr:false",
                    "-v", "q",
                    "-nologo",
                ],
                upper);
            Assert.True(exit == 0, $"Release build failed:\n{output}\n{error}");

            var hits = RunScratchReleasePublishLeakScan(copy.ToLowerInvariant(), copy, rebuild: false);
            Assert.True(hits.Count == 0, "Release publish leak(s): " + string.Join(" | ", hits.Take(5)));

            AssertPublishRefusesAPlantedPath(copy);
        }
        finally
        {
            TryDeleteDirectory(copy);
        }
    }

    // The user folder in a spelling that nothing maps, as the source of a method: it ends up in the debug data only.
    private static void AssertPublishRefusesAPlantedPath(string copy)
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var respelled = string.Concat(profile.Select(c => char.IsUpper(c) ? char.ToLowerInvariant(c) : char.ToUpperInvariant(c)));
        File.WriteAllText(
            Path.Combine(copy, "src", "BatteryCarePortal.App", "PlantedPath.cs"),
            $"internal static class PlantedPath\n{{\n#line 1 \"{respelled}\\planted.cs\"\n    internal static int Answer(int value) => value + 1;\n#line default\n}}\n");

        var output = Path.Combine(copy, "planted-output");
        var (exit, text, error) = RunProcess(
            "dotnet",
            [
                "publish",
                Path.Combine(copy, "src", "BatteryCarePortal.App", "BatteryCarePortal.App.csproj"),
                "-c", "Release",
                "-p:Platform=x64",
                "-p:NoPdb=true",
                "-p:Deterministic=true",
                "-o", output,
                "-m:1",
                "-nr:false",
                "-v", "q",
                "-nologo",
            ],
            copy);

        const string marker = "Release output check: ";
        var messages = (text + "\n" + error).Split('\n')
            .Where(line => line.Contains(marker, StringComparison.Ordinal))
            .Select(line => line[(line.IndexOf(marker, StringComparison.Ordinal) + marker.Length)..])
            .ToList();
        Assert.True(exit != 0, "A publish with the user folder in the debug data must fail.");
        Assert.Contains(messages, message => message.StartsWith("BatteryCarePortal.App.dll: its debug data holds", StringComparison.Ordinal));
        // What the check itself says names no folder and no user. (MSBuild adds the project file at the end of the line.)
        Assert.All(messages, message => Assert.DoesNotContain(Environment.UserName, message.Split(" [")[0], StringComparison.OrdinalIgnoreCase));
    }

    private static void CopySources(string root, string copy)
    {
        Directory.CreateDirectory(copy);
        foreach (var file in new[] { "Directory.Build.props", "Directory.Build.targets" })
            File.Copy(Path.Combine(root, file), Path.Combine(copy, file));
        foreach (var folder in new[] { "build", "src" })
        {
            foreach (var file in Directory.EnumerateFiles(Path.Combine(root, folder), "*", SearchOption.AllDirectories))
            {
                var relative = Path.GetRelativePath(root, file);
                if (relative.Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj"))
                    continue;
                var target = Path.Combine(copy, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(file, target);
            }
        }
    }

    private static IEnumerable<string> GetPropertyValues(XElement root, string name) =>
        root.Elements("PropertyGroup").SelectMany(pg => pg.Elements(name)).Select(e => e.Value.Trim());

    private static IReadOnlyList<(string Label, string Path)> GetCasingVariants(string root)
    {
        const string devMarker = "\\Dev\\";
        var idx = root.IndexOf(devMarker, StringComparison.OrdinalIgnoreCase);
        if (idx == 2)
        {
            var rest = root[(idx + devMarker.Length)..];
            return
            [
                ("C:\\DEV\\", "C:\\DEV\\" + rest),
                ("C:\\dev\\", "C:\\dev\\" + rest),
                ("all-lowercase", root.ToLowerInvariant()),
                ("C:\\Dev\\", "C:\\Dev\\" + rest),
            ];
        }

        return
        [
            ("all-uppercase", root.ToUpperInvariant()),
            ("all-lowercase", root.ToLowerInvariant()),
            ("canonical", root),
        ];
    }

    private static List<string> RunScratchReleasePublishLeakScan(string root, string mainRoot, bool rebuild)
    {
        var scratch = Path.Combine(Path.GetTempPath(), $"bcp-pack-rel-{Guid.NewGuid():N}");
        Directory.CreateDirectory(scratch);
        try
        {
            var appCsproj = Path.Combine(root, "src", "BatteryCarePortal.App", "BatteryCarePortal.App.csproj");
            var args = !rebuild
                ? new List<string>
                {
                    "publish",
                    appCsproj,
                    "-c", "Release",
                    "-p:Platform=x64",
                    "-p:NoPdb=true",
                    "-p:Deterministic=true",
                    "-o", scratch,
                    "-m:1",
                    "-nr:false",
                    "-v", "q",
                    "-nologo",
                }
                : new List<string>
                {
                    "msbuild",
                    appCsproj,
                    "-restore",
                    "-t:Rebuild;Publish",
                    "-p:Configuration=Release",
                    "-p:_IsPublishing=true",
                    "-p:Platform=x64",
                    "-p:NoPdb=true",
                    "-p:Deterministic=true",
                    $"-p:PublishDir={scratch}\\",
                    "-m:1",
                    "-nr:false",
                    "-v", "q",
                    "-nologo",
                };

            var (exit, output, error) = RunProcess("dotnet", args, root);
            Assert.True(exit == 0, $"Release publish failed ({root}):\n{output}\n{error}");

            var publishedFiles = Directory.GetFiles(scratch, "*", SearchOption.AllDirectories);
            Assert.NotEmpty(publishedFiles);
            Assert.True(File.Exists(Path.Combine(scratch, "BatteryCarePortal.App.exe")));
            Assert.True(File.Exists(Path.Combine(scratch, "BatteryCarePortal.App.dll")));
            Assert.True(File.Exists(Path.Combine(scratch, "Portal.Core.dll")));
            Assert.True(File.Exists(Path.Combine(scratch, "Portal.Core.UI.dll")));

            var pdbFiles = publishedFiles.Where(f => f.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase)).ToList();
            Assert.Empty(pdbFiles);

            var needles = BuildLocalPathNeedles(root, mainRoot);
            return ScanFilesForLeaks(scratch, publishedFiles, needles, checkEmbeddedPdbs: true);
        }
        finally
        {
            TryDeleteDirectory(scratch);
        }
    }

    private static List<string> ScanFilesForLeaks(string baseDir, IReadOnlyList<string> files, IReadOnlyList<string> needles, bool checkEmbeddedPdbs)
    {
        var hits = new List<string>();
        foreach (var file in files)
        {
            var rel = Path.GetRelativePath(baseDir, file);
            var fileName = Path.GetFileName(file);
            var bytes = File.ReadAllBytes(file);

            foreach (var needle in needles)
            {
                if (ContainsAsciiIgnoreCase(bytes, needle))
                    hits.Add($"{rel} [UTF8] :: {needle}");
                if (ContainsUtf16IgnoreCase(bytes, needle))
                    hits.Add($"{rel} [UTF16] :: {needle}");
            }

            if (!string.Equals(fileName, "Sentry.dll", StringComparison.OrdinalIgnoreCase) &&
                (ContainsAsciiIgnoreCase(bytes, "Sentry.ProjectDirectory") || ContainsUtf16IgnoreCase(bytes, "Sentry.ProjectDirectory")))
            {
                hits.Add($"{rel} :: Sentry.ProjectDirectory");
            }

            if (checkEmbeddedPdbs)
            {
                if (OwnManagedDllNames.Contains(fileName, StringComparer.OrdinalIgnoreCase))
                {
                    var docs = ReadEmbeddedPdbDocuments(bytes);
                    Assert.NotEmpty(docs);
                    Assert.Contains(docs, d => d.StartsWith("/_/", StringComparison.Ordinal));
                    foreach (var doc in docs)
                    {
                        foreach (var needle in needles)
                        {
                            if (doc.Contains(needle, StringComparison.OrdinalIgnoreCase))
                                hits.Add($"{rel} [EmbeddedPdb] :: {doc}");
                        }
                    }
                }
                else if (fileName.EndsWith(".deps.json", StringComparison.OrdinalIgnoreCase)
                    || fileName.EndsWith(".runtimeconfig.json", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(fileName, "resources.pri", StringComparison.OrdinalIgnoreCase))
                {
                    if (ContainsAsciiIgnoreCase(bytes, ".pdb") || ContainsUtf16IgnoreCase(bytes, ".pdb"))
                        hits.Add($"{rel} :: .pdb");
                }
                else
                {
                    foreach (var ownPdb in OwnManagedPdbNames)
                    {
                        if (ContainsAsciiIgnoreCase(bytes, ownPdb) || ContainsUtf16IgnoreCase(bytes, ownPdb))
                            hits.Add($"{rel} :: {ownPdb}");
                    }
                }
            }
        }
        return hits;
    }

    private static List<string> ReadEmbeddedPdbDocuments(byte[] peBytes)
    {
        var docs = new List<string>();
        using var stream = new MemoryStream(peBytes, writable: false);
        using var peReader = new PEReader(stream);
        var embeddedEntry = peReader.ReadDebugDirectory()
            .FirstOrDefault(e => e.Type == DebugDirectoryEntryType.EmbeddedPortablePdb);
        if (embeddedEntry.Type != DebugDirectoryEntryType.EmbeddedPortablePdb)
            return docs;

        using var provider = peReader.ReadEmbeddedPortablePdbDebugDirectoryData(embeddedEntry);
        var reader = provider.GetMetadataReader();
        foreach (var handle in reader.Documents)
        {
            docs.Add(reader.GetString(reader.GetDocument(handle).Name));
        }
        return docs;
    }

    private static List<string> ReadPortablePdbDocuments(byte[] pdbBytes)
    {
        var docs = new List<string>();
        using var stream = new MemoryStream(pdbBytes, writable: false);
        using var provider = MetadataReaderProvider.FromPortablePdbStream(stream);
        var reader = provider.GetMetadataReader();
        foreach (var handle in reader.Documents)
        {
            docs.Add(reader.GetString(reader.GetDocument(handle).Name));
        }
        return docs;
    }

    private static string[] BuildLocalPathNeedles(string repoRoot, string mainRoot)
    {
        var list = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var token in ForbiddenGlobalLeakTokens)
            list.Add(token);

        foreach (var candidate in new[] { repoRoot, mainRoot })
        {
            if (string.IsNullOrWhiteSpace(candidate)) continue;
            list.Add(candidate);
            list.Add(candidate.ToLowerInvariant());
            var rootDrive = Path.GetPathRoot(candidate);
            if (!string.IsNullOrWhiteSpace(rootDrive) && OperatingSystem.IsWindows())
                list.Add(Path.Combine(rootDrive, "Dev", "Projects"));
        }

        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(userProfile))
            list.Add(userProfile);

        var userName = Environment.UserName;
        if (!string.IsNullOrWhiteSpace(userName) && userName.Length >= 4)
            list.Add(userName);

        return [.. list];
    }

    private static bool ContainsAsciiIgnoreCase(byte[] data, string needle) =>
        ContainsEncodedIgnoreCase(data, Encoding.UTF8.GetBytes(needle.ToLowerInvariant()), step: 1);

    private static bool ContainsUtf16IgnoreCase(byte[] data, string needle) =>
        ContainsEncodedIgnoreCase(data, Encoding.Unicode.GetBytes(needle.ToLowerInvariant()), step: 2);

    private static bool ContainsEncodedIgnoreCase(byte[] data, byte[] needleLower, int step)
    {
        if (needleLower.Length == 0 || data.Length < needleLower.Length) return false;
        byte f0 = needleLower[0];
        byte f0Upper = f0 is >= (byte)'a' and <= (byte)'z' ? (byte)(f0 - 32) : f0;
        var span = data.AsSpan();
        var pos = 0;
        while (pos <= data.Length - needleLower.Length)
        {
            var idx = f0 == f0Upper
                ? span[pos..].IndexOf(f0)
                : span[pos..].IndexOfAny(f0, f0Upper);
            if (idx < 0) return false;
            var candidate = pos + idx;
            if (candidate + needleLower.Length > data.Length) return false;

            var match = true;
            for (var j = 1; j < needleLower.Length; j++)
            {
                var b = data[candidate + j];
                if ((step == 1 || (j & 1) == 0) && b is >= (byte)'A' and <= (byte)'Z')
                    b = (byte)(b + 32);
                if (b != needleLower[j])
                {
                    match = false;
                    break;
                }
            }
            if (match) return true;
            pos = candidate + 1;
        }
        return false;
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "BatteryCarePortal.sln")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("BatteryCarePortal.sln not found above test assembly.");
    }

    private static string FindMainCheckoutRoot(string repoRoot)
    {
        var (exit, output, _) = RunProcess("git", ["-C", repoRoot, "rev-parse", "--git-common-dir"], repoRoot);
        if (exit == 0 && !string.IsNullOrWhiteSpace(output))
        {
            var commonDir = Path.GetFullPath(Path.Combine(repoRoot, output.Trim()));
            var parent = Directory.GetParent(commonDir)?.FullName;
            if (!string.IsNullOrEmpty(parent) && Directory.Exists(parent))
                return parent;
        }
        return repoRoot;
    }

    private static (int ExitCode, string StdOut, string StdErr) RunProcess(string fileName, IReadOnlyList<string> args, string workingDirectory)
    {
        var psi = new ProcessStartInfo(fileName)
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var arg in args)
            psi.ArgumentList.Add(arg);

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException($"Failed to start {fileName}");
        var outTask = proc.StandardOutput.ReadToEndAsync();
        var errTask = proc.StandardError.ReadToEndAsync();
        if (!proc.WaitForExit(180_000))
        {
            try { proc.Kill(entireProcessTree: true); } catch { }
            throw new TimeoutException($"{fileName} timed out.");
        }
        proc.WaitForExit();
        return (proc.ExitCode, outTask.GetAwaiter().GetResult(), errTask.GetAwaiter().GetResult());
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch
        {
        }
    }
}
