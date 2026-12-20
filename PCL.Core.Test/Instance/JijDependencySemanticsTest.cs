using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;
using McModInfo.Parser;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace PCL.Core.Test.Instance;

[TestClass]
public sealed class JijDependencySemanticsTest
{
    [TestMethod]
    public void ConsidersEveryCandidateAndAliasWithoutMutatingOldLinks()
    {
        var root = BuildRoot(
            Fabric("root", "1", new() { ["alias"] = ">=2" }),
            Fabric("old", "1", provides: ["alias"]),
            Fabric("new", "2.1", provides: ["alias"]));
        var oldLinks = root.GetDependencyLinks().ToArray();
        var report = JijDependencySemantics.Analyze(root, new JijTarget(ModLoader.Fabric, "1.21.1"));
        var dependency = report.Dependencies.Single();
        Assert.AreEqual(2, dependency.Candidates.Count);
        Assert.AreEqual(JijVersionMatch.Unknown, dependency.Match);
        Assert.IsTrue(dependency.Candidates.All(candidate => candidate.VersionMatch == JijVersionMatch.Unknown));
        Assert.AreEqual(0, dependency.EffectiveProviders.Count);
        Assert.AreSame(dependency, report.ExternalRequiredDependencies.Single());
        CollectionAssert.AreEqual(oldLinks, root.GetDependencyLinks().ToArray());
    }

    [TestMethod]
    public void UnknownVersionNeverSatisfiesEvenWildcard()
    {
        var root = BuildRoot(Fabric("root", "1", new() { ["library"] = "*" }), Fabric("library", "${version}"));
        var report = JijDependencySemantics.Analyze(root);
        var dependency = report.ExternalRequiredDependencies.Single();
        Assert.AreEqual(JijVersionMatch.Unknown, dependency.Match);
        Assert.IsFalse(dependency.IsResolved);
        Assert.AreEqual(0, dependency.EffectiveProviders.Count);
    }

    [TestMethod]
    public void WrongVersionAndMissingProvidersRemainExternal()
    {
        var root = BuildRoot(Fabric("root", "1", new() { ["library"] = ">=2", ["missing"] = "*" }), Fabric("library", "1"));
        var report = JijDependencySemantics.Analyze(root);
        Assert.AreEqual(2, report.ExternalRequiredDependencies.Count);
        Assert.IsTrue(report.ExternalRequiredDependencies.All(dependency => dependency.Match == JijVersionMatch.Unsatisfied));
    }

    [TestMethod]
    public void FiltersWrongMinecraftAndUnknownMinecraftRanges()
    {
        var root = BuildRoot(
            Fabric("root", "1", new() { ["library"] = ">=1", ["minecraft"] = "1.21.x" }),
            Fabric("wrongmc", "2", new() { ["minecraft"] = "1.20.x" }, ["library"]),
            Fabric("unknownmc", "2", new() { ["minecraft"] = "unsupported" }, ["library"]));
        var report = JijDependencySemantics.Analyze(root, new JijTarget(ModLoader.Fabric, "1.21.1"));
        Assert.AreEqual(1, report.EffectiveMods.Count);
        var dependency = report.ExternalRequiredDependencies.Single();
        Assert.AreEqual(2, dependency.Candidates.Count);
        Assert.AreEqual(JijVersionMatch.Unknown, dependency.Match);
        Assert.IsFalse(dependency.IsResolved);
        Assert.AreEqual(0, dependency.EffectiveProviders.Count);
    }

    [TestMethod]
    public void FiltersLoaderMetadataAndLoaderVersion()
    {
        var root = BuildRoot(
            Fabric("root", "1", new() { ["library"] = "*" }),
            Fabric("library", "2", new() { ["fabricloader"] = ">=0.17" }),
            Encoding.UTF8.GetBytes("""
                [[mods]]
                modId="library"
                version="3"
                """), "META-INF/neoforge.mods.toml");
        var report = JijDependencySemantics.Analyze(root, new JijTarget(ModLoader.Fabric, "1.21.1", "0.16"));
        Assert.AreEqual(1, report.EffectiveMods.Count);
        var dependency = report.ExternalRequiredDependencies.Single();
        Assert.AreEqual(2, dependency.Candidates.Count);
        Assert.AreEqual(JijVersionMatch.Unsatisfied, dependency.Match);
    }

    [TestMethod]
    public void QuiltCanUseFabricButForgeAndNeoForgeAreNotInterchangeable()
    {
        Assert.IsTrue(JijDependencySemantics.SupportsLoader(ModLoader.Fabric, ModLoader.Quilt));
        Assert.IsFalse(JijDependencySemantics.SupportsLoader(ModLoader.Quilt, ModLoader.Fabric));
        Assert.IsFalse(JijDependencySemantics.SupportsLoader(ModLoader.Forge, ModLoader.NeoForge));
        Assert.IsFalse(JijDependencySemantics.SupportsLoader(ModLoader.NeoForge, ModLoader.Forge));
    }

    [TestMethod]
    public void OptionalAndPlatformDependenciesDoNotBecomeExternalRequired()
    {
        var metadata = Encoding.UTF8.GetBytes("""
            {"schemaVersion":1,"id":"root","version":"1","depends":{"minecraft":"*","fabricloader":"*"},
             "suggests":{"optional":"*"},"jars":[]}
            """);
        var report = JijDependencySemantics.Analyze(BuildRoot(metadata));
        Assert.AreEqual(3, report.Dependencies.Count);
        Assert.AreEqual(0, report.ExternalRequiredDependencies.Count);
    }

    [TestMethod]
    public void AnalyzesDeeplyNestedProviders()
    {
        var child = Zip(("fabric.mod.json", Fabric("middle", "1")),
            ("META-INF/jars/one.jar", Zip(("fabric.mod.json", Fabric("deep", "3")))));
        var bytes = Zip(("fabric.mod.json", Fabric("root", "1", new() { ["deep"] = "^3" })),
            ("META-INF/jars/one.jar", child));
        using var stream = new MemoryStream(bytes);
        var report = JijDependencySemantics.Analyze(JarParser.Default.Parse(stream, "deep.jar"));
        Assert.IsTrue(report.Dependencies.Single().IsResolved);
        Assert.AreEqual(2, report.Dependencies.Single().EffectiveProviders.Single().Jar.Depth);
    }

    [TestMethod]
    [DataRow("1.20.x", false)]
    [DataRow("unsupported", true)]
    [DataRow("1.21.x", true)]
    public void PrunesNestedSubtreeOnlyWhenAllParentModsAreExplicitlyIncompatible(string minecraftRange, bool traverses)
    {
        var child = Zip(
            ("fabric.mod.json", Fabric("middle", "1", new() { ["minecraft"] = minecraftRange })),
            ("META-INF/neoforge.mods.toml", Encoding.UTF8.GetBytes("""
                [[mods]]
                modId="other"
                version="1"
                """)),
            ("META-INF/jars/one.jar", Zip(("fabric.mod.json", Fabric("deep", "3", new() { ["missing"] = "*" })))));
        var bytes = Zip(("fabric.mod.json", Fabric("root", "1", new() { ["deep"] = "*" })),
            ("META-INF/jars/one.jar", child));
        using var stream = new MemoryStream(bytes);
        var root = JarParser.Default.Parse(stream, "nested.jar");
        Assert.AreEqual(2, root.NestedJars.Single(jar => jar.Path == "META-INF/jars/one.jar").Mods.Count);
        var report = JijDependencySemantics.Analyze(root, new JijTarget(ModLoader.Fabric, "1.21.1"));
        var dependency = report.Dependencies.Single(item => item.Dependency.ModId == "deep");
        Assert.AreEqual(traverses, dependency.IsResolved);
        Assert.AreEqual(traverses ? 1 : 0, dependency.Candidates.Count);
        Assert.AreEqual(traverses, report.EffectiveMods.Any(provider => provider.Mod.Id == "deep"));
        Assert.AreEqual(traverses, report.Dependencies.Any(item => item.Dependency.ModId == "missing"));
    }

    [TestMethod]
    public void PrunesChildrenOfIncompatibleRoot()
    {
        var root = BuildRoot(Fabric("root", "1", new() { ["minecraft"] = "1.20.x" }),
            Fabric("child", "1", new() { ["missing"] = "*" }));
        var report = JijDependencySemantics.Analyze(root, new JijTarget(ModLoader.Fabric, "1.21.1"));
        Assert.AreEqual(0, report.EffectiveMods.Count);
        Assert.AreEqual(0, report.Dependencies.Count);
    }

    [TestMethod]
    public void TraversesPlainLibraryParents()
    {
        var child = Zip(
            ("META-INF/MANIFEST.MF", Encoding.UTF8.GetBytes("Manifest-Version: 1.0\r\nContainedDeps: deep.jar\r\n\r\n")),
            ("deep.jar", Zip(("fabric.mod.json", Fabric("deep", "3")))));
        var bytes = Zip(("fabric.mod.json", Fabric("root", "1", new() { ["deep"] = "^3" })),
            ("META-INF/jars/one.jar", child));
        using var stream = new MemoryStream(bytes);
        var root = JarParser.Default.Parse(stream, "library.jar");
        var library = root.NestedJars.Single(jar => jar.Path == "META-INF/jars/one.jar");
        Assert.AreEqual(0, library.Mods.Count);
        Assert.AreEqual(1, library.NestedJars.Count);
        var report = JijDependencySemantics.Analyze(root, new JijTarget(ModLoader.Fabric, "1.21.1"));
        Assert.IsTrue(report.Dependencies.Single().IsResolved);
        Assert.AreEqual(2, report.Dependencies.Single().EffectiveProviders.Single().Jar.Depth);
        report = JijDependencySemantics.Analyze(library, new JijTarget(ModLoader.Fabric, "1.21.1"));
        Assert.AreEqual("deep", report.EffectiveMods.Single().Mod.Id);
    }

    [TestMethod]
    [DataRow("root")]
    [DataRow("alias")]
    public void ExcludesSelfButKeepsOtherModsWithSameIdOrAlias(string dependencyId)
    {
        var root = BuildRoot(Fabric("root", "1", new() { [dependencyId] = "*" }, ["alias"]));
        var dependency = JijDependencySemantics.Analyze(root).ExternalRequiredDependencies.Single();
        Assert.AreEqual(0, dependency.Candidates.Count);
        Assert.AreEqual(JijVersionMatch.Unsatisfied, dependency.Match);
        root = BuildRoot(Fabric("root", "1", new() { [dependencyId] = "*" }, ["alias"]),
            Fabric("root", "1", provides: ["alias"]));
        dependency = JijDependencySemantics.Analyze(root).Dependencies.Single();
        Assert.AreEqual(1, dependency.Candidates.Count);
        Assert.AreEqual(1, dependency.EffectiveProviders.Single().Jar.Depth);
        Assert.IsTrue(dependency.IsResolved);
    }

    [TestMethod]
    [DataRow(">=2")]
    [DataRow("<2")]
    [DataRow("2.1")]
    [DataRow("[2,3)")]
    public void ConstrainedAliasNeverUsesMainVersion(string range)
    {
        var root = BuildRoot(Fabric("root", "1", new() { ["alias"] = range }),
            Fabric("library", "2.1", provides: ["alias"]));
        var dependency = JijDependencySemantics.Analyze(root).ExternalRequiredDependencies.Single();
        Assert.AreEqual(JijVersionMatch.Unknown, dependency.Candidates.Single().VersionMatch);
        Assert.AreEqual(JijVersionMatch.Unknown, dependency.Match);
        Assert.IsFalse(dependency.IsResolved);
    }

    [TestMethod]
    [DataRow("")]
    [DataRow(" ")]
    [DataRow("*")]
    [DataRow(" x ")]
    [DataRow("X")]
    public void UnconstrainedAliasDoesNotRequireMainVersion(string range)
    {
        var root = BuildRoot(Fabric("root", "1", new() { ["alias"] = range }),
            Fabric("library", "${version}", provides: ["alias"]));
        var dependency = JijDependencySemantics.Analyze(root).Dependencies.Single();
        Assert.AreEqual(JijVersionMatch.Satisfied, dependency.Candidates.Single().VersionMatch);
        Assert.IsTrue(dependency.IsResolved);
    }

    [TestMethod]
    public void PrimaryIdTakesPrecedenceOverMatchingAlias()
    {
        var root = BuildRoot(Fabric("root", "1", new() { ["LIBRARY"] = ">=2" }),
            Fabric("library", "2.1", provides: ["LIBRARY"]));
        Assert.IsTrue(JijDependencySemantics.Analyze(root).Dependencies.Single().IsResolved);
    }

    [TestMethod]
    public void RejectsNullRoot()
    {
        Assert.ThrowsExactly<ArgumentNullException>(() => JijDependencySemantics.Analyze(null!));
    }

    [TestMethod]
    public void RetainsAllEffectiveProvidersAndIgnoresUnknownCandidate()
    {
        var root = BuildRoot(Fabric("root", "1", new() { ["library"] = ">=2" }),
            Fabric("library", "2"), Fabric("library", "3"));
        var dependency = JijDependencySemantics.Analyze(root).Dependencies.Single();
        Assert.AreEqual(2, dependency.EffectiveProviders.Count);
        Assert.IsTrue(dependency.IsResolved);
        root = BuildRoot(Fabric("root", "1", new() { ["library"] = ">=2" }),
            Fabric("first", "3", provides: ["library"]), Fabric("library", "3"));
        dependency = JijDependencySemantics.Analyze(root).Dependencies.Single();
        Assert.AreEqual(1, dependency.EffectiveProviders.Count);
        Assert.AreEqual(JijVersionMatch.Satisfied, dependency.Match);
    }

    [TestMethod]
    public void EvaluatesParsedNeoForgeMavenDependencyAndMinecraftFilter()
    {
        var metadata = Encoding.UTF8.GetBytes("""
            [[mods]]
            modId="root"
            version="1"
            [[dependencies.root]]
            modId="library"
            type="required"
            versionRange="[2,3)"
            """);
        var provider = Encoding.UTF8.GetBytes("""
            [[mods]]
            modId="library"
            version="2.1"
            [[dependencies.library]]
            modId="minecraft"
            type="required"
            versionRange="[1.21,1.22)"
            """);
        var bytes = Zip(("META-INF/neoforge.mods.toml", metadata),
            ("META-INF/jarjar/metadata.json", Encoding.UTF8.GetBytes("""
                {"jars":[{"identifier":{"group":"test","artifact":"library"},
                "version":{"range":"[2,3)","artifactVersion":"2.1"},"path":"lib.jar"}]}
                """)),
            ("lib.jar", Zip(("META-INF/neoforge.mods.toml", provider))));
        using var stream = new MemoryStream(bytes);
        var root = JarParser.Default.Parse(stream, "neoforge.jar");
        var compatible = JijDependencySemantics.Analyze(root, new JijTarget(ModLoader.NeoForge, "1.21.1"));
        Assert.IsTrue(compatible.Dependencies.Single(dependency => dependency.Dependency.ModId == "library").IsResolved);
        var incompatible = JijDependencySemantics.Analyze(root, new JijTarget(ModLoader.NeoForge, "1.20.1"));
        Assert.AreEqual("library", incompatible.ExternalRequiredDependencies.Single().Dependency.ModId);
    }

    private static byte[] Fabric(string id, string version, Dictionary<string, string>? depends = null, string[]? provides = null)
        => JsonSerializer.SerializeToUtf8Bytes(new
        {
            schemaVersion = 1,
            id,
            version,
            depends = depends ?? [],
            provides = provides ?? [],
            jars = new[] { new { file = "META-INF/jars/one.jar" }, new { file = "META-INF/jars/two.jar" } }
        });

    private static JarNode BuildRoot(byte[] metadata, byte[]? first = null, byte[]? second = null, string secondMetadataPath = "fabric.mod.json")
    {
        var entries = new List<(string, byte[])> { ("fabric.mod.json", metadata) };
        if (first is not null)
            entries.Add(("META-INF/jars/one.jar", Zip(("fabric.mod.json", first))));
        if (second is not null)
            entries.Add(("META-INF/jars/two.jar", Zip((secondMetadataPath, second))));
        using var stream = new MemoryStream(Zip(entries.ToArray()));
        return JarParser.Default.Parse(stream, "test.jar");
    }

    private static byte[] Zip(params (string Path, byte[] Content)[] entries)
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, true))
        {
            foreach (var entry in entries)
            {
                using var output = archive.CreateEntry(entry.Path).Open();
                output.Write(entry.Content);
            }
        }
        return stream.ToArray();
    }
}
