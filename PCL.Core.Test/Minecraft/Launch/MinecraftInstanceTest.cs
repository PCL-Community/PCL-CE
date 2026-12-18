using System;
using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.Minecraft.Instance;

namespace PCL.Core.Test.Minecraft.Launch;

[TestClass]
public sealed class MinecraftInstanceTest
{
    private string _root = null!;

    [TestInitialize]
    public void Setup()
    {
        _root = Path.Combine(Path.GetTempPath(), $"pcl-instance-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(_root, "versions", "1.20.1"));
    }

    [TestCleanup]
    public void Cleanup()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, true);
    }

    [TestMethod]
    public void ParsesVanillaInstance()
    {
        var instanceDir = Path.Combine(_root, "versions", "1.20.1");
        File.WriteAllText(
            Path.Combine(instanceDir, "1.20.1.json"),
            // language=JSON
            """
            {
              "id": "1.20.1",
              "type": "release",
              "releaseTime": "2023-06-12T13:25:51+00:00",
              "mainClass": "net.minecraft.client.main.Main",
              "assets": "5",
              "assetIndex": {
                "id": "5",
                "sha1": "abc",
                "size": 1,
                "url": "https://example.invalid/5.json"
              },
              "libraries": []
            }
            """);

        var instance = new MinecraftInstance(instanceDir, _root);

        Assert.AreEqual("1.20.1", instance.Name);
        Assert.AreEqual("1.20.1", instance.Json["id"]?.ToString());
        Assert.AreEqual(
            new DateTime(2023, 6, 12, 13, 25, 51, DateTimeKind.Utc),
            instance.ReleaseTime.ToUniversalTime());
        Assert.AreEqual("1.20.1", instance.Info.VanillaName);
        Assert.IsTrue(instance.Info.Valid);
        Assert.AreEqual("5", instance.AssetsIndexName);
        Assert.AreEqual("net.minecraft.client.main.Main", instance.Json["mainClass"]?.ToString());
    }

    [TestMethod]
    public void ParsesInheritedInstance()
    {
        var childDir = Path.Combine(_root, "versions", "forge");
        Directory.CreateDirectory(childDir);
        File.WriteAllText(
            Path.Combine(childDir, "forge.json"),
            // language=JSON
            """
            {
              "id": "forge",
              "inheritsFrom": "1.20.1",
              "mainClass": "cpw.mods.bootstraplauncher.BootstrapLauncher",
              "libraries": [
                {
                  "name": "net.minecraftforge:forge:47.1.0"
                }
              ]
            }
            """);
        File.WriteAllText(
            Path.Combine(_root, "versions", "1.20.1", "1.20.1.json"),
            // language=JSON
            """
            {
              "id": "1.20.1",
              "type": "release",
              "releaseTime": "2023-06-12T13:25:51+00:00",
              "libraries": []
            }
            """);

        var instance = new MinecraftInstance(childDir, _root);

        Assert.AreEqual("1.20.1", instance.Info.VanillaName);
        Assert.IsTrue(instance.Info.HasForge);
        Assert.AreEqual("1.20.1", instance.InheritInstanceName);
        Assert.AreEqual(
            "cpw.mods.bootstraplauncher.BootstrapLauncher",
            instance.Json["mainClass"]?.ToString());
    }

    [TestMethod]
    public void DetectsInheritanceCycle()
    {
        var firstDir = Path.Combine(_root, "versions", "cycle-a");
        var secondDir = Path.Combine(_root, "versions", "cycle-b");
        Directory.CreateDirectory(firstDir);
        Directory.CreateDirectory(secondDir);
        File.WriteAllText(
            Path.Combine(firstDir, "cycle-a.json"),
            // language=JSON
            """
            {
              "id": "cycle-a",
              "inheritsFrom": "cycle-b"
            }
            """);
        File.WriteAllText(
            Path.Combine(secondDir, "cycle-b.json"),
            // language=JSON
            """
            {
              "id": "cycle-b",
              "inheritsFrom": "cycle-a"
            }
            """);

        var instance = new MinecraftInstance(firstDir, _root).Load();

        Assert.AreNotEqual(MinecraftInstanceError.None, instance.Error);
        Assert.Contains("循环", instance.ErrorMessage ?? string.Empty);
    }

    [TestMethod]
    public void ComputesLoaderCodesFromVersionText()
    {
        var optiFine = new MinecraftInstanceInfo
        {
            HasOptiFine = true,
            OptiFine = "F5_pre2"
        };
        Assert.AreEqual(60552, optiFine.OptiFineCode);

        var forge = new MinecraftInstanceInfo
        {
            HasForge = true,
            Forge = "47.1.0"
        };
        Assert.AreEqual(47010000, forge.ForgelikeCode);

        Assert.IsTrue(MinecraftInstanceInfo.IsFormatFit("1.20.1"));
        Assert.IsTrue(MinecraftInstanceInfo.IsFormatFit("30.0"));
        Assert.IsFalse(MinecraftInstanceInfo.IsFormatFit("24.0"));
    }

    [TestMethod]
    public void ComparesVersionsAndParsesModernNumbers()
    {
        Assert.IsGreaterThan(0, MinecraftVersionComparer.CompareVersion("1.20.2", "1.20.1"));
        Assert.AreEqual(0, MinecraftVersionComparer.CompareVersion("1.20.1", "1.20.1"));
        Assert.AreEqual(
            new Version(20, 0, 1),
            MinecraftVersionHelper.ParseThreePartVersion("1.20.1"));
        Assert.AreEqual(
            new Version(30, 0, 0),
            MinecraftVersionHelper.ParseThreePartVersion("30.0"));
    }

    [TestMethod]
    public void SnapshotUsesIsolatedDirectory()
    {
        var snapshotDir = Path.Combine(_root, "versions", "24w14a");
        Directory.CreateDirectory(snapshotDir);
        File.WriteAllText(
            Path.Combine(snapshotDir, "24w14a.json"),
            // language=JSON
            """
            {
              "id": "24w14a",
              "type": "snapshot",
              "releaseTime": "2024-04-03T12:00:00+00:00",
              "libraries": []
            }
            """);

        var instance = new MinecraftInstance(
            snapshotDir,
            _root,
            new InstanceIsolationSettings(IndieSolutionV2: 2));

        Assert.AreEqual(MinecraftInstanceState.Snapshot, instance.Load().State);
        Assert.AreEqual(
            MinecraftInstancePaths.EnsureTrailingSeparator(snapshotDir),
            instance.WorkingDirectory);
    }

    [TestMethod]
    public void LabyModCountsAsModdableForIsolation()
    {
        var labyModDir = Path.Combine(_root, "versions", "labymod");
        Directory.CreateDirectory(labyModDir);
        File.WriteAllText(
            Path.Combine(labyModDir, "labymod.json"),
            // language=JSON
            """
            {
              "id": "1.20.1",
              "clientVersion": "1.20.1",
              "type": "release",
              "releaseTime": "2023-06-12T13:25:51+00:00",
              "labymod_data": {
                "version": "4.0.0"
              },
              "libraries": []
            }
            """);

        var instance = new MinecraftInstance(
            labyModDir,
            _root,
            new InstanceIsolationSettings(IndieSolutionV2: 1));

        Assert.AreEqual(MinecraftInstanceState.LabyMod, instance.Load().State);
        Assert.AreEqual(
            MinecraftInstancePaths.EnsureTrailingSeparator(labyModDir),
            instance.WorkingDirectory);
    }

    [TestMethod]
    public void ManuallyModableInstanceIsIsolated()
    {
        var dir = Path.Combine(_root, "versions", "vanilla");
        Directory.CreateDirectory(dir);
        File.WriteAllText(
            Path.Combine(dir, "vanilla.json"),
            // language=JSON
            """
            {
              "id": "1.20.1",
              "type": "release",
              "releaseTime": "2023-06-12T13:25:51+00:00",
              "libraries": []
            }
            """);

        var instance = new MinecraftInstance(
            dir,
            _root,
            new InstanceIsolationSettings(IndieSolutionV2: 1, ManuallyModable: true));

        Assert.IsTrue(instance.Moddable);
        Assert.AreEqual(
            MinecraftInstancePaths.EnsureTrailingSeparator(dir),
            instance.WorkingDirectory);
    }

    [TestMethod]
    public void InfersLiteLoaderParentFromJar()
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
              "mainClass": "net.minecraft.client.main.Main",
              "libraries": []
            }
            """);

        var childDir = Path.Combine(_root, "versions", "liteloader");
        Directory.CreateDirectory(childDir);
        File.WriteAllText(
            Path.Combine(childDir, "liteloader.json"),
            // language=JSON
            """
            {
              "id": "1.20.1",
              "jar": "1.20.1",
              "libraries": [
                {
                  "name": "com.mumfrey:liteloader:1.20.1"
                }
              ]
            }
            """);

        var instance = new MinecraftInstance(childDir, _root);

        Assert.AreEqual("1.20.1", instance.InheritInstanceName);
        Assert.AreEqual(
            "net.minecraft.client.main.Main",
            instance.Json["mainClass"]?.ToString());
    }

    [TestMethod]
    public void ModernVersionKeepsDropAndPatch()
    {
        var dir = Path.Combine(_root, "versions", "26.3.2");
        Directory.CreateDirectory(dir);
        File.WriteAllText(
            Path.Combine(dir, "26.3.2.json"),
            // language=JSON
            """
            {
              "id":"26.3.2",
              "clientVersion":"26.3.2"
            }
            """);
        var instance = new MinecraftInstance(dir, _root);
        Assert.AreEqual(new Version(26, 3, 2), instance.Info.Vanilla);
        Assert.AreEqual(263, instance.Info.Drop);
    }

    [TestMethod]
    public void HmclPatchesKeepInstanceIdAndRepeatedOptions()
    {
        var path = Path.Combine(_root, "versions", "1.20.1", "1.20.1.json");
        File.WriteAllText(
            path,
            // language=JSON
            """
            {
              "id": "test",
              "patches": [
                {
                  "id": "game",
                  "arguments": {
                    "game": [
                      "--tweakClass",
                      "a"
                    ]
                  }
                },
                {
                  "id": "loader",
                  "arguments": {
                    "game": [
                      "--tweakClass",
                      "b"
                    ]
                  }
                }
              ]
            }
            """);
        var json = MinecraftInstanceLoader.Load(path, _root, "test").Json;
        Assert.AreEqual("test", json["id"]!.ToString());
        Assert.AreEqual(4, json["arguments"]!["game"]!.AsArray().Count);
    }

    [TestMethod]
    public void ExplicitJarSelectsTheReferencedInstance()
    {
        var dir = Path.Combine(_root, "versions", "1.20.1");
        File.WriteAllText(
            Path.Combine(dir, "1.20.1.json"),
            // language=JSON
            """
            {
              "id":"1.20.1",
              "jar":"base"
            }
            """);
        var parent = Directory.CreateDirectory(Path.Combine(_root, "versions", "base"));
        File.WriteAllText(
            Path.Combine(parent.FullName, "base.json"),
            // language=JSON
            """
            {
              "id": "base",
              "downloads": {
                "client": {
                  "url": "https://example.invalid/base.jar"
                }
              }
            }
            """);
        var plan = new GameFilePlanner(new MinecraftInstance(dir, _root)).CreateClientJarPlan();
        Assert.IsNotNull(plan);
        Assert.AreEqual(Path.Combine(parent.FullName, "base.jar"), plan.LocalPath);
        Assert.AreEqual("https://example.invalid/base.jar", plan.Url);
    }

    [TestMethod]
    public void FoolUsesIsolatedDirectory()
    {
        var foolDir = Path.Combine(_root, "versions", "fool");
        Directory.CreateDirectory(foolDir);
        File.WriteAllText(
            Path.Combine(foolDir, "fool.json"),
            // language=JSON
            """
            {
              "id": "1.20.1",
              "type": "fool",
              "releaseTime": "2023-06-12T13:25:51+00:00",
              "libraries": []
            }
            """);

        var instance = new MinecraftInstance(
            foolDir,
            _root,
            new InstanceIsolationSettings(IndieSolutionV2: 2));

        Assert.AreEqual(MinecraftInstanceState.Fool, instance.Load().State);
        Assert.AreEqual(
            MinecraftInstancePaths.EnsureTrailingSeparator(foolDir),
            instance.WorkingDirectory);
    }
}
