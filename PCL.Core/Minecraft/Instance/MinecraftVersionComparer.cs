using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using PCL.Core.Utils.Exts;

namespace PCL.Core.Minecraft.Instance;

/// <summary>Minecraft 版本名的宽松比较器，支持正式版、快照、预发布版和加载器版本。</summary>
public static class MinecraftVersionComparer
{
    public const string UnknownVersionKey = "UnknownVersion";

    public static bool CompareVersionGe(string? left, string? right)
    {
        return CompareVersion(left, right) >= 0;
    }

    public static int CompareVersion(string? left, string? right)
    {
        var leftUnknown = string.IsNullOrEmpty(left)
            || string.Equals(
                left,
                MinecraftInstanceInfo.UnknownVanillaName,
                StringComparison.OrdinalIgnoreCase);
        var rightUnknown = string.IsNullOrEmpty(right)
            || string.Equals(
                right,
                MinecraftInstanceInfo.UnknownVanillaName,
                StringComparison.OrdinalIgnoreCase);
        if (leftUnknown || rightUnknown)
            return leftUnknown && rightUnknown
                ? 0
                : leftUnknown
                    ? 1
                    : -1;

        left = left!.ToLowerInvariant();
        right = right!.ToLowerInvariant();
        var leftParts = left
            .Replace("快照", "snapshot")
            .Replace("预览版", "pre")
            .RegexSearch(MinecraftVersionHelper.VersionTokenRegex());
        var rightParts = right
            .Replace("快照", "snapshot")
            .Replace("预览版", "pre")
            .RegexSearch(MinecraftVersionHelper.VersionTokenRegex());
        var index = 0;
        while (true)
        {
            if (leftParts.Count - 1 < index && rightParts.Count - 1 < index)
                return Math.Sign(string.CompareOrdinal(left, right));

            var leftValue = leftParts.Count - 1 < index ? "0" : leftParts[index];
            var rightValue = rightParts.Count - 1 < index ? "0" : rightParts[index];
            if (leftValue == rightValue)
            {
                index++;
                continue;
            }

            leftValue = _NormalizeToken(leftValue);
            rightValue = _NormalizeToken(rightValue);
            var leftNumber = MinecraftVersionHelper.Val(leftValue);
            var rightNumber = MinecraftVersionHelper.Val(rightValue);
            if (leftNumber == 0d && rightNumber == 0d)
            {
                var comparison = string.CompareOrdinal(leftValue, rightValue);
                if (comparison != 0)
                    return Math.Sign(comparison);
            }
            else if (leftNumber > rightNumber)
            {
                return 1;
            }
            else if (leftNumber < rightNumber)
            {
                return -1;
            }

            index++;
        }
    }

    private static string _NormalizeToken(string value)
    {
        return value switch
        {
            "rc" => "-1",
            "pre" => "-2",
            "snapshot" => "-3",
            "experimental" => "-4",
            _ => value
        };
    }

    public sealed class VersionComparer : IComparer<string>
    {
        public int Compare(string? x, string? y)
        {
            return CompareVersion(x, y);
        }
    }
}

internal static partial class MinecraftVersionHelper
{
    public static double Val(object? value)
    {
        if (value is null) return 0d;
        var text = value.ToString();
        if (string.IsNullOrWhiteSpace(text) || text == "&") return 0d;

        var match = _NumberRegex().Match(text);
        if (!match.Success) return 0d;
        return double.TryParse(
            match.Value,
            NumberStyles.Float,
            CultureInfo.InvariantCulture,
            out var result)
            ? result
            : 0d;
    }

    public static string? Seek(string? text, Regex regex)
    {
        if (string.IsNullOrEmpty(text)) return null;
        var match = regex.Match(text);
        return match.Success ? match.Value : null;
    }

    public static Version ParseThreePartVersion(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return new Version(9999, 0, 0);
        var segments = text.Split(' ', '_', '-', '.');
        if (text.StartsWith("1.", StringComparison.Ordinal))
            return new Version(
                (int)Math.Round(Val(segments.Length >= 2 ? segments[1] : "0")),
                0,
                (int)Math.Round(Val(segments.Length >= 3 ? segments[2] : "0")));

        if (_ModernVersionRegex().IsMatch(text))
            return new Version(
                (int)Math.Round(Val(segments[0])),
                (int)Math.Round(Val(segments[1])),
                (int)Math.Round(Val(segments.Length >= 3 ? segments[2] : "0")));

        return new Version(9999, 0, 0);
    }

    [GeneratedRegex("[a-z]+|[0-9]+")]
    internal static partial Regex VersionTokenRegex();

    [GeneratedRegex(@"[-+]?\d+(?:\.\d+)?")]
    private static partial Regex _NumberRegex();

    [GeneratedRegex(@"^[2-9][0-9]\.")]
    private static partial Regex _ModernVersionRegex();
}