using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.ApiV3;
using PCL.Core.App;
using PCL.Core.App.Essentials;
using PCL.Core.Platform;
using PCL.Core.Updates;
using static PCL.Test.ApiV3.ChannelFixture;

namespace PCL.Test.ApiV3;

[TestClass]
public sealed class ApiV3ClientAndRollbackTests
{
    public TestContext TestContext { get; set; }

    [TestMethod]
    public async Task PublicServiceProvidesProjectChannelsAnnouncementsAndLobbyStatus()
    {
        IntegrationTestGate.RequireNetwork("需要访问 PCL CE 的公开 APIv3 服务");

        using var transport = new HttpMessageInvoker(
            new HttpClientHandler
            {
                AutomaticDecompression = DecompressionMethods.All,
                UseCookies = false
            });
        using var http = new HttpClient(
            new StubHttpMessageHandler(async (request, token) =>
            {
                var response = await transport.SendAsync(request, token);
                TestContext.WriteLine(
                    $"{response.Headers.Date:O} {request.RequestUri?.AbsolutePath} HTTP/{response.Version} "
                    + $"{(int)response.StatusCode} {response.Content.Headers.ContentType}");
                if (!response.IsSuccessStatusCode)
                {
                    foreach (var field in new[]
                             {
                                 "Server",
                                 "X-Request-Id",
                                 "CF-Ray",
                                 "Cf-Mitigated"
                             })
                        if (response.Headers.TryGetValues(field, out var values))
                            TestContext.WriteLine($"{field}: {string.Join(", ", values)}");
                }

                return response;
            }))
        {
            Timeout = TimeSpan.FromSeconds(15)
        };

        var client = new ApiV3Client(
            stateStore: new ApiV3StateStore(
                Path.Combine(Path.GetTempPath(), Path.GetRandomFileName())),
            httpClientFactory: () => http);
        var token = TestContext.CancellationToken;
        var metadata = await client.GetProjectMetadataAsync(token);
        Assert.AreEqual(client.Options.Organization, metadata.Organization?.Slug);
        Assert.AreEqual(client.Options.Project, metadata.Project?.Slug);
        foreach (var channel in Enum.GetValues<UpdateChannel>())
            Assert.Contains(
                item => item.Slug == ApiV3Options.ToChannelSlug(channel),
                metadata.Channels);

        var page = await client.GetAnnouncementsAsync(
            "zh-CN",
            "stable",
            limit: 1,
            cancellationToken: token);
        Assert.AreEqual("zh-CN", page.RequestedLocale);

        var lobby = await client.GetLobbyStatusAsync(token);
        Assert.IsFalse(string.IsNullOrWhiteSpace(lobby.Status));
    }

    [TestMethod]
    public async Task RenewExpiredDelegationWithPinnedRootsAndRejectRollback()
    {
        using var feed = new Feed(Trust(Delegate([StablePolicy], Now.AddMinutes(-1))));

        feed.Delegation = Bundle(3, Roots);
        var release = await Read(feed);
        Assert.AreEqual(Release.Version, release.Release!.VersionName);
        feed.Delegation = Bundle(4, Nightly);
        await Assert.ThrowsAsync<ApiV3SecurityException>(() => Read(feed));
        feed.Delegation = Bundle(2, Roots);
        await Assert.ThrowsAsync<ApiV3SecurityException>(() => Read(feed));
        Assert.AreEqual(
            3,
            feed.Client.StateStore.GetTargetState("stable:windows:x64:portable")!
                .DelegationRevision);
        return;

        byte[] Bundle(int revision, SigningPair roots)
        {
            return Encode(
                new
                {
                    roots = roots.Keys,
                    delegation = roots.Sign(
                        PolicyType,
                        new
                        {
                            version = 1,
                            revision,
                            expiresAt = Now.AddDays(10),
                            policies = new[]
                            {
                                StablePolicy
                            }
                        })
                });
        }
    }

    private Task<VerifiedManifestResult> Read(Feed feed, string arch = "x64")
    {
        return feed.Client.GetVerifiedManifestAsync(
            feed.Current.Channel,
            "windows",
            arch,
            "portable",
            TestContext.CancellationToken);
    }

    [TestMethod]
    public async Task RechecksCachedBytesAndExpiryOn304AndReusesVerifiedIndexOnRenewal()
    {
        using var feed = new Feed
        {
            RespondNotModified = true
        };
        var first = await Read(feed);
        Assert.IsFalse(first.FromCache);
        Assert.IsTrue((await Read(feed)).FromCache);
        Assert.AreEqual(1, feed.Indexes);
        const string key = "stable:windows:x64:portable";
        var store = feed.Client.StateStore;
        var state = store.GetTargetState(key)!;
        state.Index![0] ^= 1;
        store.UpdateTargetState(key, state);
        Assert.IsFalse((await Read(feed)).FromCache);
        Assert.AreEqual(2, feed.Indexes);
        Assert.AreEqual(4, feed.Heads);

        feed.Clock.CurrentUtc = feed.Current.ExpiresAt;
        feed.Current = Head(Release, 11, "renew") with
        {
            ExpiresAt = Now.AddDays(4)
        };
        var renewed = await Read(feed);
        Assert.AreEqual(11L, renewed.Release!.DeploymentSequence);
        Assert.AreEqual(6, feed.Heads);
        Assert.AreEqual(2, feed.Indexes);
    }

    [TestMethod]
    public async Task RejectsSequenceRegressionAcrossTargetsAndRewrittenHeadsButIsolatesChannels()
    {
        using var feed = new Feed();
        await Read(feed);
        feed.Current = Head(Release, 9, "pause");
        var failure = await Assert.ThrowsAsync<ApiV3SecurityException>(() => Read(feed, "arm64"));
        Assert.AreEqual(ApiV3SecurityFailureKind.RollbackDetected, failure.Kind);
        feed.Current = Head(Release, 10, "pause");
        failure = await Assert.ThrowsAsync<ApiV3SecurityException>(() => Read(feed));
        Assert.AreEqual(ApiV3SecurityFailureKind.RollbackDetected, failure.Kind);

        feed.PublishNightly(new string('a', 40));
        feed.Current = Head(feed.Index, 1);
        var nightly = await Read(feed);
        Assert.AreEqual("nightly", nightly.Release!.Channel);
        Assert.HasCount(2, feed.Client.StateStore.Load().Targets);
    }

    [TestMethod]
    public void NightlyMetadataKeepsTheBaseVersionAndDisplaysTheExactCommitSuffix()
    {
        var nightly = new LauncherVersionModel("2.15.1", "nightly.abcdef123456", 524, "2.12.1");
        const string expected = "2.15.1-nightly.abcdef123456";
        Assert.AreEqual(expected, nightly.BaseName);
        Assert.AreEqual(expected, PageSetupUpdateViewModel.VersionNameFormat(nightly.BaseName));
        Assert.AreEqual(UpdateChannel.Nightly, ApiV3Options.InstalledChannel(nightly.BaseName));
        Assert.AreEqual(
            "2.15.1-beta.1",
            new LauncherVersionModel("2.15.1", "beta.1", 524, "2.12.1").BaseName);
        Assert.AreEqual("2.15.1", new LauncherVersionModel("2.15.1", "", 524, "2.12.1").BaseName);
    }

    [TestMethod]
    [DataRow("ffffffffffffffffffffffffffffffffffffffff", 501, UpdateStage.UpdateAvailable)]
    [DataRow("aaaaaaaaaaaaffffffffffffffffffffffffffff", 501, UpdateStage.UpdateAvailable)]
    [DataRow("bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb", 800, UpdateStage.UpdateAvailable)]
    [DataRow("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", 100, UpdateStage.UpToDate)]
    public async Task NightlyUsesEntireCommitNotVersionOrdering(
        string installed,
        int currentCode,
        UpdateStage expected)
    {
        using var feed = new Feed();
        feed.PublishNightly(new string('a', 40));
        using var engine = feed.NightlyEngine(installed, code: currentCode);
        var result =
            await engine.CheckForUpdateAsync(cancellationToken: TestContext.CancellationToken);
        Assert.AreEqual(expected, result.Stage, result.Error);
        Assert.AreEqual(feed.Index.Commit, result.Release!.Commit);

        feed.Current = Head(feed.Index, 11, "renew");
        result = await engine.CheckForUpdateAsync(cancellationToken: TestContext.CancellationToken);
        Assert.AreEqual(expected, result.Stage, result.Error);
        Assert.AreEqual(1, feed.Indexes);
        feed.Current = Head(feed.Index);
        var error = await Assert.ThrowsAsync<ApiV3SecurityException>(() => Read(feed));
        Assert.AreEqual(ApiV3SecurityFailureKind.RollbackDetected, error.Kind);
    }

    [TestMethod]
    public async Task NumericHashWithLeadingZeroesRemainsAnExactString()
    {
        using var feed = new Feed();
        feed.PublishNightly("000000000001" + new string('b', 28));
        using var engine = feed.NightlyEngine(new string('c', 40));
        var result =
            await engine.CheckForUpdateAsync(cancellationToken: TestContext.CancellationToken);
        Assert.AreEqual(UpdateStage.UpdateAvailable, result.Stage, result.Error);
        Assert.AreEqual("2.15.0-nightly.000000000001", result.Release!.VersionName);
    }

    [TestMethod]
    public async Task SameCommitStillAllowsExplicitSwitchFromStableToNightly()
    {
        using var feed = new Feed();
        feed.PublishNightly(new string('a', 40));
        using var engine = feed.NightlyEngine(feed.Index.Commit, "2.15.0");
        var result =
            await engine.CheckForUpdateAsync(cancellationToken: TestContext.CancellationToken);
        Assert.AreEqual(UpdateStage.UpdateAvailable, result.Stage, result.Error);
    }

    [TestMethod]
    [DataRow("native")]
    [DataRow("aaaaaaaaaaaa")]
    [DataRow("aaaaaaaaaaaafffffffffffffffffffffffffffz")]
    [DataRow("bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb")]
    public async Task InvalidInstalledNightlyIdentityCannotCauseUpdateLoop(string commit)
    {
        using var feed = new Feed();
        feed.PublishNightly(new string('f', 40));
        using var engine = feed.NightlyEngine(commit, "2.15.0-nightly.aaaaaaaaaaaa");
        var result =
            await engine.CheckForUpdateAsync(cancellationToken: TestContext.CancellationToken);
        Assert.AreEqual(UpdateStage.Failed, result.Stage);
        Assert.IsNull(result.Release);

        feed.Current = Head(Release);
        feed.Index = Release;
        var stable = await engine.CheckForUpdateAsync(
            UpdateChannel.Release,
            TestContext.CancellationToken);
        Assert.AreEqual(UpdateStage.UpdateAvailable, stable.Stage, stable.Error);
    }

    [TestMethod]
    public async Task DownloadRetryDistinguishesBadContentFromUnavailableMirror()
    {
        using var feed = new Feed();
        feed.PublishNightly(new string('a', 40));
        using var engine = feed.NightlyEngine(new string('b', 40));
        var token = TestContext.CancellationToken;
        await engine.CheckForUpdateAsync(cancellationToken: token);

        feed.Asset = [.. "oops"u8];
        var invalid = await engine.DownloadAndStageAsync(token);
        Assert.AreEqual(UpdateStage.Failed, invalid.Stage);
        Assert.IsTrue(invalid.VerificationFailed);
        feed.Asset = null;
        var unavailable = await engine.DownloadAndStageAsync(token);
        Assert.AreEqual(UpdateStage.Failed, unavailable.Stage);
        Assert.IsFalse(unavailable.VerificationFailed);
        feed.Asset = [.. "test"u8];
        Assert.IsTrue((await engine.DownloadAndStageAsync(token)).IsReadyToInstall);
    }

    [TestMethod]
    [DataRow(UpdateStage.Paused)]
    [DataRow(UpdateStage.Unsupported)]
    public async Task WithdrawnTargetAfterDownloadBlocksInstallEvenWithoutAnotherUserCheck(
        UpdateStage expected)
    {
        using var feed = new Feed();
        feed.PublishNightly(new string('a', 40));
        using var engine = feed.NightlyEngine(new string('b', 40));
        await engine.CheckForUpdateAsync(cancellationToken: TestContext.CancellationToken);
        var ready = await engine.DownloadAndStageAsync(TestContext.CancellationToken);
        Assert.IsTrue(ready.IsReadyToInstall);
        if (expected == UpdateStage.Unsupported)
        {
            feed.Index = feed.Index with
            {
                ReleaseId = Guid.NewGuid(),
                Targets =
                [
                    WindowsTarget with
                    {
                        Arch = "arm64"
                    }
                ]
            };
            feed.Current = Head(feed.Index, 11);
        }
        else
        {
            feed.Current = Head(feed.Index, 11, "pause");
        }

        feed.RespondNotModified = true;
        Assert.IsFalse(await engine.LaunchStagedUpdaterAsync(false, TestContext.CancellationToken));
        Assert.AreEqual(expected, engine.Snapshot.Stage);
        Assert.IsNull(feed.Client.StateStore.GetPendingInstall(feed.Executable));
        Assert.IsFalse(File.Exists(ready.PendingInstall!.StagedExecutablePath));
    }

    [TestMethod]
    [DataRow("missing")]
    [DataRow("truncated")]
    [DataRow("modified")]
    [DataRow("recheck")]
    [DataRow("launch")]
    public async Task InvalidStagingIsDiscardedAndCanBeDownloadedAgain(string damage)
    {
        using var feed = new Feed();
        var token = TestContext.CancellationToken;
        feed.PublishNightly(new string('a', 40));
        var current = new string('b', 40);
        using var engine = feed.NightlyEngine(current);
        await engine.CheckForUpdateAsync(cancellationToken: token);
        var staged = (await engine.DownloadAndStageAsync(token)).PendingInstall!;
        if (damage == "missing")
            File.Delete(staged.StagedPath);
        else
            await File.WriteAllTextAsync(
                staged.StagedPath,
                damage == "truncated" ? string.Empty : "fail",
                token);

        using var restarted = damage is "recheck" or "launch" ? null : feed.NightlyEngine(current);
        var active = restarted ?? engine;
        if (damage == "launch")
            Assert.IsFalse(await engine.LaunchStagedUpdaterAsync(false, token));
        else if (restarted is not null)
            Assert.AreEqual(UpdateStage.InvalidStaging, restarted.Snapshot.Stage);

        var checkedAgain = await active.CheckForUpdateAsync(cancellationToken: token);
        Assert.AreEqual(UpdateStage.InvalidStaging, checkedAgain.Stage);
        Assert.IsFalse(Directory.Exists(staged.StagingRoot));
        Assert.IsNull(feed.Client.StateStore.GetPendingInstall(feed.Executable));
        var downloaded = await active.DownloadAndStageAsync(token);
        Assert.IsTrue(downloaded.IsReadyToInstall, downloaded.Error);
        Assert.AreEqual(
            "test",
            await File.ReadAllTextAsync(downloaded.PendingInstall!.StagedPath, token));
    }

    [TestMethod]
    public async Task SingleFilePermissionChangesAndFailedReplacementRequireExplicitRetry()
    {
        using var feed = new Feed();
        var token = TestContext.CancellationToken;
        var current = new string('e', 40);
        feed.PublishNightly(new string('a', 40));
        var file = new FileInfo(feed.Executable);
        try
        {
            file.IsReadOnly = true;
            using var engine = feed.NightlyEngine(current);
            var check = await engine.CheckForUpdateAsync(cancellationToken: token);
            Assert.AreEqual(UpdateStage.ReadOnlyLocation, check.Stage);
            Assert.AreEqual(
                UpdateStage.ReadOnlyLocation,
                (await engine.DownloadAndStageAsync(token)).Stage);
            file.IsReadOnly = false;
            await engine.CheckForUpdateAsync(cancellationToken: token);
            var staged = (await engine.DownloadAndStageAsync(token)).PendingInstall!;
            file.IsReadOnly = true;
            Assert.IsFalse(await engine.LaunchStagedUpdaterAsync(true, token));
            using var restored = feed.NightlyEngine(current);
            Assert.AreEqual(UpdateStage.ReadOnlyLocation, restored.Snapshot.Stage);
            file.IsReadOnly = false;
            Assert.IsTrue(
                (await restored.CheckForUpdateAsync(cancellationToken: token)).IsReadyToInstall);

            var job = Path.Combine(staged.StagingRoot, "update-job.json");
            await File.WriteAllTextAsync(job, "{}", token);
            UpdateService.MarkUpdateResult(job, feed.Root.FullName, false);
            using var failed = feed.NightlyEngine(current);
            Assert.IsTrue(failed.Snapshot.CanRetryInstall);
            Assert.IsFalse(failed.Snapshot.IsReadyToInstall);
            var retried = await failed.CheckForUpdateAsync(cancellationToken: token);
            Assert.AreEqual(UpdateStage.InstallFailed, retried.Stage);
            Assert.AreEqual("original", await File.ReadAllTextAsync(file.FullName, token));
        }
        finally
        {
            file.IsReadOnly = false;
        }
    }

    [TestMethod]
    public async Task PortableCopiesKeepSeparatePendingInstallsAfterRenewalAndChannelChanges()
    {
        using var feed = new Feed();
        var installed = new string('f', 40);
        feed.PublishNightly(new string('a', 40));
        var first = Path.Combine(feed.Root.FullName, "first.exe");
        var second = Path.Combine(feed.Root.FullName, "second.exe");
        foreach (
            var path in new[]
            {
                first,
                second
            })
        {
            await File.WriteAllTextAsync(path, "original", TestContext.CancellationToken);
            using var copy = feed.NightlyEngine(installed, executable: path);
            Assert.IsFalse(copy.Snapshot.IsReadyToInstall);
            await copy.CheckForUpdateAsync(cancellationToken: TestContext.CancellationToken);
            Assert.IsTrue(
                (await copy.DownloadAndStageAsync(TestContext.CancellationToken)).IsReadyToInstall);
        }

        feed.Current = Head(feed.Index, 11, "renew");
        using var a = feed.NightlyEngine(installed, executable: first);
        var renewed = await a.CheckForUpdateAsync(cancellationToken: TestContext.CancellationToken);
        using var b = feed.NightlyEngine(installed, executable: second);
        Assert.AreEqual(11L, b.Snapshot.PendingInstall!.DeploymentSequence);
        var staged = b.Snapshot.PendingInstall.StagedExecutablePath;
        Assert.AreNotEqual(staged, renewed.PendingInstall!.StagedExecutablePath);
        a.SetChannel(UpdateChannel.Release);
        Assert.IsFalse(File.Exists(renewed.PendingInstall.StagedExecutablePath));
        Assert.IsTrue(File.Exists(staged));
        Assert.AreEqual(
            staged,
            feed.Client.StateStore.GetPendingInstall(second)?.StagedExecutablePath);
    }

    [TestMethod]
    public async Task RenewalPreservesStagedNightlyUntilThatCommitIsInstalled()
    {
        using var feed = new Feed();
        var current = new string('f', 40);
        feed.PublishNightly(new string('a', 40));
        string path;
        using (var engine = feed.NightlyEngine(current))
        {
            await engine.CheckForUpdateAsync(cancellationToken: TestContext.CancellationToken);
            var staged = await engine.DownloadAndStageAsync(TestContext.CancellationToken);
            Assert.IsTrue(staged.IsReadyToInstall, staged.Error);
            Assert.AreEqual(feed.Index.Commit, staged.PendingInstall!.Commit);
            path = staged.PendingInstall.StagedExecutablePath;
            feed.Current = Head(feed.Index, 11, "renew");
            var renewed =
                await engine.CheckForUpdateAsync(cancellationToken: TestContext.CancellationToken);
            Assert.IsTrue(renewed.IsReadyToInstall, renewed.Error);
            Assert.AreEqual(path, renewed.PendingInstall!.StagedExecutablePath);
            Assert.AreEqual(11L, renewed.PendingInstall.DeploymentSequence);
        }

        using (var restarted = feed.NightlyEngine(current))
        {
            Assert.IsTrue(restarted.Snapshot.IsReadyToInstall);
        }

        using var updated = feed.NightlyEngine(feed.Index.Commit);
        Assert.IsFalse(updated.Snapshot.IsReadyToInstall);
        Assert.IsNull(feed.Client.StateStore.GetPendingInstall(feed.Executable));
        Assert.IsFalse(File.Exists(path));
    }

    [TestMethod]
    [DataRow("2.16.0-nightly.abcdef123456", UpdateStage.UpdateAvailable)]
    [DataRow("2.16.0-beta.2", UpdateStage.UpdateAvailable)]
    [DataRow("2.16.0", UpdateStage.UpToDate)]
    public async Task AllowsLowerStableVersionOnlyWhenSwitchingChannels(
        string installed,
        UpdateStage expected)
    {
        using var feed = new Feed();
        using var engine = new UpdateEngine(
            feed.Client,
            target: new UpdateTarget("windows", "x64", "portable", UpdateInstallMode.SingleFile),
            currentExecutablePathProvider: () => feed.Executable,
            initialChannel: ApiV3Options.InstalledChannel(installed),
            currentVersionCodeProvider: () => 701,
            currentVersionNameProvider: () => installed);
        engine.SetChannel(UpdateChannel.Release);
        var result =
            await engine.CheckForUpdateAsync(cancellationToken: TestContext.CancellationToken);
        Assert.AreEqual(expected, result.Stage, result.Error);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task DiscardsPendingInstallOnPauseOrExpiredAuthorization(bool expired)
    {
        using var feed = new Feed();
        var release = (await Read(feed)).Release!;
        var staged = feed.Root.CreateSubdirectory($"{release.DeploymentId}-{Guid.NewGuid():N}");
        var exe = Path.Combine(staged.FullName, release.AssetFileName);
        await File.WriteAllTextAsync(exe, "test", TestContext.CancellationToken);
        feed.Client.StateStore.SetPendingInstall(
            new ApiV3PendingInstallState
            {
                InstallationPath = feed.Executable,
                Channel = "stable",
                TargetKey = "stable:windows:x64:portable",
                DeploymentId = release.DeploymentId,
                DeploymentSequence = release.DeploymentSequence,
                VersionName = release.VersionName,
                VersionCode = release.VersionCode,
                Commit = release.Commit,
                InstallMode = nameof(UpdateInstallMode.SingleFile),
                StagedPath = exe,
                StagingRoot = staged.FullName,
                StagedExecutablePath = exe,
                AssetSha256 = release.AssetSha256
            });
        if (expired) feed.Clock.CurrentUtc = Now.AddYears(1);
        using var engine = new UpdateEngine(
            feed.Client,
            target: new UpdateTarget("windows", "x64", "portable", UpdateInstallMode.SingleFile),
            currentExecutablePathProvider: () => feed.Executable,
            initialChannel: UpdateChannel.Release,
            currentVersionCodeProvider: () => 500,
            currentVersionNameProvider: () => "2.14.0",
            stagingParentDirectory: feed.Root.FullName);
        Assert.AreEqual(!expired, engine.Snapshot.IsReadyToInstall);
        if (!expired)
        {
            feed.Current = Head(Release, 11, "pause");
            var result =
                await engine.CheckForUpdateAsync(cancellationToken: TestContext.CancellationToken);
            Assert.AreEqual(UpdateStage.Paused, result.Stage);
            Assert.AreEqual(1, feed.Indexes);
        }

        Assert.IsNull(feed.Client.StateStore.GetPendingInstall(feed.Executable));
        Assert.IsFalse(File.Exists(exe));
    }

    [TestMethod]
    public async Task MissingBuildForInstalledArchitectureDoesNotOfferAnotherArchitecture()
    {
        using var feed = new Feed();
        using var engine = new UpdateEngine(
            feed.Client,
            target: UpdateTargetDetector.Detect(
                PlatformKind.Windows,
                Architecture.Arm64,
                "portable",
                null),
            initialChannel: UpdateChannel.Release,
            currentVersionCodeProvider: () => 500,
            currentVersionNameProvider: () => "2.14.0");
        var result =
            await engine.CheckForUpdateAsync(cancellationToken: TestContext.CancellationToken);
        Assert.AreEqual(UpdateStage.Unsupported, result.Stage, result.Error);
        Assert.IsNull(result.Release);
    }

    [TestMethod]
    [DataRow("deb", "apt", false, true)]
    [DataRow("rpm", "rpm", true, true)]
    [DataRow("deb", "rpm", false, false)]
    [DataRow("rpm", null, false, false)]
    public async Task LinuxPackagesRequireMatchingSignedRepositoryAndLocalizedNotes(
        string package,
        string? repository,
        bool wrongNotes,
        bool available)
    {
        using var feed = new Feed
        {
            WrongNotes = wrongNotes
        };
        var options = feed.Client.Options;
        var apt = repository == "apt";
        var descriptor = repository is null
            ? null
            : new RepositoryPackage(
                repository,
                "x64",
                apt ? "pcl.deb" : "pcl.rpm",
                new string('c', 64),
                "pcl-ce",
                "2.15.1-1",
                apt ? "amd64" : "x86_64",
                options.BuildProjectUri(apt ? "deb" : "rpm").AbsoluteUri,
                "stable",
                apt ? "main" : null,
                apt ? null : $"better-apiv3-{options.Organization}-{options.Project}-stable",
                new string('b', 64),
                [new string('C', 40)],
                apt ? [] : [new string('D', 40)],
                !apt);
        var target = WindowsTarget with
        {
            Platform = "linux",
            PackageFormat = "tar-gz",
            Format = "tar_gz",
            Repositories = repository is null ? null : [repository],
            RepositoryPackages = descriptor is null ? null : [descriptor]
        };
        feed.Index = Release with
        {
            Files = descriptor is null
                ? null
                :
                [
                    new ApiV3ReleaseFile(target.Name, target.Sha256, target.Bytes, false),
                    new ApiV3ReleaseFile(
                        descriptor.File,
                        descriptor.Sha256,
                        42,
                        false,
                        "x64",
                        Repository: repository)
                ],
            Targets = [target]
        };
        feed.Current = Head(feed.Index);
        using var engine = new UpdateEngine(
            feed.Client,
            target: UpdateTargetDetector.Detect(
                PlatformKind.Linux,
                Architecture.X64,
                package,
                null),
            initialChannel: UpdateChannel.Release,
            currentVersionCodeProvider: () => 500,
            currentVersionNameProvider: () => "2.14.0");
        var result =
            await engine.CheckForUpdateAsync(cancellationToken: TestContext.CancellationToken);
        if (!available)
        {
            Assert.AreEqual(UpdateStage.Unsupported, result.Stage, result.Error);
            Assert.IsNull(result.Release);
            Assert.AreEqual(Release.Version, result.UnavailableRelease?.VersionName);
            Assert.IsNotNull(result.UnavailableRelease?.ExpiresAt);
            return;
        }

        Assert.AreEqual(UpdateStage.PackageManagerUpdateAvailable, result.Stage, result.Error);
        Assert.AreEqual(
            wrongNotes ? Release.Changes : "本地化更新日志",
            result.Release!.EffectiveChangelog);
        Assert.AreEqual(!wrongNotes, result.Release.GitHubPublished);
        Assert.AreEqual(1, feed.Heads);
    }

    [TestMethod]
    public void AnnouncementFilterAndSafeActionUrlValidation()
    {
        var items = new[]
        {
            new ApiV3AnnouncementItem
            {
                Id = "a1",
                Title = "Normal",
                Pinned = false,
                PublishedAt = new DateTimeOffset(2026, 6, 2, 0, 0, 0, TimeSpan.Zero)
            },
            new ApiV3AnnouncementItem
            {
                Id = "a2",
                Title = "Pinned",
                Pinned = true,
                PublishedAt = new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero)
            },
            new ApiV3AnnouncementItem
            {
                Id = "a3",
                Title = "AlreadyRead",
                Pinned = true,
                PublishedAt = new DateTimeOffset(2026, 6, 3, 0, 0, 0, TimeSpan.Zero)
            }
        };

        var showed = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "a3"
        };

        var allUnread = AnnouncementManager.FilterUnread(items, showed, false);
        Assert.HasCount(2, allUnread);
        Assert.AreEqual("a2", allUnread[0].Id); // pinned first
        Assert.AreEqual("a1", allUnread[1].Id);

        var importantOnly = AnnouncementManager.FilterUnread(items, showed, true);
        Assert.HasCount(1, importantOnly);
        Assert.AreEqual("a2", importantOnly[0].Id);

        Assert.IsTrue(AnnouncementManager.IsSafeActionUrl("https://www.pclc.cc/news"));
        Assert.IsFalse(AnnouncementManager.IsSafeActionUrl("http://example.com"));
        Assert.IsFalse(AnnouncementManager.IsSafeActionUrl("https://user@example.com"));
        Assert.IsFalse(AnnouncementManager.IsSafeActionUrl("file:///etc/passwd"));
        Assert.IsFalse(AnnouncementManager.IsSafeActionUrl("javascript:alert(1)"));
        Assert.IsFalse(AnnouncementManager.IsSafeActionUrl("cmd.exe /c calc"));
    }

    [TestMethod]
    public void LobbyStatusNormalizationBlocksOnMaintenanceAndUnavailableOnly()
    {
        var maintenance = LobbyStatusService.Normalize(
            new ApiV3LobbyStatusResponse
            {
                Status = "maintenance",
                DegradedReason = "Scheduled upgrade",
                Services =
                [
                    new ApiV3LobbyServiceStatus
                    {
                        Slug = "relay-cn",
                        Name = "Relay CN",
                        Critical = true,
                        Status = "maintenance"
                    },
                    new ApiV3LobbyServiceStatus
                    {
                        Slug = "auth",
                        Name = "Auth",
                        Critical = true,
                        Status = "operational"
                    }
                ]
            });
        Assert.AreEqual(LobbyHealthState.Maintenance, maintenance.State);
        Assert.IsTrue(maintenance.BlocksLobbyUsage);
        Assert.HasCount(1, maintenance.AffectedServices);

        var expired = LobbyStatusService.Normalize(
            new ApiV3LobbyStatusResponse
            {
                Status = "unavailable",
                ValidUntil = DateTimeOffset.UnixEpoch,
                DegradedReason = "Outage"
            });
        Assert.AreEqual(LobbyHealthState.Unknown, expired.State);
        Assert.IsFalse(expired.BlocksLobbyUsage);
        Assert.IsNull(expired.DegradedReason);

        var degraded = LobbyStatusService.Normalize(
            new ApiV3LobbyStatusResponse
            {
                Status = "degraded",
                DegradedReason = "High latency"
            });
        Assert.AreEqual(LobbyHealthState.Degraded, degraded.State);
        Assert.IsFalse(degraded.BlocksLobbyUsage);

        var operational = LobbyStatusService.Normalize(
            new ApiV3LobbyStatusResponse
            {
                Status = "operational"
            });
        Assert.AreEqual(LobbyHealthState.Operational, operational.State);
        Assert.IsFalse(operational.BlocksLobbyUsage);
    }

    private sealed class Feed : IDisposable
    {
        private const string Prefix = "/v3/pclc/pcl-ce";
        internal readonly ApiV3Client Client;
        internal readonly FakeTimeProvider Clock = new(Now);

        internal readonly DirectoryInfo Root = Directory.CreateTempSubdirectory("pcl-apiv3-");
        private readonly HttpClient _http;
        internal byte[]? Asset = [.. "test"u8];
        internal ChannelHead Current = Head(Release);

        internal byte[]? Delegation;
        internal int Heads;
        internal ReleaseIndex Index = Release;
        internal int Indexes;
        internal bool RespondNotModified;
        internal bool WrongNotes;

        internal Feed(ApiV3TrustStore? trust = null)
        {
            File.WriteAllText(Executable, "original");
            _http = new HttpClient(
                new StubHttpMessageHandler((request, _) =>
                    Task.FromResult(Respond(request))));
            Client = new ApiV3Client(
                new ApiV3Options(
                    ApiV3Options.DefaultBaseUrl,
                    ApiV3Options.DefaultOrganization,
                    ApiV3Options.DefaultProject),
                trust ?? Trust(),
                new ApiV3StateStore(Path.Combine(Root.FullName, "state.json")),
                () => _http,
                Clock);
        }

        internal string Executable => Path.Combine(Root.FullName, "PCL.exe");

        public void Dispose()
        {
            _http.Dispose();
            Root.Delete(true);
        }

        internal void PublishNightly(string commit)
        {
            Index = Release with
            {
                Channel = "nightly",
                ChannelId = NightlyPolicy.ChannelId,
                Commit = commit,
                Version = $"2.15.0-nightly.{commit[..12]}"
            };
            Current = Head(Index);
        }

        internal UpdateEngine NightlyEngine(
            string commit,
            string? installed = null,
            int code = 501,
            string? executable = null)
        {
            return new UpdateEngine(
                Client,
                new UpdateArtifactDownloader(() => _http),
                new UpdateTarget("windows", "x64", "portable", UpdateInstallMode.SingleFile),
                UpdateChannel.Nightly,
                () => code,
                () => installed ?? $"2.15.0-nightly.{commit[..12]}",
                () => executable ?? Executable,
                Root.FullName,
                () => commit);
        }

        private HttpResponseMessage Respond(HttpRequestMessage request)
        {
            Assert.AreEqual(HttpVersion.Version20, request.Version);
            Assert.AreEqual(HttpVersionPolicy.RequestVersionOrLower, request.VersionPolicy);
            Assert.AreEqual(
                $"PCL-Community/PCL-CE/{Basics.VersionName} (pclc.cc)",
                request.Headers.NonValidated["User-Agent"].ToString());

            if (request.RequestUri!.AbsoluteUri == WindowsTarget.Url)
                return Asset is null
                    ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
                    : new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new ByteArrayContent(Asset)
                    };

            var path = request.RequestUri.AbsolutePath;
            if (path.StartsWith(Prefix, StringComparison.Ordinal))
                Assert.AreEqual(
                    "https://service.pclc.cc",
                    request.RequestUri.GetLeftPart(UriPartial.Authority));

            if (path == $"{Prefix}/channels/{Current.Channel}/head")
            {
                Heads++;
                if (RespondNotModified && request.Headers.IfNoneMatch.Count != 0)
                    return new HttpResponseMessage(HttpStatusCode.NotModified);
                var keys = Current.Channel == "nightly" ? Nightly : Stable;
                var response = Json(keys.Sign(HeadType, Current));
                if (Delegation is not null)
                    response.Headers.Add("X-ApiV3-Delegation", Digest(Delegation));
                response.Headers.ETag = new EntityTagHeaderValue("\"head\"");
                return response;
            }

            if (Delegation is not null && path == $"{Prefix}/delegations/{Digest(Delegation)}.json")
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(Delegation)
                };

            if (path == $"{Prefix}/indexes/{Current.Index.Sha256}.json")
            {
                Indexes++;
                return Json(Index);
            }

            if (path == $"{Prefix}/releases/{Current.ReleaseId}/notes")
                return Json(
                    new
                    {
                        releaseId = WrongNotes ? Guid.NewGuid() : Current.ReleaseId,
                        Index.Version,
                        Index.VersionCode,
                        notesMarkdown = "本地化更新日志",
                        githubPublished = true
                    });

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        private static HttpResponseMessage Json(object body)
        {
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(Encode(body))
                {
                    Headers =
                    {
                        ContentType = new MediaTypeHeaderValue("application/json")
                    }
                }
            };
        }
    }
}