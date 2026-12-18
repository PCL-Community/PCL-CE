using System;
using System.IO;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.Minecraft.Instance;
using PCL.Core.Minecraft.Java;
using PCL.Core.Minecraft.Launch;
using PCL.Core.Platform;
using PCL.Core.UI;
using PCL.Core.Utils;
using PCL.Platform;

namespace PCL.Core.Test.Minecraft.Launch;

[TestClass]
public sealed class LaunchScriptExporterTest
{
    [TestMethod]
    [DataRow("/home/")]
    [DataRow("/Users/")]
    public void ReportMasksJavaPathOutsideTemporaryHome(string prefix)
    {
        var path = $"{prefix}{Environment.UserName}/.sdkman/candidates/java";
        Assert.AreEqual(
            $"{prefix}{new string('*', Environment.UserName.Length)}/.sdkman/candidates/java",
            LaunchLogFilter.FilterUserName(path, '*'));
    }

    [TestMethod]
    public void RedactsAccessTokenFromExportedScript()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pcl-script-{Guid.NewGuid():N}");
        var instanceDir = Path.Combine(root, "versions", "test");
        Directory.CreateDirectory(instanceDir);
        Directory.CreateDirectory(Path.Combine(root, "java"));
        File.WriteAllText(
            Path.Combine(instanceDir, "test.json"),
            // language=JSON
            """
            {
              "id": "test",
              "type": "release",
              "releaseTime": "2023-01-01T00:00:00+00:00",
              "libraries": []
            }
            """);

        var target = Path.Combine(root, "launch.sh");
        const string token = "abcdefghijklmnop";
        var instance = new MinecraftInstance(instanceDir, root);
        var java = new JavaEntry
        {
            Installation = new JavaInstallation(
                Path.Combine(root, "java"),
                new Version(21, 0, 0),
                JavaBrandType.Unknown,
                MachineType.AMD64,
                true,
                false)
        };
        var service = new CapturingScriptService();

        var kind = PlatformDetector.Detect();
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
            new LaunchScriptExporter(service).Export(
                instance,
                java,
                ["--accessToken", token, "--uuid", "uuid-value", "--gameDir", "Test Pack"],
                $"echo {token}",
                string.Empty,
                target,
                new LaunchCredential("test", "uuid-value", token, "0", "Legacy"));

            var script = File.ReadAllText(target);
            Assert.Contains("'Test Pack'", script);
            Assert.DoesNotContain(token, script);
            Assert.DoesNotContain(token, service.Script);
            Assert.Contains("abcdefghijklmnop"[..5], script);
        }
        finally
        {
            ApplicationRuntime.Shutdown();
            ApplicationRuntime.ResetForTests();
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    private sealed class CapturingScriptService : ILaunchScriptService
    {
        public string Script { get; private set; } = string.Empty;
        public string FileExtension => ".sh";

        public string QuoteArgument(string argument)
        {
            return new PosixLaunchScriptService(".sh").QuoteArgument(argument);
        }

        public string CreateScript(LaunchScriptOptions options)
        {
            Script = string.Join(
                '\n',
                options.Arguments,
                options.GlobalCommand,
                options.VersionCommand);
            return Script;
        }

        public void MakeExecutable(string path)
        {
        }
    }
}