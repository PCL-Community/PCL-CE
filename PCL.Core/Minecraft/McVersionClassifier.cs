using System;
using System.Collections.Generic;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PCL.Core.App.Localization;
using PCL.Core.Minecraft.Versioning;
using PCL.Core.Utils;

namespace PCL;

public enum McVersionCategory
{
    Release,
    Snapshot,
    BeforeRelease,
    AprilFools
}

public static partial class McVersionClassifier
{
    private static readonly HashSet<string> AprilFoolsIds = new(StringComparer.OrdinalIgnoreCase)
    {
        "2point0_blue",
        "2point0_red",
        "2point0_purple",
        "2.0_blue",
        "2.0_red",
        "2.0_purple",
        "2.0",
        "15w14a",
        "1.rv-pre1",
        "3d shareware v1.34",
        "20w14infinite",
        "20w14∞",
        "22w13oneblockatatime",
        "23w13a_or_b",
        "24w14potato",
        "25w14craftmine",
        "26w14a"
    };

    /// <summary>
    /// 命名形态不像常规快照、但实际属于预览/测试版的特例修正（如 UVMC 中未正式发布的 1.2、不规范命名的 13w12~）。
    /// </summary>
    private static readonly HashSet<string> SpecialSnapshotIds = new(StringComparer.OrdinalIgnoreCase)
    {
        "1.2",
        "13w12~",
        "pending"
    };

    private static readonly Regex WeeklySnapshotPattern = _WeeklySnapshotPattern();

    [GeneratedRegex(@"^\d{2}w\d{2}[a-z]$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex _WeeklySnapshotPattern();

    public static string GetCategoryKey(McVersionCategory cat)
    {
        return cat switch
        {
            McVersionCategory.Release => "Download.Version.Type.Release",
            McVersionCategory.Snapshot => "Download.Version.Type.Development",
            McVersionCategory.BeforeRelease => "Download.Version.Type.BeforeRelease",
            McVersionCategory.AprilFools => "Download.Version.Type.AprilFools",
            _ => throw new ArgumentOutOfRangeException(nameof(cat))
        };
    }

    /// <summary>
    /// 根据 mc-versions 列表位置、关键字/周快照规则与愚人节特征对 Minecraft 版本进行分类：
    /// <list type="number">
    /// <item>愚人节：优先匹配硬编码特征；以及发布时间为 4 月 1 日（UTC+2）的非常规正式版。</item>
    /// <item>远古版本：直接对比其在 mc-versions 列表中的位置是否早于 <c>1.0</c>。</item>
    /// <item>预览版：包含 <c>rc</c>、<c>snapshot</c>、<c>pre</c> 关键字，或符合 <c>NNwNNa</c> 格式，或为特殊测试版（如 combat / experimental / 13w12~ / 1.2）。</item>
    /// <item>其余为正式版（同时修正官方将 1.3 / 1.4 / 1.5 / 1.6 / 1.7 等版本错标为 snapshot 的情况）。</item>
    /// </list>
    /// </summary>
    public static McVersionCategory Classify(
        string? versionId,
        DateTime? releaseTime = null,
        McVersionTimeline? timeline = null)
    {
        if (McVersionNormalizer.IsUnknown(versionId))
            return McVersionCategory.Release;

        var effectiveTimeline = timeline ?? McVersionTimelineStore.Default.Current;
        var baseId = McVersionNormalizer.StripUnobfuscatedSuffix(versionId!);
        var idLower = baseId.ToLowerInvariant();

        // 1. 愚人节（硬编码特征，优先于快照和远古判断）
        if (AprilFoolsIds.Contains(idLower))
            return McVersionCategory.AprilFools;

        // 2. 远古版本（直接对比在 mc-versions 列表中的位置是否比 1.0 更靠前）
        if (effectiveTimeline.IsBeforeRelease10(baseId))
            return McVersionCategory.BeforeRelease;

        // 3. 愚人节（按发布时间判定：排除 26.1.1 这类恰好在 4 月 1 日发布的常规正式版）
        if (_IsAprilFoolsByReleaseDate(baseId, releaseTime))
            return McVersionCategory.AprilFools;

        // 4. 预览版（关键字、周快照格式及不规范命名修正）
        if (_IsSnapshotId(idLower))
            return McVersionCategory.Snapshot;

        // 5. 其余均为正式版（含未知未来正式版如 26.9）
        return McVersionCategory.Release;
    }

    public static McVersionCategory ClassifyVersion(JsonObject version, McVersionTimeline? timeline = null)
    {
        var rawId = _GetString(version, "id");
        var releaseTime = GetReleaseTime(version);
        var category = Classify(rawId, releaseTime, timeline);

        switch (category)
        {
            case McVersionCategory.AprilFools:
                _ApplyAprilFoolsMetadata(version, rawId);
                break;
            case McVersionCategory.Release:
                version["type"] = "release";
                break;
            case McVersionCategory.Snapshot:
                version["type"] = "snapshot";
                break;
            case McVersionCategory.BeforeRelease:
                if (_GetString(version, "type") is not ("old_alpha" or "old_beta"))
                    version["type"] = "old_beta";
                break;
        }

        return category;
    }

    public static bool IsBeforeRelease(string? versionId, McVersionTimeline? timeline = null)
    {
        return (timeline ?? McVersionTimelineStore.Default.Current).IsBeforeRelease10(versionId);
    }

    public static bool IsAprilFools(string? versionId, DateTime? releaseTime = null)
    {
        if (McVersionNormalizer.IsUnknown(versionId))
            return false;

        var baseId = McVersionNormalizer.StripUnobfuscatedSuffix(versionId!);
        return AprilFoolsIds.Contains(baseId) || _IsAprilFoolsByReleaseDate(baseId, releaseTime);
    }

    public static DateTime GetReleaseTime(JsonObject version)
    {
        return _GetDateTime(version, "releaseTime");
    }

    private static bool _IsSnapshotId(string idLower)
    {
        return idLower.Contains("rc", StringComparison.Ordinal)
            || idLower.Contains("snapshot", StringComparison.Ordinal)
            || idLower.Contains("pre", StringComparison.Ordinal)
            || idLower.Contains("combat", StringComparison.Ordinal)
            || idLower.Contains("experimental", StringComparison.Ordinal)
            || WeeklySnapshotPattern.IsMatch(idLower)
            || SpecialSnapshotIds.Contains(idLower);
    }

    private static bool _IsAprilFoolsByReleaseDate(string baseId, DateTime? releaseTime)
    {
        if (!releaseTime.HasValue || releaseTime.Value.Year < 2001)
            return false;

        // 常规数字正式版（如 26.1.1 在 2026-04-01 发布）不应被误判为愚人节版本
        if (McVersionNormalizer.IsPureReleasePattern(baseId))
            return false;

        var releaseDate = releaseTime.Value.ToUniversalTime().AddHours(2d);
        return releaseDate is { Month: 4, Day: 1 };
    }

    private static void _ApplyAprilFoolsMetadata(JsonObject version, string rawId)
    {
        var idLower = rawId.ToLowerInvariant();
        if (idLower.StartsWith("2point0", StringComparison.Ordinal))
            version["id"] = rawId.Replace("point", ".", StringComparison.OrdinalIgnoreCase);
        else if (idLower is "20w14infinite" or "20w14∞")
            version["id"] = "20w14∞";

        version["type"] = "special";
        var loreKey = GetMcFoolNameKey(_GetString(version, "id"));
        if (!string.IsNullOrEmpty(loreKey))
            version["lore"] = loreKey;
    }

    public static string GetMcFoolNameKey(string name)
    {
        name = name.ToLowerInvariant();

        return name switch
        {
            _ when name.StartsWith("2.0", StringComparison.Ordinal)
                || name.StartsWith("2point0", StringComparison.Ordinal) => "Minecraft.Fool.Description.2013",

            "15w14a" => "Minecraft.Fool.Description.2015",

            "1.rv-pre1" => "Minecraft.Fool.Description.2016",

            "3d shareware v1.34" => "Minecraft.Fool.Description.2019",

            _ when name.StartsWith("20w14inf", StringComparison.Ordinal)
                || name == "20w14∞" => "Minecraft.Fool.Description.2020",

            "22w13oneblockatatime" => "Minecraft.Fool.Description.2022",

            "23w13a_or_b" => "Minecraft.Fool.Description.2023",

            "24w14potato" => "Minecraft.Fool.Description.2024",

            "25w14craftmine" => "Minecraft.Fool.Description.2025",

            "26w14a" => "Minecraft.Fool.Description.2026",

            _ => ""
        };
    }

    public static string GetMcFoolName(string name)
    {
        var key = GetMcFoolNameKey(name);
        if (string.IsNullOrEmpty(key)) return "";

        var lower = name.ToLowerInvariant();
        if (!(lower.StartsWith("2.0", StringComparison.Ordinal)
              || lower.StartsWith("2point0", StringComparison.Ordinal)))
            return Lang.Text(key);

        var tagKey = lower switch
        {
            _ when lower.EndsWith("red", StringComparison.Ordinal) => "Minecraft.Fool.Tag.Red",
            _ when lower.EndsWith("blue", StringComparison.Ordinal) => "Minecraft.Fool.Tag.Blue",
            _ when lower.EndsWith("purple", StringComparison.Ordinal) => "Minecraft.Fool.Tag.Purple",
            _ => null
        };
        return Lang.Text(key) + (tagKey is null ? "" : Lang.Text(tagKey));
    }

    private static DateTime _GetDateTime(JsonObject obj, string key)
    {
        return JsonCompat.TryGetDateTime(obj[key], out var dateTime)
            ? dateTime
            : DateTime.MinValue;
    }

    private static string _GetString(JsonObject obj, string key)
    {
        var node = obj[key];
        if (node is null) return "";

        return node is JsonValue value && value.TryGetValue<string>(out var result)
            ? result
            : node.ToString();
    }
}
