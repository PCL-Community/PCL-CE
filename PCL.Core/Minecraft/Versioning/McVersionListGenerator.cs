using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using PCL.Core.Utils;

namespace PCL.Core.Minecraft.Versioning;

/// <summary>
/// 权威 Minecraft 版本清单生成器：双源原子拉取（官方/镜像站 + UVMC）、合并去重、按 UTC 发布时间升序排列。
/// </summary>
public static class McVersionListGenerator
{
    public const string MojangManifestV2Url = "https://piston-meta.mojang.com/mc/game/version_manifest_v2.json";
    public const string MojangManifestUrl = "https://launchermeta.mojang.com/mc/game/version_manifest.json";
    public const string BmclapiManifestUrl = "https://bmclapi2.bangbang93.com/mc/game/version_manifest.json";

    public const string UvmcOfficialManifestUrl = "https://zkitefly.github.io/unlisted-versions-of-minecraft/version_manifest.json";
    public const string UvmcMirrorManifestUrl = "https://alist.8mi.tech/d/mirror/unlisted-versions-of-minecraft/Auto/version_manifest.json";

    public static IReadOnlyList<string> GetPrimaryUrls(bool preferMirror = false) => preferMirror
        ? [BmclapiManifestUrl, MojangManifestV2Url, MojangManifestUrl]
        : [MojangManifestV2Url, MojangManifestUrl, BmclapiManifestUrl];

    public static IReadOnlyList<string> GetUvmcUrls(bool preferMirror = false) => preferMirror
        ? [UvmcMirrorManifestUrl, UvmcOfficialManifestUrl]
        : [UvmcOfficialManifestUrl, UvmcMirrorManifestUrl];

    /// <summary>
    /// 并行拉取主源与 UVMC 清单并生成有序版本列表；任一源全部地址均失败时抛出异常。
    /// </summary>
    public static async Task<IReadOnlyList<string>> FetchAsync(
        Func<string, CancellationToken, Task<string>> fetchTextAsync,
        bool preferMirror = false,
        CancellationToken cancellationToken = default)
    {
        var primaryTask = _FetchFirstAsync(GetPrimaryUrls(preferMirror), "Official/Mirror", fetchTextAsync, cancellationToken);
        var uvmcTask = _FetchFirstAsync(GetUvmcUrls(preferMirror), "UVMC", fetchTextAsync, cancellationToken);

        await Task.WhenAll(primaryTask, uvmcTask).ConfigureAwait(false);
        return BuildFromManifests(await primaryTask.ConfigureAwait(false), await uvmcTask.ConfigureAwait(false));
    }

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

    private static async Task<JsonObject> _FetchFirstAsync(
        IReadOnlyList<string> urls,
        string sourceLabel,
        Func<string, CancellationToken, Task<string>> fetchTextAsync,
        CancellationToken cancellationToken)
    {
        Exception? lastError = null;
        foreach (var url in urls)
        {
            try
            {
                var text = await fetchTextAsync(url, cancellationToken).ConfigureAwait(false);
                return (JsonObject)JsonCompat.ParseNode(text);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                lastError = ex;
            }
        }

        throw new InvalidOperationException(
            $"获取 {sourceLabel} 版本清单失败（已尝试：{string.Join(", ", urls)}）。",
            lastError);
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

            entries.Add((id, _ParseReleaseTimeUtc(obj["releaseTime"]?.GetValue<string>())));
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
