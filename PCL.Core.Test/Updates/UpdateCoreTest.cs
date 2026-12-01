using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.App;
using PCL.Core.Updates;

namespace PCL.Core.Test.Updates;

[TestClass]
public sealed class UpdateCoreTest
{
    private static UpdateTarget LinuxTarget =>
        new(
            UpdateOs.Linux,
            UpdateArch.X64,
            UpdatePackageKind.Portable);

    public TestContext TestContext { get; set; }

    [TestMethod]
    public void PoliciesSelectPackageManagerForDistroPackages()
    {
        var deb = UpdatePolicy.Create(
            new UpdateTarget(UpdateOs.Linux, UpdateArch.X64, UpdatePackageKind.Deb));
        var rpm = UpdatePolicy.Create(
            new UpdateTarget(UpdateOs.Linux, UpdateArch.X64, UpdatePackageKind.Rpm));

        Assert.AreEqual(UpdateCapability.PackageManager, deb.Capability);
        Assert.AreEqual(UpdateCapability.PackageManager, rpm.Capability);
    }

    [TestMethod]
    public void PolicyUsesManualForMacOsApp()
    {
        var policy = UpdatePolicy.Create(
            new UpdateTarget(UpdateOs.MacOs, UpdateArch.Arm64, UpdatePackageKind.MacOsApp));
        Assert.AreEqual(UpdateCapability.Manual, policy.Capability);
    }

    [TestMethod]
    public void PolicyUsesSelfApplyForWritableWindows()
    {
        var policy = UpdatePolicy.Create(
            new UpdateTarget(UpdateOs.Windows, UpdateArch.X64, UpdatePackageKind.Portable));
        Assert.AreEqual(UpdateCapability.SelfApply, policy.Capability);
    }

    [TestMethod]
    public void PolicyUsesManualForUnknownPackageKind()
    {
        var policy = UpdatePolicy.Create(
            new UpdateTarget(UpdateOs.Windows, UpdateArch.X64, UpdatePackageKind.Unknown));
        Assert.AreEqual(UpdateCapability.Manual, policy.Capability);
    }

    [TestMethod]
    public void PolicyUsesManualForLinuxWithoutApiV3()
    {
        var policy = UpdatePolicy.Create(
            new UpdateTarget(UpdateOs.Linux, UpdateArch.X64, UpdatePackageKind.Portable));
        Assert.AreEqual(UpdateCapability.Manual, policy.Capability);
    }

    [TestMethod]
    public void StateStoreRoundTripsAndClears()
    {
        var path = Path.Combine(
            Path.GetTempPath(),
            $"pcl-update-state-{Guid.NewGuid():N}.json");
        try
        {
            var store = new FileUpdateStateStore(path);
            var state = new UpdateState(
                UpdateStage.ReadyToInstall,
                new UpdateVersion("2.16.0", 525, ReleaseChannel.Release),
                UpdateArtifactKind.SingleFile,
                path,
                "abc");

            store.Save(state);
            var loaded = store.Load();

            Assert.IsNotNull(loaded);
            Assert.AreEqual("2.16.0", loaded.Version.Name);
            Assert.AreEqual(525, loaded.Version.Code);

            store.Clear();
            Assert.IsNull(store.Load());
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [TestMethod]
    public void WrapperFiltersByTarget()
    {
        var windows = new FakeSource("windows", true, UpdateOs.Windows);
        var linux = new FakeSource("linux", true, UpdateOs.Linux);
        var wrapper = new UpdatesWrapperModel([windows, linux]);

        Assert.IsTrue(
            wrapper.IsAvailable(
                new UpdateTarget(UpdateOs.Windows, UpdateArch.X64, UpdatePackageKind.Portable)));
        Assert.IsTrue(
            wrapper.IsAvailable(
                new UpdateTarget(UpdateOs.Linux, UpdateArch.X64, UpdatePackageKind.Portable)));

        var linuxOnly = new UpdatesWrapperModel([windows]);
        Assert.IsFalse(
            linuxOnly.IsAvailable(
                new UpdateTarget(UpdateOs.Linux, UpdateArch.X64, UpdatePackageKind.Portable)));
    }

    [TestMethod]
    public async Task BackendReportsAvailableUpdate()
    {
        var target = new UpdateTarget(
            UpdateOs.Linux,
            UpdateArch.X64,
            UpdatePackageKind.Portable);
        var statePath = TempPath("state");
        try
        {
            var backend = new UpdateBackend(
                target,
                new FakeSource("fake", true),
                new FileUpdateStateStore(statePath),
                ReleaseChannel.Release);

            var snapshot = await backend.CheckAsync(TestContext.CancellationToken);

            Assert.AreEqual(UpdateStage.UpdateAvailable, snapshot.Stage);
            Assert.AreEqual("9.9.9", snapshot.Version?.Name);
        }
        finally
        {
            TryDelete(statePath);
        }
    }

    [TestMethod]
    public async Task DownloaderWritesSingleFile()
    {
        var bytes = "single-file-payload"u8.ToArray();
        const string url = "https://update.test/raw";
        var artifact = new UpdateArtifact(
            UpdateArtifactKind.SingleFile,
            "PCL.Launcher",
            [url],
            [],
            bytes.Length,
            Sha256(bytes));

        var output = TempPath("raw");
        try
        {
            using var client = Client(url, bytes);
            await UpdateDownloader.DownloadAsync(
                artifact,
                LinuxTarget,
                output,
                cancellationToken: CancellationToken.None,
                httpClient: client);

            Assert.AreSequenceEqual(
                bytes,
                await File.ReadAllBytesAsync(output, TestContext.CancellationToken));
        }
        finally
        {
            TryDelete(output);
        }
    }

    [TestMethod]
    public async Task DownloaderExtractsZip()
    {
        var exe = "zipped-exe"u8.ToArray();
        var zip = CreateZip("PCL.Launcher.exe", exe);
        const string url = "https://update.test/app.zip";
        var artifact = new UpdateArtifact(
            UpdateArtifactKind.ZipSingleFile,
            "PCL.Launcher.exe",
            [url],
            [],
            zip.Length,
            Sha256(exe));

        var output = TempPath("zip");
        try
        {
            using var client = Client(url, zip);
            await UpdateDownloader.DownloadAsync(
                artifact,
                LinuxTarget,
                output,
                cancellationToken: CancellationToken.None,
                httpClient: client);

            Assert.AreSequenceEqual(
                exe,
                await File.ReadAllBytesAsync(output, TestContext.CancellationToken));
        }
        finally
        {
            TryDelete(output);
        }
    }

    [TestMethod]
    public async Task DownloaderFallsBackWhenPatchDoesNotMatch()
    {
        var updated = "full-download-payload"u8.ToArray();
        const string url = "https://update.test/full";
        var artifact = new UpdateArtifact(
            UpdateArtifactKind.SingleFile,
            "PCL.Launcher",
            [url],
            [new UpdatePatch("does-not-match", Sha256(updated), ["https://update.test/patch"])],
            updated.Length,
            Sha256(updated));

        var originPath = TempPath("origin");
        var output = TempPath("fallback");
        try
        {
            await File.WriteAllBytesAsync(
                originPath,
                [.. "old-version"u8],
                TestContext.CancellationToken);
            using var client = Client(url, updated);
            await UpdateDownloader.DownloadAsync(
                artifact,
                LinuxTarget,
                output,
                cancellationToken: CancellationToken.None,
                httpClient: client,
                originPath: originPath);

            Assert.AreSequenceEqual(
                updated,
                await File.ReadAllBytesAsync(output, TestContext.CancellationToken));
        }
        finally
        {
            TryDelete(originPath);
            TryDelete(output);
        }
    }

    [TestMethod]
    public async Task DownloaderTriesNextMirrorAfterChecksumFailure()
    {
        var good = "good-mirror-payload"u8.ToArray();
        var bad = "bad-mirror-payload"u8.ToArray();
        var artifact = new UpdateArtifact(
            UpdateArtifactKind.SingleFile,
            "PCL.Launcher",
            ["https://update.test/bad", "https://update.test/good"],
            [],
            good.Length,
            Sha256(good));

        var output = TempPath("mirror");
        try
        {
            using var client = Client(
                new Dictionary<string, byte[]>
                {
                    ["https://update.test/bad"] = bad,
                    ["https://update.test/good"] = good
                });
            await UpdateDownloader.DownloadAsync(
                artifact,
                LinuxTarget,
                output,
                cancellationToken: CancellationToken.None,
                httpClient: client);

            Assert.AreSequenceEqual(
                good,
                await File.ReadAllBytesAsync(output, TestContext.CancellationToken));
        }
        finally
        {
            TryDelete(output);
        }
    }

    [TestMethod]
    public async Task BackendRejectsUnsafeArtifactFileName()
    {
        var target = new UpdateTarget(
            UpdateOs.Linux,
            UpdateArch.X64,
            UpdatePackageKind.Portable);
        var statePath = TempPath("state");
        try
        {
            var backend = new UpdateBackend(
                target,
                new FakeSource("fake", true, fileName: "../evil"),
                new FileUpdateStateStore(statePath),
                ReleaseChannel.Release);

            await backend.CheckAsync(TestContext.CancellationToken);
            await backend.StartUpdateAsync(TestContext.CancellationToken);

            Assert.AreEqual(UpdateStage.Failed, backend.Snapshot.Stage);
        }
        finally
        {
            TryDelete(statePath);
        }
    }

    [TestMethod]
    public async Task ApplyMissingArtifactReturnsToAvailable()
    {
        var statePath = TempPath("state");
        var artifactPath = TempPath("artifact");
        try
        {
            await File.WriteAllBytesAsync(
                artifactPath,
                [1, 2, 3],
                TestContext.CancellationToken);
            var store = new FileUpdateStateStore(statePath);
            store.Save(
                new UpdateState(
                    UpdateStage.ReadyToInstall,
                    new UpdateVersion(
                        "99.0.0",
                        Basics.VersionCode + 1,
                        ReleaseChannel.Release),
                    UpdateArtifactKind.SingleFile,
                    artifactPath,
                    "abc"));
            var backend = new UpdateBackend(
                new UpdateTarget(
                    UpdateOs.Linux,
                    UpdateArch.X64,
                    UpdatePackageKind.Portable),
                new FakeSource("fake", true),
                store,
                ReleaseChannel.Release);
            TryDelete(artifactPath);

            var result = await backend.ApplyAsync(false, TestContext.CancellationToken);

            Assert.IsFalse(result.ShouldExit);
            Assert.AreEqual(UpdateStage.UpdateAvailable, backend.Snapshot.Stage);
        }
        finally
        {
            TryDelete(statePath);
            TryDelete(artifactPath);
        }
    }

    private static HttpClient Client(string url, byte[] payload)
    {
        return new HttpClient(new BytesHandler(url, payload));
    }

    private static HttpClient Client(IReadOnlyDictionary<string, byte[]> responses)
    {
        return new HttpClient(new DictionaryHandler(responses));
    }

    private static byte[] CreateZip(string name, byte[] content)
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, true))
        {
            var entry = archive.CreateEntry(name);
            using var entryStream = entry.Open();
            entryStream.Write(content);
        }

        return stream.ToArray();
    }

    private static string Sha256(byte[] data)
    {
        return Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();
    }

    private static string TempPath(string name)
    {
        return Path.Combine(
            Path.GetTempPath(),
            $"pcl-update-{name}-{Guid.NewGuid():N}.bin");
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch
        {
            // ignored
        }
    }

    private sealed class DictionaryHandler(
        IReadOnlyDictionary<string, byte[]> responses) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            if (request.RequestUri is null
                || !responses.TryGetValue(request.RequestUri.ToString(), out var payload))
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));

            return Task.FromResult(
                new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(payload)
                });
        }
    }

    private sealed class BytesHandler(string url, byte[] payload) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            if (request.RequestUri?.ToString() != url)
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));

            return Task.FromResult(
                new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(payload)
                });
        }
    }

    private sealed class FakeSource(
        string name,
        bool available,
        UpdateOs? onlyOs = null,
        string fileName = "PCL.Launcher") : IUpdateSource
    {
        public string SourceName { get; } = name;

        public bool IsAvailable(UpdateTarget target)
        {
            return available && (onlyOs is null || target.Os == onlyOs);
        }

        public Task<UpdateRelease?> GetLatestAsync(
            UpdateRequest request,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult<UpdateRelease?>(
                new UpdateRelease(
                    "9.9.9",
                    999,
                    string.Empty,
                    [
                        new UpdateArtifact(
                            UpdateArtifactKind.SingleFile,
                            fileName,
                            ["https://example.invalid/PCL.Launcher"],
                            [],
                            0,
                            string.Empty)
                    ],
                    SourceName));
        }
    }
}