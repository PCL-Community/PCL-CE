using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.Utils;

namespace PCL.Test;

[TestClass]
public sealed class UpdatesWrapperModelTest
{
    public TestContext TestContext { get; set; }

    [TestMethod]
    public void MinioManifestProvidesVersionAndDownloadDataFromTheFirstAsset()
    {
        var manifest = JsonCompat.ParseNode(
            /* language=JSON */ """
            {
                "assets": [
                    {
                        "version": { "name": "2.1.0", "code": 21 },
                        "changelog": "Changes",
                        "sha256": "abc",
                        "downloads": ["https://example.org/app"],
                        "patches": ["old_abc.patch"]
                    },
                    { "version": { "name": "2.0.0", "code": 20 } }
                ]
            }
            """);

        var asset = UpdatesMinioModel.ReadAsset(manifest);
        Assert.IsNotNull(asset);
        Assert.AreEqual("2.1.0", asset.Version.Name);
        Assert.AreEqual(21, asset.Version.Code);
        Assert.AreEqual("abc", asset.Sha256);
        Assert.AreEqual("Changes", asset.Changelog);
        Assert.AreSequenceEqual(["https://example.org/app"], asset.Downloads);
        Assert.AreSequenceEqual(["old_abc.patch"], asset.Patches);
    }

    [TestMethod]
    public void VersionLookupSkipsUnavailableSourcesAndRetriesEachSourceOnlyOnce()
    {
        var first = new Source
        {
            Available = false
        };
        var second = new Source();
        var third = new Source();
        var sources = new UpdatesWrapperModel([first, second, third]);

        Assert.AreSame(second.Version, Lookup());
        Assert.AreEqual(0, first.VersionCalls);
        second.Fail = true;
        Assert.AreSame(third.Version, Lookup());
        Assert.AreEqual(2, second.VersionCalls);
        third.Available = false;
        first.Available = true;
        Assert.AreSame(first.Version, Lookup());
        Assert.AreEqual(1, third.VersionCalls);
        return;

        VersionDataModel Lookup()
        {
            return sources.GetLatestVersion(UpdateSourceChannel.Stable, UpdateArch.X64);
        }
    }

    [TestMethod]
    public async Task AnnouncementLookupSkipsUnsupportedSourcesAndHonorsCancellation()
    {
        var first = new Source
        {
            SupportsAnnouncements = false
        };
        var second = new Source();
        var sources = new UpdatesWrapperModel([new UpdatesRandomModel([first]), second]);
        Assert.AreSame(
            second.Announcement,
            await sources.GetAnnouncementListAsync(TestContext.CancellationToken));
        Assert.AreEqual(0, first.AnnouncementCalls);

        await Assert.ThrowsExactlyAsync<OperationCanceledException>(() =>
            sources.GetAnnouncementListAsync(new CancellationToken(true)));
        Assert.AreEqual(1, second.AnnouncementCalls);
    }

    [TestMethod]
    public async Task CanceledAnnouncementDoesNotChangeThePreferredSource()
    {
        using var cancellation = new CancellationTokenSource();
        var first = new Source
        {
            Available = false
        };
        var second = new Source
        {
            OnAnnouncement = cancellation.Cancel
        };
        var sources = new UpdatesWrapperModel([first, second]);

        await Assert.ThrowsExactlyAsync<OperationCanceledException>(() =>
            sources.GetAnnouncementListAsync(cancellation.Token));

        first.Available = true;
        Assert.AreSame(
            first.Announcement,
            await sources.GetAnnouncementListAsync(TestContext.CancellationToken));
        Assert.AreEqual(1, second.AnnouncementCalls);
    }

    private sealed class Source : IUpdateSource
    {
        public Action? OnAnnouncement { get; init; }
        public bool Available { get; set; } = true;
        public bool Fail { get; set; }
        public int VersionCalls { get; private set; }
        public int AnnouncementCalls { get; private set; }
        public VersionDataModel Version { get; } = new();
        public VersionAnnouncementDataModel Announcement { get; } = new();
        public string SourceName { get; set; } = "Test";
        public bool SupportsAnnouncements { get; init; } = true;

        public bool IsAvailable()
        {
            return Available;
        }

        public VersionDataModel GetLatestVersion(UpdateSourceChannel channel, UpdateArch arch)
        {
            VersionCalls++;
            return Fail ? throw new InvalidOperationException() : Version;
        }

        public VersionAnnouncementDataModel GetAnnouncementList()
        {
            AnnouncementCalls++;
            OnAnnouncement?.Invoke();
            return Announcement;
        }

        public bool RefreshCache()
        {
            throw new NotSupportedException();
        }

        public bool IsLatest(
            UpdateSourceChannel channel,
            UpdateArch arch,
            SemVer currentVersion,
            int currentVersionCode)
        {
            throw new NotSupportedException();
        }

        public List<Loading.LoaderBase> GetDownloadLoader(
            UpdateSourceChannel channel,
            UpdateArch arch,
            string output)
        {
            throw new NotSupportedException();
        }
    }
}