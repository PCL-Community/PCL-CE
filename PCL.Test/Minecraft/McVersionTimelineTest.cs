using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.Minecraft.Java;
using PCL.Core.Minecraft.Versioning;

namespace PCL.Test.Minecraft;

[TestClass]
public sealed class McVersionTimelineTest
{
    [TestMethod]
    public void Timeline_OrdersKnownFutureAndAliasVersions()
    {
        var timeline = new McVersionTimeline(McVersionTimelineStore.LoadEmbeddedVersions());
        Assert.IsTrue(timeline.Release10Index > 0);
        Assert.AreEqual("1.0", timeline.Versions[timeline.Release10Index]);

        // 同时间戳自然序破平与真实时间线交错顺序
        Assert.IsTrue(timeline.Compare("1.4.5", "1.4.6") < 0);
        Assert.IsTrue(timeline.Compare("24w14potato", "24w14a") < 0);
        Assert.IsTrue(timeline.Compare("26.2-snapshot-1", "26.1.2") < 0);
        Assert.IsTrue(timeline.Compare("26.1.2", "26.2-snapshot-2") < 0);

        // 别名标准化
        Assert.AreEqual(0, timeline.Compare("1.8.0", "1.8"));
        Assert.AreEqual(0, timeline.Compare("20w14∞", "20w14infinite"));
        Assert.AreEqual(0, timeline.Compare("25w45a_unobfuscated", "25w45a"));
        Assert.AreEqual(0, timeline.Compare("26.9.0", "26.9"));

        // 未收录补丁锚定在所属家族内
        Assert.IsTrue(timeline.Compare("26.1.2", "26.1.3") < 0);
        Assert.IsTrue(timeline.Compare("26.1.3", "26.2") < 0);

        // 整个家族未收录的未来版本按结构化顺序排在清单之后
        string[] futureChain =
        [
            "26.4.1",
            "26.9-snapshot-1",
            "26.9-snapshot-2",
            "26.9-snapshot-10",
            "26.9-pre-1",
            "26.9-rc-1",
            "26.9",
            "26.9.1-rc-1",
            "26.9.1",
            "26.10",
            "27.1-snapshot-1",
            "27.1"
        ];
        for (var i = 0; i < futureChain.Length - 1; i++)
            Assert.AreEqual(-1, timeline.Compare(futureChain[i], futureChain[i + 1]), $"{futureChain[i]} < {futureChain[i + 1]}");

        // 两位次版本家族不碰撞（避免旧 Drop 26*10+10 == 270）
        Assert.IsTrue(McVersionNormalizer.TryGetReleaseFamily("26.10.1", out var fam2610));
        Assert.IsTrue(McVersionNormalizer.TryGetReleaseFamily("27.0", out var fam270));
        Assert.AreEqual("26.10", fam2610);
        Assert.AreEqual("27.0", fam270);
        Assert.IsTrue(timeline.Compare(fam2610, fam270) < 0);
    }

    [TestMethod]
    public void Timeline_MaintainsStrictWeakOrdering()
    {
        var timeline = new McVersionTimeline(McVersionTimelineStore.LoadEmbeddedVersions());
        string?[] samples =
        [
            "rd-132211", "b1.8.2", "1.0.0-rc1", "1.0", "1.8.0", "1.8",
            "1.14-pre1", "1.14 Pre-Release 1", "24w14potato", "24w14a",
            "26.1.2", "26.1.3", "26.4.1", "26.9-snapshot-1", "26.9",
            "26.10", "27w01a", "custom-pack-v1", "Unknown", null
        ];

        for (var i = 0; i < samples.Length; i++)
        {
            Assert.AreEqual(0, timeline.Compare(samples[i], samples[i]));
            for (var j = i + 1; j < samples.Length; j++)
                Assert.AreEqual(-timeline.Compare(samples[i], samples[j]), timeline.Compare(samples[j], samples[i]));
        }

        var sorted = samples.OrderBy(s => s, Comparer<string?>.Create(timeline.Compare)).ToArray();
        for (var i = 0; i < sorted.Length; i++)
            for (var j = i + 1; j < sorted.Length; j++)
                Assert.IsTrue(timeline.Compare(sorted[i], sorted[j]) <= 0, $"{sorted[i]} <= {sorted[j]}");
    }

    [TestMethod]
    public void Classifier_HandlesCategoriesAndSpecialCases()
    {
        var timeline = new McVersionTimeline(McVersionTimelineStore.LoadEmbeddedVersions());

        // 远古版（已知早于 1.0 + 未收录 Beta）
        Assert.AreEqual(McVersionCategory.BeforeRelease, McVersionClassifier.Classify("rd-132211", timeline: timeline));
        Assert.AreEqual(McVersionCategory.BeforeRelease, McVersionClassifier.Classify("1.0.0-rc2-3", timeline: timeline));
        Assert.AreEqual(McVersionCategory.BeforeRelease, McVersionClassifier.Classify("b1.8.2", timeline: timeline));

        // 愚人节（硬编码优先于快照/远古 + 4 月 1 日未来快照），但 4 月 1 日发布的纯数字正式版不误判
        Assert.AreEqual(McVersionCategory.AprilFools, McVersionClassifier.Classify("15w14a", timeline: timeline));
        Assert.AreEqual(McVersionCategory.AprilFools, McVersionClassifier.Classify("26w14a", timeline: timeline));
        Assert.AreEqual(
            McVersionCategory.AprilFools,
            McVersionClassifier.Classify("27w14a", new DateTime(2027, 4, 1, 12, 0, 0, DateTimeKind.Utc), timeline));
        Assert.AreEqual(
            McVersionCategory.Release,
            McVersionClassifier.Classify("26.1.1", new DateTime(2026, 4, 1, 9, 6, 36, DateTimeKind.Utc), timeline));

        // 预览版（周快照、特例命名、实验快照、未来快照）
        foreach (var snap in new[] { "24w14a", "13w12~", "1.2", "1.18_experimental-snapshot-1", "26.9-snapshot-1", "pending" })
            Assert.AreEqual(McVersionCategory.Snapshot, McVersionClassifier.Classify(snap, timeline: timeline), snap);

        // 正式版（含官方曾误标为 snapshot 的 1.3 及未来正式版 26.9）
        foreach (var rel in new[] { "1.0", "1.3", "26.4.1", "26.9" })
            Assert.AreEqual(McVersionCategory.Release, McVersionClassifier.Classify(rel, timeline: timeline), rel);
    }

    [TestMethod]
    public async Task ListGenerator_MergesAndFailsAtomically()
    {
        const string PrimaryJson = """{"versions":[{"id":"1.4.6","releaseTime":"2012-12-19T22:00:00+00:00"},{"id":"1.4.5","releaseTime":"2012-12-19T22:00:00+00:00"},{"id":"1.0","releaseTime":"2011-11-17T22:00:00+00:00"}]}""";
        const string UvmcJson = """{"versions":[{"id":"c0.27_st","releaseTime":"2009-10-24T24:00:00+00:00"},{"id":"1.2","releaseTime":"2012-02-29T00:00:00+00:00"}]}""";

        var ok = await McVersionListGenerator.FetchAsync(
            (url, _) => Task.FromResult(url.Contains("unlisted-versions") ? UvmcJson : PrimaryJson));
        Assert.AreSequenceEqual(["c0.27_st", "1.0", "1.2", "1.4.5", "1.4.6"], [.. ok]);

        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() =>
            McVersionListGenerator.FetchAsync((url, _) =>
                url.Contains("unlisted-versions")
                    ? Task.FromResult(UvmcJson)
                    : Task.FromException<string>(new InvalidOperationException("primary down"))));

        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() =>
            McVersionListGenerator.FetchAsync((url, _) =>
                url.Contains("unlisted-versions")
                    ? Task.FromException<string>(new InvalidOperationException("uvmc down"))
                    : Task.FromResult(PrimaryJson)));
    }

    [TestMethod]
    public async Task TimelineStore_AppliesCacheFallbackAndLengthMismatchUpdate()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "pcl-timeline-test-" + Guid.NewGuid().ToString("N"));
        var cachePath = Path.Combine(tempDir, "mc-versions.txt");
        try
        {
            Directory.CreateDirectory(tempDir);
            string[] embedded = ["b1.7.3", "1.0", "1.20.5", "26.4.1"];

            // 缓存短于内嵌 -> 用内嵌
            File.WriteAllText(cachePath, "b1.7.3\n1.0\n");
            var shortStore = new McVersionTimelineStore(cachePath, embedded);
            Assert.AreEqual(4, shortStore.Current.Count);

            // 缓存长于内嵌 -> 启动即用缓存；拉取失败时维持不变
            File.WriteAllText(cachePath, "b1.7.3\n1.0\n1.20.5\n26.4.1\n26.5\n");
            var store = new McVersionTimelineStore(cachePath, embedded);
            Assert.AreEqual(5, store.Current.Count);
            Assert.IsFalse(await store.RefreshAsync((_, _) => Task.FromException<string>(new InvalidOperationException("offline"))));
            Assert.AreEqual(5, store.Current.Count);

            const string Uvmc = """{"versions":[{"id":"b1.7.3","releaseTime":"2011-07-07T22:00:00+00:00"}]}""";
            const string FivePrimary = """{"versions":[{"id":"1.0","releaseTime":"2011-11-17T22:00:00+00:00"},{"id":"1.20.5","releaseTime":"2024-04-23T11:54:12+00:00"},{"id":"26.4.1","releaseTime":"2026-12-17T14:36:40+00:00"},{"id":"26.5","releaseTime":"2027-03-01T12:00:00+00:00"}]}""";
            const string SixPrimary = """{"versions":[{"id":"1.0","releaseTime":"2011-11-17T22:00:00+00:00"},{"id":"1.20.5","releaseTime":"2024-04-23T11:54:12+00:00"},{"id":"26.4.1","releaseTime":"2026-12-17T14:36:40+00:00"},{"id":"26.5","releaseTime":"2027-03-01T12:00:00+00:00"},{"id":"26.9","releaseTime":"2027-09-01T12:00:00+00:00"}]}""";
            const string ThreePrimary = """{"versions":[{"id":"1.0","releaseTime":"2011-11-17T22:00:00+00:00"},{"id":"26.4.1","releaseTime":"2026-12-17T14:36:40+00:00"}]}""";

            // 长度相同（5 == 5）-> 不重写缓存
            var mtime = File.GetLastWriteTimeUtc(cachePath);
            Assert.IsTrue(await store.RefreshAsync((url, _) => Task.FromResult(url.Contains("unlisted-versions") ? Uvmc : FivePrimary), force: true));
            Assert.AreEqual(mtime, File.GetLastWriteTimeUtc(cachePath));

            // 长度变长（6 != 5）-> 更新缓存与活跃时间线并触发事件
            McVersionTimeline? notified = null;
            store.TimelineUpdated += t => notified = t;
            Assert.IsTrue(await store.RefreshAsync((url, _) => Task.FromResult(url.Contains("unlisted-versions") ? Uvmc : SixPrimary), force: true));
            Assert.IsNotNull(notified);
            Assert.AreEqual(6, store.Current.Count);
            Assert.AreEqual(6, McVersionListGenerator.ParseLines(File.ReadAllText(cachePath)).Count);

            // 长度变短且 >= 内嵌（5 != 6）-> 同步更新缓存与活跃时间线
            notified = null;
            Assert.IsTrue(await store.RefreshAsync((url, _) => Task.FromResult(url.Contains("unlisted-versions") ? Uvmc : FivePrimary), force: true));
            Assert.IsNotNull(notified);
            Assert.AreEqual(5, store.Current.Count);
            Assert.AreEqual(5, McVersionListGenerator.ParseLines(File.ReadAllText(cachePath)).Count);

            // 长度变短且 < 内嵌（3 != 5）-> 更新缓存，但活跃时间线回退内嵌
            notified = null;
            Assert.IsTrue(await store.RefreshAsync((url, _) => Task.FromResult(url.Contains("unlisted-versions") ? Uvmc : ThreePrimary), force: true));
            Assert.IsNotNull(notified);
            Assert.AreEqual(3, McVersionListGenerator.ParseLines(File.ReadAllText(cachePath)).Count);
            Assert.AreEqual(4, store.Current.Count);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, true);
        }
    }

    [TestMethod]
    public void CompProject_HandlesFutureFamilyAndLegacyDropsCache()
    {
        var project = new Comp.CompProject(JsonNode.Parse(
            """
            {
                "project_type": "mod",
                "project_id": "future-mod",
                "slug": "future-mod",
                "title": "Future Mod",
                "loaders": ["fabric", "neoforge"],
                "categories": ["optimization"],
                "game_versions": ["26.9-snapshot-1", "26.9", "26.9.1", "26.4.1", "26.3"]
            }
            """)!.AsObject());

        Assert.AreSequenceEqual(["26.9", "26.4", "26.3"], project.VersionFamilies);
        Assert.AreSequenceEqual(["26.9", "26.4", "26.3"], new Comp.CompProject(project.ToJson()).VersionFamilies);
        Assert.AreEqual("26.9, 26.4, 26.3", project.BuildVersionDescription(showMcVersionDesc: true, showLoaderDesc: false));

        var legacyCached = new Comp.CompProject(JsonNode.Parse(
            """
            {
                "DataSource": "Modrinth",
                "Type": 0,
                "Slug": "legacy-mod",
                "Id": "legacy-mod",
                "RawName": "Legacy Mod",
                "Description": "Cached by old schema",
                "Website": "https://modrinth.com/mod/legacy-mod",
                "DownloadCount": 100,
                "Tags": ["Download.Comp.Category.Optimization"],
                "Drops": [261, 210, 200, 120, 0]
            }
            """)!.AsObject());
        Assert.AreSequenceEqual(["26.1", "1.21", "1.20", "1.12", "1.0"], legacyCached.VersionFamilies);
    }

    [TestMethod]
    public void VersionStringComparer_OrdersNumericAndPrereleaseTokens()
    {
        Assert.IsTrue(VersionStringComparer.CompareVersion("36.2.25", "34.0.0") > 0);
        Assert.IsTrue(VersionStringComparer.CompareVersion("26.2 K2 pre5", "26.2 K2 pre4") > 0);
        Assert.IsTrue(VersionStringComparer.CompareVersion("21.1.10", "21.1.10-beta") > 0);
    }

    [TestMethod]
    public void JavaVersionPolicy_HandlesKeyBoundariesAndEdgeCases()
    {
        var timeline = new McVersionTimeline(McVersionTimelineStore.LoadEmbeddedVersions());

        Assert.AreEqual(McJavaVersionPolicy.Java25Min, McJavaVersionPolicy.GetVanillaRange("26.1-snapshot-1", timeline).Min);
        Assert.AreEqual(McJavaVersionPolicy.Java25Min, McJavaVersionPolicy.GetVanillaRange("26.9", timeline).Min);
        Assert.AreEqual(McJavaVersionPolicy.Java21Min, McJavaVersionPolicy.GetVanillaRange("24w14a", timeline).Min);
        Assert.AreEqual(McJavaVersionPolicy.Java17Min, McJavaVersionPolicy.GetVanillaRange("24w14potato", timeline).Min);
        Assert.AreEqual(McJavaVersionPolicy.Java8Max, McJavaVersionPolicy.GetVanillaRange("1.5.2", timeline).Max);
        Assert.AreEqual(JavaVersionRange.Unrestricted, McJavaVersionPolicy.GetVanillaRange("pending", timeline));
        Assert.AreEqual(JavaVersionRange.Unrestricted, McJavaVersionPolicy.GetVanillaRange("MyCustomForgePack", timeline));
        Assert.AreEqual(
            McJavaVersionPolicy.Java8Max,
            McJavaVersionPolicy.ApplyForgeRange(JavaVersionRange.Unrestricted, "MyCustomForgePack", "14.23.5.2860", false, timeline).Max);
        Assert.AreEqual(
            JavaVersionRange.Unrestricted,
            McJavaVersionPolicy.ApplyFabricRange(JavaVersionRange.Unrestricted, "MyCustomPack", timeline));
        Assert.AreEqual(
            McJavaVersionPolicy.Java8U60,
            McJavaVersionPolicy.GetForgelikeInstallerMinJava("MyCustomForgePack", "Forge", null, timeline));

        // Cleanroom 0.5 边界（含 2 段与 3 段版本号）与 LabyMod 解除旧版上限
        var cleanroom04 = McJavaVersionPolicy.ApplyCleanroomRange(
            McJavaVersionPolicy.GetVanillaRange("1.12.2", timeline), "0.4.99-alpha", out var parsed04);
        var cleanroom05 = McJavaVersionPolicy.ApplyCleanroomRange(
            McJavaVersionPolicy.GetVanillaRange("1.12.2", timeline), "0.5.0-alpha", out var parsed05);
        Assert.IsTrue(parsed04 && parsed05);
        Assert.AreEqual(McJavaVersionPolicy.Java21Min, cleanroom04.Min);
        Assert.AreEqual(McJavaVersionPolicy.Java25Min, cleanroom05.Min);

        var labyMod189 = McJavaVersionPolicy.ApplyLabyModRange(
            McJavaVersionPolicy.ApplyOptiFineRange(
                McJavaVersionPolicy.GetVanillaRange("1.8.9", timeline), "1.8.9", timeline));
        Assert.AreEqual(McJavaVersionPolicy.Java21Min, labyMod189.Min);
        Assert.AreEqual(JavaVersionRange.Unrestricted.Max, labyMod189.Max);
    }

    [TestMethod]
    public void CompVersionGrouping_GroupsAprilFoolsFutureAndSortsCards()
    {
        var timeline = new McVersionTimeline(McVersionTimelineStore.LoadEmbeddedVersions());

        Assert.AreEqual(
            CompVersionGrouping.AprilFoolsGroupKey,
            CompVersionGrouping.GetGroupKey("24w14potato", groupedByFamily: true, foldOld: true, timeline));
        Assert.AreEqual(
            "26.9",
            CompVersionGrouping.GetGroupKey("26.9-snapshot-1", groupedByFamily: true, foldOld: false, timeline));
        Assert.AreEqual(
            "26.9-snapshot-1",
            CompVersionGrouping.GetGroupKey("26.9-snapshot-1", groupedByFamily: false, foldOld: false, timeline));

        string[] unsortedCards =
        [
            CompVersionGrouping.OtherGroupKey,
            "1.14 Pre-Release 1",
            CompVersionGrouping.AprilFoolsGroupKey,
            "Fabric 1.21.4",
            CompVersionGrouping.OldGroupKey,
            "26.9",
            CompVersionGrouping.SnapshotGroupKey,
            CompVersionGrouping.TargetGroupKey,
            "NeoForge 1.21.4"
        ];
        var sortedCards = unsortedCards
            .OrderBy(key => key, Comparer<string>.Create((x, y) =>
                CompVersionGrouping.CompareCardKeys(x, y, CompVersionGrouping.TargetGroupKey, timeline)))
            .ToArray();
        Assert.AreSequenceEqual(
            [
                CompVersionGrouping.TargetGroupKey,
                "26.9",
                "NeoForge 1.21.4",
                "Fabric 1.21.4",
                "1.14 Pre-Release 1",
                CompVersionGrouping.SnapshotGroupKey,
                CompVersionGrouping.AprilFoolsGroupKey,
                CompVersionGrouping.OldGroupKey,
                CompVersionGrouping.OtherGroupKey
            ],
            sortedCards);

        // CurseForge 解析保留愚人节版本、过滤加载器标签
        var curseForgeVersions = Comp.CompFile.BuildCurseForgeGameVersions(
            ["fabric", "client", "24w14potato", "20w14infinite"],
            Comp.CompType.Mod);
        CollectionAssert.Contains(curseForgeVersions, "24w14potato");
        CollectionAssert.Contains(curseForgeVersions, "20w14infinite");
        CollectionAssert.DoesNotContain(curseForgeVersions, "fabric");
    }
}
