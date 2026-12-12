using System;
using System.IO;
using System.IO.Compression;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.IO.Download;
using PCL.Core.Minecraft.Instance;
using PCL.Core.Minecraft.Launch;
using PCL.Core.Platform;
using PCL.Core.UI;
using PCL.Platform;

namespace PCL.Core.Test.Minecraft.Launch;

[TestClass]
public sealed class NativesExtractorTest
{
    [TestMethod]
    [DataRow(PlatformKind.Windows, "windows", "lwjgl.dll")]
    [DataRow(PlatformKind.Linux, "linux", "liblwjgl.so")]
    [DataRow(PlatformKind.MacOs, "macos", "liblwjgl.dylib")]
    public void ExtractsNativesIntoLegacyAndJavaDirectories(
        PlatformKind kind,
        string classifier,
        string fileName)
    {
        var root = Path.Combine(Path.GetTempPath(), $"pcl-natives-{Guid.NewGuid():N}");
        var instanceDir = Path.Combine(root, "versions", "26.3");
        Directory.CreateDirectory(instanceDir);
        var archivePath = Path.Combine(root, "lwjgl-natives.jar");
        using (var archive = ZipFile.Open(archivePath, ZipArchiveMode.Create))
        {
            var entry = archive.CreateEntry($"{classifier}/x64/org/lwjgl/{fileName}");
            using var stream = entry.Open();
            stream.Write([1, 2, 3]);
        }

        var platform = PlatformModuleFactory.Create(kind);
        var ui = UiModuleFactory.Create(kind);
        var services = new ServiceCollection();
        services.AddSingleton(platform);
        services.AddSingleton(ui);
        services.AddPlatformServices(kind);
        var provider = services.BuildServiceProvider();
        ApplicationRuntime.Initialize(
            new ApplicationServices
            {
                Platform = platform,
                Ui = ui,
                Services = provider
            });

        try
        {
            var instance = new MinecraftInstance(instanceDir, root);
            NativesExtractor.Extract(
                instance,
                [
                    new LibraryPlan(
                        $"org.lwjgl:lwjgl:3.4.3:natives-{classifier}",
                        "lwjgl",
                        archivePath,
                        [],
                        new FileExpectation(),
                        true,
                        false)
                ]);

            var natives = Path.Combine(instanceDir, "26.3-natives");
            Assert.IsTrue(File.Exists(Path.Combine(natives, fileName)));
            Assert.IsTrue(File.Exists(Path.Combine(natives, "java", fileName)));
            Assert.IsTrue(Directory.Exists(Path.Combine(natives, "jna")));
            Assert.IsTrue(Directory.Exists(Path.Combine(natives, "lwjgl")));
            Assert.IsTrue(Directory.Exists(Path.Combine(natives, "netty")));
        }
        finally
        {
            ApplicationRuntime.Shutdown();
            ApplicationRuntime.ResetForTests();
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }
}