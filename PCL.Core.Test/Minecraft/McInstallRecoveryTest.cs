using System;
using System.IO;
using System.IO.Compression;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace PCL.Core.Test.Minecraft;

[TestClass]
public sealed class McInstallRecoveryTest
{
    private string _root = string.Empty;

    [TestInitialize]
    public void Initialize()
    {
        _root = Path.Combine(Path.GetTempPath(), "pcl-install-recovery-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
    }

    [TestCleanup]
    public void Cleanup()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, true);
    }

    [TestMethod]
    [DataRow("原始整合包.zip")]
    [DataRow("原始整合包.mrpack")]
    [DataRow("custom-pack.zip")]
    public void IncompleteCleanupPreservesReadableModpack(string fileName)
    {
        var folder = Path.Combine(_root, "test");
        Directory.CreateDirectory(folder);
        var pack = Path.Combine(folder, fileName);
        using (var archive = ZipFile.Open(pack, ZipArchiveMode.Create))
        using (var writer = new StreamWriter(archive.CreateEntry("probe.txt").Open()))
            writer.Write("source archive");
        var original = File.ReadAllBytes(pack);
        File.WriteAllText(Path.Combine(folder, "test.jar"), "incomplete");
        File.WriteAllText(Path.Combine(folder, ".pclignore"), "incomplete");

        Assert.IsTrue(McInstallRecovery.TryClearIncompleteInstanceFolder(folder, "test"));

        Assert.IsTrue(File.Exists(pack));
        CollectionAssert.AreEqual(original, File.ReadAllBytes(pack));
        Assert.IsFalse(File.Exists(Path.Combine(folder, "test.jar")));
        Assert.IsFalse(File.Exists(Path.Combine(folder, ".pclignore")));
        using var result = ZipFile.OpenRead(pack);
        using var reader = new StreamReader(result.GetEntry("probe.txt")!.Open());
        Assert.AreEqual("source archive", reader.ReadToEnd());
    }

    [TestMethod]
    public void IncompleteCleanupPreservesUnknownFilesAndDirectories()
    {
        File.WriteAllText(Path.Combine(_root, "notes.txt"), "keep");
        var custom = Path.Combine(_root, "custom-data");
        Directory.CreateDirectory(custom);
        File.WriteAllText(Path.Combine(custom, "data.txt"), "keep nested");

        Assert.IsTrue(McInstallRecovery.TryClearIncompleteInstanceFolder(_root, "test"));

        Assert.AreEqual("keep", File.ReadAllText(Path.Combine(_root, "notes.txt")));
        Assert.AreEqual("keep nested", File.ReadAllText(Path.Combine(custom, "data.txt")));
    }

    [TestMethod]
    public void IncompleteCleanupRemovesEmptyFolderAfterKnownArtifacts()
    {
        File.WriteAllText(Path.Combine(_root, "test.jar"), "incomplete");
        File.WriteAllText(Path.Combine(_root, ".pclignore"), "incomplete");

        Assert.IsTrue(McInstallRecovery.TryClearIncompleteInstanceFolder(_root, "test"));

        Assert.IsFalse(Directory.Exists(_root));
    }

    [TestMethod]
    public void IncompleteCleanupRejectsExistingInstance()
    {
        var json = Path.Combine(_root, "test.json");
        var jar = Path.Combine(_root, "test.jar");
        File.WriteAllText(json, "{}");
        File.WriteAllText(jar, "existing");

        Assert.IsFalse(McInstallRecovery.TryClearIncompleteInstanceFolder(_root, "test"));

        Assert.AreEqual("{}", File.ReadAllText(json));
        Assert.AreEqual("existing", File.ReadAllText(jar));
    }
}
