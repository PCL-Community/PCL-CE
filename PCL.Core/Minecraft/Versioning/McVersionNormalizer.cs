using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace PCL.Core.Minecraft.Versioning;

/// <summary>
/// Minecraft 游戏版本名标准化、格式判定与版本家族提取工具。
/// </summary>
public static partial class McVersionNormalizer
{
    public const string UnknownVersion = "Unknown";

    private static readonly Dictionary<string, string> ExactAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["20w14∞"] = "20w14infinite",
        ["2.0"] = "2point0_blue",
        ["2.0_blue"] = "2point0_blue",
        ["2.0_red"] = "2point0_red",
        ["2.0_purple"] = "2point0_purple",
        ["1.19-exp1"] = "1.19_deep_dark_experimental_snapshot-1",
        ["1.14.3 - Combat Test"] = "1_14_combat-212796",
        ["1.14.3_-_Combat_Test"] = "1_14_combat-212796",
        ["Combat Test 2"] = "1_14_combat-0",
        ["Combat_Test_2"] = "1_14_combat-0",
        ["Combat Test 3"] = "1_14_combat-3",
        ["Combat_Test_3"] = "1_14_combat-3",
        ["Combat Test 4"] = "1_15_combat-1",
        ["Combat_Test_4"] = "1_15_combat-1",
        ["Combat Test 5"] = "1_15_combat-6",
        ["Combat_Test_5"] = "1_15_combat-6",
        ["Combat Test 6"] = "1_16_combat-0",
        ["Combat_Test_6"] = "1_16_combat-0",
        ["Combat Test 7"] = "1_16_combat-1",
        ["Combat_Test_7"] = "1_16_combat-1",
        ["Combat Test 7b"] = "1_16_combat-2",
        ["Combat_Test_7b"] = "1_16_combat-2",
        ["Combat Test 7c"] = "1_16_combat-3",
        ["Combat_Test_7c"] = "1_16_combat-3",
        ["Combat Test 8"] = "1_16_combat-4",
        ["Combat_Test_8"] = "1_16_combat-4",
        ["Combat Test 8b"] = "1_16_combat-5",
        ["Combat_Test_8b"] = "1_16_combat-5",
        ["Combat Test 8c"] = "1_16_combat-6",
        ["Combat_Test_8c"] = "1_16_combat-6"
    };

    private static readonly Regex DotCombatPattern = _DotCombatPattern();
    private static readonly Regex ShortExpPattern = _ShortExpPattern();
    private static readonly Regex TrailingZeroPatchPattern = _TrailingZeroPatchPattern();
    private static readonly Regex StandardPrefixPattern = _StandardPrefixPattern();
    private static readonly Regex PureReleasePattern = _PureReleasePattern();
    private static readonly Regex FamilyPrefixPattern = _FamilyPrefixPattern();
    private static readonly Regex Pre14DashPattern = _Pre14DashPattern();

    [GeneratedRegex(@"^1\.(\d+)_combat-(\d+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex _DotCombatPattern();

    [GeneratedRegex(@"^(1\.18)-exp(\d+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex _ShortExpPattern();

    [GeneratedRegex(@"^(\d+\.\d+)\.0$", RegexOptions.CultureInvariant)]
    private static partial Regex _TrailingZeroPatchPattern();

    [GeneratedRegex(@"^(?<major>\d+)\.(?<minor>\d+)", RegexOptions.CultureInvariant)]
    private static partial Regex _StandardPrefixPattern();

    [GeneratedRegex(@"^(?<major>1|[2-9]\d+)\.(?<minor>\d+)(?:\.(?<patch>\d+))?$", RegexOptions.CultureInvariant)]
    private static partial Regex _PureReleasePattern();

    [GeneratedRegex(@"^(?<major>1|[2-9]\d+)\.(?<minor>\d+)(?:\.(?<patch>\d+))?(?:$|[-_\s])", RegexOptions.CultureInvariant)]
    private static partial Regex _FamilyPrefixPattern();

    [GeneratedRegex(@"^(1\.14(?:\.[12])?)-pre(\d+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex _Pre14DashPattern();

    /// <summary>
    /// 判定版本字符串是否为空或「未知版本」。
    /// </summary>
    public static bool IsUnknown(string? version)
    {
        return string.IsNullOrWhiteSpace(version)
            || string.Equals(version.Trim(), UnknownVersion, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 去掉 <c>_unobfuscated</c> / <c> Unobfuscated</c> 后缀。
    /// </summary>
    public static string StripUnobfuscatedSuffix(string version)
    {
        var trimmed = version.Trim();
        if (trimmed.EndsWith("_unobfuscated", StringComparison.OrdinalIgnoreCase))
            return trimmed[..^"_unobfuscated".Length];
        if (trimmed.EndsWith(" Unobfuscated", StringComparison.OrdinalIgnoreCase))
            return trimmed[..^" Unobfuscated".Length];
        return trimmed;
    }

    /// <summary>
    /// 将常见别名和格式变体规范化为与 mc-versions 列表一致的 ID。
    /// </summary>
    public static string NormalizeForLookup(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return string.Empty;

        var value = StripUnobfuscatedSuffix(raw);

        if (ExactAliases.TryGetValue(value, out var alias))
            return alias;

        var dotCombat = DotCombatPattern.Match(value);
        if (dotCombat.Success)
            return $"1_{dotCombat.Groups[1].Value}_combat-{dotCombat.Groups[2].Value}";

        var shortExp = ShortExpPattern.Match(value);
        if (shortExp.Success)
            return $"{shortExp.Groups[1].Value}_experimental-snapshot-{shortExp.Groups[2].Value}";

        var pre14 = Pre14DashPattern.Match(value);
        if (pre14.Success)
            return $"{pre14.Groups[1].Value} Pre-Release {pre14.Groups[2].Value}";

        var trailingZero = TrailingZeroPatchPattern.Match(value);
        if (trailingZero.Success)
            return trailingZero.Groups[1].Value;

        return value;
    }

    /// <summary>
    /// 判断版本字符串是否符合标准 Minecraft 版本号格式（<c>1.x...</c> 或 <c>26.x...</c> 等年份版本）。
    /// </summary>
    public static bool IsStandardVersionFormat(string? version)
    {
        if (string.IsNullOrWhiteSpace(version))
            return false;

        var match = StandardPrefixPattern.Match(version.Trim());
        if (!match.Success)
            return false;

        if (!int.TryParse(match.Groups["major"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var major))
            return false;

        return major == 1 || major >= 26;
    }

    /// <summary>
    /// 判断是否为纯数字的常规正式版形态（如 <c>1.21.4</c>、<c>26.1.1</c>、<c>26.9</c>），不含快照/预发布后缀。
    /// </summary>
    public static bool IsPureReleasePattern(string? version)
    {
        if (string.IsNullOrWhiteSpace(version))
            return false;

        var normalized = StripUnobfuscatedSuffix(version);
        var match = PureReleasePattern.Match(normalized);
        if (!match.Success)
            return false;

        if (!int.TryParse(match.Groups["major"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var major))
            return false;

        return major == 1 || major >= 26;
    }

    /// <summary>
    /// 提取版本所属的主版本/系列键（例如 <c>1.21.4</c> → <c>1.21</c>，<c>26.1.2</c> → <c>26.1</c>，<c>26.10.1</c> → <c>26.10</c>）。
    /// 不使用整数压缩，避免两位次版本号（如 <c>26.10</c> 与 <c>27.0</c>）发生冲突。
    /// </summary>
    public static bool TryGetReleaseFamily(string? version, out string family, bool allowPrerelease = false)
    {
        family = string.Empty;
        if (string.IsNullOrWhiteSpace(version))
            return false;

        var cleaned = StripUnobfuscatedSuffix(version);
        if (string.Equals(cleaned, "1.2", StringComparison.OrdinalIgnoreCase) && !allowPrerelease)
            return false;

        var match = allowPrerelease
            ? FamilyPrefixPattern.Match(cleaned)
            : PureReleasePattern.Match(cleaned);
        if (!match.Success)
            return false;

        if (!int.TryParse(match.Groups["major"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var major))
            return false;

        if (major != 1 && major < 26)
            return false;

        var minor = match.Groups["minor"].Value;
        family = $"{major}.{minor}";
        return true;
    }
}
