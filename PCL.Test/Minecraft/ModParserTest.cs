using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.Minecraft.ModParser;

namespace PCL.Test.Minecraft;

[TestClass]
public sealed class ModParserTest
{
    private string _root = null!;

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

        var tree = JarParser.Default.Parse(jarPath);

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

        var tree = JarParser.Default.Parse(jarPath);

        Assert.HasCount(1, tree.Mods);
        Assert.AreEqual(ModLoader.Quilt, tree.Mods[0].Loader);
        Assert.AreEqual("quiltmod", tree.Mods[0].Id);
        Assert.AreEqual("Quilt Mod", tree.Mods[0].Name);
        Assert.HasCount(1, tree.NestedJars);
        Assert.AreEqual(JarInJarSource.Quilt, tree.NestedJars[0].Source);
        Assert.IsTrue(tree.GetDependencyLinks().Single(l => l.Dependency.ModId == "q-embedded").IsResolved);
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

        var tree = JarParser.Default.Parse(jarPath);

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
                          "version": { "value": "9.9.9" }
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

        var tree = JarParser.Default.Parse(jarPath);

        Assert.HasCount(2, tree.Mods);
        var known = tree.Mods.Single(m => m.Id == "knownmod");
        var extra = tree.Mods.Single(m => m.Id == "extramod");
        Assert.AreEqual("Known From McModInfo", known.Name);
        Assert.AreEqual("1.0.0", known.Version);
        Assert.AreEqual("Extra Mod", extra.Name);
        Assert.AreEqual("2.3.4", extra.Version);
        Assert.IsTrue(extra.Dependencies.Any(d => d.ModId == "baubles" && d.VersionRange == "[1.5,)" && d.Kind == DependencyKind.Required));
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

        var tree = JarParser.Default.Parse(jarPath);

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

        var shallow = new JarParser(JarParserOptions.Default with { ScanNestedJars = false }).Parse(jarPath);
        Assert.IsEmpty(shallow.NestedJars);

        var full = JarParser.Default.Parse(jarPath);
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
        await File.WriteAllTextAsync(corruptPath, "not a zip");

        var results = await JarParser.Default.ParseManyAsync([validPath, corruptPath]);

        Assert.HasCount(2, results);
        var validResult = results[0];
        Assert.IsTrue(validResult.Succeeded);
        Assert.AreEqual("okmod", validResult.Jar.Mods[0].Id);
        Assert.IsFalse(results[1].Succeeded);
        Assert.IsNotNull(results[1].Error);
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
