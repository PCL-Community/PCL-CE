using System;
using System.IO;
using System.IO.Compression;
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
    [DataRow(0, 1, true, true)]
    [DataRow(2, 0, true, true)]
    [DataRow(1, 2, true, false)]
    [DataRow(0, 0, true, false)]
    [DataRow(2, 1, false, false)]
    public void RestrictedLaunchRequiresOnlyActiveMesaLoader(
        int instanceRenderer,
        int globalRenderer,
        bool supportsJavaw,
        bool requiresLoader)
    {
        var renderer = JvmArgumentBuilder.GetMesaRenderer(
            instanceRenderer,
            globalRenderer,
            supportsJavaw);
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(root.FullName, "Loader.jar");
            Assert.AreEqual(
                !requiresLoader,
                GameFileProvisioner.IsRendererAvailableLocally(renderer, path));
            File.WriteAllBytes(path, [1]);
            Assert.IsTrue(GameFileProvisioner.IsRendererAvailableLocally(renderer, path));
        }
        finally
        {
            root.Delete(true);
        }
    }

    [TestMethod]
    public void LabyModAssetsKeepDistinctManifestDirectories()
    {
        var root = Path.Combine(Path.GetTempPath(), "assets");
        foreach (
            var folder in new[]
            {
                "first",
                "second"
            })
            Assert.AreEqual(
                Path.Combine(root, folder, "common.jar"),
                GameFileProvisioner.GetLabyModAssetPath(root, $"{folder}/common"));
    }

    [TestMethod]
    [DataRow("../outside")]
    [DataRow(@"nested\..\..\outside")]
    [DataRow("/absolute")]
    [DataRow(@"C:\outside")]
    public void RejectsUnsafeLabyModAssetPaths(string key)
    {
        Assert.IsNull(GameFileProvisioner.GetLabyModAssetPath(Path.GetTempPath(), key));
    }

    [TestMethod]
    public void LegacyIndexUsesDistinctSourcesInPreferredOrder()
    {
        const string official =
            "https://launchermeta.mojang.com/mc-staging/assets/legacy/id/legacy.json";
        const string mirror =
            "https://bmclapi2.bangbang93.com/mc-staging/assets/legacy/id/legacy.json";
        Assert.AreSequenceEqual([official, mirror], [.. DownloadSourceOrder.Client(official)]);
        Assert.AreSequenceEqual(
            [mirror, official],
            [.. DownloadSourceOrder.Client(official, false)]);
    }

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

    [TestMethod]
    public async Task DisabledVerificationDownloadsMissingFilesAndKeepsExistingFiles()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var instance = new MinecraftInstance(
                Path.Combine(root.FullName, "versions", "test"),
                root.FullName);
            Directory.CreateDirectory(instance.Directory);
            await File.WriteAllTextAsync(
                instance.JsonPath,
                // language=JSON
                """
                {
                  "id":"test",
                  "type":"release",
                  "releaseTime":"2023-01-01T00:00:00+00:00"
                }
                """,
                TestContext.CancellationToken);
            const string hash = "c053ecf9ed41df0311b9df13cc6c3b6078d2d3c2";
            var index = Path.Combine(root.FullName, "indexes", "5.json");
            var library = Path.Combine(root.FullName, "lib.jar");
            var asset = Path.Combine(instance.AssetsDirectory, "objects", hash[..2], hash);
            const string url = "https://example.invalid/file";
            var expectation = new FileExpectation(4, hash);
            var plan = new GameFilePlan(
                new ClientJarPlan(instance.JarPath, url, expectation),
                [
                    new LibraryPlan(
                        "org.example:lib:1",
                        "lib",
                        library,
                        [url],
                        expectation,
                        false,
                        false)
                ],
                new AssetIndexPlan(
                    "5",
                    index,
                    url,
                    new FileExpectation(999),
                    false,
                    false),
                [],
                []);
            var provisioner = new GameFileProvisioner(new IndexDownloader(index, hash));
            var settings = new DefaultLaunchSettings
            {
                DisableFileVerification = true
            };

            Task<GameFileProvisionResult> Provision()
            {
                return provisioner.ProvisionAsync(
                    instance,
                    plan,
                    null,
                    settings,
                    cancellationToken: TestContext.CancellationToken);
            }

            var first = await Provision();
            Assert.AreEqual(0, first.Failed);
            Assert.AreEqual(4, first.Downloaded);
            var paths = new[]
            {
                instance.JarPath,
                library,
                asset
            };
            foreach (var path in paths)
            {
                Assert.IsTrue(File.Exists(path));
                await File.WriteAllTextAsync(path, "modified", TestContext.CancellationToken);
            }

            Assert.AreEqual(0, (await Provision()).Downloaded);
            foreach (var path in paths)
                Assert.AreEqual(
                    "modified",
                    await File.ReadAllTextAsync(path, TestContext.CancellationToken));
        }
        finally
        {
            root.Delete(true);
        }
    }

    [TestMethod]
    public async Task ReplacesStaleAssetObjectsAfterDownloadingIndex()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pcl-provision-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        var instanceDir = Path.Combine(root, "versions", "test");
        Directory.CreateDirectory(instanceDir);
        await File.WriteAllTextAsync(
            Path.Combine(instanceDir, "test.json"),
            // language=JSON
            """
            {
              "id": "test",
              "type": "release",
              "releaseTime": "2023-01-01T00:00:00+00:00"
            }
            """,
            TestContext.CancellationToken);
        var assetsRoot = Path.Combine(root, "assets");
        var indexPath = Path.Combine(assetsRoot, "indexes", "5.json");
        const string hash = "c053ecf9ed41df0311b9df13cc6c3b6078d2d3c2";
        var assetPath = Path.Combine(assetsRoot, "objects", hash[..2], hash);
        Directory.CreateDirectory(Path.GetDirectoryName(assetPath)!);
        await File.WriteAllTextAsync(assetPath, "bad!", TestContext.CancellationToken);
        Directory.CreateDirectory(Path.GetDirectoryName(indexPath)!);
        await File.WriteAllTextAsync(
            indexPath,
            """{"objects":{"old":{}}}""",
            TestContext.CancellationToken);
        try
        {
            var plan = new GameFilePlan(
                null,
                [],
                new AssetIndexPlan(
                    "5",
                    indexPath,
                    "https://example.invalid/5.json",
                    new FileExpectation(),
                    false,
                    false),
                [
                    new AssetObjectPlan(
                        "old",
                        Path.Combine(root, "old"),
                        "https://example.invalid/old",
                        new FileExpectation())
                ],
                []);
            var instance = new MinecraftInstance(instanceDir, root);
            var provisioner = new GameFileProvisioner(new IndexDownloader(indexPath, hash));
            var result = await provisioner.ProvisionAsync(
                instance,
                plan,
                null,
                DefaultLaunchSettings.Instance,
                cancellationToken: CancellationToken.None);

            Assert.AreEqual(2, result.Downloaded);
            Assert.AreEqual(0, result.Failed);
            Assert.IsTrue(File.Exists(indexPath));
            Assert.AreEqual("fake", File.ReadAllText(assetPath));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    [TestMethod]
    public void CachedInjectorRequiresAnAgentEntryPoint()
    {
        var path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        try
        {
            Assert.IsFalse(GameFileProvisioner.HasInjector(path));
            using (var jar = ZipFile.Open(path, ZipArchiveMode.Create))
            {
                using var writer = new StreamWriter(jar.CreateEntry("META-INF/MANIFEST.MF").Open());
                writer.WriteLine("Premain-Class: sample.Agent");
            }

            Assert.IsFalse(GameFileProvisioner.HasInjector(path));
            using (var jar = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                using var stream = jar.CreateEntry("sample/Agent.class").Open();
                stream.WriteByte(1);
            }

            Assert.IsTrue(GameFileProvisioner.HasInjector(path));
        }
        finally
        {
            File.Delete(path);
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

    private sealed class IndexDownloader(string indexPath, string hash) : IDownloadService
    {
        public Task<DownloadResult> DownloadAsync(
            DownloadRequest request,
            IProgress<DownloadProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(request.LocalPath)!);
            var content = request.LocalPath == indexPath
                ? $"{{\"objects\":{{\"asset\":{{\"hash\":\"{hash}\",\"size\":4}}}}}}"
                : "fake";
            File.WriteAllText(request.LocalPath, content);
            return Task.FromResult(new DownloadResult(request.LocalPath, true, content.Length));
        }
    }
}