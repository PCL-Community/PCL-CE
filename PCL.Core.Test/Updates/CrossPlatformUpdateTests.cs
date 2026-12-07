using System;
using System.Formats.Tar;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using ICSharpCode.SharpZipLib.BZip2;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.ApiV3;
using PCL.Core.App;
using PCL.Core.App.Essentials;
using PCL.Core.Platform;
using PCL.Core.Test.ApiV3;
using PCL.Core.Updates;

namespace PCL.Core.Test.Updates;

[TestClass]
public sealed class CrossPlatformUpdateTests
{
    public TestContext TestContext { get; set; }

    [TestMethod]
    public void UpdateTargetDetectorCoversWindowsLinuxAndMacOsMatrix()
    {
        var winX64 = UpdateTargetDetector.Detect(
            PlatformKind.Windows,
            Architecture.X64,
            null,
            @"C:\PCL\PCL.Launcher.exe");
        Assert.AreEqual("windows", winX64.Platform);
        Assert.AreEqual("x64", winX64.Arch);
        Assert.AreEqual("portable", winX64.PackageFormat);
        Assert.AreEqual(UpdateInstallMode.SingleFile, winX64.InstallMode);
        Assert.IsTrue(winX64.SupportsInAppSelfUpdate);

        var linuxTarGz = UpdateTargetDetector.Detect(
            PlatformKind.Linux,
            Architecture.Arm64,
            "tar-gz",
            "/home/user/PCL-CE/PCL.Launcher");
        Assert.AreEqual("linux", linuxTarGz.Platform);
        Assert.AreEqual("arm64", linuxTarGz.Arch);
        Assert.AreEqual("tar-gz", linuxTarGz.PackageFormat);
        Assert.AreEqual(UpdateInstallMode.Directory, linuxTarGz.InstallMode);
        Assert.IsTrue(linuxTarGz.SupportsInAppSelfUpdate);
        Assert.IsFalse(Paths.IsSystemInstalledPackage("tar-gz"));

        var linuxDeb = UpdateTargetDetector.Detect(
            PlatformKind.Linux,
            Architecture.X64,
            "deb",
            "/opt/pcl-ce/PCL.Launcher");
        Assert.AreEqual("deb", linuxDeb.PackageFormat);
        Assert.AreEqual("tar-gz", linuxDeb.FallbackCheckPackageFormat);
        Assert.AreEqual(UpdateInstallMode.PackageManagerOnly, linuxDeb.InstallMode);
        Assert.IsFalse(linuxDeb.SupportsInAppSelfUpdate);
        Assert.IsTrue(Paths.IsSystemInstalledPackage("deb"));

        var linuxRpm = UpdateTargetDetector.Detect(
            PlatformKind.Linux,
            Architecture.X64,
            "rpm",
            "/opt/pcl-ce/PCL.Launcher");
        Assert.AreEqual("rpm", linuxRpm.PackageFormat);
        Assert.AreEqual(UpdateInstallMode.PackageManagerOnly, linuxRpm.InstallMode);
        Assert.IsTrue(Paths.IsSystemInstalledPackage("rpm"));

        var macApp = UpdateTargetDetector.Detect(
            PlatformKind.MacOs,
            Architecture.Arm64,
            "macos-app",
            "/Applications/PCL CE.app/Contents/MacOS/PCL.Launcher");
        Assert.AreEqual("macos", macApp.Platform);
        Assert.AreEqual("macos-app", macApp.PackageFormat);
        Assert.AreEqual(UpdateInstallMode.MacAppBundle, macApp.InstallMode);
        Assert.IsTrue(macApp.SupportsInAppSelfUpdate);
        Assert.IsFalse(macApp.IsAppTranslocated);

        var macTranslocated = UpdateTargetDetector.Detect(
            PlatformKind.MacOs,
            Architecture.Arm64,
            "macos-app",
            "/private/var/folders/xx/AppTranslocation/ABCD/d/PCL CE.app/Contents/MacOS/PCL.Launcher");
        Assert.IsTrue(macTranslocated.IsAppTranslocated);
        Assert.IsFalse(macTranslocated.SupportsInAppSelfUpdate);

        var macDmg = UpdateTargetDetector.Detect(
            PlatformKind.MacOs,
            Architecture.X64,
            "macos-dmg",
            "/Applications/PCL CE.app/Contents/MacOS/PCL.Launcher");
        Assert.AreEqual(UpdateInstallMode.ExternalSparkle, macDmg.InstallMode);
        Assert.AreEqual("macos-app", macDmg.FallbackCheckPackageFormat);
    }

    [TestMethod]
    public void ReplaceSingleFileUpdatesAndRollsBackOnMissingSource()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"pcl-upd-sf-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var target = Path.Combine(tempDir, "PCL.Launcher.exe");
            var staged = Path.Combine(tempDir, "staged.exe");
            File.WriteAllText(target, "v1");
            File.WriteAllText(staged, "v2");

            var err = UpdateHelper.ReplaceSingleFile(staged, target);
            Assert.IsNull(err);
            Assert.AreEqual("v2", File.ReadAllText(target));

            // 缺失源文件时不得破坏现有文件
            var errMissing = UpdateHelper.ReplaceSingleFile(
                Path.Combine(tempDir, "missing.exe"),
                target);
            Assert.IsNotNull(errMissing);
            Assert.AreEqual("v2", File.ReadAllText(target));
        }
        finally
        {
            Directory.Delete(tempDir, true);
        }
    }

    [TestMethod]
    public void ReplaceDirectoryPreservesUserDataAndRemovesObsoleteManifestFiles()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pcl-upd-dir-{Guid.NewGuid():N}");
        var targetDir = Path.Combine(root, "target");
        var stagedDir = Path.Combine(root, "staged");
        Directory.CreateDirectory(Path.Combine(targetDir, "PCL"));
        Directory.CreateDirectory(Path.Combine(targetDir, ".minecraft", "saves"));
        Directory.CreateDirectory(Path.Combine(targetDir, "Assets"));
        Directory.CreateDirectory(Path.Combine(stagedDir, "Assets"));

        try
        {
            // 旧版安装文件 + 用户数据
            File.WriteAllText(Path.Combine(targetDir, "PCL.Launcher"), "old-bin");
            File.WriteAllText(Path.Combine(targetDir, "OldLib.dll"), "obsolete");
            File.WriteAllText(Path.Combine(targetDir, "Assets", "icon.png"), "old-icon");
            File.WriteAllText(Path.Combine(targetDir, "PCL", "Setup.ini"), "user-config");
            File.WriteAllText(
                Path.Combine(targetDir, ".minecraft", "saves", "world.dat"),
                "user-world");
            File.WriteAllText(
                Path.Combine(targetDir, InstallManifest.FileName),
                JsonSerializer.Serialize(
                    new InstallManifest
                    {
                        Files = ["PCL.Launcher", "OldLib.dll", "Assets/icon.png"]
                    }));

            // 新版暂存文件（移除 OldLib.dll，新增 NewLib.dll）
            File.WriteAllText(Path.Combine(stagedDir, "PCL.Launcher"), "new-bin");
            File.WriteAllText(Path.Combine(stagedDir, "NewLib.dll"), "new-lib");
            File.WriteAllText(Path.Combine(stagedDir, "Assets", "icon.png"), "new-icon");
            File.WriteAllText(
                Path.Combine(stagedDir, InstallManifest.FileName),
                JsonSerializer.Serialize(
                    new InstallManifest
                    {
                        Files = ["PCL.Launcher", "NewLib.dll", "Assets/icon.png"]
                    }));

            var err = UpdateHelper.ReplaceDirectory(stagedDir, targetDir);
            Assert.IsNull(err);

            Assert.AreEqual("new-bin", File.ReadAllText(Path.Combine(targetDir, "PCL.Launcher")));
            Assert.AreEqual("new-lib", File.ReadAllText(Path.Combine(targetDir, "NewLib.dll")));
            Assert.AreEqual(
                "new-icon",
                File.ReadAllText(Path.Combine(targetDir, "Assets", "icon.png")));
            Assert.IsFalse(File.Exists(Path.Combine(targetDir, "OldLib.dll")));

            // 用户数据必须完好无损
            Assert.AreEqual(
                "user-config",
                File.ReadAllText(Path.Combine(targetDir, "PCL", "Setup.ini")));
            Assert.AreEqual(
                "user-world",
                File.ReadAllText(Path.Combine(targetDir, ".minecraft", "saves", "world.dat")));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [TestMethod]
    public void ReplaceMacAppBundleSwapsBundleAtomically()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pcl-upd-mac-{Guid.NewGuid():N}");
        var targetApp = Path.Combine(root, "PCL CE.app");
        var stagedApp = Path.Combine(root, "staging", "PCL CE.app");
        Directory.CreateDirectory(Path.Combine(targetApp, "Contents", "MacOS"));
        Directory.CreateDirectory(Path.Combine(stagedApp, "Contents", "MacOS"));

        try
        {
            File.WriteAllText(
                Path.Combine(targetApp, "Contents", "Info.plist"),
                "<plist>v1</plist>");
            File.WriteAllText(
                Path.Combine(stagedApp, "Contents", "Info.plist"),
                "<plist>v2</plist>");
            File.WriteAllText(
                Path.Combine(targetApp, "Contents", "MacOS", "PCL.Launcher"),
                "mac-v1");
            File.WriteAllText(
                Path.Combine(stagedApp, "Contents", "MacOS", "PCL.Launcher"),
                "mac-v2");

            var err = UpdateHelper.ReplaceMacAppBundle(stagedApp, targetApp);
            Assert.IsNull(err);
            Assert.AreEqual(
                "mac-v2",
                File.ReadAllText(Path.Combine(targetApp, "Contents", "MacOS", "PCL.Launcher")));
            Assert.AreEqual(
                "<plist>v2</plist>",
                File.ReadAllText(Path.Combine(targetApp, "Contents", "Info.plist")));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [TestMethod]
    public async Task DownloaderStagesTarGzAndBlocksZipSlipPathTraversal()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pcl-upd-dl-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            // 1. 构造合法 .tar.gz（带单顶层目录 PCL-CE/）
            var tarGzBytes = CreateTarGz(
                ("PCL-CE/PCL.Launcher", "linux-bin-v2"),
                ("PCL-CE/.install-manifest.json", """{"files":["PCL.Launcher"]}"""));
            var sha = Convert.ToHexStringLower(SHA256.HashData(tarGzBytes));

            using var okHttp = new HttpClient(
                new StubHttpMessageHandler((_, _) =>
                    Task.FromResult(
                        new HttpResponseMessage(HttpStatusCode.OK)
                        {
                            Content = new ByteArrayContent(tarGzBytes)
                        })));

            var downloader = new UpdateArtifactDownloader(() => okHttp);
            var linuxTarget = UpdateTargetDetector.Detect(
                PlatformKind.Linux,
                Architecture.X64,
                "tar-gz",
                null);
            var release = new UpdateReleaseInfo(
                "dep-1",
                1,
                "rel-1",
                "stable",
                "2.16.0",
                21600,
                "PCL2_CE_Release_linux_x64.tar.gz",
                ApiV3AssetFormats.TarGz,
                sha,
                tarGzBytes.Length,
                ["https://cdn.example.test/app.tar.gz"],
                [],
                string.Empty,
                DateTimeOffset.UtcNow,
                "direct");

            var staged = await downloader.DownloadAndStageAsync(
                release,
                linuxTarget,
                root,
                cancellationToken: TestContext.CancellationToken);
            Assert.IsTrue(File.Exists(staged.StagedExecutablePath));
            Assert.AreEqual(
                "linux-bin-v2",
                await File.ReadAllTextAsync(
                    staged.StagedExecutablePath,
                    TestContext.CancellationToken));

            // 2. 构造 Zip-Slip 恶意压缩包 -> 必须拒绝
            var evilZipBytes = CreateZip(("../evil.txt", "pwned"), ("PCL.Launcher.exe", "fake"));
            var evilSha = Convert.ToHexStringLower(SHA256.HashData(evilZipBytes));

            using var evilHttp = new HttpClient(
                new StubHttpMessageHandler((_, _) =>
                    Task.FromResult(
                        new HttpResponseMessage(HttpStatusCode.OK)
                        {
                            Content = new ByteArrayContent(evilZipBytes)
                        })));

            var evilDownloader = new UpdateArtifactDownloader(() => evilHttp);
            var winTarget = UpdateTargetDetector.Detect(
                PlatformKind.Windows,
                Architecture.X64,
                null,
                null);
            var evilRelease = release with
            {
                AssetFileName = "evil.zip",
                AssetFormat = ApiV3AssetFormats.Zip,
                AssetSha256 = evilSha,
                AssetSize = evilZipBytes.Length
            };

            await Assert.ThrowsAsync<InvalidDataException>(() =>
                evilDownloader.DownloadAndStageAsync(
                    evilRelease,
                    winTarget,
                    root,
                    cancellationToken: TestContext.CancellationToken));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [TestMethod]
    public async Task DownloaderStagesZipFormatForWindowsPortableAndMacAppBundle()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pcl-upd-zip-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            // 1. Windows portable zip (asset.format == "zip")
            var winZipBytes = CreateZip(("PCL.Launcher.exe", "win-exe-v2"));
            var winZipSha = Convert.ToHexStringLower(SHA256.HashData(winZipBytes));

            using var winHttp = new HttpClient(
                new StubHttpMessageHandler((_, _) =>
                    Task.FromResult(
                        new HttpResponseMessage(HttpStatusCode.OK)
                        {
                            Content = new ByteArrayContent(winZipBytes)
                        })));
            var winTarget = UpdateTargetDetector.Detect(
                PlatformKind.Windows,
                Architecture.X64,
                null,
                null);
            var winRelease = new UpdateReleaseInfo(
                "dep-win-zip",
                1,
                "rel-1",
                "stable",
                "2.17.0",
                21700,
                "PCL2_CE_Release_win_x64.zip",
                ApiV3AssetFormats.Zip,
                winZipSha,
                winZipBytes.Length,
                ["https://cdn.example.test/win.zip"],
                [],
                string.Empty,
                DateTimeOffset.UtcNow,
                "direct");

            var winStaged = await new UpdateArtifactDownloader(() => winHttp).DownloadAndStageAsync(
                winRelease,
                winTarget,
                root,
                cancellationToken: TestContext.CancellationToken);
            Assert.IsTrue(File.Exists(winStaged.StagedExecutablePath));
            Assert.AreEqual(
                "win-exe-v2",
                await File.ReadAllTextAsync(
                    winStaged.StagedExecutablePath,
                    TestContext.CancellationToken));

            // 2. macOS .app.zip (asset.format == "zip")
            var macZipBytes = CreateZip(
                ("PCL CE.app/Contents/Info.plist", "<plist>v2</plist>"),
                ("PCL CE.app/Contents/MacOS/PCL.Launcher", "mac-bin-v2"));
            var macZipSha = Convert.ToHexStringLower(SHA256.HashData(macZipBytes));

            using var macHttp = new HttpClient(
                new StubHttpMessageHandler((_, _) =>
                    Task.FromResult(
                        new HttpResponseMessage(HttpStatusCode.OK)
                        {
                            Content = new ByteArrayContent(macZipBytes)
                        })));
            var macTarget = UpdateTargetDetector.Detect(
                PlatformKind.MacOs,
                Architecture.Arm64,
                "macos-app",
                "/Applications/PCL CE.app/Contents/MacOS/PCL.Launcher");
            var macRelease = new UpdateReleaseInfo(
                "dep-mac-zip",
                1,
                "rel-1",
                "stable",
                "2.17.0",
                21700,
                "PCL2_CE_Release_macos_arm64.app.zip",
                ApiV3AssetFormats.Zip,
                macZipSha,
                macZipBytes.Length,
                ["https://cdn.example.test/mac.app.zip"],
                [],
                string.Empty,
                DateTimeOffset.UtcNow,
                "direct");

            var macStaged = await new UpdateArtifactDownloader(() => macHttp).DownloadAndStageAsync(
                macRelease,
                macTarget,
                root,
                cancellationToken: TestContext.CancellationToken);
            Assert.EndsWith("PCL CE.app", macStaged.StagedPath);
            Assert.IsTrue(File.Exists(macStaged.StagedExecutablePath));
            Assert.AreEqual(
                "mac-bin-v2",
                await File.ReadAllTextAsync(
                    macStaged.StagedExecutablePath,
                    TestContext.CancellationToken));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [TestMethod]
    public async Task DownloaderAppliesBsDiffPatchDirectlyFromPatchUrls()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pcl-upd-patch-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var oldExePath = Path.Combine(root, "current.exe");
            var oldBytes = "old-binary-v1"u8.ToArray();
            var newBytes = "new-binary-v2-patched"u8.ToArray();
            await File.WriteAllBytesAsync(oldExePath, oldBytes, TestContext.CancellationToken);

            var baseSha = Convert.ToHexStringLower(SHA256.HashData(oldBytes));
            var targetSha = Convert.ToHexStringLower(SHA256.HashData(newBytes));
            var patchBytes = CreateReplaceAllBsDiffPatch(newBytes);
            var patchSha = Convert.ToHexStringLower(SHA256.HashData(patchBytes));
            var patchUrl = $"https://cdn.example.test/patches/{baseSha}_{targetSha}.patch";

            var requestedPatchUrl = false;
            var requestedFullUrl = false;

            using var http = new HttpClient(
                new StubHttpMessageHandler((req, _) =>
                {
                    var uri = req.RequestUri!.ToString();
                    if (uri == patchUrl)
                    {
                        requestedPatchUrl = true;
                        return Task.FromResult(
                            new HttpResponseMessage(HttpStatusCode.OK)
                            {
                                Content = new ByteArrayContent(patchBytes)
                            });
                    }

                    requestedFullUrl = true;
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
                }));

            var target = UpdateTargetDetector.Detect(
                PlatformKind.Windows,
                Architecture.X64,
                null,
                oldExePath);
            var release = new UpdateReleaseInfo(
                "dep-patch-1",
                2,
                "rel-2",
                "stable",
                "2.18.0",
                21800,
                "PCL.Launcher.exe",
                ApiV3AssetFormats.SingleFile,
                targetSha,
                newBytes.Length,
                ["https://cdn.example.test/full/PCL.Launcher.exe"],
                [
                    new ApiV3ManifestPatch
                    {
                        Name = $"{baseSha}_{targetSha}.patch",
                        Sha256 = patchSha,
                        Size = patchBytes.Length,
                        BaseSha256 = baseSha,
                        TargetSha256 = targetSha,
                        Urls = [patchUrl]
                    }
                ],
                string.Empty,
                DateTimeOffset.UtcNow,
                "direct");

            var staged = await new UpdateArtifactDownloader(() => http).DownloadAndStageAsync(
                release,
                target,
                root,
                oldExePath,
                cancellationToken: TestContext.CancellationToken);

            Assert.IsTrue(requestedPatchUrl);
            Assert.IsFalse(requestedFullUrl);
            Assert.IsTrue(File.Exists(staged.StagedExecutablePath));
            Assert.AreSequenceEqual(
                newBytes,
                await File.ReadAllBytesAsync(
                    staged.StagedExecutablePath,
                    TestContext.CancellationToken));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    private static byte[] CreateReplaceAllBsDiffPatch(byte[] newBytes)
    {
        var ctrlRaw = new byte[24];
        BitConverter.TryWriteBytes(ctrlRaw.AsSpan(0, 8), 0L); // addRange = 0
        BitConverter.TryWriteBytes(
            ctrlRaw.AsSpan(8, 8),
            (long)newBytes.Length); // copyRange = newBytes.Length
        BitConverter.TryWriteBytes(ctrlRaw.AsSpan(16, 8), 0L); // seekPos = 0

        var ctrl = CompressBZip2(ctrlRaw);
        var diff = CompressBZip2([]);
        var extra = CompressBZip2(newBytes);

        using var outMs = new MemoryStream();
        outMs.Write("BSDIFF40"u8);
        outMs.Write(BitConverter.GetBytes((long)ctrl.Length));
        outMs.Write(BitConverter.GetBytes((long)diff.Length));
        outMs.Write(BitConverter.GetBytes((long)newBytes.Length));
        outMs.Write(ctrl);
        outMs.Write(diff);
        outMs.Write(extra);
        return outMs.ToArray();

        static byte[] CompressBZip2(byte[] data)
        {
            using var ms = new MemoryStream();
            using (
                var bz = new BZip2OutputStream(ms)
                {
                    IsStreamOwner = false
                })
            {
                bz.Write(data, 0, data.Length);
            }

            return ms.ToArray();
        }
    }

    private static byte[] CreateTarGz(params (string EntryName, string Content)[] files)
    {
        using var ms = new MemoryStream();
        using (var gzip = new GZipStream(ms, CompressionLevel.Fastest, true))
        using (var writer = new TarWriter(gzip, TarEntryFormat.Pax, true))
        {
            foreach (var (name, content) in files)
            {
                var data = Encoding.UTF8.GetBytes(content);
                var entry = new PaxTarEntry(TarEntryType.RegularFile, name)
                {
                    DataStream = new MemoryStream(data),
                    Mode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
                };
                writer.WriteEntry(entry);
            }
        }

        return ms.ToArray();
    }

    private static byte[] CreateZip(params (string EntryName, string Content)[] files)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
        {
            foreach (var (name, content) in files)
            {
                var entry = zip.CreateEntry(name);
                using var stream = entry.Open();
                var data = Encoding.UTF8.GetBytes(content);
                stream.Write(data, 0, data.Length);
            }
        }

        return ms.ToArray();
    }
}