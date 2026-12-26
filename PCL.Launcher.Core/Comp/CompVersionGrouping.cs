// SPDX-License-Identifier: Apache-2.0

using PCL.Core.App.Localization;
using PCL.Core.Minecraft.Versioning;

namespace PCL;

/// <summary>
/// 负责资源详情页的游戏版本分组键计算、本地化显示名称解析及卡片/筛选项排序。
/// 所有愚人节版本统一归入 <see cref="AprilFoolsGroupKey" /> 合并显示。
/// </summary>
public static class CompVersionGrouping
{
    public const string TargetGroupKey = "\u0001target";
    public const string SnapshotGroupKey = "\u0001snapshot";
    public const string AprilFoolsGroupKey = "\u0001april_fools";
    public const string OldGroupKey = "\u0001old";
    public const string OtherGroupKey = "\u0001other";

    /// <summary>判断分组键是否为内置特殊分组（目标版本、快照、愚人节、旧版本或其他）。</summary>
    public static bool IsSpecialGroup(string? key)
    {
        return key is TargetGroupKey
            or SnapshotGroupKey
            or AprilFoolsGroupKey
            or OldGroupKey
            or OtherGroupKey;
    }

    /// <summary>
    /// 将资源文件声明的游戏版本映射为稳定的语言中立分组键。
    /// </summary>
    public static string GetGroupKey(
        string? version,
        bool groupedByFamily,
        bool foldOld,
        McVersionTimeline? timeline = null)
    {
        if (string.IsNullOrWhiteSpace(version) || version == Comp.CompFile.UnknownGameVersion)
            return OtherGroupKey;

        if (version == Comp.CompFile.AncientGameVersion)
            return OldGroupKey;

        if (McVersionClassifier.IsAprilFools(version))
            return AprilFoolsGroupKey;

        var effective = timeline ?? McVersionTimelineStore.Default.Current;
        var category = McVersionClassifier.Classify(version, timeline: effective);
        if (category == McVersionCategory.BeforeRelease)
            return OldGroupKey;

        if (category == McVersionCategory.Snapshot
            && !McVersionNormalizer.TryGetReleaseFamily(version, out _, allowPrerelease: true))
            return SnapshotGroupKey;

        if (foldOld && effective.Compare(version, "1.12") < 0)
            return OldGroupKey;

        if (groupedByFamily
            && McVersionNormalizer.TryGetReleaseFamily(version, out var family, allowPrerelease: true))
            return family;

        return version;
    }

    /// <summary>获取特殊分组对应的本地化资源键；普通版本键返回 <see langword="null" />。</summary>
    public static string? GetDisplayKey(string key)
    {
        return key switch
        {
            OtherGroupKey => "Download.Comp.Detail.VersionGroup.Other",
            SnapshotGroupKey => "Download.Comp.Detail.VersionGroup.Snapshot",
            AprilFoolsGroupKey => "Download.Version.Type.AprilFools",
            OldGroupKey => "Download.Comp.Detail.VersionGroup.Old",
            _ => null
        };
    }

    /// <summary>将稳定分组键（含可能的加载器前缀）转换为当前语言下的显示名称。</summary>
    public static string GetDisplayName(string key)
    {
        if (key.Contains(OtherGroupKey, StringComparison.Ordinal))
            return key.Replace(
                OtherGroupKey,
                Lang.Text("Download.Comp.Detail.VersionGroup.Other"),
                StringComparison.Ordinal);
        if (key.Contains(SnapshotGroupKey, StringComparison.Ordinal))
            return key.Replace(
                SnapshotGroupKey,
                Lang.Text("Download.Comp.Detail.VersionGroup.Snapshot"),
                StringComparison.Ordinal);
        if (key.Contains(AprilFoolsGroupKey, StringComparison.Ordinal))
            return key.Replace(
                AprilFoolsGroupKey,
                Lang.Text("Download.Version.Type.AprilFools"),
                StringComparison.Ordinal);
        if (key.Contains(OldGroupKey, StringComparison.Ordinal))
            return key.Replace(
                OldGroupKey,
                Lang.Text("Download.Comp.Detail.VersionGroup.Old"),
                StringComparison.Ordinal);

        return Comp.FormatGameVersionInKey(key);
    }

    /// <summary>按版本倒序比较筛选项分组键；特殊分组按 快照 &lt; 愚人节 &lt; 旧版本 &lt; 其他 排在普通版本之后。</summary>
    public static int CompareGroupKeys(
        string? left,
        string? right,
        McVersionTimeline? timeline = null)
    {
        var sx = left ?? string.Empty;
        var sy = right ?? string.Empty;
        if (sx == sy)
            return 0;

        var rankX = GetSpecialGroupRank(sx);
        var rankY = GetSpecialGroupRank(sy);
        if (rankX > 0 || rankY > 0)
        {
            if (rankX == 0) return -1;
            if (rankY == 0) return 1;
            return rankX != rankY
                ? rankX.CompareTo(rankY)
                : string.Compare(sx, sy, StringComparison.Ordinal);
        }

        var effective = timeline ?? McVersionTimelineStore.Default.Current;
        return -effective.Compare(sx, sy);
    }

    /// <summary>按卡片展示顺序比较分组键：指定置顶项最前，其余按版本号倒序，特殊分组置后。</summary>
    public static int CompareCardKeys(
        string? left,
        string? right,
        string topmost = "",
        McVersionTimeline? timeline = null)
    {
        var sx = left ?? string.Empty;
        var sy = right ?? string.Empty;
        if (sx == sy)
            return 0;
        if (!string.IsNullOrEmpty(topmost))
        {
            if (sx == topmost) return -1;
            if (sy == topmost) return 1;
        }

        var versionX = StripLoaderPrefix(sx);
        var versionY = StripLoaderPrefix(sy);
        var rankX = GetSpecialGroupRank(versionX);
        var rankY = GetSpecialGroupRank(versionY);
        if (rankX > 0 || rankY > 0)
        {
            if (rankX == 0) return -1;
            if (rankY == 0) return 1;
            return rankX != rankY
                ? rankX.CompareTo(rankY)
                : string.Compare(sx, sy, StringComparison.Ordinal);
        }

        var effective = timeline ?? McVersionTimelineStore.Default.Current;
        var versionSort = -effective.Compare(versionX, versionY);
        return versionSort != 0
            ? versionSort
            : -VersionStringComparer.CompareVersion(sx, sy);
    }

    public static IComparer<string> GroupKeyComparer { get; } =
        Comparer<string>.Create((x, y) => CompareGroupKeys(x, y));

    public static IComparer<string> CreateCardKeyComparer(string topmost = "")
    {
        return Comparer<string>.Create((x, y) => CompareCardKeys(x, y, topmost));
    }

    private static int GetSpecialGroupRank(string key)
    {
        return key switch
        {
            SnapshotGroupKey => 1,
            AprilFoolsGroupKey => 2,
            OldGroupKey => 3,
            OtherGroupKey => 4,
            _ when !key.Contains('.') => 5,
            _ => 0
        };
    }

    private static string StripLoaderPrefix(string value)
    {
        var space = value.IndexOf(' ');
        if (space <= 0)
            return value;

        var prefix = value[..space];
        return Enum.TryParse<Comp.CompLoaderType>(prefix, ignoreCase: false, out var loader)
            && loader != Comp.CompLoaderType.Any
                ? value[(space + 1)..]
                : value;
    }
}
