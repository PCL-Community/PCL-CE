using System;
using System.Collections.Generic;

namespace PCL.Core.Minecraft.Versioning;

/// <summary>
/// 不可变的 mc-versions 列表时间线快照（按发布时间从早到晚、从上到下排列）。
/// 已知版本直接按行号对比；未收录版本委托给 <see cref="McVersionFallbackAnchorIndex"/> 定位。
/// </summary>
public sealed class McVersionTimeline
{
    private readonly IReadOnlyList<string> _versions;
    private readonly Dictionary<string, int> _indexById;
    private readonly Dictionary<string, int> _releaseFamilyIndexDesc;
    private readonly McVersionFallbackAnchorIndex _fallbackIndex;

    public McVersionTimeline(IReadOnlyList<string> versions)
    {
        _versions = versions;
        _indexById = new Dictionary<string, int>(versions.Count, StringComparer.OrdinalIgnoreCase);

        var release10Index = -1;
        for (var i = 0; i < versions.Count; i++)
        {
            var id = versions[i];
            if (string.IsNullOrWhiteSpace(id))
                continue;

            _indexById.TryAdd(id, i);
            var normalized = McVersionNormalizer.NormalizeForLookup(id);
            if (!string.Equals(normalized, id, StringComparison.OrdinalIgnoreCase))
                _indexById.TryAdd(normalized, i);

            if (release10Index < 0 && string.Equals(id, "1.0", StringComparison.OrdinalIgnoreCase))
                release10Index = i;
        }

        Release10Index = release10Index;
        _fallbackIndex = new McVersionFallbackAnchorIndex(versions, release10Index);

        var families = new List<string>();
        var familySet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string? latestRelease = null;

        for (var i = versions.Count - 1; i >= 0; i--)
        {
            var id = versions[i];
            if (release10Index >= 0 && i < release10Index)
                break;

            if (!McVersionNormalizer.TryGetReleaseFamily(id, out var family, allowPrerelease: false))
                continue;

            latestRelease ??= id;
            if (familySet.Add(family))
                families.Add(family);
        }

        ReleaseFamiliesDescending = families;
        LatestReleaseVersion = latestRelease;
        LatestReleaseFamily = families.Count > 0 ? families[0] : null;
        LatestVersion = versions.Count > 0 ? versions[^1] : null;

        _releaseFamilyIndexDesc = new Dictionary<string, int>(families.Count, StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < families.Count; i++)
            _releaseFamilyIndexDesc[families[i]] = i;
    }

    public int Count => _versions.Count;

    public IReadOnlyList<string> Versions => _versions;

    /// <summary>版本 <c>1.0</c> 在 mc-versions 列表中的行号（0-based）。</summary>
    public int Release10Index { get; }

    /// <summary>按时间从新到旧排列的已知正式版主版本家族（如 <c>26.4</c>、<c>26.3</c>、…、<c>1.0</c>）。</summary>
    public IReadOnlyList<string> ReleaseFamiliesDescending { get; }

    /// <summary>mc-versions 列表中最新的正式版完整版本号（如 <c>26.4.1</c>）。</summary>
    public string? LatestReleaseVersion { get; }

    /// <summary>mc-versions 列表中最新的正式版主版本家族（如 <c>26.4</c>）。</summary>
    public string? LatestReleaseFamily { get; }

    /// <summary>mc-versions 列表中最后一行（最新）版本。</summary>
    public string? LatestVersion { get; }

    public int GetReleaseFamilyIndexDescending(string family) =>
        _releaseFamilyIndexDesc.TryGetValue(family, out var idx) ? idx : -1;

    public bool TryGetIndex(string? version, out int index)
    {
        index = -1;
        if (McVersionNormalizer.IsUnknown(version))
            return false;

        var trimmed = version!.Trim();
        if (_indexById.TryGetValue(trimmed, out index))
            return true;

        var normalized = McVersionNormalizer.NormalizeForLookup(trimmed);
        return !string.IsNullOrEmpty(normalized) && _indexById.TryGetValue(normalized, out index);
    }

    public bool IsKnown(string? version) => TryGetIndex(version, out _);

    /// <summary>
    /// 判断版本号是否可被 mc-versions 列表或结构化规则识别（已知版本、结构化版本或周快照）；
    /// 无法识别的自定义名称或占位符（如 <c>pending</c>）返回 <see langword="false"/>。
    /// </summary>
    public bool IsRecognized(string? version)
    {
        if (McVersionNormalizer.IsUnknown(version))
            return false;

        if (TryGetIndex(version, out _))
            return true;

        var normalized = McVersionNormalizer.NormalizeForLookup(version);
        return McStructuredVersion.TryParse(normalized, out _)
            || McStructuredVersion.TryParseWeeklySnapshot(normalized, out _, out _, out _);
    }

    /// <summary>
    /// 判断是否为远古版本：直接对比其在列表中的位置是否比 <c>1.0</c> 所在行数更靠前。
    /// </summary>
    public bool IsBeforeRelease10(string? version)
    {
        if (McVersionNormalizer.IsUnknown(version))
            return false;

        if (TryGetIndex(version, out var idx))
            return Release10Index >= 0 && idx < Release10Index;

        return Compare(version, "1.0") < 0;
    }

    /// <summary>
    /// 比较两个 Minecraft 版本号：若 <paramref name="left"/> 较新返回 1，相同返回 0，<paramref name="right"/> 较新返回 -1。
    /// </summary>
    public int Compare(string? left, string? right)
    {
        var cmp = _ResolveSortKey(left).CompareTo(_ResolveSortKey(right));
        return cmp switch
        {
            > 0 => 1,
            < 0 => -1,
            _ => 0
        };
    }

    public bool CompareGe(string? left, string? right) => Compare(left, right) >= 0;

    public bool IsInRange(string? version, string minInclusive, string maxInclusive) =>
        !McVersionNormalizer.IsUnknown(version)
        && Compare(version, minInclusive) >= 0
        && Compare(version, maxInclusive) <= 0;

    private McVersionSortKey _ResolveSortKey(string? version)
    {
        if (McVersionNormalizer.IsUnknown(version))
            return new McVersionSortKey(int.MaxValue, 0, default, string.Empty);

        if (TryGetIndex(version, out var knownIndex))
            return new McVersionSortKey(knownIndex, 0, default, string.Empty);

        var normalized = McVersionNormalizer.NormalizeForLookup(version);
        return _fallbackIndex.ResolveUnknownKey(normalized);
    }
}
