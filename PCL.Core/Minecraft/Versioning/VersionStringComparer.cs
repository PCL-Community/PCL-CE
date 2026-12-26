using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace PCL.Core.Minecraft.Versioning;

/// <summary>
/// 通用版本号字符串比较器（用于 Forge、NeoForge、OptiFine、Maven 支持库等非 Minecraft 游戏本体版本）。
/// </summary>
public sealed partial class VersionStringComparer : IComparer<string?>
{
    public static VersionStringComparer Instance { get; } = new();

    private static readonly Regex TokenPattern = _TokenPattern();

    [GeneratedRegex("[a-z]+|[0-9]+", RegexOptions.CultureInvariant)]
    private static partial Regex _TokenPattern();

    public int Compare(string? x, string? y) => CompareVersion(x, y);

    public static bool CompareGe(string? left, string? right) => CompareVersion(left, right) >= 0;

    public static int CompareVersion(string? left, string? right)
    {
        var leftEmpty = string.IsNullOrEmpty(left);
        var rightEmpty = string.IsNullOrEmpty(right);
        if (leftEmpty || rightEmpty)
        {
            if (leftEmpty && rightEmpty) return 0;
            return leftEmpty ? -1 : 1;
        }

        var leftLower = left!.ToLowerInvariant();
        var rightLower = right!.ToLowerInvariant();
        var leftMatches = TokenPattern.Matches(leftLower);
        var rightMatches = TokenPattern.Matches(rightLower);

        var maxCount = Math.Max(leftMatches.Count, rightMatches.Count);
        for (var i = 0; i < maxCount; i++)
        {
            var leftToken = i < leftMatches.Count ? leftMatches[i].Value : "0";
            var rightToken = i < rightMatches.Count ? rightMatches[i].Value : "0";
            if (string.Equals(leftToken, rightToken, StringComparison.Ordinal))
                continue;

            var leftHasNum = _TryGetNumericWeight(leftToken, out var leftNum);
            var rightHasNum = _TryGetNumericWeight(rightToken, out var rightNum);

            if (leftHasNum || rightHasNum)
            {
                var lVal = leftHasNum ? leftNum : 0L;
                var rVal = rightHasNum ? rightNum : 0L;
                var numCmp = lVal.CompareTo(rVal);
                if (numCmp != 0)
                    return numCmp;
            }

            var strCmp = string.CompareOrdinal(leftToken, rightToken);
            if (strCmp != 0)
                return strCmp > 0 ? 1 : -1;
        }

        return string.CompareOrdinal(leftLower, rightLower) switch
        {
            > 0 => 1,
            < 0 => -1,
            _ => 0
        };
    }

    private static bool _TryGetNumericWeight(string token, out long weight)
    {
        switch (token)
        {
            case "rc":
                weight = -1;
                return true;
            case "pre":
                weight = -2;
                return true;
            case "beta":
                weight = -3;
                return true;
            case "snapshot":
                weight = -4;
                return true;
            case "alpha":
                weight = -5;
                return true;
            case "experimental":
                weight = -6;
                return true;
            default:
                return long.TryParse(token, NumberStyles.None, CultureInfo.InvariantCulture, out weight);
        }
    }
}
