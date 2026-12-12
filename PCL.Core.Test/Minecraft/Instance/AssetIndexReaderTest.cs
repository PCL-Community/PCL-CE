using System;
using System.IO;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.Minecraft.Instance;

namespace PCL.Core.Test.Minecraft.Instance;

[TestClass]
public sealed class AssetIndexReaderTest
{
    private string _root = null!;

    [TestInitialize]
    public void Setup()
    {
        _root = Path.Combine(Path.GetTempPath(), $"pcl-assets-{Guid.NewGuid():N}");
        var instanceDir = Path.Combine(_root, "versions", "test");
        Directory.CreateDirectory(instanceDir);
        File.WriteAllText(
            Path.Combine(instanceDir, "test.json"),
            /* language=JSON */
            """
            {
              "id": "1.20.1",
              "type": "release",
              "releaseTime": "2023-06-12T13:25:51+00:00",
              "assetIndex": {
                "id": "17",
                "url": "https://example.invalid/17.json"
              }
            }
            """);
    }

    [TestCleanup]
    public void Cleanup()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, true);
    }

    [TestMethod]
    public void ReadsVirtualAssetLayout()
    {
        var indexPath = Path.Combine(_root, "assets", "indexes", "17.json");
        Directory.CreateDirectory(Path.GetDirectoryName(indexPath)!);
        File.WriteAllText(
            indexPath,
            // language=JSON
            """
            {
              "virtual": true,
              "objects": {
                "minecraft/sounds/test.ogg": {
                  "hash": "abcdef0123456789",
                  "size": 3
                }
              }
            }
            """);

        var instance = new MinecraftInstance(
            Path.Combine(_root, "versions", "test"),
            _root);
        _ = new AssetIndexReader();
        var plan = AssetIndexReader.ReadIndexPlan(instance);
        Assert.IsNotNull(plan);
        Assert.AreEqual("17", plan.Id);
        Assert.AreEqual(indexPath, plan.LocalPath);

        var asset = AssetIndexReader.ReadObjects(instance, plan).Single();
        Assert.AreEqual("minecraft/sounds/test.ogg", asset.SourcePath);
        Assert.AreEqual(
            Path.Combine(_root, "assets", "virtual", "legacy", "minecraft", "sounds", "test.ogg"),
            asset.LocalPath);
        Assert.AreEqual("https://resources.download.minecraft.net/ab/abcdef0123456789", asset.Url);
        Assert.AreEqual(3L, asset.Expectation.ActualSize);
        Assert.AreEqual("abcdef0123456789", asset.Expectation.Hash);
    }

    [TestMethod]
    public void ReadsLegacyFallbackUrl()
    {
        var instanceDir = Path.Combine(_root, "versions", "legacy");
        Directory.CreateDirectory(instanceDir);
        File.WriteAllText(
            Path.Combine(instanceDir, "legacy.json"),
            // language=JSON
            """
            { 
              "id": "legacy",
              "type": "release",
              "releaseTime": "2013-05-01T00:00:00+00:00"
            }
            """);

        var instance = new MinecraftInstance(instanceDir, _root);
        var plan = AssetIndexReader.ReadIndexPlan(instance);
        Assert.IsNotNull(plan);
        Assert.AreEqual("legacy", plan.Id);
        Assert.IsTrue(plan.Url?.Contains("launchermeta.mojang.com", StringComparison.Ordinal));
    }

    [TestMethod]
    public void ThrowsOnCorruptAssetIndex()
    {
        var indexPath = Path.Combine(_root, "assets", "indexes", "17.json");
        Directory.CreateDirectory(Path.GetDirectoryName(indexPath)!);
        File.WriteAllText(indexPath, "{ not json");

        var instance = new MinecraftInstance(
            Path.Combine(_root, "versions", "test"),
            _root);
        var plan = AssetIndexReader.ReadIndexPlan(instance);

        Assert.ThrowsExactly<InvalidDataException>(() =>
            AssetIndexReader.ReadObjects(instance, plan));
    }
}