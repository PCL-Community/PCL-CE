using System;
using System.Collections.Generic;
using System.Formats.Tar;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ICSharpCode.SharpZipLib.BZip2;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.ApiV3;
using PCL.Core.App;
using PCL.Core.App.Essentials;
using PCL.Core.Platform;
using PCL.Core.Updates;
using PCL.Platform;
using PCL.Test.ApiV3;
using FakeTimeProvider = Microsoft.Extensions.Time.Testing.FakeTimeProvider;

namespace PCL.Test.Updates;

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
        Assert.AreEqual("tar-gz", linuxRpm.FallbackCheckPackageFormat);
        Assert.IsTrue(linuxRpm.IsPackageManaged);
        Assert.IsFalse(linuxRpm.SupportsInAppSelfUpdate);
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
    }

    [TestMethod]
    public void PortableDataOnlyOffersAnExistingConfigurationOrGameInstance()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var portable = root.CreateSubdirectory("便携版 PCL").FullName;
            var xdg = root.CreateSubdirectory("xdg").FullName;
            var versions = Directory.CreateDirectory(Path.Combine(xdg, ".minecraft", "versions"));
            var config = Path.Combine(xdg, "config.v1.yml");
            File.WriteAllText(config, "");
            Assert.AreEqual((portable, (string?)null), Paths.ResolvePortableData(portable, xdg));
            File.WriteAllText(config, "SystemUpdateChannel: Beta");
            Assert.AreEqual((portable, xdg), Paths.ResolvePortableData(portable, xdg));
            File.Delete(config);
            var game = versions.CreateSubdirectory("sample");
            File.WriteAllText(Path.Combine(game.FullName, "sample.json"), "{}");
            Assert.AreEqual((portable, xdg), Paths.ResolvePortableData(portable, xdg));
            File.WriteAllText(Path.Combine(portable, "config.v1.yml"), "LocalFileVersion: 1");
            Assert.AreEqual((portable, (string?)null), Paths.ResolvePortableData(portable, xdg));
        }
        finally
        {
            root.Delete(true);
        }
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void PortableDataRemembersTheSelectedDirectoryAcrossLaunches(bool useExisting)
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var portable = root.CreateSubdirectory("PCL").FullName;
            var xdg = root.CreateSubdirectory("xdg").FullName;
            File.WriteAllText(Path.Combine(xdg, "setup.ini"), "existing");
            Assert.AreEqual((portable, xdg), Paths.ResolvePortableData(portable, xdg));

            Paths.SavePortableDataChoice(portable, useExisting);

            var selected = useExisting ? xdg : portable;
            Assert.AreEqual((selected, (string?)null), Paths.ResolvePortableData(portable, xdg));
            File.WriteAllText(Path.Combine(portable, "config.v1.yml"), "LocalFileVersion: 1");
            Assert.AreEqual((selected, (string?)null), Paths.ResolvePortableData(portable, xdg));
            Assert.AreEqual("existing", File.ReadAllText(Path.Combine(xdg, "setup.ini")));
        }
        finally
        {
            root.Delete(true);
        }
    }

    [TestMethod]
    [DataRow(PlatformKind.Windows, @"C:\Program Files\dotnet\dotnet.exe")]
    [DataRow(PlatformKind.Linux, "/usr/lib64/dotnet/dotnet")]
    [DataRow(PlatformKind.Linux, "/home/user/.dotnet/dotnet")]
    [DataRow(PlatformKind.MacOs, "/usr/local/share/dotnet/dotnet")]
    public void DotnetHostRequiresManualInstallation(PlatformKind platform, string executable)
    {
        var target = UpdateTargetDetector.Detect(platform, Architecture.X64, null, executable);
        Assert.AreEqual(UpdateInstallMode.Unsupported, target.InstallMode);
        Assert.IsFalse(target.SupportsInAppSelfUpdate);
    }

    [TestMethod]
    [DataRow("apt", "stable", "amd64", "2.15.1-1")]
    [DataRow("apt", "nightly", "arm64", "2.15.1+nightly.242.012345abcdef-1")]
    [DataRow("rpm", "stable", "x86_64", "2.15.1-1")]
    [DataRow("rpm", "beta", "aarch64", "2.15.2~beta.1-1")]
    public void PackageCommandsUseTheSignedNativeVersion(
        string format,
        string channel,
        string nativeArch,
        string version)
    {
        var apt = format == "apt";
        var options = ApiV3Options.Default;
        var repo = $"better-apiv3-{options.Organization}-{options.Project}-{channel}";
        var package = new RepositoryPackage(
            format,
            nativeArch is "amd64" or "x86_64" ? "x64" : "arm64",
            "launcher." + (apt ? "deb" : "rpm"),
            new string('a', 64),
            "pcl-ce",
            version,
            nativeArch,
            options.BuildProjectUri(apt ? "deb" : "rpm").AbsoluteUri,
            channel,
            apt ? "main" : null,
            apt ? null : repo,
            new string('b', 64),
            [new string('C', 40)],
            apt ? [] : [new string('D', 40)],
            !apt);
        var file = new ApiV3ReleaseFile(
            package.File,
            package.Sha256,
            123,
            false,
            package.Arch,
            Repository: format);
        var files = new Dictionary<string, ApiV3ReleaseFile>
        {
            [file.Name] = file
        };
        Assert.IsTrue(package.MatchesTarget(channel, package.Arch, files));
        var keyFile = apt ? "key.gpg" : "key.asc";
        Assert.AreEqual(
            $"{package.BaseUrl}/{keyFile}?sha256={package.KeySha256}",
            LinuxRepositorySetup.KeyUrl(package));
        Assert.IsFalse(
            (package with
            {
                Sha256 = new string('f', 64)
            }).MatchesTarget(channel, package.Arch, files));
        Assert.IsFalse(package.MatchesTarget("other", package.Arch, files));
        Assert.AreEqual(
            apt
                ? $"sudo apt install pcl-ce:{nativeArch}={version}"
                : $"sudo dnf distro-sync --refresh --repo={repo} pcl-ce-{version}.{nativeArch}",
            LinuxSystemRepository.InstallCommand(package));
        Assert.Throws<InvalidDataException>(() =>
            LinuxSystemRepository.InstallCommand(
                package with
                {
                    PackageVersion = "1; command"
                }));
    }

    [TestMethod]
    public void PackageManagedInstallationsOnlyNotifyUnlessChecksAreDisabled()
    {
        var managed = UpdateTargetDetector.Detect(
            PlatformKind.Linux,
            Architecture.X64,
            "rpm",
            null);
        var portable = UpdateTargetDetector.Detect(
            PlatformKind.Linux,
            Architecture.X64,
            "tar-gz",
            null);
        foreach (var mode in Enum.GetValues<LauncherAutoUpdateBehavior>())
        {
            var expected = mode == LauncherAutoUpdateBehavior.Disable
                ? LauncherAutoUpdateBehavior.Disable
                : LauncherAutoUpdateBehavior.AnnounceOnly;
            Assert.AreEqual(expected, managed.ResolveUpdateMode(mode));
            Assert.AreEqual(mode, portable.ResolveUpdateMode(mode));
        }
    }

    [TestMethod]
    [DataRow(PlatformKind.Windows, "deb")]
    [DataRow(PlatformKind.Linux, "unknown")]
    [DataRow(PlatformKind.MacOs, "tar-gz")]
    public void RejectsPackageMarkersThatDoNotMatchThePlatform(PlatformKind platform, string kind)
    {
        var target = UpdateTargetDetector.Detect(platform, Architecture.X64, kind, null);

        Assert.AreEqual(UpdateInstallMode.Unsupported, target.InstallMode);
        Assert.IsFalse(target.SupportsInAppSelfUpdate);
        Assert.IsNull(target.FallbackCheckPackageFormat);
    }

    [TestMethod]
    [DataRow("channel")]
    [DataRow("paused")]
    [DataRow("replaced")]
    [DataRow("foreign")]
    [DataRow("missing")]
    [DataRow("malformed")]
    public void DiscardsInvalidPendingUpdateWithoutDeletingUnrelatedFiles(string scenario)
    {
        var root = Directory.CreateTempSubdirectory("pcl-pending-");
        try
        {
            var parent = Path.Combine(root.FullName, "updates");
            var staging = Directory.CreateDirectory(
                Path.Combine(
                    scenario == "foreign" ? root.FullName : parent,
                    $"dep-1-{Guid.NewGuid():N}"));
            var exe = Path.Combine(staging.FullName, "PCL.Launcher.exe");
            File.WriteAllText(exe, "pending");
            const string key = "stable:windows:x64:portable";
            var statePath = Path.Combine(root.FullName, "state.json");
            var store = new ApiV3StateStore(statePath);
            store.UpdateTargetState(
                key,
                new ApiV3TargetState
                {
                    LastDeploymentId = "dep-1",
                    LastSequence = 1
                });
            var pending = new ApiV3PendingInstallState
            {
                InstallationPath = Basics.ExecutablePath,
                Channel = "stable",
                TargetKey = key,
                DeploymentId = "dep-1",
                DeploymentSequence = 1,
                VersionName = "2.15.2",
                VersionCode = 525,
                InstallMode = nameof(UpdateInstallMode.SingleFile),
                StagedPath = exe,
                StagedExecutablePath = exe,
                StagingRoot = staging.FullName,
                AssetSha256 = new string('a', 64)
            };
            switch (scenario)
            {
                case "malformed":
                    File.WriteAllText(statePath, "{");
                    Assert.Throws<IOException>(() => store.SetPendingInstall(pending));
                    Assert.Throws<IOException>(store.Load);
                    return;
                case "missing":
                    File.Delete(statePath);
                    Assert.Throws<InvalidOperationException>(() =>
                        store.SetPendingInstall(pending));
                    Assert.IsNull(store.GetPendingInstall());
                    return;
            }

            store.SetPendingInstall(pending);
            Assert.IsNotNull(store.GetPendingInstall());
            store.UpdateTargetState(
                key,
                new ApiV3TargetState
                {
                    LastDeploymentId = scenario == "replaced" ? "dep-2" : "dep-1",
                    LastSequence = scenario == "replaced" ? 2 : 1,
                    IsPaused = scenario == "paused"
                });

            using var engine = new UpdateEngine(
                new ApiV3Client(stateStore: store),
                target: UpdateTargetDetector.Detect(
                    PlatformKind.Windows,
                    Architecture.X64,
                    null,
                    null),
                initialChannel: scenario == "channel" ? UpdateChannel.Beta : UpdateChannel.Release,
                currentVersionCodeProvider: () => 524,
                stagingParentDirectory: parent);
            Assert.IsFalse(engine.Snapshot.IsReadyToInstall);
            Assert.IsNull(store.GetPendingInstall());
            Assert.AreEqual(scenario == "foreign", File.Exists(exe));
            if (scenario is "paused" or "replaced")
                Assert.Throws<InvalidOperationException>(() => store.SetPendingInstall(pending));
        }
        finally
        {
            root.Delete(true);
        }
    }

    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(false, true)]
    public async Task DownloadRetriesTimedOutAndMismatchedMirrors(
        bool cancelByCaller,
        bool cancelAfterStage)
    {
        var root = Directory.CreateTempSubdirectory("pcl-mirrors-");
        try
        {
            var bytes = "valid"u8.ToArray();
            var clock = new FakeTimeProvider();
            using var caller = CancellationTokenSource.CreateLinkedTokenSource(
                TestContext.CancellationToken);
            var attempts = 0;
            using var http = new HttpClient(
                new StubHttpMessageHandler((request, _) =>
                {
                    attempts++;
                    var host = request.RequestUri!.Host;
                    if (host == "timeout.test") throw new TaskCanceledException("timeout");
                    return Task.FromResult(
                        new HttpResponseMessage(HttpStatusCode.OK)
                        {
                            Content = host == "wrong.test"
                                ? new ByteArrayContent("other"u8.ToArray())
                                : new StreamContent(
                                    new TimedStream(
                                        bytes,
                                        () =>
                                        {
                                            if (cancelByCaller) caller.Cancel();
                                            clock.Advance(
                                                TimeSpan.FromSeconds(
                                                    host == "stalled.test" ? 31 : 15));
                                        }))
                        });
                }));
            var release = new UpdateReleaseInfo(
                "dep-1",
                1,
                null,
                "stable",
                "2.15.2",
                525,
                "PCL.Launcher.exe",
                ApiV3AssetFormats.SingleFile,
                Convert.ToHexStringLower(SHA256.HashData(bytes)),
                bytes.Length,
                [
                    "https://stalled.test/app", "https://timeout.test/app",
                    "https://wrong.test/app", "https://valid.test/app"
                ],
                [],
                string.Empty,
                DateTimeOffset.UtcNow,
                "direct");
            var target = UpdateTargetDetector.Detect(
                PlatformKind.Windows,
                Architecture.X64,
                null,
                null);
            var download = new UpdateArtifactDownloader(() => http, clock).DownloadAndStageAsync(
                release,
                target,
                root.FullName,
                "current.exe",
                cancelAfterStage ? new CancelAfterStage(caller) : null,
                caller.Token);
            if (cancelByCaller || cancelAfterStage)
            {
                await Assert.ThrowsAsync<OperationCanceledException>(() => download);
                Assert.AreEqual(cancelByCaller ? 1 : 4, attempts);
                Assert.IsEmpty(root.GetFileSystemInfos());
                return;
            }

            var staged = await download;
            Assert.AreEqual(4, attempts);
            Assert.AreSequenceEqual(
                bytes,
                await File.ReadAllBytesAsync(staged.StagedExecutablePath, caller.Token));
        }
        finally
        {
            root.Delete(true);
        }
    }

    [TestMethod]
    public async Task DisposingEngineCancelsActiveManifestRequest()
    {
        var root = Directory.CreateTempSubdirectory("pcl-cancel-");
        try
        {
            using var http = new HttpClient(
                new StubHttpMessageHandler(async (_, token) =>
                {
                    await Task.Delay(Timeout.Infinite, token);
                    return new HttpResponseMessage(HttpStatusCode.NotFound);
                }));
            var client = new ApiV3Client(
                stateStore: new ApiV3StateStore(Path.Combine(root.FullName, "state.json")),
                httpClientFactory: () => http);
            using var engine = new UpdateEngine(
                client,
                target: UpdateTargetDetector.Detect(
                    PlatformKind.Windows,
                    Architecture.X64,
                    null,
                    null),
                initialChannel: UpdateChannel.Release,
                stagingParentDirectory: root.FullName);

            var check =
                engine.CheckForUpdateAsync(cancellationToken: TestContext.CancellationToken);
            Assert.AreEqual(UpdateStage.Checking, engine.Snapshot.Stage);
            engine.Dispose();

            await Assert.ThrowsAsync<OperationCanceledException>(() => check);
            Assert.AreEqual(UpdateStage.Idle, engine.Snapshot.Stage);
        }
        finally
        {
            root.Delete(true);
        }
    }

    [TestMethod]
    public void OnlyCompletedUpdatesAreCleanedUpOnNextStartup()
    {
        var root = Directory.CreateTempSubdirectory("pcl-finished-");
        try
        {
            var parent = root.CreateSubdirectory("Update");
            var complete = parent.CreateSubdirectory($"dep-1-{Guid.NewGuid():N}");
            var pending = parent.CreateSubdirectory($"dep-2-{Guid.NewGuid():N}");
            var other = parent.CreateSubdirectory("user-data");
            var elsewhere = root.CreateSubdirectory($"dep-3-{Guid.NewGuid():N}");
            foreach (
                var dir in new[]
                {
                    complete,
                    pending,
                    other,
                    elsewhere
                })
            {
                var job = Path.Combine(dir.FullName, "update-job.json");
                File.WriteAllText(job, "{}");
                if (dir != pending)
                    UpdateService.MarkUpdateResult(job, parent.FullName, true);
            }

            UpdateService.CleanupCompletedUpdates(parent.FullName);

            Assert.IsFalse(Directory.Exists(complete.FullName));
            foreach (
                var dir in new[]
                {
                    pending,
                    other,
                    elsewhere
                })
                Assert.IsTrue(File.Exists(Path.Combine(dir.FullName, "update-job.json")));
        }
        finally
        {
            root.Delete(true);
        }
    }

    [TestMethod]
    public void UpdateWaitAbortsIfOldProcessIsStillRunning()
    {
        Assert.Throws<TimeoutException>(() =>
            UpdateService.WaitForOldProcessExit(Basics.CurrentProcessId, 0));
    }

    [TestMethod]
    public void StateStoreReportsWriteFailureWhenParentIsAFile()
    {
        var root = Directory.CreateTempSubdirectory("pcl-state-");
        try
        {
            var parent = Path.Combine(root.FullName, "blocked");
            File.WriteAllText(parent, "keep");
            var store = new ApiV3StateStore(Path.Combine(parent, "state.json"));
            Assert.Throws<IOException>(() =>
                store.UpdateTargetState("stable:windows:x64:portable", new ApiV3TargetState()));
            Assert.AreEqual("keep", File.ReadAllText(parent));
        }
        finally
        {
            root.Delete(true);
        }
    }

    [TestMethod]
    public void DirectoryRollbackKeepsBackupWhenOldFileCannotBeRestored()
    {
        var root = Directory.CreateTempSubdirectory("pcl-rollback-");
        try
        {
            var target = root.CreateSubdirectory("target");
            var staged = root.CreateSubdirectory("staged");
            var oldManifest = JsonSerializer.Serialize(
                new InstallManifest
                {
                    Files = []
                });
            File.WriteAllText(Path.Combine(target.FullName, InstallManifest.FileName), oldManifest);
            var conflict = staged.CreateSubdirectory(InstallManifest.FileName);
            File.WriteAllText(Path.Combine(conflict.FullName, "new.bin"), "new");

            var error = UpdateHelper.ReplaceDirectory(staged.FullName, target.FullName);

            Assert.IsInstanceOfType<AggregateException>(error);
            var backups = root.GetDirectories(".pcl-ce-update-bak-*");
            Assert.HasCount(1, backups);
            Assert.AreEqual(
                oldManifest,
                File.ReadAllText(Path.Combine(backups[0].FullName, InstallManifest.FileName)));
        }
        finally
        {
            root.Delete(true);
        }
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
            Directory.CreateDirectory(Path.Combine(stagedDir, "PCL"));
            File.WriteAllText(Path.Combine(stagedDir, "PCL", "Setup.ini"), "updater-config");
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
    [OSCondition(ConditionMode.Exclude, OperatingSystems.Windows)]
    public void ReplaceMacAppBundlePreservesFrameworkLinks()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var target = root.CreateSubdirectory("PCL CE.app");
            var staged = root.CreateSubdirectory("staged/PCL CE.app");
            var contents = staged.CreateSubdirectory("Contents");
            File.WriteAllText(Path.Combine(contents.FullName, "Info.plist"), "<plist/>");
            var framework = contents.CreateSubdirectory("Frameworks/Sparkle.framework");
            var versions = framework.CreateSubdirectory("Versions");
            var version = versions.CreateSubdirectory("A");
            var resources = version.CreateSubdirectory("Resources");
            File.WriteAllText(Path.Combine(resources.FullName, "Info.plist"), "framework");
            File.WriteAllText(Path.Combine(version.FullName, "Sparkle"), "binary");
            Directory.CreateSymbolicLink(Path.Combine(versions.FullName, "Current"), "A");
            Directory.CreateSymbolicLink(
                Path.Combine(framework.FullName, "Resources"),
                "Versions/Current/Resources");
            File.CreateSymbolicLink(
                Path.Combine(framework.FullName, "Sparkle"),
                "Versions/Current/Sparkle");

            Assert.IsNull(UpdateHelper.ReplaceMacAppBundle(staged.FullName, target.FullName));
            staged.Delete(true);

            var installed = Path.Combine(target.FullName, "Contents/Frameworks/Sparkle.framework");
            Assert.AreEqual(
                "A",
                new DirectoryInfo(Path.Combine(installed, "Versions/Current")).LinkTarget);
            Assert.AreEqual(
                "Versions/Current/Resources",
                new DirectoryInfo(Path.Combine(installed, "Resources")).LinkTarget);
            Assert.AreEqual(
                "Versions/Current/Sparkle",
                new FileInfo(Path.Combine(installed, "Sparkle")).LinkTarget);
            Assert.AreEqual(
                "framework",
                File.ReadAllText(Path.Combine(installed, "Resources/Info.plist")));
            Assert.AreEqual("binary", File.ReadAllText(Path.Combine(installed, "Sparkle")));
        }
        finally
        {
            root.Delete(true);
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

            Assert.IsTrue(
                UpdateArtifactDownloader.MatchesStagedArtifact(staged, release, linuxTarget));
            var manifest = Path.Combine(staged.StagedPath, InstallManifest.FileName);
            var content = await File.ReadAllBytesAsync(manifest, TestContext.CancellationToken);
            content[0] ^= 1;
            await File.WriteAllBytesAsync(manifest, content, TestContext.CancellationToken);
            Assert.IsFalse(
                UpdateArtifactDownloader.MatchesStagedArtifact(staged, release, linuxTarget));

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

    private sealed class CancelAfterStage(CancellationTokenSource source) : IProgress<double>
    {
        public void Report(double value)
        {
            if (value >= 1d) source.Cancel();
        }
    }

    private sealed class TimedStream(byte[] bytes, Action beforeRead) : MemoryStream(bytes)
    {
        public override ValueTask<int> ReadAsync(
            Memory<byte> buffer,
            CancellationToken cancellationToken = default)
        {
            beforeRead();
            return base.ReadAsync(buffer[..1], cancellationToken);
        }
    }
}