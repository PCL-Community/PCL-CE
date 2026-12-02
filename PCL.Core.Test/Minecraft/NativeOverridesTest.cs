using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.Platform;
using PCL.Platform;

namespace PCL.Core.Test.Minecraft;

[TestClass]
[DoNotParallelize]
public class NativeOverridesTest
{
    [TestMethod]
    [DataRow("3.4.3", "3.4.3-mojang-2.15.0", false)]
    [DataRow("3.4.1", "3.4.1-mojang-2.15.0.3", true)]
    public void ShouldReplaceAllFreeTypeArtifacts(string version, string patched, bool hasX86)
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
                });

            var classifiers = new[]
            {
                "natives-windows", "natives-windows-arm64", "natives-windows-x86",
                "natives-linux", "natives-macos", "natives-macos-arm64"
            }.Where(native => hasX86 || !native.EndsWith("x86", StringComparison.Ordinal));

            var names = classifiers
                .Select(native => $"org.lwjgl:lwjgl-freetype:{version}:{native}")
                .Prepend($"org.lwjgl:lwjgl-freetype:{version}")
                .ToList();

            var libraries = new JsonArray(names
                .Select(name => (JsonNode)new JsonObject
                {
                    ["name"] = name,
                    ["downloads"] = new JsonObject
                    {
                        ["artifact"] = new JsonObject
                        {
                            ["path"] = "org/lwjgl/lwjgl-freetype/old.jar",
                            ["sha1"] = new string('0', 40),
                            ["size"] = 1
                        }
                    }
                })
                .ToArray());

            var tokens = Libraries.McLibListGetWithJson(
                new JsonObject { ["libraries"] = libraries },
                customMcFolder: folder);

            Assert.AreEqual(names.Count, tokens.Count);
            foreach (var token in tokens)
            {
                var parts = token.OriginalName.Split(':');
                Assert.AreEqual(
                    $"org.lwjgl:lwjgl-freetype:{patched}" + (parts.Length > 3 ? $":{parts[3]}" : ""),
                    token.OriginalName);
                Assert.AreEqual(40, token.Sha1?.Length);
                Assert.IsTrue(token.size > 0);
                StringAssert.Contains(token.Url!, $"/lwjgl-freetype/{patched}/");
                StringAssert.Contains(token.LocalPath.Replace('\\', '/'), $"/{patched}/lwjgl-freetype-{patched}");
            }
        }
        finally
        {
            ApplicationRuntime.Shutdown();
            ApplicationRuntime.ResetForTests();
            Directory.Delete(folder, true);
        }
    }

    private static string GetResourcePath()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !Directory.Exists(Path.Combine(directory.FullName, "PCL.Core")))
            directory = directory.Parent;
        Assert.IsNotNull(directory);
        return Path.Combine(
            directory.FullName,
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
