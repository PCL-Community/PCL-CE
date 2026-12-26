using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.Minecraft.Java;
using PCL.Core.Minecraft.Versioning;
using PCL.Download.Loaders;
using PCL.Install.Selection;

namespace PCL.Test.Minecraft;

[TestClass]
public sealed class McVersionTimelineTest
{
    [TestMethod]
    public void EmbeddedTimeline_ContainsExpectedChronologicalOrderAndTieBreaks()
    {
        var embedded = McVersionTimelineStore.LoadEmbeddedVersions();
        Assert.IsTrue(embedded.Count >= 1100, $"内嵌清单应包含完整的官方 + UVMC 历史版本，当前仅 {embedded.Count} 行");
        Assert.AreEqual("rd-132211", embedded[0]);

        var timeline = new McVersionTimeline(embedded);
        Assert.IsTrue(timeline.Release10Index > 100);
        Assert.AreEqual("1.0", timeline.Versions[timeline.Release10Index]);

        // 同时间戳版本按自然版本号升序：1.4.5 早于 1.4.6，12w07a 早于 12w07b
        Assert.IsTrue(timeline.Compare("1.4.5", "1.4.6") < 0);
        Assert.IsTrue(timeline.Compare("12w07a", "12w07b") < 0);
        Assert.IsTrue(timeline.Compare("b1.8-pre1-1", "b1.8-pre1-2") < 0);

        // 真实时间线顺序验证
        Assert.IsTrue(timeline.Compare("rd-132211", "b1.7.3") < 0);
        Assert.IsTrue(timeline.Compare("b1.7.3", "1.0.0-rc2-3") < 0);
        Assert.IsTrue(timeline.Compare("1.0.0-rc2-3", "1.0") < 0);
        Assert.IsTrue(timeline.Compare("1.0", "1.1") < 0);
        Assert.IsTrue(timeline.Compare("13w16a", "1.5.2") < 0);
        Assert.IsTrue(timeline.Compare("1.5.2", "13w17a") < 0);
        Assert.IsTrue(timeline.Compare("13w17a", "13w23b") < 0);
        Assert.IsTrue(timeline.Compare("1.20.3", "1.20.4") < 0);
        Assert.IsTrue(timeline.Compare("24w14potato", "24w14a") < 0);
        Assert.IsTrue(timeline.Compare("24w14a", "1.20.5") < 0);
        Assert.IsTrue(timeline.Compare("1.21.11", "26.1-snapshot-1") < 0);
        Assert.IsTrue(timeline.Compare("26.1", "26.1.1") < 0);
        Assert.IsTrue(timeline.Compare("26.1.1", "26w14a") < 0);
        Assert.IsTrue(timeline.Compare("26.2-snapshot-1", "26.1.2") < 0);
        Assert.IsTrue(timeline.Compare("26.1.2", "26.2-snapshot-2") < 0);
        Assert.IsTrue(timeline.Compare("26.2", "26.4.1") < 0);

        // 别名标准化
        Assert.AreEqual(0, timeline.Compare("1.8.0", "1.8"));
        Assert.AreEqual(0, timeline.Compare("1.0.0", "1.0"));
        Assert.AreEqual(0, timeline.Compare("20w14∞", "20w14infinite"));
        Assert.AreEqual(0, timeline.Compare("2.0_blue", "2point0_blue"));
        Assert.AreEqual(0, timeline.Compare("25w45a_unobfuscated", "25w45a"));
    }

    [TestMethod]
    public void FutureVersionNotInTimeline_OrdersAndClassifiesCorrectly()
    {
        var timeline = new McVersionTimeline(McVersionTimelineStore.LoadEmbeddedVersions());

        // 确认 26.9 整个版本家族确实不在当前本地清单中
        Assert.IsFalse(timeline.IsKnown("26.9"));
        Assert.IsFalse(timeline.IsKnown("26.9-snapshot-1"));
        Assert.IsFalse(timeline.IsKnown("26.9.1"));
        Assert.IsFalse(timeline.IsKnown("26.10"));
        Assert.IsFalse(timeline.IsKnown("27.1"));

        // 严格递增链：从远古版到清单最新再到未来新家族
        string[] ordered =
        [
            "rd-132211",
            "b1.7.3",
            "1.0.0-rc2-3",
            "1.0",
            "1.5.2",
            "1.12.2",
            "1.20.3",
            "24w14a",
            "1.20.5",
            "1.21.11",
            "26.1",
            "26.1.2",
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

        for (var i = 0; i < ordered.Length; i++)
        {
            Assert.AreEqual(0, timeline.Compare(ordered[i], ordered[i]), $"自反性失败：{ordered[i]}");
            for (var j = i + 1; j < ordered.Length; j++)
            {
                Assert.AreEqual(-1, timeline.Compare(ordered[i], ordered[j]), $"期望 {ordered[i]} < {ordered[j]}");
                Assert.AreEqual(1, timeline.Compare(ordered[j], ordered[i]), $"期望 {ordered[j]} > {ordered[i]}");
            }
        }

        // 26.9.0 与 26.9 等价
        Assert.AreEqual(0, timeline.Compare("26.9.0", "26.9"));

        // 未收录的已存在家族补丁（如 26.1.3 应紧跟 26.1.2 之后、26.2 之前）
        Assert.IsTrue(timeline.Compare("26.1.2", "26.1.3") < 0);
        Assert.IsTrue(timeline.Compare("26.1.3", "26.2") < 0);

        // 26.9 系列分类正确，不会被误判为远古版
        Assert.IsFalse(timeline.IsBeforeRelease10("26.9"));
        Assert.IsFalse(timeline.IsBeforeRelease10("26.9-snapshot-1"));
        Assert.AreEqual(McVersionCategory.Release, McVersionClassifier.Classify("26.9", timeline: timeline));
        Assert.AreEqual(McVersionCategory.Release, McVersionClassifier.Classify("26.9.1", timeline: timeline));
        Assert.AreEqual(McVersionCategory.Snapshot, McVersionClassifier.Classify("26.9-snapshot-1", timeline: timeline));
        Assert.AreEqual(McVersionCategory.Snapshot, McVersionClassifier.Classify("26.9-pre-1", timeline: timeline));
        Assert.AreEqual(McVersionCategory.Snapshot, McVersionClassifier.Classify("26.9-rc-1", timeline: timeline));
        Assert.AreEqual(
            McVersionCategory.Release,
            McVersionClassifier.Classify("26.9.1", new DateTime(2026, 4, 1, 10, 0, 0, DateTimeKind.Utc), timeline));

        // 26.10 与 27.0 的主版本家族不会像旧 Drop (26*10+10 == 270) 一样碰撞
        Assert.IsTrue(McVersionNormalizer.TryGetReleaseFamily("26.10.1", out var fam2610));
        Assert.IsTrue(McVersionNormalizer.TryGetReleaseFamily("27.0", out var fam270));
        Assert.AreEqual("26.10", fam2610);
        Assert.AreEqual("27.0", fam270);
        Assert.AreNotEqual(fam2610, fam270);
        Assert.IsTrue(timeline.Compare(fam2610, fam270) < 0);
    }

    [TestMethod]
    public void Compare_MaintainsStrictWeakOrderingAcrossMixedKnownAndUnknownVersions()
    {
        var timeline = new McVersionTimeline(McVersionTimelineStore.LoadEmbeddedVersions());
        string?[] samples =
        [
            "rd-132211", "b1.7.3", "b1.8.2", "1.0.0-rc1", "1.0", "1.2", "1.4.5", "1.4.6",
            "13w16a", "1.5.2", "1.8.0", "1.8", "1.14-pre1", "1.14 Pre-Release 1", "1.21.11",
            "1.21.12", "20w14∞", "24w14potato", "24w14a", "26.1", "26.1.2", "26.1.3",
            "26.2-snapshot-1", "26.4.1", "26.9-snapshot-1", "26.9", "26.9.1", "26.10", "27.1",
            "27w01a", "custom-pack-v1", "Unknown", null
        ];

        for (var i = 0; i < samples.Length; i++)
        {
            Assert.AreEqual(0, timeline.Compare(samples[i], samples[i]));
            for (var j = 0; j < samples.Length; j++)
            {
                var ij = timeline.Compare(samples[i], samples[j]);
                var ji = timeline.Compare(samples[j], samples[i]);
                Assert.AreEqual(-ij, ji, $"反对称性失败：{samples[i]} vs {samples[j]}");
            }
        }

        // 排序后校验全局传递性
        var sorted = samples.OrderBy(s => s, Comparer<string?>.Create(timeline.Compare)).ToArray();
        for (var i = 0; i < sorted.Length; i++)
            for (var j = i + 1; j < sorted.Length; j++)
                Assert.IsTrue(
                    timeline.Compare(sorted[i], sorted[j]) <= 0,
                    $"传递性失败：{sorted[i]} 应 <= {sorted[j]}");
    }

    [TestMethod]
    public void Classifier_ClassifiesBeforeReleaseSnapshotAprilFoolsAndCorrectedReleases()
    {
        var timeline = new McVersionTimeline(McVersionTimelineStore.LoadEmbeddedVersions());

        // 远古版本（权威清单中在 1.0 之前的全部条目，以及未收录的旧 Beta）
        foreach (var old in new[] { "rd-132211", "c0.30_01c", "in-20100223", "inf-20100618", "a1.2.6", "b1.7.3", "b1.9-pre6", "1.0.0-rc1", "1.0.0-rc2-3", "b1.8.2" })
            Assert.AreEqual(McVersionCategory.BeforeRelease, McVersionClassifier.Classify(old, timeline: timeline), old);

        // 愚人节版本（硬编码特征 + 4 月 1 日未知快照）
        foreach (var fool in new[] { "2point0_blue", "2.0_red", "15w14a", "1.RV-Pre1", "3D Shareware v1.34", "20w14infinite", "20w14∞", "22w13oneblockatatime", "23w13a_or_b", "24w14potato", "25w14craftmine", "26w14a" })
            Assert.AreEqual(McVersionCategory.AprilFools, McVersionClassifier.Classify(fool, timeline: timeline), fool);

        Assert.AreEqual(
            McVersionCategory.AprilFools,
            McVersionClassifier.Classify("27w14a", new DateTime(2027, 4, 1, 12, 0, 0, DateTimeKind.Utc), timeline));

        // 恰好在 4 月 1 日发布的常规正式版 26.1.1 不应被误判为愚人节
        Assert.AreEqual(
            McVersionCategory.Release,
            McVersionClassifier.Classify("26.1.1", new DateTime(2026, 4, 1, 9, 6, 36, DateTimeKind.Utc), timeline));

        // 预览版（关键字、周快照及不规范命名修正）
        foreach (var snap in new[] { "11w47a", "13w12~", "1.2", "1.14 Pre-Release 2", "1_14_combat-212796", "1_16_combat-6", "1.18_experimental-snapshot-1", "1.19_deep_dark_experimental_snapshot-1", "24w14a", "25w45a_unobfuscated", "26.1-snapshot-1", "26.4-pre-3", "26.4.1-rc-4", "pending" })
            Assert.AreEqual(McVersionCategory.Snapshot, McVersionClassifier.Classify(snap, timeline: timeline), snap);

        // 正式版（含 Mojang 官方曾误标为 snapshot 的 1.3 / 1.4 / 1.5 / 1.6 / 1.7 等版本）
        foreach (var rel in new[] { "1.0", "1.1", "1.2.5", "1.3", "1.4", "1.5", "1.6", "1.7", "1.12.2", "1.21.11", "26.1", "26.4", "26.4.1" })
            Assert.AreEqual(McVersionCategory.Release, McVersionClassifier.Classify(rel, timeline: timeline), rel);
    }

    [TestMethod]
    public async Task TimelineGenerator_FailsAtomicallyIfEitherSourceFails()
    {
        const string PrimaryJson = """
            {
              "versions": [
                { "id": "1.4.6", "type": "release", "releaseTime": "2012-12-19T22:00:00+00:00" },
                { "id": "1.4.5", "type": "release", "releaseTime": "2012-12-19T22:00:00+00:00" },
                { "id": "1.0", "type": "release", "releaseTime": "2011-11-17T22:00:00+00:00" }
              ]
            }
            """;
        const string UvmcJson = """
            {
              "versions": [
                { "id": "c0.27_st", "type": "old_alpha", "releaseTime": "2009-10-24T24:00:00+00:00" },
                { "id": "1.2", "type": "snapshot", "releaseTime": "2012-02-29T00:00:00+00:00" }
              ]
            }
            """;

        // 两源均成功：合并去重、处理 T24:00:00 并正确按时间升序 + 自然版本号破平
        var ok = await McVersionManifestFetcher.FetchAsync(
            (url, _) => Task.FromResult(url.Contains("unlisted-versions") ? UvmcJson : PrimaryJson));
        Assert.AreSequenceEqual(
            ["c0.27_st", "1.0", "1.2", "1.4.5", "1.4.6"],
            [.. ok.Versions]);

        // 主源失败、UVMC 成功 -> 整次失败
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() =>
            McVersionManifestFetcher.FetchAsync((url, _) =>
                url.Contains("unlisted-versions")
                    ? Task.FromResult(UvmcJson)
                    : Task.FromException<string>(new InvalidOperationException("primary down"))));

        // 主源成功、UVMC 失败 -> 整次失败
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() =>
            McVersionManifestFetcher.FetchAsync((url, _) =>
                url.Contains("unlisted-versions")
                    ? Task.FromException<string>(new InvalidOperationException("uvmc down"))
                    : Task.FromResult(PrimaryJson)));
    }

    [TestMethod]
    public async Task TimelineStore_CacheFallbackAndUpdateRulesWorkAsSpecified()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "pcl-timeline-test-" + Guid.NewGuid().ToString("N"));
        var cachePath = Path.Combine(tempDir, "mc-versions.txt");
        try
        {
            Directory.CreateDirectory(tempDir);
            string[] embedded = ["b1.7.3", "1.0", "1.20.5", "26.4.1"];

            // 1. 缓存行数少于内嵌列表 -> 使用内嵌列表
            File.WriteAllText(cachePath, "b1.7.3\n1.0\n");
            var storeWithShortCache = new McVersionTimelineStore(cachePath, embedded);
            Assert.AreEqual(4, storeWithShortCache.Current.Count);
            Assert.IsTrue(storeWithShortCache.Current.IsKnown("26.4.1"));

            // 2. 缓存行数多于内嵌列表 -> 启动立即使用缓存
            File.WriteAllText(cachePath, "b1.7.3\n1.0\n1.20.5\n26.4.1\n26.5\n");
            var storeWithLongerCache = new McVersionTimelineStore(cachePath, embedded);
            Assert.AreEqual(5, storeWithLongerCache.Current.Count);
            Assert.IsTrue(storeWithLongerCache.Current.IsKnown("26.5"));

            // 3. 在线拉取任一源失败 -> 保持缓存不变
            var failed = await storeWithLongerCache.RefreshAsync(
                (_, _) => Task.FromException<string>(new InvalidOperationException("offline")));
            Assert.IsFalse(failed);
            Assert.AreEqual(5, storeWithLongerCache.Current.Count);

            // 4. 在线拉取成功但结果不长于缓存 -> 不覆盖缓存、不退化内存
            const string ShorterPrimary = """
                { "versions": [
                    { "id": "1.0", "releaseTime": "2011-11-17T22:00:00+00:00" },
                    { "id": "26.4.1", "releaseTime": "2026-12-17T14:36:40+00:00" }
                ] }
                """;
            const string ShorterUvmc = """
                { "versions": [
                    { "id": "b1.7.3", "releaseTime": "2011-07-07T22:00:00+00:00" }
                ] }
                """;
            var shorterOk = await storeWithLongerCache.RefreshAsync(
                (url, _) => Task.FromResult(url.Contains("unlisted-versions") ? ShorterUvmc : ShorterPrimary));
            Assert.IsTrue(shorterOk);
            Assert.AreEqual(5, storeWithLongerCache.Current.Count);
            Assert.AreEqual(5, McVersionTimelineBuilder.ParseLines(File.ReadAllText(cachePath)).Count);

            // 5. 在线拉取成功且结果长于缓存 -> 更新缓存与活跃时间线并触发事件
            McVersionTimeline? notified = null;
            storeWithLongerCache.TimelineUpdated += t => notified = t;

            const string LongerPrimary = """
                { "versions": [
                    { "id": "1.0", "releaseTime": "2011-11-17T22:00:00+00:00" },
                    { "id": "1.20.5", "releaseTime": "2024-04-23T11:54:12+00:00" },
                    { "id": "26.4.1", "releaseTime": "2026-12-17T14:36:40+00:00" },
                    { "id": "26.5", "releaseTime": "2027-03-01T12:00:00+00:00" },
                    { "id": "26.9", "releaseTime": "2027-09-01T12:00:00+00:00" }
                ] }
                """;
            var longerOk = await storeWithLongerCache.RefreshAsync(
                (url, _) => Task.FromResult(url.Contains("unlisted-versions") ? ShorterUvmc : LongerPrimary),
                force: true);
            Assert.IsTrue(longerOk);
            Assert.IsNotNull(notified);
            Assert.AreEqual(6, storeWithLongerCache.Current.Count);
            Assert.IsTrue(storeWithLongerCache.Current.IsKnown("26.9"));
            Assert.AreEqual(6, McVersionTimelineBuilder.ParseLines(File.ReadAllText(cachePath)).Count);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, true);
        }
    }

    [TestMethod]
    public void FutureVersion269_WorksAcrossCompProjectAndLoaderCompatibility()
    {
        var modrinthJson = JsonNode.Parse(
            """
            {
                "project_type": "mod",
                "project_id": "future-mod",
                "slug": "future-mod",
                "title": "Future Mod",
                "description": "Supports 26.9",
                "loaders": ["fabric", "neoforge"],
                "categories": ["optimization"],
                "game_versions": ["26.9-snapshot-1", "26.9", "26.9.1", "26.4.1", "26.3"]
            }
            """)!.AsObject();

        var project = new Comp.CompProject(modrinthJson);
        Assert.AreSequenceEqual(["26.9", "26.4", "26.3"], project.VersionFamilies);

        // ToJson -> 反序列化保持 VersionFamilies 完整
        var roundTripped = new Comp.CompProject(project.ToJson());
        Assert.AreSequenceEqual(["26.9", "26.4", "26.3"], roundTripped.VersionFamilies);

        // 版本描述正确展示 26.9 而不错误折叠或崩溃
        var desc = project.BuildVersionDescription(showMcVersionDesc: true, showLoaderDesc: false);
        Assert.AreEqual("26.9, 26.4, 26.3", desc);

        // 仅支持 26.9 的工程同样能正确展示
        var only269 = new Comp.CompProject(JsonNode.Parse(
            """
            {
                "project_type": "mod",
                "project_id": "only-269",
                "slug": "only-269",
                "title": "Only 26.9",
                "loaders": ["fabric"],
                "categories": [],
                "game_versions": ["26.9"]
            }
            """)!.AsObject());
        Assert.AreEqual("26.9", only269.BuildVersionDescription(showMcVersionDesc: true, showLoaderDesc: false));

        // 加载器兼容评估与分组对 26.9 正常工作
        var evaluator = new LoaderCompatibilityEvaluator();
        var selection = new InstallLoaderSelection
        {
            FabricVersion = "0.18.0",
            OptiFine = new GameDownload.DlOptiFineListEntry(displayName: "26.9 K1", inherit: "26.9")
        };
        var warnings = evaluator.EvaluateWarnings("26.9", selection);
        Assert.IsTrue(warnings.ModOptiFine);
        Assert.IsTrue(warnings.OptiFabric);
        Assert.IsFalse(warnings.OptiFabricOld);

        var grouper = new OptiFineVersionGrouper(new McReleaseVersionParser());
        var groups = grouper.Group(
        [
            new GameDownload.DlOptiFineListEntry(displayName: "26.4.1 K3", inherit: "26.4.1"),
            new GameDownload.DlOptiFineListEntry(displayName: "26.9 K1", inherit: "26.9"),
            new GameDownload.DlOptiFineListEntry(displayName: "26.9-snapshot-1 K1 pre1", isPreview: true, inherit: "26.9-snapshot-1")
        ]);
        Assert.AreSequenceEqual([OptiFineVersionGrouper.SnapshotGroupKey, "26.9", "26.4"], [.. groups.Select(g => g.Key)]);
    }

    [TestMethod]
    public void VersionStringComparer_HandlesLoaderAndLibraryVersions()
    {
        Assert.IsTrue(VersionStringComparer.CompareVersion("36.2.25", "34.0.0") > 0);
        Assert.AreEqual(0, VersionStringComparer.CompareVersion("47.2.20", "47.2.20"));
        Assert.IsTrue(VersionStringComparer.CompareVersion("26.2 K2 pre5", "26.2 K2 pre4") > 0);
        Assert.IsTrue(VersionStringComparer.CompareVersion("21.1.10", "21.1.10-beta") > 0);
        Assert.IsTrue(VersionStringComparer.CompareVersion("3.4.1", "3.3.3") > 0);
    }

    [TestMethod]
    public void JavaVersionPolicy_MatchesOfficialMinecraftLoaderAndInstallerSpecs()
    {
        var timeline = new McVersionTimeline(McVersionTimelineStore.LoadEmbeddedVersions());

        // 原版 MC 官方 Java 规范边界
        Assert.AreEqual(McJavaVersionPolicy.Java25Min, McJavaVersionPolicy.GetVanillaRange("26.1-snapshot-1", timeline).Min);
        Assert.AreEqual(McJavaVersionPolicy.Java25Min, McJavaVersionPolicy.GetVanillaRange("26.4.1", timeline).Min);
        Assert.AreEqual(McJavaVersionPolicy.Java25Min, McJavaVersionPolicy.GetVanillaRange("26.9", timeline).Min);
        Assert.AreEqual(McJavaVersionPolicy.Java21Min, McJavaVersionPolicy.GetVanillaRange("24w14a", timeline).Min);
        Assert.AreEqual(McJavaVersionPolicy.Java21Min, McJavaVersionPolicy.GetVanillaRange("1.20.5", timeline).Min);
        Assert.AreEqual(McJavaVersionPolicy.Java21Min, McJavaVersionPolicy.GetVanillaRange("1.21.11", timeline).Min);
        Assert.AreEqual(McJavaVersionPolicy.Java17Min, McJavaVersionPolicy.GetVanillaRange("24w14potato", timeline).Min);
        Assert.AreEqual(McJavaVersionPolicy.Java17Min, McJavaVersionPolicy.GetVanillaRange("1.18-pre2", timeline).Min);
        Assert.AreEqual(McJavaVersionPolicy.Java16Min, McJavaVersionPolicy.GetVanillaRange("21w19a", timeline).Min);
        Assert.AreEqual(McJavaVersionPolicy.Java16Min, McJavaVersionPolicy.GetVanillaRange("1.17.1", timeline).Min);
        Assert.AreEqual(McJavaVersionPolicy.Java8Min, McJavaVersionPolicy.GetVanillaRange("17w13a", timeline).Min);
        Assert.AreEqual(McJavaVersionPolicy.Java8Min, McJavaVersionPolicy.GetVanillaRange("1.12.2", timeline).Min);
        Assert.AreEqual(JavaVersionRange.Unrestricted, McJavaVersionPolicy.GetVanillaRange("17w06a", timeline));
        Assert.AreEqual(McJavaVersionPolicy.Java8Max, McJavaVersionPolicy.GetVanillaRange("1.5.2", timeline).Max);
        Assert.AreEqual(McJavaVersionPolicy.Java8Max, McJavaVersionPolicy.GetVanillaRange("b1.7.3", timeline).Max);

        // 加载器运行约束
        var forge172 = McJavaVersionPolicy.ApplyForgeRange(
            McJavaVersionPolicy.GetVanillaRange("1.7.2", timeline), "1.7.2", "10.12.2.1161", false, timeline);
        Assert.AreEqual(McJavaVersionPolicy.Java7Min, forge172.Min);
        Assert.AreEqual(McJavaVersionPolicy.Java7Max, forge172.Max);

        var forge114 = McJavaVersionPolicy.ApplyForgeRange(
            McJavaVersionPolicy.GetVanillaRange("1.14.4", timeline), "1.14.4", "28.2.26", false, timeline);
        Assert.AreEqual(McJavaVersionPolicy.Java8Min, forge114.Min);
        Assert.AreEqual(McJavaVersionPolicy.Java10Max, forge114.Max);

        var forge115 = McJavaVersionPolicy.ApplyForgeRange(
            McJavaVersionPolicy.GetVanillaRange("1.15.2", timeline), "1.15.2", "31.2.57", false, timeline);
        Assert.AreEqual(McJavaVersionPolicy.Java15Max, forge115.Max);

        var forge116Old = McJavaVersionPolicy.ApplyForgeRange(
            McJavaVersionPolicy.GetVanillaRange("1.16.5", timeline), "1.16.5", "36.2.20", false, timeline);
        Assert.AreEqual(McJavaVersionPolicy.Java8U321, forge116Old.Max);

        var forge118OptiFine = McJavaVersionPolicy.ApplyForgeRange(
            McJavaVersionPolicy.GetVanillaRange("1.18.2", timeline), "1.18.2", "40.2.0", true, timeline);
        Assert.AreEqual(McJavaVersionPolicy.Java17Min, forge118OptiFine.Min);
        Assert.AreEqual(McJavaVersionPolicy.Java18Max, forge118OptiFine.Max);
        Assert.IsTrue(JavaManager.IsVersionSuitable(new Version(17, 0, 10, 0), forge118OptiFine.Min, forge118OptiFine.Max));
        Assert.IsFalse(JavaManager.IsVersionSuitable(new Version(21, 0, 5, 0), forge118OptiFine.Min, forge118OptiFine.Max));

        var optiFine1710 = McJavaVersionPolicy.ApplyOptiFineRange(
            McJavaVersionPolicy.GetVanillaRange("1.7.10", timeline), "1.7.10", timeline);
        Assert.AreEqual(McJavaVersionPolicy.Java8Max, optiFine1710.Max);

        var cleanroom04 = McJavaVersionPolicy.ApplyCleanroomRange(
            McJavaVersionPolicy.GetVanillaRange("1.12.2", timeline), "0.4.99-alpha", out var parsed04);
        Assert.IsTrue(parsed04);
        Assert.AreEqual(McJavaVersionPolicy.Java21Min, cleanroom04.Min);

        var cleanroom05 = McJavaVersionPolicy.ApplyCleanroomRange(
            McJavaVersionPolicy.GetVanillaRange("1.12.2", timeline), "0.5.0-alpha", out var parsed05);
        Assert.IsTrue(parsed05);
        Assert.AreEqual(McJavaVersionPolicy.Java25Min, cleanroom05.Min);

        var cleanroom05Short = McJavaVersionPolicy.ApplyCleanroomRange(
            McJavaVersionPolicy.GetVanillaRange("1.12.2", timeline), "0.5", out var parsed05Short);
        Assert.IsTrue(parsed05Short);
        Assert.AreEqual(McJavaVersionPolicy.Java25Min, cleanroom05Short.Min);

        var liteLoader1122 = McJavaVersionPolicy.ApplyLiteLoaderRange(
            McJavaVersionPolicy.GetVanillaRange("1.12.2", timeline), "1.12.2");
        Assert.AreEqual(McJavaVersionPolicy.Java8Max, liteLoader1122.Max);

        var labyMod189 = McJavaVersionPolicy.ApplyLabyModRange(
            McJavaVersionPolicy.ApplyOptiFineRange(
                McJavaVersionPolicy.GetVanillaRange("1.8.9", timeline), "1.8.9", timeline));
        Assert.AreEqual(McJavaVersionPolicy.Java21Min, labyMod189.Min);
        Assert.AreEqual(JavaVersionRange.Unrestricted.Max, labyMod189.Max);

        var labyMod261 = McJavaVersionPolicy.ApplyLabyModRange(
            McJavaVersionPolicy.GetVanillaRange("26.1", timeline));
        Assert.AreEqual(McJavaVersionPolicy.Java25Min, labyMod261.Min);

        // 安装器最低 Java 需求
        Assert.AreEqual(McJavaVersionPolicy.Java25Min, McJavaVersionPolicy.GetForgelikeInstallerMinJava("26.1", "NeoForge", null, timeline));
        Assert.AreEqual(McJavaVersionPolicy.Java25Min, McJavaVersionPolicy.GetForgelikeInstallerMinJava("26.9", "Forge", null, timeline));
        Assert.AreEqual(McJavaVersionPolicy.Java21Min, McJavaVersionPolicy.GetForgelikeInstallerMinJava("1.20.5", "NeoForge", null, timeline));
        Assert.AreEqual(McJavaVersionPolicy.Java17Min, McJavaVersionPolicy.GetForgelikeInstallerMinJava("1.18.2", "Forge", null, timeline));
        Assert.AreEqual(McJavaVersionPolicy.Java16Min, McJavaVersionPolicy.GetForgelikeInstallerMinJava("1.17.1", "Forge", null, timeline));
        Assert.AreEqual(McJavaVersionPolicy.Java8U60, McJavaVersionPolicy.GetForgelikeInstallerMinJava("1.12.2", "Forge", null, timeline));
        Assert.AreEqual(McJavaVersionPolicy.Java21Min, McJavaVersionPolicy.GetForgelikeInstallerMinJava("1.12.2", "Cleanroom", "0.4.2-alpha", timeline));
        Assert.AreEqual(McJavaVersionPolicy.Java25Min, McJavaVersionPolicy.GetForgelikeInstallerMinJava("1.12.2", "Cleanroom", "0.5.0-alpha", timeline));
        Assert.AreEqual(McJavaVersionPolicy.Java21Min, McJavaVersionPolicy.GetOptiFineInstallerMinJava("26.1.2", timeline));
        Assert.AreEqual(McJavaVersionPolicy.Java8Min, McJavaVersionPolicy.GetOptiFineInstallerMinJava("1.21.4", timeline));
    }

    [TestMethod]
    public void LoaderVersionPolicy_MatchesSupportedMinecraftVersionRanges()
    {
        var timeline = new McVersionTimeline(McVersionTimelineStore.LoadEmbeddedVersions());

        // Forge: 1.1+ 标准格式
        Assert.IsFalse(McLoaderVersionPolicy.IsForgeApplicable("1.0", timeline));
        Assert.IsTrue(McLoaderVersionPolicy.IsForgeApplicable("1.1", timeline));
        Assert.IsTrue(McLoaderVersionPolicy.IsForgeApplicable("26.1.1", timeline));
        Assert.IsTrue(McLoaderVersionPolicy.IsForgeApplicable("26.9", timeline));
        Assert.IsFalse(McLoaderVersionPolicy.IsForgeApplicable("24w14a", timeline));

        // Cleanroom: 仅 1.12.2
        Assert.IsTrue(McLoaderVersionPolicy.IsCleanroomApplicable("1.12.2"));
        Assert.IsFalse(McLoaderVersionPolicy.IsCleanroomApplicable("1.12.1"));
        Assert.IsFalse(McLoaderVersionPolicy.IsCleanroomApplicable("1.13"));

        // NeoForge: 1.20.1+
        Assert.IsFalse(McLoaderVersionPolicy.IsNeoForgeApplicable("1.20", timeline));
        Assert.IsTrue(McLoaderVersionPolicy.IsNeoForgeApplicable("1.20.1", timeline));
        Assert.IsTrue(McLoaderVersionPolicy.IsNeoForgeApplicable("26.9", timeline));

        // Fabric: 18w43b+
        Assert.IsFalse(McLoaderVersionPolicy.IsFabricApplicable("18w43a", timeline));
        Assert.IsTrue(McLoaderVersionPolicy.IsFabricApplicable("18w43b", timeline));
        Assert.IsTrue(McLoaderVersionPolicy.IsFabricApplicable("26.9-snapshot-1", timeline));

        // Legacy Fabric: 1.3 .. 1.13.2
        Assert.IsFalse(McLoaderVersionPolicy.IsLegacyFabricApplicable("1.2.5", timeline));
        Assert.IsTrue(McLoaderVersionPolicy.IsLegacyFabricApplicable("1.3", timeline));
        Assert.IsTrue(McLoaderVersionPolicy.IsLegacyFabricApplicable("1.8.9", timeline));
        Assert.IsTrue(McLoaderVersionPolicy.IsLegacyFabricApplicable("1.13.2", timeline));
        Assert.IsFalse(McLoaderVersionPolicy.IsLegacyFabricApplicable("1.14", timeline));

        // OptiFine: 1.7.2+
        Assert.IsFalse(McLoaderVersionPolicy.IsOptiFineApplicable("1.6.4", timeline));
        Assert.IsTrue(McLoaderVersionPolicy.IsOptiFineApplicable("1.7.2", timeline));
        Assert.IsTrue(McLoaderVersionPolicy.IsOptiFineApplicable("26.9", timeline));

        // LiteLoader: 1.5.2 .. 1.12.2 标准格式
        Assert.IsFalse(McLoaderVersionPolicy.IsLiteLoaderApplicable("1.5.1", timeline));
        Assert.IsTrue(McLoaderVersionPolicy.IsLiteLoaderApplicable("1.5.2", timeline));
        Assert.IsTrue(McLoaderVersionPolicy.IsLiteLoaderApplicable("1.12.2", timeline));
        Assert.IsFalse(McLoaderVersionPolicy.IsLiteLoaderApplicable("1.13", timeline));
        Assert.IsTrue(McLoaderVersionPolicy.IsLegacyLiteLoader("1.7.10", timeline));
        Assert.IsFalse(McLoaderVersionPolicy.IsLegacyLiteLoader("1.8", timeline));

        // LabyMod: 1.8.9+ 标准格式
        Assert.IsFalse(McLoaderVersionPolicy.IsLabyModApplicable("1.8.8", timeline));
        Assert.IsTrue(McLoaderVersionPolicy.IsLabyModApplicable("1.8.9", timeline));
        Assert.IsTrue(McLoaderVersionPolicy.IsLabyModApplicable("26.9", timeline));

        // 兼容性规则
        Assert.IsTrue(McLoaderVersionPolicy.RequiresOptiFabricOrigins("1.14.4", timeline));
        Assert.IsTrue(McLoaderVersionPolicy.RequiresOptiFabricOrigins("1.15.2", timeline));
        Assert.IsFalse(McLoaderVersionPolicy.RequiresOptiFabricOrigins("1.16", timeline));
        Assert.IsTrue(McLoaderVersionPolicy.IsOptiFineIncompatibleWithForge("1.13.2", timeline));
        Assert.IsTrue(McLoaderVersionPolicy.IsOptiFineIncompatibleWithForge("1.14.3", timeline));
        Assert.IsFalse(McLoaderVersionPolicy.IsOptiFineIncompatibleWithForge("1.14.4", timeline));
        Assert.IsFalse(McLoaderVersionPolicy.IsOptiFineIncompatibleWithFabric("1.20.4", timeline));
        Assert.IsTrue(McLoaderVersionPolicy.IsOptiFineIncompatibleWithFabric("1.20.5", timeline));
        Assert.IsTrue(McLoaderVersionPolicy.IsOptiFineIncompatibleWithFabric("26.9", timeline));
        Assert.IsTrue(McLoaderVersionPolicy.UsesModernOptiFineInstaller("18w43a", timeline));
        Assert.IsFalse(McLoaderVersionPolicy.UsesModernOptiFineInstaller("1.13.2", timeline));
    }

    [TestMethod]
    public void CompVersionGrouping_MergesAllAprilFoolsVersionsAndPreservesOrder()
    {
        var timeline = new McVersionTimeline(McVersionTimelineStore.LoadEmbeddedVersions());

        // 所有愚人节版本无论是否按主版本家族或折叠旧版，均合并至同一愚人节分组
        string[] aprilFools =
        [
            "2.0_blue", "2point0_red", "15w14a", "1.RV-Pre1", "3D Shareware v1.34",
            "20w14infinite", "20w14∞", "22w13oneblockatatime", "23w13a_or_b",
            "24w14potato", "25w14craftmine", "26w14a"
        ];
        foreach (var version in aprilFools)
        {
            Assert.AreEqual(
                CompVersionGrouping.AprilFoolsGroupKey,
                CompVersionGrouping.GetGroupKey(version, groupedByFamily: false, foldOld: false, timeline),
                $"应合并至愚人节分组：{version}");
            Assert.AreEqual(
                CompVersionGrouping.AprilFoolsGroupKey,
                CompVersionGrouping.GetGroupKey(version, groupedByFamily: true, foldOld: true, timeline),
                $"折叠模式下也应合并至愚人节分组：{version}");
        }

        Assert.AreEqual(
            "Download.Version.Type.AprilFools",
            CompVersionGrouping.GetDisplayKey(CompVersionGrouping.AprilFoolsGroupKey));

        // 特殊哨兵与常规版本分组
        Assert.AreEqual(
            CompVersionGrouping.OtherGroupKey,
            CompVersionGrouping.GetGroupKey(Comp.CompFile.UnknownGameVersion, false, false, timeline));
        Assert.AreEqual(
            CompVersionGrouping.OldGroupKey,
            CompVersionGrouping.GetGroupKey(Comp.CompFile.AncientGameVersion, false, false, timeline));
        Assert.AreEqual(
            CompVersionGrouping.OldGroupKey,
            CompVersionGrouping.GetGroupKey("b1.7.3", false, false, timeline));
        Assert.AreEqual(
            CompVersionGrouping.SnapshotGroupKey,
            CompVersionGrouping.GetGroupKey("24w14a", false, false, timeline));
        Assert.AreEqual(
            "26.9",
            CompVersionGrouping.GetGroupKey("26.9-snapshot-1", groupedByFamily: true, foldOld: false, timeline));
        Assert.AreEqual(
            "26.9-snapshot-1",
            CompVersionGrouping.GetGroupKey("26.9-snapshot-1", groupedByFamily: false, foldOld: false, timeline));

        // 排序：目标卡片置顶 -> 常规版本倒序 -> 快照 -> 愚人节 -> 旧版本 -> 其他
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

        // Modrinth 与 CurseForge 文件解析均保留愚人节版本，避免在进入详情页前被过滤
        var modrinthFile = new Comp.CompFile(JsonNode.Parse(
            """
            {
                "id": "mr-fool-1",
                "project_id": "proj-1",
                "name": "April Fools Mod",
                "version_number": "1.0.0",
                "date_published": "2025-04-02T00:00:00Z",
                "version_type": "release",
                "downloads": 10,
                "loaders": ["fabric"],
                "game_versions": ["24w14potato", "25w14craftmine", "26w14a", "1.21.4"],
                "files": []
            }
            """)!.AsObject(), Comp.CompType.Mod);
        CollectionAssert.Contains(modrinthFile.GameVersions, "24w14potato");
        CollectionAssert.Contains(modrinthFile.GameVersions, "25w14craftmine");
        CollectionAssert.Contains(modrinthFile.GameVersions, "26w14a");
        CollectionAssert.Contains(modrinthFile.GameVersions, "1.21.4");

        var curseForgeVersions = Comp.CompFile.BuildCurseForgeGameVersions(
            ["fabric", "client", "24w14potato", "20w14infinite", "1.rv-pre1", "3d shareware v1.34"],
            Comp.CompType.Mod);
        CollectionAssert.Contains(curseForgeVersions, "24w14potato");
        CollectionAssert.Contains(curseForgeVersions, "20w14infinite");
        CollectionAssert.Contains(curseForgeVersions, "1.rv-pre1");
        CollectionAssert.Contains(curseForgeVersions, "3d shareware v1.34");
        CollectionAssert.DoesNotContain(curseForgeVersions, "fabric");
        CollectionAssert.DoesNotContain(curseForgeVersions, "client");
    }
}
