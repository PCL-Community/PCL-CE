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
using Microsoft.VisualStudio.TestTools.UnitTesting;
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
                "tar_gz",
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
                AssetFormat = "zip",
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