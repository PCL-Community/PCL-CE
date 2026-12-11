using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.IO.Download;
using PCL.Core.Minecraft.Instance;
using PCL.Core.Minecraft.Launch;

namespace PCL.Core.Test.Minecraft.Launch;

[TestClass]
public sealed class GameFileProvisionerTest
{
    public TestContext TestContext { get; set; }

    [TestMethod]
    public async Task DownloadsPlannedClientJar()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pcl-provision-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        await File.WriteAllTextAsync(
            Path.Combine(root, $"{Path.GetFileName(root)}.json"),
            // language=JSON
            """
            {
              "id": "test",
              "type": "release",
              "releaseTime": "2023-01-01T00:00:00+00:00",
              "libraries": []
            }
            """,
            TestContext.CancellationToken);
        var clientPath = Path.Combine(root, "client.jar");
        try
        {
            var plan = new GameFilePlan(
                new ClientJarPlan(
                    clientPath,
                    "https://example.invalid/client.jar",
                    new FileExpectation()),
                [],
                null,
                [],
                []);
            var instance = new MinecraftInstance(root, root);
            var downloader = new FakeDownloader();
            var provisioner = new GameFileProvisioner(downloader);
            var result = await provisioner.ProvisionAsync(
                instance,
                plan,
                null,
                DefaultLaunchSettings.Instance,
                cancellationToken: CancellationToken.None);
            Assert.AreEqual(1, result.Downloaded);
            Assert.AreEqual(0, result.Failed);
            Assert.IsTrue(File.Exists(clientPath));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    private sealed class FakeDownloader : IDownloadService
    {
        public Task<DownloadResult> DownloadAsync(
            DownloadRequest request,
            IProgress<DownloadProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(request.LocalPath)!);
            File.WriteAllText(request.LocalPath, "fake");
            return Task.FromResult(new DownloadResult(request.LocalPath, true, 4));
        }
    }
}