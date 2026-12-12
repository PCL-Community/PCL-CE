using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.Minecraft.Launch;

namespace PCL.Core.Test.Minecraft.Launch;

[TestClass]
public sealed class LaunchPreflightTest
{
    public TestContext TestContext { get; set; }

    [TestMethod]
    public async Task AcceptsValidInstanceWithExplicitAccount()
    {
        var root = Path.Combine(
            Path.GetTempPath(),
            $"pcl-preflight-{Guid.NewGuid():N}");
        var dir = Path.Combine(root, "versions", "1.20.1");
        Directory.CreateDirectory(dir);
        await File.WriteAllTextAsync(
            Path.Combine(dir, "1.20.1.json"),
            // language=JSON
            """
            {
              "id": "1.20.1",
              "type": "release",
              "releaseTime": "2023-06-12T13:25:51+00:00",
              "libraries": []
            }
            """,
            TestContext.CancellationToken);
        try
        {
            var request = new LaunchRequest(root, dir, "1.20.1")
            {
                Account = new LaunchCredential(
                    "Steve",
                    Guid.Empty.ToString(),
                    "token",
                    "client",
                    "Legacy")
            };
            var result = await new LaunchPreflight().CheckAsync(request, CancellationToken.None);
            Assert.IsTrue(result.CanLaunch, string.Join("\n", result.Issues));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [TestMethod]
    public async Task RejectsMissingInstanceJson()
    {
        var root = Path.Combine(
            Path.GetTempPath(),
            $"pcl-preflight-{Guid.NewGuid():N}");
        var dir = Path.Combine(root, "versions", "missing");
        Directory.CreateDirectory(dir);
        try
        {
            var request = new LaunchRequest(root, dir, "missing")
            {
                Account = new LaunchCredential(
                    "Steve",
                    Guid.Empty.ToString(),
                    "token",
                    "client",
                    "Legacy")
            };
            var result = await new LaunchPreflight().CheckAsync(request, CancellationToken.None);
            Assert.IsFalse(result.CanLaunch);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }
}