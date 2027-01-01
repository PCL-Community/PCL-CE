using System;
using System.Collections.Generic;

namespace PCL.Core.Minecraft.Versioning;

/// <summary>
/// 不可变的排序键，为已知与未收录版本提供严格全序（保证自反、反对称、传递）。
/// </summary>
internal readonly record struct McVersionSortKey(
    int AnchorIndex,
    int SubOrder,
    McStructuredKey StructuredKey,
    string Normalized) : IComparable<McVersionSortKey>
{
    public int CompareTo(McVersionSortKey other)
    {
        var cmp = AnchorIndex.CompareTo(other.AnchorIndex);
        if (cmp != 0) return cmp;
        cmp = SubOrder.CompareTo(other.SubOrder);
        if (cmp != 0) return cmp;
        cmp = StructuredKey.CompareTo(other.StructuredKey);
        if (cmp != 0) return cmp;
        return string.CompareOrdinal(Normalized, other.Normalized);
    }
}

/// <summary>
/// 专职为「不在 mc-versions 列表中」的版本（如整个家族尚未收录的 <c>26.9</c> 或未收录补丁 <c>26.1.3</c>）
/// 计算与已知时间线一致且可传递的锚点排序键。
/// </summary>
internal sealed class McVersionFallbackAnchorIndex
{
    private readonly int _totalCount;
    private readonly int _release10Index;
    private readonly Dictionary<string, List<(int Index, McStructuredKey Key)>> _entriesByFamily;
    private readonly List<(McStructuredKey Key, int Index)> _orderedStructuredEntries;
    private readonly List<(int Year, int Week, char Suffix, int Index)> _weeklySnapshots;
    private readonly McStructuredKey _maxStructuredKey;
    private readonly bool _hasMaxStructuredKey;
    private readonly int _maxYear;

    public McVersionFallbackAnchorIndex(IReadOnlyList<string> versions, int release10Index)
    {
        _totalCount = versions.Count;
        _release10Index = release10Index;
        _entriesByFamily = new Dictionary<string, List<(int Index, McStructuredKey Key)>>(StringComparer.OrdinalIgnoreCase);
        _orderedStructuredEntries = new List<(McStructuredKey Key, int Index)>(versions.Count);
        _weeklySnapshots = [];

        var maxYear = 0;
        for (var i = 0; i < versions.Count; i++)
        {
            var id = versions[i];
            if (string.IsNullOrWhiteSpace(id))
                continue;

            if (McStructuredVersion.TryParse(id, out var key))
            {
                _orderedStructuredEntries.Add((key, i));
                if (!_hasMaxStructuredKey || key > _maxStructuredKey)
                {
                    _maxStructuredKey = key;
                    _hasMaxStructuredKey = true;
                }

                if (key.Era == McStructuredKey.EraYearDrop && key.Major > maxYear)
                    maxYear = key.Major;

                if (key.Family is { } family)
                {
                    if (!_entriesByFamily.TryGetValue(family, out var list))
                    {
                        list = [];
                        _entriesByFamily[family] = list;
                    }
                    list.Add((i, key));
                }
            }
            else if (McStructuredVersion.TryParseWeeklySnapshot(id, out var year, out var week, out var suffix))
            {
                _weeklySnapshots.Add((year, week, suffix, i));
                if (year > maxYear)
                    maxYear = year;
            }
        }

        _orderedStructuredEntries.Sort(static (a, b) =>
        {
            var cmp = a.Key.CompareTo(b.Key);
            return cmp != 0 ? cmp : a.Index.CompareTo(b.Index);
        });
        _weeklySnapshots.Sort(static (a, b) =>
        {
            var cmp = a.Year.CompareTo(b.Year);
            if (cmp != 0) return cmp;
            cmp = a.Week.CompareTo(b.Week);
            if (cmp != 0) return cmp;
            cmp = a.Suffix.CompareTo(b.Suffix);
            return cmp != 0 ? cmp : a.Index.CompareTo(b.Index);
        });

        _maxYear = maxYear;
    }

    public McVersionSortKey ResolveUnknownKey(string normalized)
    {
        var lower = normalized.ToLowerInvariant();

        // 1. 可解析为结构化 MC 版本（含未来新家族如 26.9、26.9-snapshot-1、26.10、27.1）
        if (McStructuredVersion.TryParse(normalized, out var structured))
        {
            if (structured.Era == McStructuredKey.EraPreRelease)
            {
                var anchor = _FindPreReleaseAnchor(structured);
                return new McVersionSortKey(anchor, anchor < 0 ? 0 : 1, structured, lower);
            }

            if (!_hasMaxStructuredKey || structured > _maxStructuredKey)
                return new McVersionSortKey(_totalCount, 0, structured, lower);

            if (structured.Family is { } family && _entriesByFamily.TryGetValue(family, out var familyEntries))
                return _AnchorWithinFamily(familyEntries, structured, lower);

            var floorIndex = _FindFloorStructuredAnchor(structured);
            return new McVersionSortKey(floorIndex, 1, structured, lower);
        }

        // 2. 未收录的周快照（如未来愚人节或假设周快照 27w01a）
        if (McStructuredVersion.TryParseWeeklySnapshot(normalized, out var year, out var week, out var suffix))
        {
            var weeklyKey = new McStructuredKey(
                year >= 26 ? McStructuredKey.EraYearDrop : McStructuredKey.EraLegacy1,
                year,
                1000 + week,
                suffix,
                McStructuredKey.StageSnapshot,
                0,
                0);

            if (year > _maxYear)
                return new McVersionSortKey(_totalCount, 1, weeklyKey, lower);

            var anchor = _FindWeeklySnapshotAnchor(year, week, suffix);
            return anchor >= 0
                ? new McVersionSortKey(anchor, 1, weeklyKey, lower)
                : new McVersionSortKey(_totalCount, 1, weeklyKey, lower);
        }

        // 3. 其他无法解析的非空自定义版本字符串：置于结构化未来版本之后、Unknown 之前
        return new McVersionSortKey(_totalCount + 1, 0, default, lower);
    }

    private static McVersionSortKey _AnchorWithinFamily(
        List<(int Index, McStructuredKey Key)> familyEntries,
        McStructuredKey structured,
        string lower)
    {
        var bestIndex = -1;
        McStructuredKey bestKey = default;
        var minIndex = int.MaxValue;
        foreach (var entry in familyEntries)
        {
            if (entry.Index < minIndex)
                minIndex = entry.Index;
            if (entry.Key <= structured && (bestIndex < 0 || entry.Key >= bestKey))
            {
                bestIndex = entry.Index;
                bestKey = entry.Key;
            }
        }

        return bestIndex >= 0
            ? new McVersionSortKey(bestIndex, 1, structured, lower)
            : new McVersionSortKey(minIndex, -1, structured, lower);
    }

    private int _FindPreReleaseAnchor(McStructuredKey key)
    {
        var limit = _release10Index >= 0 ? _release10Index : _totalCount;
        var anchor = -1;
        foreach (var entry in _orderedStructuredEntries)
        {
            if (entry.Key.Era != McStructuredKey.EraPreRelease)
                break;
            if (entry.Index >= limit)
                continue;
            if (entry.Key <= key)
            {
                if (entry.Index > anchor)
                    anchor = entry.Index;
            }
            else
            {
                break;
            }
        }

        return anchor;
    }

    private int _FindFloorStructuredAnchor(McStructuredKey key)
    {
        var anchor = _release10Index >= 0 ? _release10Index : -1;
        foreach (var entry in _orderedStructuredEntries)
        {
            if (entry.Key <= key)
            {
                if (entry.Index > anchor)
                    anchor = entry.Index;
            }
            else
            {
                break;
            }
        }

        return anchor;
    }

    private int _FindWeeklySnapshotAnchor(int year, int week, char suffix)
    {
        var anchor = -1;
        foreach (var entry in _weeklySnapshots)
        {
            var cmp = entry.Year.CompareTo(year);
            if (cmp == 0) cmp = entry.Week.CompareTo(week);
            if (cmp == 0) cmp = entry.Suffix.CompareTo(suffix);
            if (cmp <= 0)
            {
                if (entry.Index > anchor)
                    anchor = entry.Index;
            }
            else
            {
                break;
            }
        }

        return anchor;
    }
}
