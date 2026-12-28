using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.ApiV3;
using PCL.Core.App;
using PCL.Core.Platform;
using PCL.Core.Updates;
using static PCL.Test.ApiV3.ChannelFixture;

namespace PCL.Test.ApiV3;

[TestClass]
public sealed class SparkleUpdateTests
{
    public TestContext TestContext { get; set; }

    [TestMethod]
    [DataRow("install")]
    [DataRow("pause")]
    [DataRow("bad-feed")]
    [DataRow("older-build")]
    [DataRow("no-bridge")]
    [DataRow("translocated")]
    [DoNotParallelize]
    public async Task NativeInstallIsBoundToTheAuthorizedArchive(string scenario)
    {
        var token = TestContext.CancellationToken;
        var installerBytes = new byte[100000];
        var target = new IndexTarget(
            "macos",
            "arm64",
            "macos-app",
            "zip",
            "app.zip",
            5,
            Digest("bytes"u8),
            "https://cdn.example/app.zip");
        var ed = Convert.ToBase64String(new byte[64]);
        var index = Release with
        {
            Targets = [target],
            Files =
            [
                new ApiV3ReleaseFile(
                    "app.zip",
                    target.Sha256,
                    5,
                    false,
                    "arm64",
                    true,
                    ed,
                    "10005"),
                new ApiV3ReleaseFile(
                    "app.dmg",
                    Digest(installerBytes),
                    installerBytes.Length,
                    true,
                    Url: "https://cdn.example/app.dmg")
            ]
        };
        var current = Head(index);
        var pair = Nightly;
        var rsa = new ApiV3FeedKey("rsa-4096", pair.Keys[0].KeyId, pair.Keys[0].SpkiBase64);
        var ml = new ApiV3FeedKey("ml-dsa-87", pair.Keys[1].KeyId, pair.Keys[1].SpkiBase64);
        var trust = Trust(
            Delegate(
            [
                StablePolicy with
                {
                    SparkleKeys = [rsa, ml]
                }
            ]));
        var xml = Encoding.UTF8.GetBytes(
            $"""
             <rss xmlns:sparkle="http://www.andymatuschak.org/xml-namespaces/sparkle"
                 xmlns:apiv3="https://better-apiv3.invalid/ns/sparkle">
                 <channel>
                     <apiv3:publication kind="release" bundleIdentifier="cc.pclc.pcl-ce"
                         deploymentId="{index.ReleaseId}" expiresAt="{Now.AddDays(1):O}" />
                     <apiv3:signaturePolicy domain="apiv3-sparkle-v1" scope="sparkle_feed">
                         <apiv3:requiredKey scheme="{rsa.Scheme}" keyId="{rsa.KeyId}"/>
                         <apiv3:requiredKey scheme="{ml.Scheme}" keyId="{ml.KeyId}"/>
                     </apiv3:signaturePolicy>
                     <item>
                         <sparkle:version>10005</sparkle:version>
                         <sparkle:shortVersionString>{index.Version}</sparkle:shortVersionString>
                         <enclosure url="{target.Url}" length="5" sparkle:installationType="application"
                             sparkle:edSignature="{ed}" apiv3:sha256="{target.Sha256}" />
                     </item>
                 </channel>
             </rss>
             """);
        var (mlSignature, rsaSignature) = pair.SignFeed(xml);
        if (scenario == "bad-feed") mlSignature[0] ^= 1;
        var pinned = $"/v3/org/pcl-ce/sparkle/publications/{Digest(xml)}.xml";
        var invalidInstaller = false;
        string? appcastQuery = null;
        using var http = new HttpClient(
            new StubHttpMessageHandler((req, _) =>
            {
                var name = Path.GetFileName(req.RequestUri!.AbsolutePath);
                var payload = name switch
                {
                    "head" => Encode(Stable.Sign(HeadType, current)),
                    "appcast.xml" => xml,
                    "app.dmg" => invalidInstaller ? [] : installerBytes,
                    _ when name.EndsWith(".mldsa", StringComparison.Ordinal) => mlSignature,
                    _ when name.EndsWith(".rsa", StringComparison.Ordinal) => rsaSignature,
                    _ => Encode(index)
                };
                var response = new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(payload)
                };
                if (name == "appcast.xml")
                {
                    appcastQuery = req.RequestUri.Query;
                    response.Headers.Add(
                        "Link",
                        $"<{pinned}.rsa>; rel=\"signature\", <{pinned}.mldsa>; rel=\"signature\"");
                }
                return Task.FromResult(response);
            }));
        var root = Directory.CreateTempSubdirectory("pcl-sparkle-");
        try
        {
            var app = root.CreateSubdirectory("PCL CE.app/Contents/MacOS");
            var bridge = new Session(
                scenario switch
                {
                    "older-build" => 10006,
                    "no-bridge" => 0,
                    _ => 10004
                });
            var client = new ApiV3Client(
                new ApiV3Options("https://app.example", "org", "pcl-ce"),
                trust,
                new ApiV3StateStore(Path.Combine(root.FullName, "state")),
                () => http,
                new FakeTimeProvider(Now));
            using var engine = new UpdateEngine(
                client,
                new UpdateArtifactDownloader(() => http),
                target: new UpdateTarget(
                    "macos",
                    "arm64",
                    "macos-app",
                    UpdateInstallMode.MacAppBundle,
                    IsAppTranslocated: scenario == "translocated"),
                currentExecutablePathProvider: () => Path.Combine(app.FullName, "PCL.Launcher"),
                initialChannel: UpdateChannel.Release,
                currentVersionCodeProvider: () => 500,
                currentVersionNameProvider: () => "2.14.0",
                stagingParentDirectory: root.FullName,
                native: bridge);
            var candidate = await engine.CheckForUpdateAsync(cancellationToken: token);
            if (scenario == "translocated")
            {
                Assert.AreEqual(UpdateStage.ReadOnlyLocation, candidate.Stage);
                Assert.AreEqual(
                    UpdateStage.ReadOnlyLocation,
                    (await engine.DownloadAndStageAsync(token)).Stage);
                Assert.IsNull(bridge.Request);
                return;
            }

            if (scenario == "no-bridge")
            {
                Assert.AreEqual(UpdateStage.ManualInstall, candidate.Stage, candidate.Error);
                Assert.AreEqual("app.dmg", candidate.ManualInstaller?.Name);
                Assert.IsTrue(candidate.ManualInstaller!.Publish);
                var shell = new Shell();
                ApplicationRuntime.Initialize(
                    new ApplicationServices
                    {
                        Platform = new PlatformModule
                        {
                            Kind = PlatformKind.MacOs,
                            Capabilities = PlatformCapabilities.MacOs
                        },
                        Ui = new UiModule(),
                        Services = new TestServiceProvider().Add<IShellLauncher>(shell)
                    });
                try
                {
                    void Cancel(object? sender, UpdateSnapshot state)
                    {
                        if (state.Stage == UpdateStage.Downloading && state.Progress > 0)
                            engine.CancelDownload();
                    }

                    engine.SnapshotChanged += Cancel;
                    for (var i = 0; i < 2; i++)
                    {
                        Assert.AreEqual(candidate, await engine.DownloadAndStageAsync(token));
                        Assert.IsEmpty(root.GetDirectories("dmg-*"));
                    }

                    engine.SnapshotChanged -= Cancel;
                    invalidInstaller = true;
                    Assert.IsNotNull((await engine.DownloadAndStageAsync(token)).Error);
                    Assert.IsEmpty(root.GetDirectories("dmg-*"));
                    Assert.IsNull(shell.Path);
                    invalidInstaller = false;
                    await engine.CheckForUpdateAsync(cancellationToken: token);
                    await engine.DownloadAndStageAsync(token);
                    Assert.IsNotNull(shell.Path);
                    Assert.AreEqual(installerBytes.Length, new FileInfo(shell.Path).Length);
                    current = Head(index, 11, "pause");
                    Assert.AreEqual(
                        UpdateStage.Idle,
                        (await engine.DownloadAndStageAsync(token)).Stage);
                    Assert.HasCount(1, root.GetDirectories("dmg-*"));
                    Assert.IsTrue(File.Exists(shell.Path));
                }
                finally
                {
                    ApplicationRuntime.Shutdown();
                }

                return;
            }

            if (scenario == "older-build")
            {
                Assert.AreEqual(UpdateStage.ManualInstall, candidate.Stage, candidate.Error);
                Assert.AreEqual("app.dmg", candidate.ManualInstaller?.Name);
                return;
            }

            Assert.AreEqual(UpdateStage.UpdateAvailable, candidate.Stage, candidate.Error);
            var result = await engine.DownloadAndStageAsync(token);
            Assert.Contains($"release_id={index.ReleaseId}", appcastQuery!);
            if (scenario == "bad-feed")
            {
                Assert.AreEqual(UpdateStage.Failed, result.Stage);
                Assert.IsNull(bridge.Request);
                return;
            }

            Assert.IsTrue(result.IsReadyToInstall && result.NativeReady, result.Error);
            Assert.IsNull(result.PendingInstall);
            Assert.AreEqual("https://app.example" + pinned, bridge.Request?.Feed);
            if (scenario == "pause") current = Head(index, 11, "pause");
            var applied = await engine.LaunchStagedUpdaterAsync(true, token);
            Assert.AreEqual(scenario == "install", applied);
            Assert.AreEqual(applied, bridge.Applied);
            Assert.IsFalse(await engine.LaunchStagedUpdaterAsync(true, token));
        }
        finally
        {
            root.Delete(true);
        }
    }

    private sealed class Shell : IShellLauncher
    {
        public string? Path { get; private set; }

        public void OpenPath(string path, string? workingDirectory = null, string? arguments = null)
        {
            Path = path;
        }

        public void OpenUrl(string url)
        {
            Assert.Fail();
        }
    }

    private sealed class Session(long build) : INativeUpdateSession
    {
        public NativeUpdateRequest? Request { get; private set; }
        public bool Applied { get; private set; }
        public long CurrentBuild => build;

        public Task PrepareAsync(
            NativeUpdateRequest request,
            IProgress<double> progress,
            CancellationToken token)
        {
            Request = request;
            return Task.CompletedTask;
        }

        public Task<bool> InstallAsync(bool restart)
        {
            Applied = true;
            return Task.FromResult(true);
        }

        public void Cancel()
        {
            Request = null;
        }
    }
}