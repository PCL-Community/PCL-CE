using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json.Nodes;
using PCL.Core.Utils;

namespace PCL.Core.Minecraft.Versioning;

/// <summary>
/// 权威版本清单纯数据构建器（无网络与磁盘 I/O）：
/// 负责合并主源与 UVMC 清单、去重、按 UTC 发布时间升序排列（同时间戳按自然版本号破平）以及文本行序列化/反序列化。
/// </summary>
public static class McVersionTimelineBuilder
{
    public static IReadOnlyList<string> BuildFromManifests(JsonObject primaryManifest, JsonObject uvmcManifest)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var entries = new List<(string Id, DateTimeOffset ReleaseTimeUtc)>();

        _CollectEntries(primaryManifest["versions"] as JsonArray, seen, entries);
        _CollectEntries(uvmcManifest["versions"] as JsonArray, seen, entries);

        entries.Sort(static (left, right) =>
        {
            var timeCmp = left.ReleaseTimeUtc.CompareTo(right.ReleaseTimeUtc);
            return timeCmp != 0 ? timeCmp : _CompareNaturalId(left.Id, right.Id);
        });

        var result = new string[entries.Count];
        for (var i = 0; i < entries.Count; i++)
            result[i] = entries[i].Id;
        return result;
    }

    public static string FormatLines(IReadOnlyList<string> versions) =>
        string.Join('\n', versions) + "\n";

    public static IReadOnlyList<string> ParseLines(string content)
    {
        var result = new List<string>();
        foreach (var rawLine in content.Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length > 0)
                result.Add(line);
        }
        return result;
    }

    private static void _CollectEntries(
        JsonArray? versions,
        HashSet<string> seen,
        List<(string Id, DateTimeOffset ReleaseTimeUtc)> entries)
    {
        if (versions is null)
            return;

        foreach (var node in versions)
        {
            if (node is not JsonObject obj)
                continue;

            var id = obj["id"]?.GetValue<string>().Trim();
            if (string.IsNullOrEmpty(id) || !seen.Add(id))
                continue;

            var releaseTimeText = obj["releaseTime"]?.GetValue<string>();
            entries.Add((id, _ParseReleaseTimeUtc(releaseTimeText)));
        }
    }

    private static DateTimeOffset _ParseReleaseTimeUtc(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return DateTimeOffset.MinValue;

        var normalized = text.Trim();
        var addDay = false;
        var endOfDay = RegexPatterns.Iso8601EndOfDay.Match(normalized);
        if (endOfDay.Success)
        {
            normalized = normalized.Remove(endOfDay.Index + 1, 2).Insert(endOfDay.Index + 1, "00");
            addDay = true;
        }

        if (normalized.EndsWith("-00:00", StringComparison.Ordinal))
            normalized = normalized[..^6] + "+00:00";

        var parsed = DateTimeOffset.Parse(normalized, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
        if (addDay)
            parsed = parsed.AddDays(1);
        return parsed.ToUniversalTime();
    }

    private static int _CompareNaturalId(string left, string right)
    {
        var i = 0;
        var j = 0;
        while (i < left.Length && j < right.Length)
        {
            var leftDigit = char.IsAsciiDigit(left[i]);
            var rightDigit = char.IsAsciiDigit(right[j]);

            if (leftDigit && rightDigit)
            {
                var leftStart = i;
                while (i < left.Length && char.IsAsciiDigit(left[i])) i++;
                var rightStart = j;
                while (j < right.Length && char.IsAsciiDigit(right[j])) j++;

                var leftNum = long.Parse(left.AsSpan(leftStart, i - leftStart), CultureInfo.InvariantCulture);
                var rightNum = long.Parse(right.AsSpan(rightStart, j - rightStart), CultureInfo.InvariantCulture);
                var cmp = leftNum.CompareTo(rightNum);
                if (cmp != 0) return cmp;
            }
            else if (leftDigit != rightDigit)
            {
                return leftDigit ? -1 : 1;
            }
            else
            {
                var cmp = char.ToLowerInvariant(left[i]).CompareTo(char.ToLowerInvariant(right[j]));
                if (cmp != 0) return cmp;
                i++;
                j++;
            }
        }

        return left.Length.CompareTo(right.Length);
    }
}
