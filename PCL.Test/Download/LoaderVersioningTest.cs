using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Download.Loaders;

namespace PCL.Test.Download;

[TestClass]
public sealed class LoaderVersioningTest
{
    private readonly IMcReleaseVersionParser _releaseParser = new McReleaseVersionParser();

    [TestMethod]
    public void McReleaseVersionParser_HandlesLegacyAndYearDropVersions()
    {
        Assert.IsTrue(_releaseParser.TryGetReleaseMainVersion("26.3", out var drop263));
        Assert.AreEqual("26.3", drop263);

        Assert.IsTrue(_releaseParser.TryGetReleaseMainVersion("26.2", out var drop262));
        Assert.AreEqual("26.2", drop262);

        Assert.IsTrue(_releaseParser.TryGetReleaseMainVersion("26.1.2", out var drop261));
        Assert.AreEqual("26.1", drop261);

        Assert.IsTrue(_releaseParser.TryGetReleaseMainVersion("26.10.1", out var drop2610));
        Assert.AreEqual("26.10", drop2610);

        Assert.IsTrue(_releaseParser.TryGetReleaseMainVersion("1.21.4", out var legacy121));
        Assert.AreEqual("1.21", legacy121);

        Assert.IsTrue(_releaseParser.TryGetReleaseMainVersion("1.8", out var legacy18));
        Assert.AreEqual("1.8", legacy18);
    }

    [TestMethod]
    public void McReleaseVersionParser_RejectsSnapshotsAndNonReleaseVersions()
    {
        foreach (var version in new string?[]
                 {
                     null,
                     "",
                     "   ",
                     "24w14a",
                     "19w11b",
                     "26.1-snapshot-1",
                     "26.1-pre-1",
                     "26.1-rc-1",
                     "1.20.5-rc2",
                     "1.19-pre1",
                     "1.14_combat-1",
                     "2.0"
                 })
        {
            Assert.IsFalse(
                _releaseParser.TryGetReleaseMainVersion(version, out _),
                $"版本 {version ?? "<null>"} 不应被识别为正式版主版本");
        }
    }

    [TestMethod]
    public void OptiFineVersionGrouper_GroupsYearDropVersionsSeparatelyFromSnapshots()
    {
        ILoaderVersionGrouper<GameDownload.DlOptiFineListEntry> grouper =
            new OptiFineVersionGrouper(_releaseParser);
        var entries = new[]
        {
            new GameDownload.DlOptiFineListEntry(displayName: "26.3 K3", inherit: "26.3"),
            new GameDownload.DlOptiFineListEntry(displayName: "26.2 K2 pre5", isPreview: true, inherit: "26.2"),
            new GameDownload.DlOptiFineListEntry(displayName: "26.2 K2 pre4", isPreview: true, inherit: "26.2"),
            new GameDownload.DlOptiFineListEntry(displayName: "26.1.2 K1 pre2", isPreview: true, inherit: "26.1.2"),
            new GameDownload.DlOptiFineListEntry(displayName: "26.1.2 K1 pre1", isPreview: true, inherit: "26.1.2"),
            new GameDownload.DlOptiFineListEntry(displayName: "1.21.4 J3", inherit: "1.21.4"),
            new GameDownload.DlOptiFineListEntry(displayName: "1.8 H6", inherit: "1.8.0"),
            new GameDownload.DlOptiFineListEntry(displayName: "26.1-snapshot-1 K1 pre1", isPreview: true, inherit: "26.1-snapshot-1"),
            new GameDownload.DlOptiFineListEntry(displayName: "24w14a J1 pre1", isPreview: true, inherit: "24w14a")
        };

        var groups = grouper.Group(entries);

        Assert.AreSequenceEqual(
            [OptiFineVersionGrouper.SnapshotGroupKey, "26.3", "26.2", "26.1", "1.21", "1.8"],
            [.. groups.Select(group => group.Key)]);
        Assert.IsTrue(groups[0].IsSpecial);
        Assert.IsTrue(groups.Skip(1).All(group => !group.IsSpecial));

        Assert.AreSequenceEqual(
            ["26.1-snapshot-1 K1 pre1", "24w14a J1 pre1"],
            [.. groups[0].Entries.Select(entry => entry.DisplayName)]);
        Assert.AreSequenceEqual(
            ["26.2 K2 pre5", "26.2 K2 pre4"],
            [.. groups[2].Entries.Select(entry => entry.DisplayName)]);
        Assert.AreSequenceEqual(
            ["26.1.2 K1 pre2", "26.1.2 K1 pre1"],
            [.. groups[3].Entries.Select(entry => entry.DisplayName)]);
    }

    [TestMethod]
    public void OptiFineVersionGrouper_OmitsSnapshotGroupWhenOnlyReleasesExist()
    {
        ILoaderVersionGrouper<GameDownload.DlOptiFineListEntry> grouper =
            new OptiFineVersionGrouper(_releaseParser);
        var entries = new[]
        {
            new GameDownload.DlOptiFineListEntry(displayName: "26.3 K3", inherit: "26.3"),
            new GameDownload.DlOptiFineListEntry(displayName: "26.2 K2 pre5", isPreview: true, inherit: "26.2"),
            new GameDownload.DlOptiFineListEntry(displayName: "26.1.2 K1 pre2", isPreview: true, inherit: "26.1.2")
        };

        var groups = grouper.Group(entries);

        Assert.AreSequenceEqual(
            ["26.3", "26.2", "26.1"],
            [.. groups.Select(group => group.Key)]);
        Assert.IsTrue(groups.All(group => !group.IsSpecial));
    }

    [TestMethod]
    public void LiteLoaderVersionGrouper_SortsReleaseGroupsDescendingWithUnknownLast()
    {
        ILoaderVersionGrouper<GameDownload.DlLiteLoaderListEntry> grouper =
            new LiteLoaderVersionGrouper(_releaseParser);
        var entries = new[]
        {
            new GameDownload.DlLiteLoaderListEntry(inherit: "1.8"),
            new GameDownload.DlLiteLoaderListEntry(inherit: "1.12.2"),
            new GameDownload.DlLiteLoaderListEntry(inherit: "1.12"),
            new GameDownload.DlLiteLoaderListEntry(inherit: "1.12-SNAPSHOT")
        };

        var groups = grouper.Group(entries);

        Assert.AreSequenceEqual(
            ["1.12", "1.8", LiteLoaderVersionGrouper.UnknownGroupKey],
            [.. groups.Select(group => group.Key)]);
        Assert.IsFalse(groups[0].IsSpecial);
        Assert.IsTrue(groups[2].IsSpecial);
        Assert.AreSequenceEqual(
            ["1.12.2", "1.12"],
            [.. groups[0].Entries.Select(entry => entry.Inherit)]);
    }

    [TestMethod]
    public void MinecraftVersionGrouper_SortsDropAndLegacyVersionsDescending()
    {
        ILoaderVersionGrouper<GameDownload.DlNeoForgeListEntry> grouper =
            new MinecraftVersionGrouper<GameDownload.DlNeoForgeListEntry>(entry => entry.Inherit);
        var entries = new[]
        {
            new GameDownload.DlNeoForgeListEntry("21.1.10"),
            new GameDownload.DlNeoForgeListEntry("26.1.0.5-beta"),
            new GameDownload.DlNeoForgeListEntry("1.20.1-47.1.99"),
            new GameDownload.DlNeoForgeListEntry("26.2.0.1")
        };

        var groups = grouper.Group(entries);

        Assert.AreSequenceEqual(
            ["26.2", "26.1", "1.21.1", "1.20.1"],
            [.. groups.Select(group => group.Key)]);
    }

    [TestMethod]
    public void FeaturedSelectors_PickExpectedPrimaryAndSecondaryEntries()
    {
        ILoaderFeaturedSelector<GameDownload.DlNeoForgeListEntry> neoSelector =
            new NeoForgeFeaturedSelector();
        var betaNewer = new GameDownload.DlNeoForgeListEntry("21.1.10-beta");
        var betaOlder = new GameDownload.DlNeoForgeListEntry("21.1.9-beta");
        var stableNewer = new GameDownload.DlNeoForgeListEntry("21.1.8");
        var betaAfterStable = new GameDownload.DlNeoForgeListEntry("21.1.7-beta");

        var neoFeatured = neoSelector.Select([betaNewer, betaOlder, stableNewer, betaAfterStable]);
        Assert.AreSame(stableNewer, neoFeatured.Primary);
        Assert.AreSame(betaNewer, neoFeatured.Secondary);

        var singleNeo = neoSelector.Select([stableNewer]);
        Assert.IsNull(singleNeo.Primary);
        Assert.IsNull(singleNeo.Secondary);

        ILoaderFeaturedSelector<GameDownload.DlForgeVersionEntry> forgeSelector =
            new ForgeFeaturedSelector();
        var latestForge = new GameDownload.DlForgeVersionEntry("47.3.0", null, "1.20.1");
        var recommendedForge = new GameDownload.DlForgeVersionEntry("47.2.0", null, "1.20.1")
        {
            IsRecommended = true
        };
        var forgeFeatured = forgeSelector.Select([latestForge, recommendedForge]);
        Assert.AreSame(recommendedForge, forgeFeatured.Primary);
        Assert.AreSame(latestForge, forgeFeatured.Secondary);
    }

    [TestMethod]
    public void OptiFineEntry_InheritAndCompatParsing_AreNormalizedSafely()
    {
        var legacyZero = new GameDownload.DlOptiFineListEntry(inherit: "1.8.0");
        Assert.AreEqual("1.8", legacyZero.Inherit);

        var twoSegmentZero = new GameDownload.DlOptiFineListEntry(inherit: "26.0");
        Assert.AreEqual("26.0", twoSegmentZero.Inherit);

        var neoEntry = new GameDownload.DlOptiFineListEntry();
        GameDownload.DlOptiFineListEntry.ApplyCompatRequirement(neoEntry, "NeoForge #119");
        Assert.IsNull(neoEntry.RequiredForgeVersion);
        Assert.AreEqual("119", neoEntry.RequiredNeoForgeVersion);

        var neoShortEntry = new GameDownload.DlOptiFineListEntry();
        GameDownload.DlOptiFineListEntry.ApplyCompatRequirement(neoShortEntry, "Neo #119");
        Assert.IsNull(neoShortEntry.RequiredForgeVersion);
        Assert.AreEqual("119", neoShortEntry.RequiredNeoForgeVersion);

        var incompatibleEntry = new GameDownload.DlOptiFineListEntry();
        GameDownload.DlOptiFineListEntry.ApplyCompatRequirement(incompatibleEntry, "Forge N/A");
        Assert.IsNull(incompatibleEntry.RequiredForgeVersion);
        Assert.IsNull(incompatibleEntry.RequiredNeoForgeVersion);
    }
}
