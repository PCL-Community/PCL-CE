using System;
using System.IO;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.IO.Download;
using PCL.Core.Minecraft.Launch;

namespace PCL.Core.Test.Minecraft.Launch;

[TestClass]
public sealed class JavaRuntimeInstallerTest
{
    public TestContext TestContext { get; set; }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task InterruptedDownloadLeavesNoRuntimeAndCanRetry(bool cancel)
    {
        var temp = Directory.CreateTempSubdirectory();
        try
        {
            var root = Path.Combine(temp.FullName, "JavaRuntime");
            var target = Path.Combine(root, "21");
            var java = Path.Combine(target, "bin", "java");
            var files = JsonNode.Parse(
                """
                {
                  "bin/java": {
                    "executable":true,
                    "downloads": {
                      "raw": {
                        "url":"https://example.invalid/java",
                        "sha1":"1234"
                      }
                    }
                  }
                }
                """)!.AsObject();
            using var source = new CancellationTokenSource();
            var downloader = new RuntimeDownloader(() =>
            {
                Assert.IsFalse(File.Exists(java));
                if (cancel) source.Cancel();
                return cancel;
            });
            var installer = new JavaRuntimeInstaller(downloader, root);

            Task<string> Install()
            {
                return installer.InstallFilesAsync(
                    "21",
                    files,
                    _ => { },
                    null,
                    source.Token);
            }

            if (cancel)
                await Assert.ThrowsAsync<OperationCanceledException>(Install);
            else
                await Assert.ThrowsExactlyAsync<InvalidOperationException>(Install);

            Assert.IsFalse(Directory.Exists(target));
            Assert.IsEmpty(temp.GetDirectories());

            installer = new JavaRuntimeInstaller(new RuntimeDownloader(() => true), root);
            await installer.InstallFilesAsync(
                "21",
                files,
                _ => { },
                null,
                TestContext.CancellationToken);
            Assert.AreEqual("runtime", await File.ReadAllTextAsync(java, TestContext.CancellationToken));

            await File.WriteAllTextAsync(java, "previous", TestContext.CancellationToken);
            installer = new JavaRuntimeInstaller(new RuntimeDownloader(() => false), root);
            await Assert.ThrowsExactlyAsync<InvalidOperationException>(() =>
                installer.InstallFilesAsync(
                    "21",
                    files,
                    _ => { },
                    null,
                    TestContext.CancellationToken));
            Assert.AreEqual("previous", await File.ReadAllTextAsync(java, TestContext.CancellationToken));
        }
        finally
        {
            temp.Delete(true);
        }
    }

    private sealed class RuntimeDownloader(Func<bool> complete) : IDownloadService
    {
        public Task<DownloadResult> DownloadAsync(
            DownloadRequest request,
            IProgress<DownloadProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(request.LocalPath)!);
            File.WriteAllText(request.LocalPath, "runtime");
            return Task.FromResult(new DownloadResult(request.LocalPath, complete(), 7));
        }
    }

    [TestMethod]
    public async Task CancellationStopsMetadataFallback()
    {
        using var source = new CancellationTokenSource();
        var attempts = 0;
        await Assert.ThrowsExactlyAsync<OperationCanceledException>(() =>
            JavaRuntimeInstaller.FetchMetadataAsync(
                "https://piston-meta.mojang.com/index.json",
                "索引",
                (_, token) =>
                {
                    attempts++;
                    source.Cancel();
                    return Task.FromCanceled<JsonObject>(token);
                },
                source.Token));
        Assert.AreEqual(1, attempts);
    }

    [TestMethod]
    public async Task RequestTimeoutStillTriesMirror()
    {
        var result = await JavaRuntimeInstaller.FetchMetadataAsync(
            "https://piston-meta.mojang.com/manifest.json",
            "清单",
            (url, _) => url.StartsWith("https://piston-meta.", StringComparison.Ordinal)
                ? throw new TaskCanceledException()
                : Task.FromResult(
                    new JsonObject
                    {
                        ["url"] = url
                    }),
            CancellationToken.None);
        Assert.AreEqual("https://bmclapi2.bangbang93.com/manifest.json", result["url"]?.ToString());
    }
}