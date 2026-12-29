using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.Minecraft.ModParser;

namespace PCL.Test.Minecraft;

[TestClass]
public sealed class ModParserTest
{
    private string _root = null!;

    public TestContext TestContext { get; set; }

    [TestInitialize]
    public void Initialize()
    {
        _root = Path.Combine(
            Path.GetTempPath(),
            "PCLTest",
            "ModParser",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
    }

    [TestCleanup]
    public void Cleanup()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, true);
    }

    [TestMethod]
    public void ParsesFabricAndResolvesNestedDependencyLinks()
    {
        var nested = BuildZipBytes(
            ("fabric.mod.json", """
                                {
                                  "schemaVersion": 1,
                                  "id": "sublib",
                                  "version": "1.4.0",
                                  "name": "Sub Library",
                                  "provides": ["sublib-api"]
                                }
                                """));

        var jarPath = Path.Combine(_root, "fabric-mod.jar");
        WriteZip(
            jarPath,
            ("fabric.mod.json", """
                                {
                                  "schemaVersion": 1,
                                  "id": "mainmod",
                                  "version": "2.0.0",
                                  "name": "Main Mod",
                                  "depends": {
                                    "sublib-api": ">=1.0.0",
                                    "external-dep": ">=3.0.0"
                                  },
                                  "jars": [
                                    { "file": "META-INF/jars/sublib.jar" }
                                  ]
                                }
                                """),
            ("META-INF/jars/sublib.jar", nested));

        var tree = JarParser.Default.Parse(jarPath, TestContext.CancellationToken);

        Assert.HasCount(1, tree.Mods);
        Assert.AreEqual(ModLoader.Fabric, tree.Mods[0].Loader);
        Assert.AreEqual("mainmod", tree.Mods[0].Id);
        Assert.HasCount(1, tree.NestedJars);
        Assert.AreEqual(JarInJarSource.Fabric, tree.NestedJars[0].Source);
        Assert.AreEqual("sublib", tree.NestedJars[0].Mods[0].Id);

        var links = tree.GetDependencyLinks();
        var resolved = links.Single(l => l.Dependency.ModId == "sublib-api");
        var unresolved = links.Single(l => l.Dependency.ModId == "external-dep");
        Assert.IsTrue(resolved.IsResolved);
        Assert.AreEqual("sublib", resolved.Provider?.Id);
        Assert.IsFalse(unresolved.IsResolved);
    }

    [TestMethod]
    public void NestedJarsPreserveDeclarationOrderAndResolveClosestAlias()
    {
        var names = Enumerable.Range(0, 32).Select(i => $"libs/库{i:D2}.jar").ToArray();
        var declarations = string.Join(
            ",",
            names.Append("/" + names[0]).Select(name => $$"""{"file":"{{name}}"}"""));
        var root = $$"""
                     {"schemaVersion":1,"id":"root","version":"1","depends":{"alias":"*"},"jars":[{{declarations}}]}
                     """;
        var leaf = BuildZipBytes(
            ("fabric.mod.json", """
                                {"schemaVersion":1,"id":"leaf","version":"1","provides":["alias","alias"]}
                                """));
        var branch = BuildZipBytes(
            ("fabric.mod.json", """
                                {"schemaVersion":1,"id":"branch","version":"1","depends":{"alias":"*"},"jars":[{"file":"leaf.jar"}]}
                                """),
            ("leaf.jar", leaf));
        var entries = names
            .SkipLast(1)
            .Reverse()
            .Select(name => (Name: name, Content: (object)(name == names[0] ? branch : leaf)))
            .ToList();
        entries.Add((names[0], leaf));
        entries.Add(("fabric.mod.json", root));
        entries.Add(("extra.JAR", leaf));
        var path = Path.Combine(_root, "wide.jar");
        WriteZip(path, [.. entries]);

        var tree = JarParser.Default.Parse(path, TestContext.CancellationToken);
        Assert.AreSequenceEqual(names, tree.NestedJars.Select(j => j.Path).ToArray());
        Assert.AreEqual(JarProblemKind.MissingEntry, tree.NestedJars[^1].Problems.Single().Kind);
        Assert.AreEqual(33, tree.DescendantCount);
        var first = tree.NestedJars[0];
        var inner = first.Descendants().Single();
        Assert.AreEqual(1, first.DescendantCount);
        Assert.AreSame(inner, tree.Descendants().ElementAt(1));
        var links = tree.GetDependencyLinks();
        Assert.AreSame(tree.NestedJars[1], links[0].ProviderJar);
        Assert.AreSame(inner, links[1].ProviderJar);

        var expanded = new JarParser(
            new JarParserOptions
            {
                IncludeUndeclaredJars = true
            }).Parse(path, TestContext.CancellationToken);
        Assert.AreEqual(34, expanded.DescendantCount);
        Assert.AreEqual("extra.JAR", expanded.NestedJars[^1].Path);
        Assert.AreEqual(JarInJarSource.None, expanded.NestedJars[^1].Source);
    }

    [TestMethod]
    public void NestedFabricRangesAndLegacyOverridesSurviveMixedCompression()
    {
        var child = BuildZipBytes(
            ("fabric.mod.json", """
                                {"schemaVersion":1,"id":"shared","version":"1",
                                 "dep\u0065nds":{"minecraft":"1.12.x || >=1.20.5-pre1  <1.21"}}
                                """));
        using var branch = new MemoryStream();
        using (var archive = new ZipArchive(branch, ZipArchiveMode.Create, true))
        {
            using (var metadata = archive.CreateEntry("fabric.mod.json").Open())
            {
                metadata.Write(
                    """
                    {"schemaVersion":1,"id":"branch","version":"1","depends":{"minecraft":"~1.20.5"},
                     "recommends":{"legacy-fabric-api":"*"},"jars":[{"file":"leaf.jar"}]}
                    """u8);
            }

            using var stored =
                archive.CreateEntry("leaf.jar", CompressionLevel.NoCompression).Open();
            stored.Write(child);
        }

        var root = BuildZipBytes(
            ("fabric.mod.json", """
                                {"schemaVersion":1,"id":"root","version":"1","depends":{"minecraft":">=1.14"},
                                 "jars":[{"file":"branch.jar"}]}
                                """),
            ("branch.jar", branch.ToArray()));
        using var input = new MemoryStream(root);
        var tree = JarParser.Default.Parse(input, cancellationToken: TestContext.CancellationToken);

        Assert.AreEqual(ModLoader.Fabric, tree.Mods.Single().Loader);
        var nested = tree.NestedJars.Single();
        Assert.AreEqual(ModLoader.LegacyFabric, nested.Mods.Single().Loader);
        Assert.AreSequenceEqual(
            [ModLoader.Fabric, ModLoader.LegacyFabric],
            nested.NestedJars.Single().Mods.Select(mod => mod.Loader).ToArray());
    }

    [TestMethod]
    public void NestedArchiveWithLongCommentPreservesParentAndSiblingData()
    {
        var child = BuildZipBytes(
            ("fabric.mod.json", """{"schemaVersion":1,"id":"inner","version":"1"}"""));
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, true))
        {
            archive.Comment = new string('x', 8192);
            using var entry = archive.CreateEntry("fabric.mod.json").Open();
            entry.Write("""{"schemaVersion":1,"id":"commented","version":"1"}"""u8);
        }

        var root = BuildZipBytes(
            ("fabric.mod.json", """
                                {"schemaVersion":1,"id":"parent","version":"1","jars":[{"file":"one.jar"},{"file":"two.jar"}]}
                                """),
            ("one.jar", stream.ToArray()),
            ("two.jar", child));
        using var input = new MemoryStream(root);
        var tree = JarParser.Default.Parse(input, cancellationToken: TestContext.CancellationToken);

        Assert.IsTrue(input.CanRead);
        Assert.AreSequenceEqual(
            ["parent", "commented", "inner"],
            tree.DescendantsAndSelf().Select(jar => jar.Mods.Single().Id).ToArray());
    }

    [TestMethod]
    public void ParsesQuiltModAndNestedJars()
    {
        var nested = BuildZipBytes(
            ("fabric.mod.json", """
                                {
                                  "schemaVersion": 1,
                                  "id": "q-embedded",
                                  "version": "0.5.0"
                                }
                                """));

        var jarPath = Path.Combine(_root, "quilt-mod.jar");
        WriteZip(
            jarPath,
            ("quilt.mod.json", """
                               {
                                 "schema_version": 1,
                                 "quilt_loader": {
                                   "group": "com.example",
                                   "id": "quiltmod",
                                   "version": "3.1.0",
                                   "metadata": {
                                     "name": "Quilt Mod",
                                     "contributors": { "AuthorOne": "Owner" }
                                   },
                                   "jars": ["META-INF/jars/q-embedded.jar"],
                                   "depends": [
                                     { "id": "q-embedded", "versions": ">=0.5.0" }
                                   ]
                                 }
                               }
                               """),
            ("META-INF/jars/q-embedded.jar", nested));

        var tree = JarParser.Default.Parse(jarPath, TestContext.CancellationToken);

        Assert.HasCount(1, tree.Mods);
        Assert.AreEqual(ModLoader.Quilt, tree.Mods[0].Loader);
        Assert.AreEqual("quiltmod", tree.Mods[0].Id);
        Assert.AreEqual("Quilt Mod", tree.Mods[0].Name);
        Assert.HasCount(1, tree.NestedJars);
        Assert.AreEqual(JarInJarSource.Quilt, tree.NestedJars[0].Source);
        Assert.IsTrue(
            tree.GetDependencyLinks().Single(l => l.Dependency.ModId == "q-embedded").IsResolved);
    }

    [TestMethod]
    public void ParsesNeoForgeJarJarAndResolvesManifestVersion()
    {
        var nested = BuildZipBytes(
            ("META-INF/MANIFEST.MF", "Manifest-Version: 1.0\r\nImplementation-Version: 0.9.1\r\n"));

        var jarPath = Path.Combine(_root, "neoforge-mod.jar");
        WriteZip(
            jarPath,
            ("META-INF/MANIFEST.MF", "Manifest-Version: 1.0\r\nImplementation-Version: 5.2.0\r\n"),
            ("META-INF/neoforge.mods.toml", """
                                            modLoader="javafml"
                                            loaderVersion="[4,)"
                                            [[mods]]
                                            modId="nf_demo"
                                            version="${file.jarVersion}"
                                            displayName="NeoForge Demo"
                                            """),
            ("META-INF/jarjar/metadata.json", """
                                              {
                                                "jars": [
                                                  {
                                                    "identifier": { "group": "org.example", "artifact": "core-lib" },
                                                    "version": { "range": "[0.9,)", "artifactVersion": "0.9.1" },
                                                    "path": "META-INF/jarjar/core-lib.jar"
                                                  }
                                                ]
                                              }
                                              """),
            ("META-INF/jarjar/core-lib.jar", nested));

        var tree = JarParser.Default.Parse(jarPath, TestContext.CancellationToken);

        Assert.HasCount(1, tree.Mods);
        Assert.AreEqual(ModLoader.NeoForge, tree.Mods[0].Loader);
        Assert.AreEqual("5.2.0", tree.Mods[0].Version);
        Assert.HasCount(1, tree.NestedJars);
        Assert.AreEqual(JarInJarSource.JarJar, tree.NestedJars[0].Source);
        Assert.AreEqual("org.example:core-lib:0.9.1", tree.NestedJars[0].Artifact?.ToString());
    }

    [TestMethod]
    public void FmlCacheAnnotationSupplementsLegacyForgeWithoutOverridingMcModInfo()
    {
        var jarPath = Path.Combine(_root, "legacy-forge.jar");
        WriteZip(
            jarPath,
            ("mcmod.info", """
                           [
                             {
                               "modid": "knownmod",
                               "name": "Known From McModInfo",
                               "version": "1.0.0"
                             }
                           ]
                           """),
            ("META-INF/fml_cache_annotation.json", """
                                                   {
                                                     "com/example/KnownMod": {
                                                       "annotations": [
                                                         {
                                                           "name": "Lnet/minecraftforge/fml/common/Mod;",
                                                           "values": {
                                                             "modid": { "value": "knownmod" },
                                                             "name": { "value": "Should Not Override" },
                                                             "version": { "value": "9.9.9" },
                                                             "acceptedMinecraftVersions": { "value": "[1.12,1.13)" },
                                                             "dependencies": { "value": "required-after:cofhcore@[4.6,)" }
                                                           }
                                                         }
                                                       ]
                                                     },
                                                     "com/example/ExtraMod": {
                                                       "annotations": [
                                                         {
                                                           "name": "Lnet/minecraftforge/fml/common/Mod;",
                                                           "values": {
                                                             "modid": { "value": "extramod" },
                                                             "name": { "value": "Extra Mod" },
                                                             "version": { "value": "2.3.4" },
                                                             "dependencies": { "value": "required-after:baubles@[1.5,);after:jei" }
                                                           }
                                                         }
                                                       ]
                                                     }
                                                   }
                                                   """));

        var tree = JarParser.Default.Parse(jarPath, TestContext.CancellationToken);

        Assert.HasCount(2, tree.Mods);
        var known = tree.Mods.Single(m => m.Id == "knownmod");
        var extra = tree.Mods.Single(m => m.Id == "extramod");
        Assert.AreEqual("Known From McModInfo", known.Name);
        Assert.AreEqual("1.0.0", known.Version);
        Assert.IsTrue(
            known.Dependencies.Any(d =>
                d.ModId == "minecraft"
                && d.VersionRange == "[1.12,1.13)"
                && d.Kind == DependencyKind.Required));
        Assert.IsTrue(
            known.Dependencies.Any(d =>
                d.ModId == "cofhcore"
                && d.VersionRange == "[4.6,)"
                && d.Kind == DependencyKind.Required));
        Assert.AreEqual("Extra Mod", extra.Name);
        Assert.AreEqual("2.3.4", extra.Version);
        Assert.IsTrue(
            extra.Dependencies.Any(d =>
                d.ModId == "baubles"
                && d.VersionRange == "[1.5,)"
                && d.Kind == DependencyKind.Required));
    }

    [TestMethod]
    public void LiteModEnrichedByMcModInfoDoesNotCreateDuplicateForgeMod()
    {
        var jarPath = Path.Combine(_root, "voxelmap.litemod");
        WriteZip(
            jarPath,
            ("litemod.json", """
                             {
                               "name": "VoxelMap",
                               "version": "1.7.0",
                               "mcversion": "1.12.2"
                             }
                             """),
            ("mcmod.info", """
                           [
                             {
                               "modid": "VoxelMap",
                               "name": "VoxelMap",
                               "description": "Minimap mod",
                               "authorList": ["MamiyaOtaru"]
                             }
                           ]
                           """));

        var tree = JarParser.Default.Parse(jarPath, TestContext.CancellationToken);

        Assert.HasCount(1, tree.Mods);
        Assert.AreEqual(ModLoader.LiteLoader, tree.Mods[0].Loader);
        Assert.AreEqual("Minimap mod", tree.Mods[0].Description);
        Assert.AreEqual("MamiyaOtaru", tree.Mods[0].Authors[0]);
    }

    [TestMethod]
    public void ShallowParserSkipsNestedJarsAndRecordsMissingEntryProblemInFullMode()
    {
        var jarPath = Path.Combine(_root, "missing-nested.jar");
        WriteZip(
            jarPath,
            ("fabric.mod.json", """
                                {
                                  "schemaVersion": 1,
                                  "id": "brokenjij",
                                  "version": "1.0.0",
                                  "jars": [{ "file": "META-INF/jars/does-not-exist.jar" }]
                                }
                                """));

        var shallow = new JarParser(
            JarParserOptions.Default with
            {
                ScanNestedJars = false
            }).Parse(jarPath, TestContext.CancellationToken);
        Assert.IsEmpty(shallow.NestedJars);

        var full = JarParser.Default.Parse(jarPath, TestContext.CancellationToken);
        Assert.HasCount(1, full.NestedJars);
        Assert.AreEqual(JarProblemKind.MissingEntry, full.NestedJars[0].Problems[0].Kind);
    }

    [TestMethod]
    public async Task ParseManyAsyncPreservesOrderAndIsolatesFailures()
    {
        var validPath = Path.Combine(_root, "valid.jar");
        var corruptPath = Path.Combine(_root, "corrupt.jar");
        WriteZip(
            validPath,
            ("fabric.mod.json", """{"schemaVersion":1,"id":"okmod","version":"1.0.0"}"""));
        await File.WriteAllTextAsync(corruptPath, "not a zip", TestContext.CancellationToken);

        var results = await JarParser.Default.ParseManyAsync(
            [validPath, corruptPath],
            cancellationToken: TestContext.CancellationToken);

        Assert.HasCount(2, results);
        var validResult = results[0];
        Assert.IsTrue(validResult.Succeeded);
        Assert.AreEqual("okmod", validResult.Jar.Mods[0].Id);
        Assert.IsFalse(results[1].Succeeded);
        Assert.IsNotNull(results[1].Error);
    }

    [TestMethod]
    public void ParsesModsTomlDependencySide()
    {
        var jarPath = Path.Combine(_root, "sided-deps.jar");
        WriteZip(
            jarPath,
            ("META-INF/neoforge.mods.toml", """
                                            [[mods]]
                                            modId="sidedmod"
                                            version="1.0.0"
                                            [[dependencies.sidedmod]]
                                            modId="server_only_lib"
                                            type="required"
                                            side="SERVER"
                                            [[dependencies.sidedmod]]
                                            modId="client_only_lib"
                                            type="required"
                                            side="CLIENT"
                                            [[dependencies.sidedmod]]
                                            modId="both_lib"
                                            type="required"
                                            """));

        var tree = JarParser.Default.Parse(jarPath, TestContext.CancellationToken);
        var deps = tree.Mods.Single().Dependencies;

        Assert.AreEqual(DependencySide.Server, deps.Single(d => d.ModId == "server_only_lib").Side);
        Assert.AreEqual(DependencySide.Client, deps.Single(d => d.ModId == "client_only_lib").Side);
        Assert.AreEqual(DependencySide.Both, deps.Single(d => d.ModId == "both_lib").Side);
    }

    [TestMethod]
    public void ParseObservesCancellationForRootOnlyAndShallowArchives()
    {
        var jarPath = Path.Combine(_root, "root-only.jar");
        WriteZip(
            jarPath,
            ("fabric.mod.json", """{"schemaVersion":1,"id":"rootonly","version":"1.0.0"}"""),
            ("quilt.mod.json",
                """{"schema_version":1,"quilt_loader":{"id":"rootonly","version":"1.0.0"}}"""));

        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        var shallow = new JarParser(
            JarParserOptions.Default with
            {
                ScanNestedJars = false
            });
        Assert.ThrowsExactly<OperationCanceledException>(() => shallow.Parse(
            jarPath,
            cancelled.Token));
        Assert.ThrowsExactly<OperationCanceledException>(() =>
            JarParser.Default.Parse(jarPath, cancelled.Token));

        using var midWalk = new CancellationTokenSource();
        var secondReaderCalled = false;
        var parser = new JarParser(
            JarParserOptions.Default with
            {
                ScanNestedJars = false,
                MetadataReaders =
                [
                    new CancelingReader("fabric.mod.json", midWalk),
                    new TrackingReader("quilt.mod.json", () => secondReaderCalled = true)
                ]
            });

        Assert.ThrowsExactly<OperationCanceledException>(() => parser.Parse(
            jarPath,
            midWalk.Token));
        Assert.IsFalse(secondReaderCalled);
    }

    [TestMethod]
    public void DependencyLinkerRespectsDirectionalLoaderCompatibility()
    {
        var quiltOnlyNested = BuildZipBytes(
            ("quilt.mod.json", """
                               {
                                 "schema_version": 1,
                                 "quilt_loader": {
                                   "group": "com.example",
                                   "id": "quilt-only-lib",
                                   "version": "1.0.0"
                                 }
                               }
                               """));

        var jarPath = Path.Combine(_root, "fabric-with-quilt-only-nested.jar");
        WriteZip(
            jarPath,
            ("fabric.mod.json", """
                                {
                                  "schemaVersion": 1,
                                  "id": "fabricmod",
                                  "version": "1.0.0",
                                  "depends": { "quilt-only-lib": "*" },
                                  "jars": [{ "file": "META-INF/jars/quilt-only-lib.jar" }]
                                }
                                """),
            ("META-INF/jars/quilt-only-lib.jar", quiltOnlyNested));

        var tree = JarParser.Default.Parse(jarPath, TestContext.CancellationToken);
        var link = tree.GetDependencyLinks().Single(l => l.Dependency.ModId == "quilt-only-lib");
        Assert.IsFalse(link.IsResolved);
    }

    [TestMethod]
    public void ManifestVersionResolvesLegacyVersionPlaceholders()
    {
        var atPlaceholderPath = Path.Combine(_root, "legacy-at-version.jar");
        WriteZip(
            atPlaceholderPath,
            ("META-INF/MANIFEST.MF",
                "Manifest-Version: 1.0\r\nImplementation-Version: 1.12.2-4.2.0\r\n"),
            ("mcmod.info", """
                           [
                             {
                               "modid": "atvermod",
                               "name": "At Version Mod",
                               "version": "@VERSION@"
                             }
                           ]
                           """));

        var dollarPlaceholderPath = Path.Combine(_root, "legacy-dollar-version.jar");
        WriteZip(
            dollarPlaceholderPath,
            ("META-INF/MANIFEST.MF", "Manifest-Version: 1.0\r\nImplementation-Version: 2.5.1\r\n"),
            ("mcmod.info", """
                           [
                             {
                               "modid": "dollarvermod",
                               "name": "Dollar Version Mod",
                               "version": "${version}"
                             }
                           ]
                           """));

        Assert.AreEqual(
            "1.12.2-4.2.0",
            JarParser
                .Default.Parse(atPlaceholderPath, TestContext.CancellationToken)
                .Mods.Single()
                .Version);
        Assert.AreEqual(
            "2.5.1",
            JarParser
                .Default.Parse(dollarPlaceholderPath, TestContext.CancellationToken)
                .Mods.Single()
                .Version);
    }

    [TestMethod]
    public void ReadsIconPathsAcrossLoadersAndExtractsEntryWithCacheHit()
    {
        byte[] iconBytes = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        var fabricPath = Path.Combine(_root, "icon-fabric.jar");
        WriteZip(
            fabricPath,
            ("fabric.mod.json", """
                                {
                                  "schemaVersion": 1,
                                  "id": "iconmod",
                                  "version": "1.0.0",
                                  "icon": { "32": "assets/icon-32.png", "128": "assets/icon-128.png" }
                                }
                                """),
            ("assets/icon-128.png", iconBytes));

        var tree = JarParser.Default.Parse(fabricPath, TestContext.CancellationToken);
        Assert.AreEqual("assets/icon-128.png", tree.Mods.Single().IconPath);

        var outPath = Path.Combine(_root, "extracted.png");
        var first = JarParser.TryExtractEntry(
            fabricPath,
            [tree.Mods.Single().IconPath!, "pack.png"],
            (_, _, _) => outPath);
        Assert.AreEqual(outPath, first);
        Assert.AreSequenceEqual(iconBytes, File.ReadAllBytes(outPath));

        // Overwrite cached file with sentinel to prove cache hit skips decompression.
        byte[] sentinel = [1, 2, 3];
        File.WriteAllBytes(outPath, sentinel);
        var second = JarParser.TryExtractEntry(
            fabricPath,
            [tree.Mods.Single().IconPath!, "pack.png"],
            (_, _, _) => outPath);
        Assert.AreEqual(outPath, second);
        Assert.AreSequenceEqual(sentinel, File.ReadAllBytes(outPath));
    }

    private static void WriteZip(string path, params (string Name, object Content)[] entries)
    {
        File.WriteAllBytes(path, BuildZipBytes(entries));
    }

    private static byte[] BuildZipBytes(params (string Name, object Content)[] entries)
    {
        using var ms = new MemoryStream();
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Create, true))
        {
            foreach (var (name, content) in entries)
            {
                var entry = archive.CreateEntry(name);
                using var stream = entry.Open();
                var bytes = content switch
                {
                    byte[] raw => raw,
                    string text => Encoding.UTF8.GetBytes(text),
                    _ => throw new ArgumentOutOfRangeException(nameof(content))
                };
                stream.Write(bytes);
            }
        }

        return ms.ToArray();
    }

    private sealed class CancelingReader(string entryPath, CancellationTokenSource cts)
        : IJarMetadataReader
    {
        public string EntryPath => entryPath;

        public void Read(ReadOnlySpan<byte> content, IJarMetadataSink sink)
        {
            cts.Cancel();
        }
    }

    private sealed class TrackingReader(string entryPath, Action onRead) : IJarMetadataReader
    {
        public string EntryPath => entryPath;

        public void Read(ReadOnlySpan<byte> content, IJarMetadataSink sink)
        {
            onRead();
        }
    }
}