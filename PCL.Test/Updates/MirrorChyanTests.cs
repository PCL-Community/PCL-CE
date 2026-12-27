using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.ApiV3;
using PCL.Core.Updates;
using PCL.Test.ApiV3;

namespace PCL.Test.Updates;

[TestClass]
public sealed class MirrorChyanTests
{
    public TestContext TestContext { get; set; }

    [TestMethod]
    [DataRow("valid", "mirrorchyan.com,archive.test")]
    [DataRow("nightly", "official.test")]
    [DataRow("old", "mirrorchyan.com,official.test")]
    [DataRow("expired", "mirrorchyan.com,official.test")]
    [DataRow("wrong-zip", "mirrorchyan.com,archive.test,official.test")]
    [DataRow("wrong-exe", "mirrorchyan.com,archive.test,official.test")]
    public async Task DownloadRequiresBothSignedDigests(string scenario, string expectedHosts)
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var exe = "portable"u8.ToArray();
            using var data = new MemoryStream();
            await using (var archive = new ZipArchive(data, ZipArchiveMode.Create, true))
            {
                await using var entry = await archive
                    .CreateEntry("PCL.Launcher.exe")
                    .OpenAsync(TestContext.CancellationToken);
                await entry.WriteAsync(
                    scenario == "wrong-exe" ? "not-good"u8.ToArray() : exe,
                    TestContext.CancellationToken);
            }

            var zip = data.ToArray();
            var zipHash = Convert.ToHexStringLower(SHA256.HashData(zip));
            var hosts = new List<string>();
            using var http = new HttpClient(
                new StubHttpMessageHandler((request, _) =>
                {
                    var uri = request.RequestUri!;
                    hosts.Add(uri.Host);
                    var response = new HttpResponseMessage(HttpStatusCode.OK);
                    response.Content = uri.Host switch
                    {
                        "mirrorchyan.com"
                            => JsonContent.Create(
                                new
                                {
                                    code = scenario == "expired" ? 7001 : 0,
                                    data = new
                                    {
                                        version_name = scenario == "old" ? "v2.1.0" : "v2.2.0",
                                        url = "https://archive.test/download",
                                        sha256 = zipHash,
                                        arch = "arm64",
                                        os = "win",
                                        channel = "stable"
                                    }
                                }),
                        "archive.test"
                            => new ByteArrayContent(
                                scenario == "wrong-zip" ? new byte[zip.Length] : zip),
                        _
                            => new ByteArrayContent(exe)
                    };
                    return Task.FromResult(response);
                }));
            var release = new UpdateReleaseInfo(
                "dep",
                1,
                "id",
                scenario == "nightly" ? scenario : "stable",
                "2.2.0",
                22,
                "PCL2_CE_Release_windows_ARM64.exe",
                ApiV3AssetFormats.SingleFile,
                Convert.ToHexStringLower(SHA256.HashData(exe)),
                exe.Length,
                ["https://official.test/file.exe"],
                [],
                "notes",
                DateTimeOffset.UtcNow,
                "direct",
                Files:
                [
                    new ApiV3ReleaseFile(
                        "PCL2_CE_Release_windows_ARM64.zip",
                        zipHash,
                        zip.Length,
                        true)
                ]);
            var downloader = new UpdateArtifactDownloader(
                () => http,
                mirrorChyanKey: () => "abc+123");
            var staged = await downloader.DownloadAndStageAsync(
                release,
                new UpdateTarget("windows", "arm64", "portable", UpdateInstallMode.SingleFile),
                root.FullName,
                Path.Combine(root.FullName, "before.exe"),
                cancellationToken: TestContext.CancellationToken);
            Assert.AreEqual(expectedHosts, string.Join(",", hosts));
            Assert.AreSequenceEqual(
                exe,
                await File.ReadAllBytesAsync(
                    staged.StagedExecutablePath,
                    TestContext.CancellationToken));
        }
        finally
        {
            root.Delete(true);
        }
    }
}