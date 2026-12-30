using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace PCL.Test.Instance;

[TestClass]
public sealed class LocalModParserTest
{
    private string _root = null!;

    [TestInitialize]
    public void Initialize()
    {
        _root = Path.Combine(
            Path.GetTempPath(),
            "PCLTest",
            "LocalModParser",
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
    public void ParsesFabricJarInJarAndExcludesBundledDependencies()
    {
        var nestedBytes = BuildZipBytes(
            ("fabric.mod.json", """
                                {
                                  "schemaVersion": 1,
                                  "id": "bundled-lib",
                                  "version": "2.1.0",
                                  "name": "Bundled Library",
                                  "provides": ["bundled-alias"]
                                }
                                """));

        var modPath = Path.Combine(_root, "root-fabric.jar");
        WriteZip(
            modPath,
            ("fabric.mod.json", """
                                {
                                  "schemaVersion": 1,
                                  "id": "rootmod",
                                  "version": "1.2.3",
                                  "name": "Root Fabric Mod",
                                  "description": "Tests JiJ parsing",
                                  "authors": ["Alice", { "name": "Bob" }],
                                  "contact": { "homepage": "https://example.com/rootmod" },
                                  "depends": {
                                    "fabricloader": ">=0.16.0",
                                    "minecraft": "1.21.1",
                                    "bundled-lib": "*",
                                    "external-api": ">=1.0.0"
                                  },
                                  "jars": [
                                    { "file": "META-INF/jars/bundled-lib-2.1.0.jar" }
                                  ]
                                }
                                """),
            ("META-INF/jars/bundled-lib-2.1.0.jar", nestedBytes));

        var file = new LocalComp.LocalCompFile(modPath);
        file.Load();

        Assert.AreEqual(LocalComp.LocalCompFile.LocalFileStatus.Fine, file.State);
        Assert.AreEqual("rootmod", file.ModId);
        Assert.AreEqual("Root Fabric Mod", file.Name);
        Assert.AreEqual("1.2.3", file.Version);
        Assert.AreEqual("Alice, Bob", file.Authors);
        Assert.AreEqual("https://example.com/rootmod", file.Url);
        Assert.IsTrue(file.HasEmbeddedJars);
        Assert.AreEqual(1, file.EmbeddedJarCount);
        Assert.IsTrue(file.ContainsModId("bundled-lib"));
        Assert.IsTrue(file.ContainsModId("bundled-alias"));
        Assert.IsTrue(file.MatchesAnyModId(["other", "bundled-alias"]));
        Assert.IsFalse(file.Dependencies.ContainsKey("bundled-lib"));
        Assert.IsFalse(file.Dependencies.ContainsKey("fabricloader"));
        Assert.AreEqual(">=1.0.0", file.Dependencies["external-api"]);
        Assert.AreEqual("1.21.1", file.Dependencies["minecraft"]);
    }

    [TestMethod]
    public void MultiLoaderArchiveSelectsPreferredLoaderSummary()
    {
        var modPath = Path.Combine(_root, "multi-loader.jar");
        WriteZip(
            modPath,
            ("fabric.mod.json", """
                                {
                                  "schemaVersion": 1,
                                  "id": "multimod",
                                  "version": "1.0.0-fabric",
                                  "name": "MultiMod Fabric",
                                  "depends": { "fabric-api": "*" }
                                }
                                """),
            ("META-INF/neoforge.mods.toml", """
                                            [[mods]]
                                            modId="multimod"
                                            version="1.0.0-neoforge"
                                            displayName="MultiMod NeoForge"
                                            [[dependencies.multimod]]
                                            modId="neoforge"
                                            type="required"
                                            versionRange="[21.1,)"
                                            [[dependencies.multimod]]
                                            modId="architectury"
                                            type="required"
                                            versionRange="[13.0,)"
                                            """));

        var fabricView = new LocalComp.LocalCompFile(modPath);
        fabricView.Load([Comp.CompLoaderType.Fabric]);
        Assert.AreEqual("1.0.0-fabric", fabricView.Version);
        Assert.IsTrue(fabricView.Dependencies.ContainsKey("fabric-api"));
        Assert.IsFalse(fabricView.Dependencies.ContainsKey("architectury"));

        var neoForgeView = new LocalComp.LocalCompFile(modPath);
        neoForgeView.Load([Comp.CompLoaderType.NeoForge]);
        Assert.AreEqual("1.0.0-neoforge", neoForgeView.Version);
        Assert.IsTrue(neoForgeView.Dependencies.ContainsKey("architectury"));
        Assert.IsFalse(neoForgeView.Dependencies.ContainsKey("fabric-api"));
    }

    [TestMethod]
    public void ScanInstalledModsIncludesJarInJarAndIgnoresDisabledMods()
    {
        var nestedBytes = BuildZipBytes(
            ("fabric.mod.json", """
                                {
                                  "schemaVersion": 1,
                                  "id": "mixinextras",
                                  "version": "0.4.1",
                                  "provides": ["mixinextras-alias"]
                                }
                                """));
        WriteZip(
            Path.Combine(_root, "parent.jar"),
            ("fabric.mod.json", """
                                {
                                  "schemaVersion": 1,
                                  "id": "parentmod",
                                  "version": "1.0.0",
                                  "jars": [{ "file": "META-INF/jars/mixinextras.jar" }]
                                }
                                """),
            ("META-INF/jars/mixinextras.jar", nestedBytes));

        WriteZip(
            Path.Combine(_root, "disabled.jar.disabled"),
            ("fabric.mod.json", """
                                {
                                  "schemaVersion": 1,
                                  "id": "disabledmod",
                                  "version": "1.0.0"
                                }
                                """));

        var installed = CompDependency.ScanInstalledMods(_root);

        Assert.IsTrue(installed.Any(m => m.ModId == "parentmod"));
        Assert.IsTrue(installed.Any(m => m.ModId == "mixinextras"));
        Assert.IsTrue(installed.Any(m => m.ModId == "mixinextras-alias"));
        Assert.IsFalse(installed.Any(m => m.ModId == "disabledmod"));
    }

    [TestMethod]
    public void SearchAndInfoLinesSurfaceJarInJarDetails()
    {
        var nestedBytes = BuildZipBytes(
            ("fabric.mod.json", """
                                {
                                  "schemaVersion": 1,
                                  "id": "jij-submod",
                                  "version": "0.9.0",
                                  "name": "Special Embedded Lib"
                                }
                                """));
        var modPath = Path.Combine(_root, "host-mod.jar");
        WriteZip(
            modPath,
            ("fabric.mod.json", """
                                {
                                  "schemaVersion": 1,
                                  "id": "hostmod",
                                  "version": "2.0.0",
                                  "name": "Host Mod",
                                  "jars": [{ "file": "META-INF/jars/jij-submod.jar" }]
                                }
                                """),
            ("META-INF/jars/jij-submod.jar", nestedBytes));

        var entry = new LocalComp.LocalCompFile(modPath);
        entry.Load();

        var vm = new PageInstanceCompResourceViewModel
        {
            SearchText = "Special Embedded"
        };
        var searchResults = vm.FilterBySearch([entry]);
        Assert.HasCount(1, searchResults);

        var infoLines = PageInstanceCompResourceViewModel.BuildInfoLines(entry);
        Assert.IsTrue(
            infoLines.Any(line => line.Contains("Special Embedded Lib", StringComparison.Ordinal)));
    }

    [TestMethod]
    public void LocalArchiveIconExtractorInvalidatesCacheWhenArchiveChanges()
    {
        var path = Path.Combine(_root, "pack.zip");
        string? first = null;
        string? second = null;
        try
        {
            var stamp = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            WriteIcon([1, 2, 3, 4], stamp);
            var length = new FileInfo(path).Length;

            first = LocalArchiveIconExtractor.TryExtractIcon(path, false);
            Assert.IsNotNull(first);
            Assert.AreEqual(first, LocalArchiveIconExtractor.TryExtractIcon(path, false));

            File.WriteAllBytes(first, [1]);
            Assert.AreEqual(first, LocalArchiveIconExtractor.TryExtractIcon(path, false));
            CollectionAssert.AreEqual(
                new byte[]
                {
                    1,
                    2,
                    3,
                    4
                },
                File.ReadAllBytes(first));

            WriteIcon([4, 3, 2, 1], stamp);
            Assert.AreEqual(length, new FileInfo(path).Length);

            second = LocalArchiveIconExtractor.TryExtractIcon(path, false);
            Assert.IsNotNull(second);
            Assert.AreNotEqual(first, second);
            CollectionAssert.AreEqual(
                new byte[]
                {
                    4,
                    3,
                    2,
                    1
                },
                File.ReadAllBytes(second));
        }
        finally
        {
            if (first is not null && File.Exists(first))
                File.Delete(first);
            if (second is not null && File.Exists(second))
                File.Delete(second);
        }

        void WriteIcon(byte[] bytes, DateTime stamp)
        {
            WriteZip(path, ("pack.png", bytes));
            File.SetLastWriteTimeUtc(path, stamp);
        }
    }

    [TestMethod]
    public void LocalArchiveIconExtractorReadsTomlLogoWithTrailingComment()
    {
        var modPath = Path.Combine(_root, "commented-logo.jar");
        byte[] iconBytes = [0x89, 0x50, 0x4E, 0x47];
        WriteZip(
            modPath,
            ("META-INF/neoforge.mods.toml", """
                                            [[mods]]
                                            modId="logotest"
                                            logoFile = "assets/logo.png" # inline comment
                                            """),
            ("assets/logo.png", iconBytes));

        var extracted = LocalArchiveIconExtractor.TryExtractIcon(modPath, true);
        try
        {
            Assert.IsNotNull(extracted);
            CollectionAssert.AreEqual(iconBytes, File.ReadAllBytes(extracted));
        }
        finally
        {
            if (extracted is not null && File.Exists(extracted))
                File.Delete(extracted);
        }
    }

    [TestMethod]
    public void QuiltPreferenceSelectsExactQuiltMetadataBeforeCompatibleFabric()
    {
        var dualPath = Path.Combine(_root, "dual-fabric-quilt.jar");
        WriteZip(
            dualPath,
            ("fabric.mod.json", """
                                {
                                  "schemaVersion": 1,
                                  "id": "dualmod",
                                  "version": "1.0.0-fabric",
                                  "name": "DualMod Fabric",
                                  "depends": { "fabric-api": "*" }
                                }
                                """),
            ("quilt.mod.json", """
                               {
                                 "schema_version": 1,
                                 "quilt_loader": {
                                   "group": "com.example",
                                   "id": "dualmod",
                                   "version": "1.0.0-quilt",
                                   "metadata": { "name": "DualMod Quilt" },
                                   "depends": [
                                     { "id": "quilted_fabric_api", "versions": "*" }
                                   ]
                                 }
                               }
                               """));

        var quiltView = new LocalComp.LocalCompFile(dualPath);
        quiltView.Load([Comp.CompLoaderType.Quilt]);
        Assert.AreEqual("1.0.0-quilt", quiltView.Version);
        Assert.AreEqual("DualMod Quilt", quiltView.Name);
        Assert.IsTrue(quiltView.Dependencies.ContainsKey("quilted_fabric_api"));
        Assert.IsFalse(quiltView.Dependencies.ContainsKey("fabric-api"));

        var fabricOnlyPath = Path.Combine(_root, "fabric-only.jar");
        WriteZip(
            fabricOnlyPath,
            ("fabric.mod.json", """
                                {
                                  "schemaVersion": 1,
                                  "id": "fabriconly",
                                  "version": "2.0.0-fabric",
                                  "name": "Fabric Only"
                                }
                                """));

        var fallbackView = new LocalComp.LocalCompFile(fabricOnlyPath);
        fallbackView.Load([Comp.CompLoaderType.Quilt]);
        Assert.AreEqual("2.0.0-fabric", fallbackView.Version);
        Assert.AreEqual("Fabric Only", fallbackView.Name);
    }

    [TestMethod]
    public void ModsTomlExcludesServerOnlyDependenciesFromClientRequirements()
    {
        var modPath = Path.Combine(_root, "server-dep-mod.jar");
        WriteZip(
            modPath,
            ("META-INF/mods.toml", """
                                   [[mods]]
                                   modId="clienttest"
                                   version="1.0.0"
                                   displayName="Client Test"
                                   [[dependencies.clienttest]]
                                   modId="forge"
                                   mandatory=true
                                   versionRange="[47,)"
                                   [[dependencies.clienttest]]
                                   modId="server_only_dep"
                                   mandatory=true
                                   versionRange="[1.0,)"
                                   side="SERVER"
                                   [[dependencies.clienttest]]
                                   modId="client_dep"
                                   mandatory=true
                                   versionRange="[2.0,)"
                                   side="CLIENT"
                                   [[dependencies.clienttest]]
                                   modId="both_dep"
                                   mandatory=true
                                   versionRange="[3.0,)"
                                   side="BOTH"
                                   """));

        var file = new LocalComp.LocalCompFile(modPath);
        file.Load([Comp.CompLoaderType.Forge]);

        Assert.IsFalse(file.Dependencies.ContainsKey("server_only_dep"));
        Assert.AreEqual("[2.0,)", file.Dependencies["client_dep"]);
        Assert.AreEqual("[3.0,)", file.Dependencies["both_dep"]);
    }

    [TestMethod]
    public async Task GetLogoExtractsLocalIconAsynchronouslyAndNotifiesUpdate()
    {
        var packPath = Path.Combine(_root, "async-icon.zip");
        byte[] iconBytes = [0x89, 0x50, 0x4E, 0x47];
        WriteZip(packPath, ("pack.png", iconBytes));

        var file = new LocalComp.LocalCompFile(packPath);
        file.Load();

        var updated =
            new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        file.OnCompUpdate += _ => updated.TrySetResult(true);

        var initialLogo = file.GetLogo();
        Assert.IsTrue(initialLogo.EndsWith("Icons/NoIcon.png", StringComparison.Ordinal));

        var completed = await Task.WhenAny(updated.Task, Task.Delay(TimeSpan.FromSeconds(5)));
        Assert.AreSame(updated.Task, completed);

        var extractedLogo = file.GetLogo();
        try
        {
            Assert.IsTrue(File.Exists(extractedLogo));
            CollectionAssert.AreEqual(iconBytes, await File.ReadAllBytesAsync(extractedLogo));
        }
        finally
        {
            if (File.Exists(extractedLogo))
                File.Delete(extractedLogo);
        }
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
}