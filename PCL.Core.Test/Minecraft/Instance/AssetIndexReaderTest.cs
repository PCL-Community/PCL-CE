using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json.Nodes;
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
    [DataRow("virtual")]
    [DataRow("map_to_resources")]
    public void ReadsMappedAssetLayout(string layout)
    {
        var indexPath = Path.Combine(_root, "assets", "indexes", "17.json");
        Directory.CreateDirectory(Path.GetDirectoryName(indexPath)!);
        File.WriteAllText(
            indexPath,
            // language=JSON
            $$"""
              {
                "{{layout}}": true,
                "objects": {
                  "minecraft/sounds/test.ogg": {
                    "hash": "abcdef0123456789abcdef0123456789abcdef01",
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
            layout == "virtual"
                ? Path.Combine(
                    _root,
                    "assets",
                    "virtual",
                    "legacy",
                    "minecraft",
                    "sounds",
                    "test.ogg")
                : Path.Combine(
                    instance.WorkingDirectory,
                    "resources",
                    "minecraft",
                    "sounds",
                    "test.ogg"),
            asset.LocalPath);
        Assert.AreEqual(
            "https://resources.download.minecraft.net/ab/abcdef0123456789abcdef0123456789abcdef01",
            asset.Url);
        Assert.AreEqual(3L, asset.Expectation.ActualSize);
        Assert.AreEqual("abcdef0123456789abcdef0123456789abcdef01", asset.Expectation.Hash);
    }

    [TestMethod]
    [DataRow("virtual", "../outside")]
    [DataRow("virtual", @"C:\outside")]
    [DataRow("virtual", @"\\host\share\outside")]
    [DataRow("map_to_resources", @"sounds\..\..\outside")]
    [DataRow("map_to_resources", "/outside")]
    [DataRow("map_to_resources", "C:outside")]
    public void RejectsUnsafeMappedAssetPaths(string layout, string path)
    {
        var instance = new MinecraftInstance(Path.Combine(_root, "versions", "test"), _root);
        var plan = AssetIndexReader.ReadIndexPlan(instance);
        Directory.CreateDirectory(Path.GetDirectoryName(plan.LocalPath)!);
        var index = new JsonObject
        {
            [layout] = true,
            ["objects"] = new JsonObject
            {
                [path] = new JsonObject
                {
                    ["hash"] = "abcdef0123456789abcdef0123456789abcdef01"
                }
            }
        };
        File.WriteAllText(plan.LocalPath, index.ToJsonString());

        Assert.IsFalse(plan.Expectation.IsSatisfied(plan.LocalPath));
        Assert.ThrowsExactly<InvalidDataException>(() =>
            AssetIndexReader.ReadObjects(instance, plan));
    }

    [TestMethod]
    public void RejectsIndexIdOutsideIndexesDirectory()
    {
        var instance = new MinecraftInstance(Path.Combine(_root, "versions", "test"), _root);
        instance.Json["assetIndex"]!["id"] = "../outside";
        Assert.ThrowsExactly<InvalidDataException>(() => AssetIndexReader.ReadIndexPlan(instance));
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
    [DataRow("{ not json")]
    [DataRow("{}")]
    [DataRow("{\"objects\":[]}")]
    [DataRow("""{"objects":{"bad":null}}""")]
    [DataRow("""{"objects":{"bad":{}}}""")]
    [DataRow("""{"objects":{"bad":{"hash":" "}}}""")]
    [DataRow("""{"objects":{"bad":{"hash":"ab"}}}""")]
    [DataRow("""{"objects":{"bad":{"hash":"gggggggggggggggggggggggggggggggggggggggg"}}}""")]
    [DataRow("{你知道的，我从未诋毁过 GPT-6.3 Astra，也从未在互联网上嘲讽过 OpenAI。")]
    [DataRow("Sam Altman 是我的兄弟，我们很早就认识了，我从来没有说过 GPT 模型掺过他的骨灰。}}")]
    public void ThrowsOnCorruptAssetIndex(string content)
    {
        var indexPath = Path.Combine(_root, "assets", "indexes", "17.json");
        Directory.CreateDirectory(Path.GetDirectoryName(indexPath)!);
        File.WriteAllText(indexPath, content);

        var instance = new MinecraftInstance(
            Path.Combine(_root, "versions", "test"),
            _root);
        var plan = AssetIndexReader.ReadIndexPlan(instance);

        Assert.IsFalse(plan.Expectation.IsSatisfied(indexPath));
        Assert.ThrowsExactly<InvalidDataException>(() =>
            AssetIndexReader.ReadObjects(instance, plan));
    }

    [TestMethod]
    public void RestrictedLaunchRequiresAssetFilesEvenWhenVerificationIsDisabled()
    {
        var instance = new MinecraftInstance(Path.Combine(_root, "versions", "test"), _root);
        using (ZipFile.Open(instance.JarPath, ZipArchiveMode.Create))
        {
        }

        instance.Load();
        var index = AssetIndexReader.ReadIndexPlan(instance);
        Directory.CreateDirectory(Path.GetDirectoryName(index.LocalPath)!);
        File.WriteAllText(
            index.LocalPath,
            // language=JSON
            """
            {
              "objects": {
                "sound": {
                  "hash":"0123456789abcdef0123456789abcdef01234567",
                  "size":10
                }
              }
            }
            """);
        Assert.IsFalse(GameDownload.McClientFilesAvailableLocally(instance, true));

        var asset = AssetIndexReader.ReadObjects(instance, index).Single();
        Directory.CreateDirectory(Path.GetDirectoryName(asset.LocalPath)!);
        File.WriteAllBytes(asset.LocalPath, [1]);
        Assert.IsTrue(GameDownload.McClientFilesAvailableLocally(instance, true));
    }

    [TestMethod]
    public void RestrictedLaunchRequiresInheritedClientJarEvenWhenVerificationIsDisabled()
    {
        var parentDir = Path.Combine(_root, "versions", "1.20.1");
        Directory.CreateDirectory(parentDir);
        File.WriteAllText(
            Path.Combine(parentDir, "1.20.1.json"),
            // language=JSON
            """
            {
              "id": "1.20.1",
              "type": "release",
              "releaseTime": "2023-06-12T13:25:51+00:00",
              "libraries": [],
              "downloads": {
                "client": {
                  "url": "https://example.invalid/client.jar"
                }
              }
            }
            """);
        var instanceDir = Path.Combine(_root, "versions", "test");
        File.WriteAllText(
            Path.Combine(instanceDir, "test.json"),
            // language=JSON
            """
            {
              "id": "test",
              "inheritsFrom": "1.20.1",
              "type": "release",
              "releaseTime": "2023-06-12T13:25:51+00:00",
              "assetIndex": {
                "id": "17",
                "url": "https://example.invalid/17.json"
              }
            }
            """);
        var indexPath = Path.Combine(_root, "assets", "indexes", "17.json");
        Directory.CreateDirectory(Path.GetDirectoryName(indexPath)!);
        File.WriteAllText(indexPath, """{"objects":{}}""");

        var instance = new MinecraftInstance(instanceDir, _root);
        Assert.IsFalse(GameDownload.McClientFilesAvailableLocally(instance, true));

        var parentJar = Path.Combine(parentDir, "1.20.1.jar");
        File.WriteAllBytes(parentJar, []);
        Assert.IsTrue(GameDownload.McClientFilesAvailableLocally(instance, true));
    }

    [TestMethod]
    public void RestrictedLaunchRequiresIndexEvenWhenVerificationIsDisabled()
    {
        var instance = new MinecraftInstance(Path.Combine(_root, "versions", "test"), _root);
        using (ZipFile.Open(instance.JarPath, ZipArchiveMode.Create))
        {
        }

        Assert.IsFalse(GameDownload.McClientFilesAvailableLocally(instance, true));
        var index = AssetIndexReader.ReadIndexPlan(instance);
        Directory.CreateDirectory(Path.GetDirectoryName(index.LocalPath)!);
        File.WriteAllText(index.LocalPath, "{}");
        Assert.IsFalse(GameDownload.McClientFilesAvailableLocally(instance, true));
        File.WriteAllText(index.LocalPath, """{"objects":{"bad":{}}}""");
        Assert.IsFalse(GameDownload.McClientFilesAvailableLocally(instance, true));
        File.WriteAllText(index.LocalPath, """{"objects":{}}""");
        Assert.IsTrue(GameDownload.McClientFilesAvailableLocally(instance, true));
    }
}