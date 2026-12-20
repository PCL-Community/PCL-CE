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
public sealed class JijInstanceDiagnosticsTest
{
    private static readonly JijTarget Target = new(ModLoader.Fabric, "1.21.1", "0.16");

    [TestMethod]
    public void ClassifiesAllRequiredStatesAndRetainsCandidateEvidence()
    {
        var source = Root("source.jar", Fabric("source", depends: new()
        {
            ["bundled"] = ">=2", ["installed"] = "^3", ["disabled"] = "*",
            ["wrong"] = ">=2", ["missing"] = "*", ["unknown"] = "*"
        }), ("nested.jar", Zip(("fabric.mod.json", Fabric("bundled", "2")))));
        var report = JijInstanceDiagnostics.Analyze([
            new(source), new(Root("installed.jar", Fabric("installed", "3.1"))),
            new(Root("disabled.jar.disabled", Fabric("disabled")), false),
            new(Root("wrong.jar", Fabric("wrong", "1"))),
            new(Root("unknown.jar", Fabric("unknown", "${version}")))], Target);
        var expected = new Dictionary<string, JijRequiredStatus>
        {
            ["bundled"] = JijRequiredStatus.Bundled, ["installed"] = JijRequiredStatus.Installed,
            ["disabled"] = JijRequiredStatus.Disabled, ["wrong"] = JijRequiredStatus.VersionMismatch,
            ["missing"] = JijRequiredStatus.Missing, ["unknown"] = JijRequiredStatus.Unknown
        };
        Assert.AreEqual(expected.Count, report.RequiredDependencies.Count);
        foreach (var item in report.RequiredDependencies)
            Assert.AreEqual(expected[item.Dependency.Dependency.ModId], item.Status);
        var bundled = report.RequiredDependencies.Single(item => item.Status == JijRequiredStatus.Bundled);
        Assert.AreEqual("source.jar!/nested.jar", bundled.Candidates.Single().Provider.Jar.FullPath);
        Assert.AreEqual("2", bundled.Candidates.Single().Provider.Mod.Version);
        Assert.AreEqual(">=2", bundled.Dependency.Dependency.VersionRange);
        var text = string.Join('\n', report.FormatLines());
        StringAssert.Contains(text, "Required [Bundled]");
        StringAssert.Contains(text, "source.jar!/nested.jar");
        StringAssert.Contains(text, "bundled@2");
        StringAssert.Contains(text, "constraint=>=2");
        StringAssert.Contains(text, "disabled.jar.disabled");
    }

    [TestMethod]
    public void ForcedTopLevelCopiesReplaceBundledCandidate()
    {
        var source = Root("source.jar", Fabric("source", depends: new() { ["library"] = ">=2" }),
            ("nested.jar", Zip(("fabric.mod.json", Fabric("library", "2")))));
        var report = JijInstanceDiagnostics.Analyze([
            new(source), new(Root("other.jar", Fabric("library", "3"))),
            new(Root("unknown.jar", Fabric("library", "${version}")))], Target);
        var item = report.RequiredDependencies.Single();
        Assert.AreEqual(JijRequiredStatus.Installed, item.Status);
        Assert.AreEqual(2, item.Candidates.Count);
        Assert.AreEqual(1, item.Candidates.Count(candidate => candidate.Evaluation.IsEffective));
        Assert.AreEqual(2, report.DuplicateIds.Single().Candidates.Count);
        Assert.AreEqual(0, report.Conflicts.Count);
        StringAssert.Contains(string.Join('\n', report.FormatLines()), "not a confirmed conflict");
    }

    [TestMethod]
    public void DisabledRootsDoNotCreateRequirementsOrCascade()
    {
        var source = Root("source.jar", Fabric("source", depends: new() { ["library"] = "*" }));
        var library = Root("library.jar", Fabric("library", depends: new() { ["missing"] = "*" }));
        var disabled = Root("disabled.jar", Fabric("disabled", depends: new() { ["unreported"] = "*" }));
        var report = JijInstanceDiagnostics.Analyze([new(source), new(library), new(disabled, false)], Target);
        Assert.AreEqual(2, report.RequiredDependencies.Count);
        Assert.AreEqual(JijRequiredStatus.Installed, report.RequiredDependencies.Single(item => item.Dependency.Mod.Id == "source").Status);
        Assert.AreEqual(JijRequiredStatus.Missing, report.RequiredDependencies.Single(item => item.Dependency.Mod.Id == "library").Status);
    }

    [TestMethod]
    public void UnknownAliasAndTargetNeverBecomeMissingOrConflict()
    {
        var source = Root("source.jar", Fabric("source", depends: new() { ["alias"] = ">=2", ["wrongmc"] = "*", ["unknownmc"] = "*" },
            breaks: new() { ["alias"] = ">=2", ["wrongmc"] = "*", ["unknownmc"] = "*" }));
        var report = JijInstanceDiagnostics.Analyze([
            new(source), new(Root("alias.jar", Fabric("provider", "3", provides: ["alias"]))),
            new(Root("wrongmc.jar", Fabric("wrongmc", depends: new() { ["minecraft"] = "1.20.x" }))),
            new(Root("unknownmc.jar", Fabric("unknownmc", depends: new() { ["minecraft"] = "unsupported" })))], Target);
        Assert.AreEqual(3, report.RequiredDependencies.Count);
        Assert.IsTrue(report.RequiredDependencies.All(item => item.Status == JijRequiredStatus.Unknown));
        Assert.AreEqual(0, report.Conflicts.Count);
    }

    [TestMethod]
    public void ReportsOnlyMatchingEffectiveConflictsAndDiscouragements()
    {
        var source = Root("source.jar", Fabric("source",
            breaks: new() { ["bad"] = ">=2", ["old"] = ">=2", ["disabled"] = "*", ["unknown"] = "*", ["source"] = "*" },
            conflicts: new() { ["bad"] = "^2" }));
        var report = JijInstanceDiagnostics.Analyze([
            new(source), new(Root("bad.jar", Fabric("bad", "2.1"))),
            new(Root("old.jar", Fabric("old"))), new(Root("disabled.jar", Fabric("disabled")), false),
            new(Root("unknown.jar", Fabric("unknown", "${version}")))], Target);
        Assert.AreEqual(1, report.Conflicts.Count);
        Assert.AreEqual(DependencyKind.Incompatible, report.Conflicts.Single().Dependency.Dependency.Kind);
        Assert.IsTrue(report.Conflicts.All(item => item.Candidates.Single().Provider.Mod.Id == "bad"));
        Assert.IsTrue(report.Conflicts.All(item => item.Candidates.Single().Evaluation.IsEffective));
        Assert.AreEqual(0, report.RequiredDependencies.Count);
        var text = string.Join('\n', report.FormatLines());
        StringAssert.Contains(text, "Incompatible:");
        Assert.IsFalse(text.Contains("Discouraged:"));
    }

    [TestMethod]
    public void BidirectionalConflictsDeduplicateInstancePairsAndHardConflictsWin()
    {
        var first = Root("first.jar", Fabric("first", conflicts: new() { ["second"] = "*" }));
        var second = Root("second.jar", Fabric("second", breaks: new() { ["first"] = "*" },
            conflicts: new() { ["first"] = "*" }));
        var other = Root("other.jar", Fabric("second", conflicts: new() { ["first"] = "*" }));
        foreach (var roots in new JijInstanceRoot[][]
        {
            [new(first), new(second), new(other)], [new(other), new(second), new(first)]
        })
        {
            var report = JijInstanceDiagnostics.Analyze(roots, Target);
            Assert.AreEqual(2, report.Conflicts.Count);
            Assert.AreEqual(1, report.Conflicts.Count(item => item.Dependency.Dependency.Kind == DependencyKind.Incompatible));
            Assert.AreEqual(1, report.Conflicts.Count(item => item.Dependency.Dependency.Kind == DependencyKind.Discouraged));
            var paths = report.Conflicts.SelectMany(item => new[]
                { item.Dependency.Jar.FullPath, item.Candidates.Single().Provider.Jar.FullPath }).ToArray();
            CollectionAssert.AreEquivalent(new[] { "first.jar", "first.jar", "second.jar", "other.jar" }, paths);
        }
        Assert.AreEqual(0, JijInstanceDiagnostics.Analyze([new(first), new(second, false)], Target).Conflicts.Count);
        Assert.AreEqual(0, JijInstanceDiagnostics.Analyze([new(first, false), new(second)], Target).Conflicts.Count);
    }

    [TestMethod]
    public void DefaultDepthLimitIsConservativelyIncompleteEvenWithoutVisibleDeclarations()
    {
        var nested = Zip(("fabric.mod.json", Fabric("leaf")));
        for (var depth = 7; depth > 0; depth--)
            nested = Zip(("fabric.mod.json", JsonNodeMetadata(Fabric("level" + depth), ["nested.jar"])),
                ("nested.jar", nested));
        var deep = Root("deep.jar", Fabric("deep", depends: new() { ["absent"] = "*" }), ("nested.jar", nested));
        Assert.AreEqual(8, deep.DescendantsAndSelf().Max(jar => jar.Depth));
        Assert.AreEqual(JijRequiredStatus.Unknown, JijInstanceDiagnostics.Analyze([new(deep)], Target)
            .RequiredDependencies.Single().Status);
        var source = Root("source.jar", Fabric("source", depends: new() { ["absent"] = "*" }));
        Assert.AreEqual(JijRequiredStatus.Missing, JijInstanceDiagnostics.Analyze([new(source), new(deep, false)], Target)
            .RequiredDependencies.Single().Status);
    }

    [TestMethod]
    public void CollectsProblemsFromDisabledAndPrunedDescendantsAndAvoidsMissingOnIncompleteInput()
    {
        var broken = Zip(("fabric.mod.json", Encoding.UTF8.GetBytes("{")));
        var deep = Zip(("fabric.mod.json", JsonNodeMetadata(Fabric("wrongmc", depends: new() { ["minecraft"] = "1.20.x" }), ["nested.jar"])),
            ("nested.jar", broken));
        var root = Root("broken.jar", Fabric("root", depends: new() { ["absent"] = "*" }), ("nested.jar", deep));
        var disabled = Root("disabled.jar", Fabric("disabled"), ("nested.jar", broken));
        var report = JijInstanceDiagnostics.Analyze([new(root), new(disabled, false)], Target);
        Assert.AreEqual(JijRequiredStatus.Unknown, report.RequiredDependencies.Single().Status);
        Assert.AreEqual(root.DescendantsAndSelf().Sum(jar => jar.Problems.Count)
            + disabled.DescendantsAndSelf().Sum(jar => jar.Problems.Count), report.Problems.Count);
        Assert.AreEqual(2, report.Problems.Count);
        StringAssert.Contains(string.Join('\n', report.FormatLines()), "broken.jar!/nested.jar!/nested.jar");
        StringAssert.Contains(string.Join('\n', report.FormatLines()), "JarProblem [InvalidMetadata] [disabled]");
    }

    [TestMethod]
    public void ExplicitShallowInputIsUnknownButDisabledIncompleteInputDoesNotHideMissing()
    {
        var root = Root("source.jar", Fabric("source", depends: new() { ["absent"] = "*" }));
        Assert.AreEqual(JijRequiredStatus.Unknown, JijInstanceDiagnostics.Analyze([new(root, IsComplete: false)], Target)
            .RequiredDependencies.Single().Status);
        var disabled = Root("disabled.jar", Fabric("disabled"));
        Assert.AreEqual(JijRequiredStatus.Missing, JijInstanceDiagnostics.Analyze([new(root), new(disabled, false, false)], Target)
            .RequiredDependencies.Single().Status);
    }

    [TestMethod]
    public void UsesExistingLoaderCompatibilityAndPrunesIncompatibleParents()
    {
        var source = Root("source.jar", Fabric("source", depends: new() { ["hidden"] = "*", ["provider"] = "*" }));
        var pruned = Root("pruned.jar", Fabric("pruned", depends: new() { ["minecraft"] = "1.20.x" }),
            ("nested.jar", Zip(("fabric.mod.json", Fabric("hidden")))));
        var report = JijInstanceDiagnostics.Analyze([
            new(source), new(pruned), new(Root("provider.jar", Fabric("provider")))], Target with { Loader = ModLoader.Quilt });
        Assert.AreEqual(JijRequiredStatus.Missing, report.RequiredDependencies.Single(item => item.Dependency.Dependency.ModId == "hidden").Status);
        Assert.AreEqual(JijRequiredStatus.Installed, report.RequiredDependencies.Single(item => item.Dependency.Dependency.ModId == "provider").Status);
    }

    [TestMethod]
    public void ExcludesPlatformAndOptionalDependenciesAndAcceptsEmptyInput()
    {
        var bytes = Encoding.UTF8.GetBytes("""
            {"schemaVersion":1,"id":"source","version":"1","depends":{"minecraft":"*","fabricloader":"*"},
             "suggests":{"optional":"*"}}
            """);
        Assert.AreEqual(0, JijInstanceDiagnostics.Analyze([new(Root("source.jar", bytes))], Target).RequiredDependencies.Count);
        var report = JijInstanceDiagnostics.Analyze([], Target);
        Assert.AreEqual(0, report.RequiredDependencies.Count);
        Assert.AreEqual(1, report.FormatLines().Count);
        Assert.ThrowsExactly<ArgumentNullException>(() => JijInstanceDiagnostics.Analyze(null!));
    }

    [TestMethod]
    public void RemovalImpactRequiresLastMatchingProviderAndComputesTransitiveClosure()
    {
        var first = new JijInstanceRoot(Root("first.jar", Fabric("library", "2")));
        var second = new JijInstanceRoot(Root("second.jar", Fabric("library", "3")));
        var wrong = new JijInstanceRoot(Root("wrong.jar", Fabric("library", "1")));
        var host = new JijInstanceRoot(Root("host.jar", Fabric("host", depends: new() { ["library"] = ">=2" })));
        var consumer = new JijInstanceRoot(Root("consumer.jar", Fabric("consumer", depends: new() { ["host"] = "*" })));
        JijInstanceRoot[] roots = [first, second, wrong, host, consumer];
        Assert.AreEqual(0, JijRemovalImpactAnalysis.Analyze(roots, [first], Target).Affected.Count);
        var report = JijRemovalImpactAnalysis.Analyze(roots, [first, second], Target);
        CollectionAssert.AreEquivalent(new[] { host, consumer }, report.AffectedRoots.ToArray());
        Assert.AreEqual(0, report.Unknown.Count);
        Assert.IsTrue(roots.All(root => root.Enabled));
    }

    [TestMethod]
    public void RemovalImpactReselectsNestedFallbackAndIgnoresOptionalPlatformDisabledAndExistingFailures()
    {
        var first = new JijInstanceRoot(Root("first.jar", Fabric("first"),
            ("nested.jar", Zip(("fabric.mod.json", Fabric("library", "3"))))));
        var second = new JijInstanceRoot(Root("second.jar", Fabric("second"),
            ("nested.jar", Zip(("fabric.mod.json", Fabric("library", "2"))))));
        var host = new JijInstanceRoot(Root("host.jar", Fabric("host", depends: new() { ["library"] = ">=2" })));
        var disabled = new JijInstanceRoot(Root("disabled.jar", Fabric("disabled", depends: new() { ["library"] = "*" })), false);
        var missing = new JijInstanceRoot(Root("missing.jar", Fabric("missing", depends: new() { ["absent"] = "*" })));
        var optional = new JijInstanceRoot(Root("optional.jar", Encoding.UTF8.GetBytes("""
            {"schemaVersion":1,"id":"optional","version":"1","suggests":{"library":"*"},"depends":{"minecraft":"*"}}
            """)));
        JijInstanceRoot[] roots = [first, second, host, disabled, missing, optional];
        Assert.AreEqual(0, JijRemovalImpactAnalysis.Analyze(roots, [first], Target).Affected.Count);
        var report = JijRemovalImpactAnalysis.Analyze(roots, [first, second], Target);
        CollectionAssert.AreEqual(new[] { host }, report.AffectedRoots.ToArray());
    }

    [TestMethod]
    public void RemovalImpactSeparatesUnknownRemainingProviderAndIncompleteInput()
    {
        var provider = new JijInstanceRoot(Root("provider.jar", Fabric("library", "2")));
        var unknown = new JijInstanceRoot(Root("unknown.jar", Fabric("library", "${version}")));
        var host = new JijInstanceRoot(Root("host.jar", Fabric("host", depends: new() { ["library"] = ">=2" })));
        var report = JijRemovalImpactAnalysis.Analyze([provider, unknown, host], [provider], Target);
        Assert.AreEqual(0, report.Affected.Count);
        Assert.AreSame(host, report.Unknown.Single().Root);
        report = JijRemovalImpactAnalysis.Analyze([provider, host with { IsComplete = false }], [provider], Target);
        Assert.AreEqual(0, report.Affected.Count);
        Assert.AreEqual(1, report.Unknown.Count);
    }

    private static byte[] Fabric(string id, string version = "1", Dictionary<string, string>? depends = null,
        Dictionary<string, string>? breaks = null, Dictionary<string, string>? conflicts = null, string[]? provides = null)
        => JsonSerializer.SerializeToUtf8Bytes(new
        {
            schemaVersion = 1, id, version, depends = depends ?? [], breaks = breaks ?? [],
            conflicts = conflicts ?? [], provides = provides ?? []
        });

    private static JarNode Root(string name, byte[] metadata, params (string Path, byte[] Content)[] nested)
    {
        var json = JsonNodeMetadata(metadata, nested.Select(entry => entry.Path).ToArray());
        using var stream = new MemoryStream(Zip([("fabric.mod.json", json), .. nested]));
        return JarParser.Default.Parse(stream, name);
    }

    private static byte[] JsonNodeMetadata(byte[] metadata, string[] nested)
    {
        var json = System.Text.Json.Nodes.JsonNode.Parse(metadata)!.AsObject();
        json["jars"] = JsonSerializer.SerializeToNode(nested.Select(file => new { file }));
        return JsonSerializer.SerializeToUtf8Bytes(json);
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
