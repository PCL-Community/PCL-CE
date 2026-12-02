using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.Platform;

namespace PCL.Core.Test.Minecraft;

[TestClass]
[DoNotParallelize]
public class NativeOverridesTest
{
    /// <summary>同一系统的全部 classifier 都要替换，且元数据必须来自修复产物本身。</summary>
    [TestMethod]
    [DataRow("3.4.3", "3.4.3-mojang-2.15.0", false)]
    [DataRow("3.4.1", "3.4.1-mojang-2.15.0.3", true)]
    public void ShouldReplaceAllFreeTypeArtifacts(string version, string patched, bool hasX86)
    {
        var names = new[]
        {
            "natives-windows", "natives-windows-arm64", "natives-windows-x86",
            "natives-linux", "natives-macos", "natives-macos-arm64"
        }
        .Where(native => hasX86 || !native.EndsWith("x86", StringComparison.Ordinal))
        .Select(native => $"org.lwjgl:lwjgl-freetype:{version}:{native}")
        .Prepend($"org.lwjgl:lwjgl-freetype:{version}")
        .ToList();

        var expected = names
            .Select(name => name.Split(':') is var parts && parts.Length > 3
                ? $"org.lwjgl:lwjgl-freetype:{patched}:{parts[3]}"
                : $"org.lwjgl:lwjgl-freetype:{patched}")
            .ToList();

        var tokens = Run(names.Select(Artifact).ToArray());

        CollectionAssert.AreEquivalent(expected, tokens.Select(token => token.OriginalName).ToList());
        var overrides = LoadOverrides();
        foreach (var token in tokens)
        {
            var entry = overrides[ToOriginalName(token.OriginalName, patched)];
            Assert.AreEqual(entry["sha1"]!.GetValue<string>(), token.Sha1, $"{token.OriginalName} 的 SHA1 有误");
            Assert.AreEqual(entry["size"]!.GetValue<long>(), token.size, $"{token.OriginalName} 的大小有误");
            StringAssert.Contains(token.Url!, $"/lwjgl-freetype/{patched}/");
            StringAssert.Contains(
                token.LocalPath.Replace('\\', '/'),
                $"/{patched}/lwjgl-freetype-{patched}");
        }
    }

    /// <summary>旧版 natives + classifiers 声明必须换成同 classifier 的修复产物。</summary>
    [TestMethod]
    public void LegacyNativesShouldUseSameClassifier()
    {
        var library = (JsonObject)JsonNode.Parse(
            """
            {
              "name": "org.lwjgl:lwjgl-freetype:3.4.3",
              "natives": { "windows": "natives-windows" },
              "downloads": {
                "artifact": { "path": "org/lwjgl/lwjgl-freetype/3.4.3/lwjgl-freetype-3.4.3.jar", "sha1": "0", "size": 1 },
                "classifiers": {
                  "natives-windows": { "path": "org/lwjgl/lwjgl-freetype/3.4.3/lwjgl-freetype-3.4.3-natives-windows.jar", "sha1": "0", "size": 1 }
                }
              }
            }
            """)!;

        var token = Run(library).Single();

        Assert.IsTrue(token.IsNatives);
        Assert.AreEqual("org.lwjgl:lwjgl-freetype:3.4.3-mojang-2.15.0:natives-windows", token.OriginalName);
        StringAssert.EndsWith(
            token.LocalPath.Replace('\\', '/'),
            "3.4.3-mojang-2.15.0/lwjgl-freetype-3.4.3-mojang-2.15.0-natives-windows.jar");
    }

    /// <summary>修复产物已存在时旧条目要移除，不能两个都留在 classpath 里。</summary>
    [TestMethod]
    public void VulnerableEntryShouldBeRemovedWhenPatchedEntryExists()
    {
        var tokens = Run(
            Artifact("org.lwjgl:lwjgl-freetype:3.4.3"),
            Artifact("org.lwjgl:lwjgl-freetype:3.4.3-mojang-2.15.0"));

        Assert.AreEqual(
            "org.lwjgl:lwjgl-freetype:3.4.3-mojang-2.15.0",
            tokens.Single().OriginalName);
    }

    private static JsonObject Artifact(string name) =>
        new() { ["name"] = name, ["downloads"] = new JsonObject { ["artifact"] = new JsonObject() } };

    private static string ToOriginalName(string patched, string version) =>
        patched.Replace(version, version.Split("-mojang-")[0]);

    private static List<Libraries.McLibToken> Run(params JsonObject[] libraries)
    {
        var folder = Path.Combine(Path.GetTempPath(), "pcl-native-override-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        ApplicationRuntime.ResetForTests();
        try
        {
            ApplicationRuntime.Initialize(
                new ApplicationServices
                {
                    Platform = new PlatformModule
                    {
                        Kind = PlatformKind.Windows,
                        Capabilities = PlatformCapabilities.Windows
                    },
                    Ui = new UiModule(),
                    Services = new TestServiceProvider()
                        .Add<IResourceStore>(new StubResourceStore(File.ReadAllText(GetResourcePath())))
                        .Add<IMinecraftPlatformRules>(new PCL.Platform.WindowsMinecraftPlatformRules())
                });

            return Libraries.McLibListGetWithJson(
                new JsonObject { ["libraries"] = new JsonArray(libraries) },
                customMcFolder: folder);
        }
        finally
        {
            ApplicationRuntime.Shutdown();
            ApplicationRuntime.ResetForTests();
            Directory.Delete(folder, true);
        }
    }

    private static IReadOnlyDictionary<string, JsonObject> LoadOverrides() =>
        ((JsonObject)JsonNode.Parse(File.ReadAllText(GetResourcePath()))!["replacements"]!)
        .ToDictionary(pair => pair.Key, pair => (JsonObject)pair.Value!);

    private static string GetResourcePath()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !Directory.Exists(Path.Combine(directory.FullName, "PCL.Core")))
            directory = directory.Parent;
        return Path.Combine(
            directory!.FullName,
            "PCL.Launcher/Resources/lwjgl-native-overrides.json".Replace('/', Path.DirectorySeparatorChar));
    }

    private sealed class StubResourceStore(string content) : IResourceStore
    {
        public Stream? GetResourceStream(string path) =>
            path.EndsWith("lwjgl-native-overrides.json", StringComparison.Ordinal)
                ? new MemoryStream(Encoding.UTF8.GetBytes(content))
                : null;

        public string GetImageRootUri() => "avares://test/Assets/Images/";
    }
}
