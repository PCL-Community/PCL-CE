using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.Minecraft.Instance;
using PCL.Core.Minecraft.Launch;
using PCL.Core.Platform;

namespace PCL.Core.Test.Minecraft.Launch;

[TestClass]
public sealed class LaunchPlanningTest
{
    private string _root = null!;

    [TestInitialize]
    public void Setup()
    {
        _root = Path.Combine(Path.GetTempPath(), $"pcl-plan-{Guid.NewGuid():N}");
    }

    [TestCleanup]
    public void Cleanup()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, true);
    }

    [TestMethod]
    public void JavaRequirementForModernVanilla()
    {
        var instance = CreateInstance(
            // language=JSON
            """
            {
              "id": "1.20.5",
              "type": "release",
              "releaseTime": "2024-04-23T12:00:00+00:00",
              "libraries": []
            }
            """);
        var requirement = JavaRequirementResolver.Resolve(instance);
        Assert.IsGreaterThanOrEqualTo(new Version(21, 0, 0), requirement.Min);
    }

    [TestMethod]
    public void JavaRequirementForLegacyVanilla()
    {
        var instance = CreateInstance(
            // language=JSON
            """
            {
              "id": "1.5.2",
              "type": "release",
              "releaseTime": "2013-04-25T12:00:00+00:00",
              "libraries": []
            }
            """);
        var requirement = JavaRequirementResolver.Resolve(instance);
        Assert.IsLessThan(new Version(999, 0, 0), requirement.Max);
    }

    [TestMethod]
    [DataRow("org.example:../../outside:1.0")]
    [DataRow(@"org.example:lib:..\..\outside")]
    [DataRow("org.example:lib:1.0:../../outside")]
    [DataRow("org.example:lib:zip:/outside")]
    [DataRow(".example:lib:1.0")]
    public void RejectsMavenCoordinatesWithUnsafePaths(string name)
    {
        Assert.ThrowsExactly<FormatException>(() => MavenPathResolver.GetLibraryPath(_root, name));
    }

    [TestMethod]
    [DataRow("org.example:lib:1.0", "lib-1.0.jar")]
    [DataRow("org.example:lib:zip:1.0", "lib-1.0.zip")]
    [DataRow("org.example:lib:1.0:natives-linux", "lib-1.0-natives-linux.jar")]
    public void ResolvesMavenCoordinatesUnderLibraryRoot(string name, string file)
    {
        Assert.AreEqual(
            Path.Combine(_root, "org", "example", "lib", "1.0", file),
            MavenPathResolver.GetLibraryPath(_root, name));
    }

    [TestMethod]
    public void RejectsUnsafeNativeClassifierAfterExpansion()
    {
        var instance = CreateInstance(
            // language=JSON
            """
            {
              "id": "1.20.1",
              "type": "release",
              "releaseTime": "2023-06-12T13:25:51+00:00",
              "libraries": [
                {
                  "name": "org.example:lib:1.0",
                  "natives": {
                    "windows": "native/../../outside",
                    "linux": "native/../../outside",
                    "osx": "native/../../outside"
                  }
                }
              ]
            }
            """);
        Assert.IsEmpty(new LibraryFilePlanner(instance).Create());
    }

    [TestMethod]
    public void LibraryPlannerHandlesArtifactAndNative()
    {
        var instance = CreateInstance(
            // language=JSON
            """
            {
              "id": "1.20.1", "type": "release", "releaseTime": "2023-06-12T13:25:51+00:00",
              "libraries": [
                {
                  "name": "org.example:test:1.0",
                  "downloads": {
                    "artifact": {
                      "path": "org/example/test/1.0/test-1.0.jar",
                      "size": 10,
                      "sha1": "abc"
                    }
                  }
                },
                {
                  "name": "org.lwjgl:lwjgl:3.3.1",
                  "natives": {
                    "linux": "natives-linux"
                  },
                  "downloads": {
                    "classifiers": {
                      "natives-linux": {
                        "path": "org/lwjgl/lwjgl/3.3.1/lwjgl-3.3.1-natives-linux.jar",
                        "size": 20,
                        "sha1": "def"
                      }
                    }
                  }
                }
              ]
            }
            """);
        var plans = new LibraryFilePlanner(
            instance,
            new MinecraftVersionRuleEvaluator(new FakeRules())).Create();
        Assert.HasCount(2, plans);
        Assert.Contains(plan => plan.IsNative, plans);
        Assert.Contains(plan => !plan.IsNative, plans);
    }

    [TestMethod]
    public void LibraryPlannerKeepsModernNativeClassifierOutOfClasspath()
    {
        var instance = CreateInstance(
            // language=JSON
            """
            {
              "id": "1.21.1",
              "type": "release",
              "releaseTime": "2024-08-08T12:00:00+00:00",
              "libraries": [
                {
                  "name": "org.lwjgl:lwjgl:3.3.3",
                  "downloads": {
                    "artifact": {
                      "path": "org/lwjgl/lwjgl/3.3.3/lwjgl-3.3.3.jar",
                      "size": 785029,
                      "sha1": "base"
                    }
                  }
                },
                {
                  "name": "org.lwjgl:lwjgl:3.3.3:natives-linux",
                  "rules": [
                    {
                      "action": "allow",
                      "os": {
                        "name": "linux"
                      }
                    }
                  ],
                  "downloads": {
                    "artifact": {
                      "path": "org/lwjgl/lwjgl/3.3.3/lwjgl-3.3.3-natives-linux.jar",
                      "size": 114627,
                      "sha1": "native"
                    }
                  }
                }
              ]
            }
            """);
        var plans = new LibraryFilePlanner(
            instance,
            new MinecraftVersionRuleEvaluator(new FakeRules())).Create();
        Assert.HasCount(2, plans);
        var basePlan = plans.Single(plan => !plan.IsNative);
        var nativePlan = plans.Single(plan => plan.IsNative);
        Assert.AreEqual("org.lwjgl:lwjgl:3.3.3", basePlan.MavenId);
        Assert.IsTrue(basePlan.LocalPath.EndsWith("lwjgl-3.3.3.jar", StringComparison.Ordinal));
        Assert.AreEqual("org.lwjgl:lwjgl:3.3.3:natives-linux", nativePlan.MavenId);
        Assert.IsTrue(
            nativePlan.LocalPath.EndsWith(
                "lwjgl-3.3.3-natives-linux.jar",
                StringComparison.Ordinal));
    }

    [TestMethod]
    public void LibraryPlannerUsesOptiFineInstallerJarWhenPresent()
    {
        var instance = CreateInstance(
            // language=JSON
            """
            {
              "id": "1.20.1",
              "type": "release",
              "releaseTime": "2023-06-12T13:25:51+00:00",
              "libraries": [
                {
                  "name": "optifine:OptiFine:1.20.4_HD_U_I7",
                  "downloads": {
                    "artifact": {
                      "path": "optifine/OptiFine/1.20.4_HD_U_I7/OptiFine-1.20.4_HD_U_I7.jar"
                    }
                  }
                }
              ]
            }
            """);
        var jar = Path.Combine(
            instance.LibrariesDirectory,
            "optifine",
            "OptiFine",
            "1.20.4_HD_U_I7",
            "OptiFine-1.20.4_HD_U_I7.jar");
        var installer = jar.Replace(".jar", "-installer.jar");
        Directory.CreateDirectory(Path.GetDirectoryName(jar)!);
        File.WriteAllText(installer, "installer");
        var plan = new LibraryFilePlanner(
                instance,
                new MinecraftVersionRuleEvaluator(new FakeRules()))
            .Create()
            .Single();
        Assert.AreEqual(installer, plan.LocalPath);
    }

    private MinecraftInstance CreateInstance(string json)
    {
        var dir = Path.Combine(_root, "versions", "test");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "test.json"), json);
        return new MinecraftInstance(dir, _root);
    }

    private sealed class FakeRules : IMinecraftPlatformRules
    {
        public IReadOnlyList<string> NativeOsNames { get; } = ["linux"];

        public IReadOnlyList<string> GetNativeClassifierNames(Architecture architecture)
        {
            return ["natives-linux"];
        }

        public bool MatchesOsRule(string osName, string? versionPattern)
        {
            return osName == "linux";
        }

        public bool MatchesArchRule(string arch)
        {
            return true;
        }

        public bool GameWindowUsesPhysicalPixels => false;
    }
}