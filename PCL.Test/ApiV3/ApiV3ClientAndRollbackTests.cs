using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.ApiV3;
using PCL.Core.App;
using PCL.Core.Platform;
using PCL.Core.Updates;

namespace PCL.Test.ApiV3;

[TestClass]
public sealed class ApiV3ClientAndRollbackTests
{
    private static ApiV3Options TestOptions =>
        new("https://api.test.local", "pcl-community", "pcl-ce");

    public TestContext TestContext { get; set; }

    private static string CreateTempStateFile()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"pcl-apiv3-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, "apiv3-state.json");
    }

    private static HttpResponseMessage CreateManifestResponse(
        SignedManifestVector vector,
        string etag,
        bool stale = false)
    {
        var res = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(vector.RawBytes)
        };
        res.Content.Headers.TryAddWithoutValidation("Content-Type", "application/json");
        res.Headers.TryAddWithoutValidation("ETag", etag);
        res.Headers.TryAddWithoutValidation(
            "Link",
            $"</v3/pcl-community/pcl-ce/manifests/{vector.Sha256}.json.mldsa>; rel=\"signature\"; type=\"application/octet-stream\"; title=\"ml-dsa-87\", "
            + $"<https://api.test.local/sigs/{vector.Sha256}.json.rsa>; rel=\"signature\"; type=\"application/octet-stream\"; title=\"rsa-4096\"");
        res.Headers.TryAddWithoutValidation(
            "Link",
            "<https://another.example/sig.rsa>; rel=signature, <//another.example/sig.mldsa>; rel=signature");
        if (stale)
            res.Headers.TryAddWithoutValidation("Warning", "110 - \"Response is Stale\"");
        return res;
    }

    [TestMethod]
    public async Task FetchesViaLinkHeaderReusesEtag304AndRefetchesWhenExpired()
    {
        var vectors = ApiV3TestFixtureLoader.Vectors;
        var statePath = CreateTempStateFile();
        try
        {
            var time =
                new FakeTimeProvider(new DateTimeOffset(2026, 6, 15, 0, 0, 0, TimeSpan.Zero));
            var activeVector = vectors.ReleaseSeq10Pub1;
            var activeEtag = "\"v10-1\"";
            var manifestHits = 0;

            using var http = new HttpClient(
                new StubHttpMessageHandler((req, _) =>
                {
                    Assert.AreEqual(
                        "https://api.test.local",
                        req.RequestUri!.GetLeftPart(UriPartial.Authority));
                    var path = req.RequestUri.AbsolutePath;
                    if (path.EndsWith("/updates/stable", StringComparison.Ordinal))
                    {
                        var query = req.RequestUri.Query;
                        Assert.Contains("package_format=portable", query);
                        Assert.DoesNotContain("&package=", query);
                        Assert.DoesNotContain("?package=", query);
                        manifestHits++;
                        if (req.Headers.TryGetValues("If-None-Match", out var etags)
                            && string.Join(",", etags) == activeEtag)
                        {
                            var notModified = new HttpResponseMessage(HttpStatusCode.NotModified);
                            notModified.Headers.TryAddWithoutValidation(
                                "Warning",
                                "110 - \"Response is Stale\"");
                            return Task.FromResult(notModified);
                        }

                        return Task.FromResult(CreateManifestResponse(activeVector, activeEtag));
                    }

                    if (path.EndsWith(".mldsa", StringComparison.Ordinal))
                        return Task.FromResult(
                            new HttpResponseMessage(HttpStatusCode.OK)
                            {
                                Content = new ByteArrayContent(activeVector.MlDsaBytes)
                            });

                    if (path.EndsWith(".rsa", StringComparison.Ordinal))
                        return Task.FromResult(
                            new HttpResponseMessage(HttpStatusCode.OK)
                            {
                                Content = new ByteArrayContent(activeVector.RsaBytes)
                            });

                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
                }));

            var client = new ApiV3Client(
                TestOptions,
                vectors.CreateTrustStore(),
                new ApiV3StateStore(statePath),
                () => http,
                time);

            // 1. 首次拉取并验签
            var first = await client.GetVerifiedManifestAsync(
                "stable",
                "windows",
                "x64",
                "portable",
                TestContext.CancellationToken);
            Assert.IsFalse(first.FromCache);
            Assert.IsFalse(first.IsStale);
            Assert.AreEqual(1, first.Manifest.Deployment.PublicationSequence);
            Assert.IsNotNull(first.Manifest.Asset);
            Assert.HasCount(1, first.Manifest.Asset.Patches);
            Assert.StartsWith("https://", first.Manifest.Asset.Patches[0].Urls[0]);

            // 2. 命中 ETag 304 复用缓存并保留 Warning 110 标记
            var second = await client.GetVerifiedManifestAsync(
                "stable",
                "windows",
                "x64",
                "portable",
                TestContext.CancellationToken);
            Assert.IsTrue(second.FromCache);
            Assert.IsTrue(second.IsStale);
            Assert.AreEqual(first.Sha256, second.Sha256);

            var restrictedClient = new ApiV3Client(
                TestOptions,
                ApiV3TrustStore.FromJson("""{"keys":[]}"""),
                new ApiV3StateStore(statePath),
                () => http,
                time);
            var rejection = await Assert.ThrowsAsync<ApiV3SecurityException>(() =>
                restrictedClient.GetVerifiedManifestAsync(
                    "stable",
                    "windows",
                    "x64",
                    "portable",
                    TestContext.CancellationToken));
            Assert.AreEqual(ApiV3SecurityFailureKind.UntrustedOrRevokedKey, rejection.Kind);

            const string key = "stable:windows:x64:portable";
            var saved = client.StateStore.GetTargetState(key)!;
            client.StateStore.UpdateTargetState(
                key,
                saved with
                {
                    CachedManifestRawJson = "{"
                });
            var recovered = await client.GetVerifiedManifestAsync(
                "stable",
                "windows",
                "x64",
                "portable",
                TestContext.CancellationToken);
            Assert.IsFalse(recovered.FromCache);
            Assert.AreEqual(first.Sha256, recovered.Sha256);

            client.StateStore.UpdateTargetState(
                key,
                saved with
                {
                    CachedRsaSignature = "!"
                });
            Assert.AreEqual(10, client.StateStore.GetTargetState(key)!.LastSequence);
            var refreshed = await client.GetVerifiedManifestAsync(
                "stable",
                "windows",
                "x64",
                "portable",
                TestContext.CancellationToken);
            Assert.IsFalse(refreshed.FromCache);
            Assert.AreEqual(first.Sha256, refreshed.Sha256);

            // 3. 推进时间超过缓存 expiresAt，服务器即使返回 304 也必须触发无条件刷新获取续签清单
            time.CurrentUtc = new DateTimeOffset(2027, 2, 1, 0, 0, 0, TimeSpan.Zero);
            activeVector = vectors.ReleaseSeq10Pub2Renewal;
            var hitsBeforeRenewal = manifestHits;

            var third = await client.GetVerifiedManifestAsync(
                "stable",
                "windows",
                "x64",
                "portable",
                TestContext.CancellationToken);
            Assert.IsFalse(third.FromCache);
            Assert.AreEqual(10, third.Manifest.Deployment.Sequence);
            Assert.AreEqual(2, third.Manifest.Deployment.PublicationSequence);
            Assert.AreEqual(hitsBeforeRenewal + 2, manifestHits);
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(statePath)!, true);
        }
    }

    [TestMethod]
    public async Task RejectsSequenceRollbackAndPublicationSequenceRollback()
    {
        var vectors = ApiV3TestFixtureLoader.Vectors;
        var statePath = CreateTempStateFile();
        try
        {
            var time =
                new FakeTimeProvider(new DateTimeOffset(2026, 6, 15, 0, 0, 0, TimeSpan.Zero));
            var activeVector = vectors.ReleaseSeq10Pub2Renewal;

            using var http = new HttpClient(
                new StubHttpMessageHandler((req, _) =>
                {
                    var path = req.RequestUri!.AbsolutePath;
                    if (path.EndsWith("/updates/stable", StringComparison.Ordinal))
                        return Task.FromResult(
                            CreateManifestResponse(activeVector, $"\"{Guid.NewGuid():N}\""));
                    if (path.EndsWith(".mldsa", StringComparison.Ordinal))
                        return Task.FromResult(
                            new HttpResponseMessage(HttpStatusCode.OK)
                            {
                                Content = new ByteArrayContent(activeVector.MlDsaBytes)
                            });
                    if (path.EndsWith(".rsa", StringComparison.Ordinal))
                        return Task.FromResult(
                            new HttpResponseMessage(HttpStatusCode.OK)
                            {
                                Content = new ByteArrayContent(activeVector.RsaBytes)
                            });
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
                }));

            var client = new ApiV3Client(
                TestOptions,
                vectors.CreateTrustStore(),
                new ApiV3StateStore(statePath),
                () => http,
                time);

            // 记录 sequence=10, publicationSequence=2
            await client.GetVerifiedManifestAsync(
                "stable",
                "windows",
                "x64",
                "portable",
                TestContext.CancellationToken);

            // 回退到 publicationSequence=1 -> 必须拒绝
            activeVector = vectors.ReleaseSeq10Pub1;
            var pubRollbackEx = await Assert.ThrowsAsync<ApiV3SecurityException>(() =>
                client.GetVerifiedManifestAsync(
                    "stable",
                    "windows",
                    "x64",
                    "portable",
                    TestContext.CancellationToken));
            Assert.AreEqual(ApiV3SecurityFailureKind.RollbackDetected, pubRollbackEx.Kind);

            // 回退到 sequence=9 -> 必须拒绝
            activeVector = vectors.ReleaseSeq9Rollback;
            var seqRollbackEx = await Assert.ThrowsAsync<ApiV3SecurityException>(() =>
                client.GetVerifiedManifestAsync(
                    "stable",
                    "windows",
                    "x64",
                    "portable",
                    TestContext.CancellationToken));
            Assert.AreEqual(ApiV3SecurityFailureKind.RollbackDetected, seqRollbackEx.Kind);
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(statePath)!, true);
        }
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task DiscardsPendingInstallOnPauseOrTrustChange(bool trustChanged)
    {
        var vectors = ApiV3TestFixtureLoader.Vectors;
        var statePath = CreateTempStateFile();
        const string deploymentId = "10000000-0000-4000-8000-000000000010";
        var fakeStagingRoot = Path.Combine(
            Path.GetDirectoryName(statePath)!,
            $"{deploymentId}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(fakeStagingRoot);
        var fakeExe = Path.Combine(fakeStagingRoot, "PCL.Launcher.exe");
        await File.WriteAllTextAsync(fakeExe, "staged-binary", TestContext.CancellationToken);

        try
        {
            var time =
                new FakeTimeProvider(new DateTimeOffset(2026, 6, 15, 0, 0, 0, TimeSpan.Zero));
            var stateStore = new ApiV3StateStore(statePath);
            var release = vectors.ReleaseSeq10Pub1;
            stateStore.UpdateTargetState(
                "stable:windows:x64:portable",
                new ApiV3TargetState
                {
                    LastDeploymentId = deploymentId,
                    LastSequence = 10,
                    LastPublicationSequence = 1,
                    CachedManifestSha256 = release.Sha256,
                    CachedManifestRawJson = release.RawJson,
                    CachedMlDsaSignature = release.MlDsaSignatureBase64,
                    CachedRsaSignature = release.RsaSignatureBase64
                });
            stateStore.SetPendingInstall(
                new ApiV3PendingInstallState
                {
                    Channel = "stable",
                    TargetKey = "stable:windows:x64:portable",
                    DeploymentId = deploymentId,
                    DeploymentSequence = 10,
                    VersionName = "2.15.0",
                    VersionCode = 21500,
                    InstallMode = nameof(UpdateInstallMode.SingleFile),
                    StagedPath = fakeExe,
                    StagingRoot = fakeStagingRoot,
                    StagedExecutablePath = fakeExe,
                    AssetSha256 = new string('b', 64)
                });

            using var http = new HttpClient(
                new StubHttpMessageHandler((req, _) =>
                {
                    var path = req.RequestUri!.AbsolutePath;
                    if (path.EndsWith("/updates/stable", StringComparison.Ordinal))
                        return Task.FromResult(
                            CreateManifestResponse(vectors.PauseSeq11Pub1, "\"pause-11\""));
                    if (path.EndsWith(".mldsa", StringComparison.Ordinal))
                        return Task.FromResult(
                            new HttpResponseMessage(HttpStatusCode.OK)
                            {
                                Content = new ByteArrayContent(vectors.PauseSeq11Pub1.MlDsaBytes)
                            });
                    if (path.EndsWith(".rsa", StringComparison.Ordinal))
                        return Task.FromResult(
                            new HttpResponseMessage(HttpStatusCode.OK)
                            {
                                Content = new ByteArrayContent(vectors.PauseSeq11Pub1.RsaBytes)
                            });
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
                }));

            var client = new ApiV3Client(
                TestOptions,
                trustChanged
                    ? ApiV3TrustStore.FromJson("""{"keys":[]}""")
                    : vectors.CreateTrustStore(),
                stateStore,
                () => http,
                time);

            var target = UpdateTargetDetector.Detect(
                PlatformKind.Windows,
                Architecture.X64,
                null,
                null);
            using var engine = new UpdateEngine(
                client,
                target: target,
                initialChannel: UpdateChannel.Release,
                currentVersionCodeProvider: () => 21400,
                currentVersionNameProvider: () => "2.14.0",
                stagingParentDirectory: Path.GetDirectoryName(statePath)!);

            if (trustChanged)
            {
                Assert.IsFalse(engine.Snapshot.IsReadyToInstall);
                Assert.IsNull(stateStore.GetPendingInstall());
                Assert.IsFalse(Directory.Exists(fakeStagingRoot));
                return;
            }

            Assert.IsTrue(engine.Snapshot.IsReadyToInstall);

            var snapshot =
                await engine.CheckForUpdateAsync(cancellationToken: TestContext.CancellationToken);
            Assert.AreEqual(UpdateStage.Paused, snapshot.Stage);
            Assert.IsNull(stateStore.GetPendingInstall());
            Assert.IsFalse(Directory.Exists(fakeStagingRoot));
            Assert.AreEqual(
                UpdateVersionStatus.Paused,
                await engine.GetVersionStatusAsync(TestContext.CancellationToken));
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(statePath)!, true);
        }
    }

    [TestMethod]
    [DataRow("rel-21600", true)]
    [DataRow("rel-21500", false)]
    public async Task LinuxDebFallsBackToTarGzManifestOnTargetNotDirectAndFetchesLocalizedNotes(
        string notesReleaseId,
        bool useLocalizedNotes)
    {
        var vectors = ApiV3TestFixtureLoader.Vectors;
        var statePath = CreateTempStateFile();
        try
        {
            var time =
                new FakeTimeProvider(new DateTimeOffset(2026, 6, 15, 0, 0, 0, TimeSpan.Zero));
            using var http = new HttpClient(
                new StubHttpMessageHandler((req, _) =>
                {
                    var uri = req.RequestUri!;
                    if (uri.AbsolutePath.EndsWith("/updates/stable", StringComparison.Ordinal))
                    {
                        if (uri.Query.Contains("package_format=deb", StringComparison.Ordinal))
                        {
                            const string problem =
                                // language=JSON
                                """
                                {
                                  "type": "https://api.pclc.cc/problems/target-not-direct",
                                  "title": "Target Not Direct",
                                  "status": 404,
                                  "code": "TARGET_NOT_DIRECT",
                                  "detail": "deb is managed via package_repo"
                                }
                                """;
                            return Task.FromResult(
                                new HttpResponseMessage(HttpStatusCode.NotFound)
                                {
                                    Content = new StringContent(
                                        problem,
                                        Encoding.UTF8,
                                        "application/problem+json")
                                });
                        }

                        if (uri.Query.Contains("package_format=tar-gz", StringComparison.Ordinal))
                            return Task.FromResult(
                                CreateManifestResponse(vectors.LinuxTarGzSeq12, "\"linux-12\""));
                    }

                    if (uri.AbsolutePath.EndsWith(".mldsa", StringComparison.Ordinal))
                        return Task.FromResult(
                            new HttpResponseMessage(HttpStatusCode.OK)
                            {
                                Content = new ByteArrayContent(vectors.LinuxTarGzSeq12.MlDsaBytes)
                            });

                    if (uri.AbsolutePath.EndsWith(".rsa", StringComparison.Ordinal))
                        return Task.FromResult(
                            new HttpResponseMessage(HttpStatusCode.OK)
                            {
                                Content = new ByteArrayContent(vectors.LinuxTarGzSeq12.RsaBytes)
                            });

                    if (uri.AbsolutePath.Contains(
                            "/releases/rel-21600/notes",
                            StringComparison.Ordinal))
                    {
                        var notesJson =
                            // language=JSON
                            $$"""
                              {
                                "releaseId": "{{notesReleaseId}}",
                                "version": "2.16.0",
                                "versionCode": 21600,
                                "locale": "zh-CN",
                                "requestedLocale": "zh-CN",
                                "fallbackUsed": false,
                                "availableLocales": ["zh-CN", "en-US"],
                                "notesMarkdown": "## 更新内容\n- 完整接入 APIv3"
                              }
                              """;
                        return Task.FromResult(
                            new HttpResponseMessage(HttpStatusCode.OK)
                            {
                                Content = new StringContent(
                                    notesJson,
                                    Encoding.UTF8,
                                    "application/json")
                            });
                    }

                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
                }));

            var client = new ApiV3Client(
                TestOptions,
                vectors.CreateTrustStore(),
                new ApiV3StateStore(statePath),
                () => http,
                time);

            var debTarget = UpdateTargetDetector.Detect(
                PlatformKind.Linux,
                Architecture.X64,
                "deb",
                null);
            using var engine = new UpdateEngine(
                client,
                target: debTarget,
                initialChannel: UpdateChannel.Release,
                currentVersionCodeProvider: () => 21400,
                currentVersionNameProvider: () => "2.14.0");

            var snapshot =
                await engine.CheckForUpdateAsync(cancellationToken: TestContext.CancellationToken);
            Assert.AreEqual(UpdateStage.PackageManagerUpdateAvailable, snapshot.Stage);
            Assert.IsNotNull(snapshot.Release);
            Assert.AreEqual("2.16.0", snapshot.Release.VersionName);
            if (useLocalizedNotes)
                Assert.Contains("完整接入 APIv3", snapshot.Release.EffectiveChangelog);
            else
                Assert.AreEqual(
                    snapshot.Release.FallbackChangelog,
                    snapshot.Release.EffectiveChangelog);
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(statePath)!, true);
        }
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
}