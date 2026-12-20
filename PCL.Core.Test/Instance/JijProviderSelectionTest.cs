using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using McModInfo.Parser;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace PCL.Core.Test.Instance;

[TestClass]
public sealed class JijProviderSelectionTest
{
    private static JarNode MavenRoot(string version, string range, bool combined = false)
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, true))
        {
            using (var output = zip.CreateEntry("META-INF/jarjar/metadata.json").Open())
                output.Write(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new
                {
                    jars = new[] { new { identifier = new { group = "example", artifact = "library" },
                        version = new { range, artifactVersion = version }, path = "library.jar" } }
                }));
            if (combined)
            {
                using var metadata = zip.CreateEntry("fabric.mod.json").Open();
                metadata.Write(Encoding.UTF8.GetBytes("""
                    {"schemaVersion":1,"id":"host","version":"1","jars":[{"file":"library.jar"}]}
                    """));
            }
            using var child = zip.CreateEntry("library.jar").Open();
            child.Write(Archive("library", version));
        }
        stream.Position = 0;
        return JarParser.Default.Parse(stream, version + ".jar");
    }

    [TestMethod]
    public void JarJarUsesAllDeclarationRangesAndMavenOrdering()
    {
        var report = JijProviderSelection.Select([new(MavenRoot("1.9", "[1,2)")),
            new(MavenRoot("1.10", "[1.5,3)")), new(MavenRoot("2.0", "[1,3)"))]);
        Assert.IsTrue(report.Converged);
        var selected = report.Candidates.Where(item => item.Jar.Artifact is not null && item.Status == JijSelectionStatus.Selected).ToArray();
        Assert.AreEqual(1, selected.Length);
        Assert.AreEqual("1.10", selected[0].Jar.Artifact!.Version);
    }

    [TestMethod]
    public void CombinedJarJarAndFabricSourceStillUsesMavenIdentity()
    {
        var first = MavenRoot("1.9", "[1,2)", true);
        var second = MavenRoot("1.10", "[1,2)", true);
        Assert.IsTrue(first.NestedJars.Single().Source.HasFlag(JarInJarSource.JarJar));
        Assert.AreNotEqual(JarInJarSource.JarJar, first.NestedJars.Single().Source);
        var report = JijProviderSelection.Select([new(first), new(second)]);
        Assert.IsTrue(report.Converged);
        var selected = report.Candidates.Single(item => item.Jar.Parent is not null && item.Status == JijSelectionStatus.Selected);
        Assert.AreEqual("1.10", selected.Jar.Artifact!.Version);
        StringAssert.Contains(selected.Reason, "maven:");
    }

    [TestMethod]
    public void MixedLoaderMetadataIsUnknownInsteadOfRejectingCompatibleMod()
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, true))
        {
            using (var output = zip.CreateEntry("fabric.mod.json").Open())
                output.Write(Encoding.UTF8.GetBytes("""{"schemaVersion":1,"id":"fabric_mod","version":"1"}"""));
            using (var output = zip.CreateEntry("META-INF/mods.toml").Open())
                output.Write(Encoding.UTF8.GetBytes("""
                    modLoader="javafml"
                    loaderVersion="[1,)"
                    license="MIT"
                    [[mods]]
                    modId="forge_mod"
                    version="1"
                    """));
        }
        stream.Position = 0;
        var root = JarParser.Default.Parse(stream, "mixed.jar");
        Assert.IsTrue(root.Mods.Count > 1);
        Assert.AreEqual(JijSelectionStatus.Unknown,
            JijProviderSelection.Select([new(root)], new(ModLoader.Fabric)).Candidates.Single().Status);
        var directory = Path.Combine(Path.GetTempPath(), "jij-mixed-" + System.Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var path = Path.Combine(directory, "mixed.jar");
            File.WriteAllBytes(path, stream.ToArray());
            var fabric = CompDependency.ScanInstalledMods(directory, targetLoaders: [Comp.CompLoaderType.Fabric]);
            CollectionAssert.AreEquivalent(new[] { "fabric_mod" }, fabric.Select(item => item.ModId).ToArray());
            var forge = CompDependency.ScanInstalledMods(directory, targetLoaders: [Comp.CompLoaderType.Forge]);
            CollectionAssert.AreEquivalent(new[] { "forge_mod" }, forge.Select(item => item.ModId).ToArray());
            var both = CompDependency.ScanInstalledMods(directory,
                targetLoaders: [Comp.CompLoaderType.Fabric, Comp.CompLoaderType.Forge]);
            CollectionAssert.AreEquivalent(new[] { "fabric_mod", "forge_mod" }, both.Select(item => item.ModId).ToArray());
            File.Move(path, path + ".disabled");
            Assert.AreEqual(0, CompDependency.ScanInstalledMods(directory,
                targetLoaders: [Comp.CompLoaderType.Fabric]).Count);
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    [TestMethod]
    public void IterationLimitReportsUnknownRatherThanSolution()
    {
        var report = JijProviderSelection.Select([new(Root("first", "1", Archive("library", "1"))),
            new(Root("second", "1", Archive("library", "2")))], iterationLimit: 1);
        Assert.IsFalse(report.Converged);
        Assert.IsTrue(report.Candidates.All(item => item.Status == JijSelectionStatus.Unknown));
    }

    private static JarNode Root(string id, string version, byte[]? child = null)
    {
        using var stream = new MemoryStream(Archive(id, version, child));
        return new JarParser().Parse(stream, id + version + ".jar");
    }

    private static byte[] Archive(string id, string version, byte[]? child = null)
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, true))
        {
            using (var output = zip.CreateEntry("fabric.mod.json").Open())
            {
                var json = "{\"schemaVersion\":1,\"id\":\"" + id + "\",\"version\":\"" + version + "\""
                    + (child is null ? "" : ",\"jars\":[{\"file\":\"child.jar\"}]") + "}";
                output.Write(Encoding.UTF8.GetBytes(json));
            }
            if (child is not null)
            {
                using var output = zip.CreateEntry("child.jar").Open();
                output.Write(child);
            }
        }
        return stream.ToArray();
    }

    [TestMethod]
    public void SelectsHighestNestedCopyAndPrunesLosingSubtree()
    {
        var old = Root("first", "1", Archive("library", "1", Archive("hidden", "1")));
        var newer = Root("second", "1", Archive("library", "2"));
        var report = JijProviderSelection.Select([new(old), new(newer)]);
        Assert.IsTrue(report.Converged);
        Assert.AreEqual(JijSelectionStatus.Selected, report.Candidates.Single(item => item.Jar.Mods.Any(mod => mod.Id == "library" && mod.Version == "2")).Status);
        Assert.IsTrue(report.Candidates.Where(item => item.Jar.Mods.Any(mod => mod.Id == "hidden" || mod.Id == "library" && mod.Version == "1"))
            .All(item => item.Status == JijSelectionStatus.Excluded));
    }

    [TestMethod]
    public void InstalledScanUsesInstanceWinnerAndDoesNotProjectLosingDescendants()
    {
        var directory = Path.Combine(Path.GetTempPath(), "jij-scan-" + System.Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            File.WriteAllBytes(Path.Combine(directory, "first.jar"), Archive("first", "1", Archive("library", "1", Archive("hidden", "1"))));
            File.WriteAllBytes(Path.Combine(directory, "second.jar"), Archive("second", "1", Archive("library", "2")));
            File.WriteAllBytes(Path.Combine(directory, "disabled.jar.disabled"), Archive("disabled", "1", Archive("disabled_child", "1")));
            var untargeted = CompDependency.ScanInstalledMods(directory);
            var emptyTarget = CompDependency.ScanInstalledMods(directory, targetLoaders: []);
            CollectionAssert.AreEquivalent(untargeted.Select(item => item.ModId).ToArray(),
                emptyTarget.Select(item => item.ModId).ToArray());
            var multiple = CompDependency.ScanInstalledMods(directory,
                targetLoaders: [Comp.CompLoaderType.Fabric, Comp.CompLoaderType.Forge]);
            CollectionAssert.AreEquivalent(untargeted.Select(item => item.ModId).ToArray(),
                multiple.Select(item => item.ModId).ToArray());
            var compatibleFamily = CompDependency.ScanInstalledMods(directory,
                targetLoaders: [Comp.CompLoaderType.Quilt, Comp.CompLoaderType.Fabric]);
            CollectionAssert.AreEquivalent(untargeted.Select(item => item.ModId).ToArray(),
                compatibleFamily.Select(item => item.ModId).ToArray());
            var identities = CompDependency.ScanInstalledMods(directory, targetLoaders: [Comp.CompLoaderType.Fabric]);
            Assert.AreEqual(1, identities.Count(item => item.ModId == "library"));
            Assert.IsFalse(identities.Any(item => item.ModId is "hidden" or "disabled_child" or "disabled"));
            Assert.IsTrue(identities.Where(item => item.ModId == "library")
                .All(item => item.Source is null && item.SourceProjectId is null));
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    [TestMethod]
    public void SameLoaderMultiModRootRemainsSelectedAndInstalled()
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, true))
        {
            using var output = zip.CreateEntry("META-INF/mods.toml").Open();
            output.Write(Encoding.UTF8.GetBytes("""
                modLoader="javafml"
                loaderVersion="[1,)"
                license="MIT"
                [[mods]]
                modId="first"
                version="1"
                [[mods]]
                modId="second"
                version="1"
                """));
        }
        stream.Position = 0;
        var root = JarParser.Default.Parse(stream, "multi.jar");
        Assert.AreEqual(2, root.Mods.Count);
        var selection = JijProviderSelection.Select([new(root)], new(ModLoader.Forge));
        Assert.IsTrue(selection.Converged);
        Assert.AreEqual(JijSelectionStatus.Selected, selection.Candidates.Single().Status);
        var directory = Path.Combine(Path.GetTempPath(), "jij-multi-" + System.Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            File.WriteAllBytes(Path.Combine(directory, "multi.jar"), stream.ToArray());
            var installed = CompDependency.ScanInstalledMods(directory,
                targetLoaders: [Comp.CompLoaderType.Fabric, Comp.CompLoaderType.Forge]);
            CollectionAssert.AreEquivalent(new[] { "first", "second" }, installed.Select(item => item.ModId).ToArray());
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    [TestMethod]
    public void TopLevelCopyIsForcedAndDisabledRootDoesNotCompete()
    {
        var top = Root("library", "1");
        var nested = Root("container", "1", Archive("library", "2"));
        var disabled = Root("library", "9");
        var report = JijProviderSelection.Select([new(top), new(nested), new(disabled, false)]);
        Assert.IsTrue(report.Converged);
        Assert.AreEqual(JijSelectionStatus.Selected, report.Candidates.Single(item => ReferenceEquals(item.Jar, top)).Status);
        Assert.IsTrue(report.Candidates.Where(item => item.Jar.Parent is not null || ReferenceEquals(item.Jar, disabled))
            .All(item => item.Status == JijSelectionStatus.Excluded));
    }
}
