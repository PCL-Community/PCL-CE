using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.Minecraft.ModParser;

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
        Assert.IsTrue(infoLines.Any(line => line.Contains("Special Embedded Lib", StringComparison.Ordinal)));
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

            first = LocalArchiveIconExtractor.TryExtractIcon(path, isModArchive: false);
            Assert.IsNotNull(first);
            Assert.AreEqual(first, LocalArchiveIconExtractor.TryExtractIcon(path, isModArchive: false));

            WriteIcon([4, 3, 2, 1], stamp.AddMinutes(1));
            Assert.AreEqual(length, new FileInfo(path).Length);

            second = LocalArchiveIconExtractor.TryExtractIcon(path, isModArchive: false);
            Assert.IsNotNull(second);
            Assert.AreNotEqual(first, second);
            CollectionAssert.AreEqual(new byte[] { 4, 3, 2, 1 }, File.ReadAllBytes(second));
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

        var extracted = LocalArchiveIconExtractor.TryExtractIcon(modPath, isModArchive: true);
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

    private static void WriteZip(string path, params (string Name, object Content)[] entries)
        => File.WriteAllBytes(path, BuildZipBytes(entries));

    private static byte[] BuildZipBytes(params (string Name, object Content)[] entries)
    {
        using var ms = new MemoryStream();
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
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
