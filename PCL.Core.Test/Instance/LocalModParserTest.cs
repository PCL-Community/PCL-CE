using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using McModInfo.Parser;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace PCL.Core.Test.Instance;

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
        Assert.IsFalse(file.Dependencies.ContainsKey("bundled-lib"));
        Assert.IsFalse(file.Dependencies.ContainsKey("fabricloader"));
        Assert.AreEqual(">=1.0.0", file.Dependencies["external-api"]);
        Assert.AreEqual("1.21.1", file.Dependencies["minecraft"]);
    }

    [TestMethod]
    public void ParsesNeoForgeJarJarAndResolvesManifestJarVersion()
    {
        var nestedLibBytes = BuildZipBytes(
            ("META-INF/MANIFEST.MF", "Manifest-Version: 1.0\r\nImplementation-Version: 0.4.0\r\n"));

        var modPath = Path.Combine(_root, "neoforge-mod.jar");
        WriteZip(
            modPath,
            ("META-INF/MANIFEST.MF", "Manifest-Version: 1.0\r\nImplementation-Version: 4.5.6\r\n"),
            ("META-INF/neoforge.mods.toml", """
                modLoader="javafml"
                loaderVersion="[4,)"
                license="MIT"
                [[mods]]
                modId="nfmod"
                version="${file.jarVersion}"
                displayName="NeoForge Test Mod"
                displayURL="https://example.com/nf"
                authors="Tester"
                description='''
                Line 1
                Line 2
                '''
                [[dependencies.nfmod]]
                modId="neoforge"
                type="required"
                versionRange="[21.1,)"
                [[dependencies.nfmod]]
                modId="curios"
                type="required"
                versionRange="[9.0,)"
                [[dependencies.nfmod]]
                modId="jei"
                type="optional"
                versionRange="[19.0,)"
                """),
            ("META-INF/jarjar/metadata.json", """
                {
                  "jars": [
                    {
                      "identifier": { "group": "com.example", "artifact": "helper-lib" },
                      "version": { "range": "[0.4.0,)", "artifactVersion": "0.4.0" },
                      "path": "META-INF/jarjar/helper-lib-0.4.0.jar"
                    }
                  ]
                }
                """),
            ("META-INF/jarjar/helper-lib-0.4.0.jar", nestedLibBytes));

        var file = new LocalComp.LocalCompFile(modPath);
        file.Load();

        Assert.AreEqual("nfmod", file.ModId);
        Assert.AreEqual("NeoForge Test Mod", file.Name);
        Assert.AreEqual("4.5.6", file.Version);
        Assert.AreEqual("Tester", file.Authors);
        Assert.AreEqual("https://example.com/nf", file.Url);
        Assert.IsTrue(file.DetectedLoaders.Contains(ModLoader.NeoForge));
        Assert.IsTrue(file.HasEmbeddedJars);
        Assert.AreEqual(1, file.EmbeddedJarCount);
        Assert.AreEqual("com.example:helper-lib:0.4.0", file.NestedJars[0].Artifact?.ToString());
        Assert.AreEqual("[9.0,)", file.Dependencies["curios"]);
        Assert.IsFalse(file.Dependencies.ContainsKey("jei"));
        Assert.IsFalse(file.Dependencies.ContainsKey("neoforge"));
    }

    [TestMethod]
    public void ParsesFmlCacheAnnotationFallback()
    {
        var modPath = Path.Combine(_root, "legacy-fml.jar");
        WriteZip(
            modPath,
            ("META-INF/fml_cache_annotation.json", """
                {
                  "com/example/LegacyMod": {
                    "annotations": [
                      {
                        "name": "Lnet/minecraftforge/fml/common/Mod;",
                        "values": {
                          "modid": { "value": "legacyfml" },
                          "name": { "value": "Legacy FML Mod" },
                          "version": { "value": "1.12.2-1.0" },
                          "acceptedMinecraftVersions": { "value": "[1.12,1.12.2]" },
                          "dependencies": { "value": "required-after:baubles@[1.5,);after:jei" }
                        }
                      }
                    ]
                  }
                }
                """));

        var file = new LocalComp.LocalCompFile(modPath);
        file.Load();

        Assert.AreEqual("legacyfml", file.ModId);
        Assert.AreEqual("Legacy FML Mod", file.Name);
        Assert.AreEqual("1.12.2-1.0", file.Version);
        Assert.AreEqual("[1.5,)", file.Dependencies["baubles"]);
        Assert.IsFalse(file.Dependencies.ContainsKey("jei"));
    }

    [TestMethod]
    public void PreferredLoaderSelectsMatchingMetadataOnMultiLoaderJar()
    {
        var modPath = Path.Combine(_root, "multiloader.jar");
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
    [DataRow(false)]
    [DataRow(true)]
    public void DependenciesExcludeEmbeddedModOnlyWhenALaterCandidateSatisfiesVersion(bool includeSatisfyingCandidate)
    {
        var entries = new List<(string Name, object Content)>
        {
            ("fabric.mod.json", """
                {
                  "schemaVersion": 1,
                  "id": "hostmod",
                  "version": "1.0.0",
                  "depends": {
                    "bundled-lib": ">=2.0.0",
                    "external-api": ">=1.0.0"
                  },
                  "jars": [{ "file": "META-INF/jars/01-old.jar" }]
                }
                """),
            ("META-INF/jars/01-old.jar", BuildZipBytes(
                ("fabric.mod.json", """
                    {
                      "schemaVersion": 1,
                      "id": "bundled-lib",
                      "version": "1.0.0"
                    }
                    """)))
        };
        if (includeSatisfyingCandidate)
        {
            entries[0] = ("fabric.mod.json", """
                {
                  "schemaVersion": 1,
                  "id": "hostmod",
                  "version": "1.0.0",
                  "depends": {
                    "bundled-lib": ">=2.0.0",
                    "external-api": ">=1.0.0"
                  },
                  "jars": [
                    { "file": "META-INF/jars/01-old.jar" },
                    { "file": "META-INF/jars/02-new.jar" }
                  ]
                }
                """);
            entries.Add(("META-INF/jars/02-new.jar", BuildZipBytes(
                ("fabric.mod.json", """
                    {
                      "schemaVersion": 1,
                      "id": "bundled-lib",
                      "version": "2.1.0"
                    }
                    """))));
        }

        var modPath = Path.Combine(_root, "versioned-host.jar");
        WriteZip(modPath, entries.ToArray());

        var file = new LocalComp.LocalCompFile(modPath);
        file.Load();

        Assert.AreEqual(LocalComp.LocalCompFile.LocalFileStatus.Fine, file.State);
        Assert.AreEqual("hostmod", file.ModId);
        Assert.AreEqual(includeSatisfyingCandidate ? 2 : 1, file.EmbeddedJarCount);
        Assert.AreEqual("1.0.0", file.NestedJars[0].Mods.Single().Version);
        Assert.IsTrue(file.ContainsModId("bundled-lib"));
        Assert.AreEqual(!includeSatisfyingCandidate, file.Dependencies.ContainsKey("bundled-lib"));
        if (includeSatisfyingCandidate)
            Assert.AreEqual("2.1.0", file.NestedJars[1].Mods.Single().Version);
        else
            Assert.AreEqual(">=2.0.0", file.Dependencies["bundled-lib"]);
        Assert.AreEqual(">=1.0.0", file.Dependencies["external-api"]);
    }

    [TestMethod]
    public void ScanInstalledModsExcludesDisabledHostAndItsEmbeddedMods()
    {
        var nestedBytes = BuildZipBytes(
            ("fabric.mod.json", """
                {
                  "schemaVersion": 1,
                  "id": "disabled-lib",
                  "version": "1.0.0",
                  "provides": ["disabled-alias"]
                }
                """));
        var modPath = Path.Combine(_root, "disabled-host.jar.disabled");
        WriteZip(
            modPath,
            ("fabric.mod.json", """
                {
                  "schemaVersion": 1,
                  "id": "disabled-host",
                  "version": "1.0.0",
                  "jars": [{ "file": "META-INF/jars/disabled-lib.jar" }]
                }
                """),
            ("META-INF/jars/disabled-lib.jar", nestedBytes));
        WriteZip(
            Path.Combine(_root, "enabled.jar"),
            ("fabric.mod.json", """
                {
                  "schemaVersion": 1,
                  "id": "enabled-mod",
                  "version": "1.0.0"
                }
                """));

        var file = new LocalComp.LocalCompFile(modPath);
        file.Load();

        Assert.AreEqual(LocalComp.LocalCompFile.LocalFileStatus.Disabled, file.State);
        Assert.AreEqual("disabled-host", file.ModId);
        Assert.AreEqual(1, file.EmbeddedJarCount);
        Assert.IsTrue(file.ContainsModId("disabled-lib"));

        var installed = CompDependency.ScanInstalledMods(_root);

        Assert.HasCount(1, installed);
        Assert.AreEqual("enabled-mod", installed.Single().ModId);
        Assert.IsFalse(installed.Any(m => m.ModId == "disabled-host"));
        Assert.IsFalse(installed.Any(m => m.ModId == "disabled-lib"));
        Assert.IsFalse(installed.Any(m => m.ModId == "disabled-alias"));
    }

    [TestMethod]
    [DataRow(Comp.CompLoaderType.Fabric)]
    [DataRow(Comp.CompLoaderType.NeoForge)]
    public void ScanInstalledModsExcludesMinecraftMismatchedHostAndItsDescendants(Comp.CompLoaderType loader)
    {
        var grandchild = BuildTargetedModZip(loader, "grandchild");
        var child = BuildTargetedModZip(loader, "child", nestedBytes: grandchild);
        File.WriteAllBytes(
            Path.Combine(_root, "host.jar"),
            BuildTargetedModZip(loader, "host", "1.20.1", child));
        File.WriteAllBytes(
            Path.Combine(_root, "compatible.jar"),
            BuildTargetedModZip(loader, "compatible"));

        var matching = CompDependency.ScanInstalledMods(_root, "1.20.1", [loader]);

        CollectionAssert.AreEquivalent(
            new[] { "host", "child", "grandchild", "compatible" },
            matching.Select(mod => mod.ModId).ToArray());

        var installed = CompDependency.ScanInstalledMods(_root, "1.21.1", [loader]);

        Assert.HasCount(1, installed);
        Assert.AreEqual("compatible", installed.Single().ModId);
        Assert.IsFalse(installed.Any(mod => mod.ModId == "host"));
        Assert.IsFalse(installed.Any(mod => mod.ModId == "child"));
        Assert.IsFalse(installed.Any(mod => mod.ModId == "grandchild"));
    }

    [TestMethod]
    [DataRow(Comp.CompLoaderType.Fabric)]
    [DataRow(Comp.CompLoaderType.NeoForge)]
    public void ScanInstalledModsExcludesLoaderMismatchedHostAndItsDescendants(Comp.CompLoaderType hostLoader)
    {
        var targetLoader = hostLoader == Comp.CompLoaderType.Fabric
            ? Comp.CompLoaderType.NeoForge
            : Comp.CompLoaderType.Fabric;
        var grandchild = BuildTargetedModZip(targetLoader, "grandchild");
        var child = BuildTargetedModZip(targetLoader, "child", nestedBytes: grandchild);
        File.WriteAllBytes(
            Path.Combine(_root, "host.jar"),
            BuildTargetedModZip(hostLoader, "host", nestedBytes: child));

        var unfiltered = CompDependency.ScanInstalledMods(_root);

        CollectionAssert.AreEquivalent(
            new[] { "host", "child", "grandchild" },
            unfiltered.Select(mod => mod.ModId).ToArray());

        File.WriteAllBytes(
            Path.Combine(_root, "compatible.jar"),
            BuildTargetedModZip(targetLoader, "compatible"));

        var installed = CompDependency.ScanInstalledMods(_root, "1.21.1", [targetLoader]);

        Assert.HasCount(1, installed);
        Assert.AreEqual("compatible", installed.Single().ModId);
        Assert.IsFalse(installed.Any(mod => mod.ModId == "host"));
        Assert.IsFalse(installed.Any(mod => mod.ModId == "child"));
        Assert.IsFalse(installed.Any(mod => mod.ModId == "grandchild"));
    }

    [TestMethod]
    public void ScanInstalledModsIncludesJarInJarMods()
    {
        var nestedBytes = BuildZipBytes(
            ("fabric.mod.json", """
                {
                  "schemaVersion": 1,
                  "id": "mixinextras",
                  "version": "0.4.1"
                }
                """));
        var modPath = Path.Combine(_root, "parent.jar");
        WriteZip(
            modPath,
            ("fabric.mod.json", """
                {
                  "schemaVersion": 1,
                  "id": "parentmod",
                  "version": "1.0.0",
                  "jars": [{ "file": "META-INF/jars/mixinextras.jar" }]
                }
                """),
            ("META-INF/jars/mixinextras.jar", nestedBytes));

        var installed = CompDependency.ScanInstalledMods(_root);

        Assert.IsTrue(installed.Any(m => m.ModId == "parentmod"));
        Assert.IsTrue(installed.Any(m => m.ModId == "mixinextras"));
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

    private static byte[] BuildTargetedModZip(
        Comp.CompLoaderType loader,
        string modId,
        string minecraftRange = "*",
        byte[]? nestedBytes = null)
    {
        var entries = new List<(string Name, object Content)>();
        if (loader == Comp.CompLoaderType.Fabric)
        {
            entries.Add(("fabric.mod.json", $$"""
                {
                  "schemaVersion": 1,
                  "id": "{{modId}}",
                  "version": "1.0.0",
                  "depends": { "minecraft": "{{minecraftRange}}" },
                  "jars": {{(nestedBytes is null ? "[]" : "[{\"file\":\"META-INF/jars/nested.jar\"}]")}}
                }
                """));
            if (nestedBytes is not null)
                entries.Add(("META-INF/jars/nested.jar", nestedBytes));
        }
        else
        {
            entries.Add(("META-INF/neoforge.mods.toml", $$"""
                modLoader="javafml"
                loaderVersion="[4,)"
                license="MIT"
                [[mods]]
                modId="{{modId}}"
                version="1.0.0"
                [[dependencies.{{modId}}]]
                modId="minecraft"
                type="required"
                versionRange="{{(minecraftRange == "*" ? "[1,)" : $"[{minecraftRange}]")}}"
                """));
            if (nestedBytes is not null)
            {
                entries.Add(("META-INF/jarjar/metadata.json", $$"""
                    {
                      "jars": [{
                        "identifier": { "group": "com.example", "artifact": "{{modId}}-nested" },
                        "version": { "range": "[1,)", "artifactVersion": "1.0.0" },
                        "path": "META-INF/jarjar/nested.jar"
                      }]
                    }
                    """));
                entries.Add(("META-INF/jarjar/nested.jar", nestedBytes));
            }
        }

        return BuildZipBytes(entries.ToArray());
    }

    private static void WriteZip(string path, params (string Name, object Content)[] entries)
    {
        File.WriteAllBytes(path, BuildZipBytes(entries));
    }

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
