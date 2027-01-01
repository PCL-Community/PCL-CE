using PCL.Core.Minecraft.Versioning;

namespace PCL;

/// <summary>
/// Minecraft 游戏版本号比较器。
/// 基于按发布时间从早到晚排列的 mc-versions 列表直接比较行号；对尚未收录的未来版本（如 <c>26.9</c>）提供结构化全序定位。
/// </summary>
public static class McVersionComparer
{
    public const string UNKNOWN_VERSION_KEY = "UnknownVersion";

    public static IComparer<string> Instance { get; } = new VersionComparer();

    /// <summary>
    /// 判断版本名是否可被 mc-versions 列表或结构化规则识别（排除未知值、占位符及自定义名称）。
    /// </summary>
    public static bool IsRecognizedVersion(string? version) =>
        McVersionTimelineStore.Default.Current.IsRecognized(version);

    /// <summary>
    /// 比较两个 Minecraft 版本号；等同 <c>left &gt;= right</c>。
    /// </summary>
    public static bool CompareVersionGe(string? left, string? right) => CompareVersion(left, right) >= 0;

    /// <summary>
    /// 比较两个 Minecraft 版本号；等同 <c>left &gt; right</c>。
    /// </summary>
    public static bool CompareVersionGt(string? left, string? right) => CompareVersion(left, right) > 0;

    /// <summary>
    /// 比较两个 Minecraft 版本号；等同 <c>left &lt;= right</c>。
    /// </summary>
    public static bool CompareVersionLe(string? left, string? right) => CompareVersion(left, right) <= 0;

    /// <summary>
    /// 比较两个 Minecraft 版本号；等同 <c>left &lt; right</c>。
    /// </summary>
    public static bool CompareVersionLt(string? left, string? right) => CompareVersion(left, right) < 0;

    /// <summary>
    /// 判断指定 Minecraft 版本是否位于闭区间 <c>[minInclusive, maxInclusive]</c> 内。
    /// 未知/空版本返回 <see langword="false"/>。
    /// </summary>
    public static bool IsVersionInRange(string? version, string minInclusive, string maxInclusive) =>
        McVersionTimelineStore.Default.Current.IsInRange(version, minInclusive, maxInclusive);

    /// <summary>
    /// 比较两个 Minecraft 版本号：若 <paramref name="left"/> 较新返回 1，相同返回 0，<paramref name="right"/> 较新返回 -1。
    /// </summary>
    public static int CompareVersion(string? left, string? right) =>
        McVersionTimelineStore.Default.Current.Compare(left, right);

    /// <summary>
    /// 使用指定时间线快照比较两个 Minecraft 版本号。
    /// </summary>
    public static int CompareVersion(string? left, string? right, McVersionTimeline timeline) =>
        timeline.Compare(left, right);

    /// <summary>
    /// 比较两个 Minecraft 版本号的排序器。
    /// </summary>
    public sealed class VersionComparer : IComparer<string>
    {
        public int Compare(string? x, string? y) => CompareVersion(x, y);
    }
}
