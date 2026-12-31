using System;
using System.Globalization;
using System.Text.RegularExpressions;

namespace PCL.Core.Minecraft.Versioning;

/// <summary>
/// 面向未收录或未来 Minecraft 版本（如尚未出现在本地清单中的 <c>26.9</c>、<c>26.9-snapshot-1</c>）的结构化解析结果。
/// </summary>
public readonly record struct McStructuredKey(
    int Era,
    int Major,
    int Minor,
    int Patch,
    int Stage,
    int StageNumber,
    int SubNumber) : IComparable<McStructuredKey>
{
    public const int EraPreRelease = 0;
    public const int EraLegacy1 = 1;
    public const int EraYearDrop = 2;

    public const int StageExperimental = 0;
    public const int StageCombat = 1;
    public const int StageSnapshot = 2;
    public const int StagePre = 3;
    public const int StageRc = 4;
    public const int StageRelease = 5;

    public string? Family => Era switch
    {
        EraLegacy1 => $"1.{Minor}",
        EraYearDrop => $"{Major}.{Minor}",
        _ => null
    };

    public int CompareTo(McStructuredKey other)
    {
        var cmp = Era.CompareTo(other.Era);
        if (cmp != 0) return cmp;
        cmp = Major.CompareTo(other.Major);
        if (cmp != 0) return cmp;
        cmp = Minor.CompareTo(other.Minor);
        if (cmp != 0) return cmp;
        cmp = Patch.CompareTo(other.Patch);
        if (cmp != 0) return cmp;
        cmp = Stage.CompareTo(other.Stage);
        if (cmp != 0) return cmp;
        cmp = StageNumber.CompareTo(other.StageNumber);
        if (cmp != 0) return cmp;
        return SubNumber.CompareTo(other.SubNumber);
    }

    public static bool operator <(McStructuredKey left, McStructuredKey right) => left.CompareTo(right) < 0;
    public static bool operator <=(McStructuredKey left, McStructuredKey right) => left.CompareTo(right) <= 0;
    public static bool operator >(McStructuredKey left, McStructuredKey right) => left.CompareTo(right) > 0;
    public static bool operator >=(McStructuredKey left, McStructuredKey right) => left.CompareTo(right) >= 0;
}

/// <summary>
/// 解析 Minecraft 版本号的结构化表示，用于为不在 mc-versions 列表中的未来/未收录版本提供确定性、可传递的排序定位。
/// </summary>
public static partial class McStructuredVersion
{
    private static readonly Regex WeeklySnapshotPattern = _WeeklySnapshotPattern();
    private static readonly Regex StandardVersionPattern = _StandardVersionPattern();
    private static readonly Regex CombatVersionPattern = _CombatVersionPattern();
    private static readonly Regex PreReleaseRc100Pattern = _PreReleaseRc100Pattern();
    private static readonly Regex RdPattern = _RdPattern();
    private static readonly Regex ClassicPattern = _ClassicPattern();
    private static readonly Regex IndevPattern = _IndevPattern();
    private static readonly Regex InfdevPattern = _InfdevPattern();
    private static readonly Regex AlphaBetaPattern = _AlphaBetaPattern();

    [GeneratedRegex(@"^(?<year>\d{2})w(?<week>\d{2})(?<suffix>[a-z~])$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex _WeeklySnapshotPattern();

    [GeneratedRegex(
        @"^(?<major>\d+)\.(?<minor>\d+)(?:\.(?<patch>\d+))?(?:(?:\s+Pre-Release\s*(?<preSpace>\d+)?)|(?:[-_](?<stage>experimental[-_]?snapshot|experimental|snapshot|pre[-_]?release|pre|rc)(?:[-_]?(?<stageNum>\d+))?(?:[-_](?<subNum>\d+))?))?$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex _StandardVersionPattern();

    [GeneratedRegex(@"^1[_.]?(?<minor>\d+)[_-]combat[-_]?(?<num>\d+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex _CombatVersionPattern();

    [GeneratedRegex(@"^1\.0\.0-rc(?<rc>\d+)(?:-(?<sub>\d+))?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex _PreReleaseRc100Pattern();

    [GeneratedRegex(@"^rd-(?<num>\d+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex _RdPattern();

    [GeneratedRegex(@"^c(?<major>\d+)\.(?<minor>\d+)(?:\.(?<patch>\d+))?(?<letter>[a-z])?(?:[_-](?<extra>\d+))?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex _ClassicPattern();

    [GeneratedRegex(@"^in-(?<date>\d{8})(?:-(?<sub>\d+))?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex _IndevPattern();

    [GeneratedRegex(@"^inf-(?<date>\d{8})(?:-(?<sub>\d+))?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex _InfdevPattern();

    [GeneratedRegex(@"^(?<kind>[ab])(?<major>\d+)\.(?<minor>\d+)(?:\.(?<patch>\d+))?(?:_(?<sub>\d+))?(?:-pre(?<pre>\d+)(?:-(?<preSub>\d+))?)?(?:-tb(?<tb>\d+))?(?:-(?<rev>\d+))?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex _AlphaBetaPattern();

    public static bool TryParseWeeklySnapshot(string? version, out int year, out int week, out char suffix)
    {
        year = 0;
        week = 0;
        suffix = '\0';
        if (string.IsNullOrWhiteSpace(version))
            return false;

        var normalized = McVersionNormalizer.StripUnobfuscatedSuffix(version);
        var match = WeeklySnapshotPattern.Match(normalized);
        if (!match.Success)
            return false;

        year = int.Parse(match.Groups["year"].Value, CultureInfo.InvariantCulture);
        week = int.Parse(match.Groups["week"].Value, CultureInfo.InvariantCulture);
        suffix = char.ToLowerInvariant(match.Groups["suffix"].Value[0]);
        return true;
    }

    public static bool TryParse(string? version, out McStructuredKey key)
    {
        key = default;
        if (string.IsNullOrWhiteSpace(version))
            return false;

        var normalized = McVersionNormalizer.NormalizeForLookup(version);

        // 1.0.0-rc* 属于 1.0 之前的远古版本
        var rc100 = PreReleaseRc100Pattern.Match(normalized);
        if (rc100.Success)
        {
            var rc = int.Parse(rc100.Groups["rc"].Value, CultureInfo.InvariantCulture);
            var sub = rc100.Groups["sub"].Success
                ? int.Parse(rc100.Groups["sub"].Value, CultureInfo.InvariantCulture)
                : 0;
            key = new McStructuredKey(McStructuredKey.EraPreRelease, 6, 0, 0, McStructuredKey.StageRc, rc, sub);
            return true;
        }

        // Pre-1.0: rd / Classic / Indev / Infdev / Alpha / Beta
        if (_TryParsePreRelease(normalized, out key))
            return true;

        // Combat Tests: 1_14_combat-0 等
        var combat = CombatVersionPattern.Match(normalized);
        if (combat.Success)
        {
            var minor = int.Parse(combat.Groups["minor"].Value, CultureInfo.InvariantCulture);
            var num = int.Parse(combat.Groups["num"].Value, CultureInfo.InvariantCulture);
            key = new McStructuredKey(McStructuredKey.EraLegacy1, 1, minor, 0, McStructuredKey.StageCombat, num, 0);
            return true;
        }

        // Deep Dark experimental snapshot 等特殊前缀
        if (normalized.Contains("experimental", StringComparison.OrdinalIgnoreCase))
        {
            var familyMatch = Regex.Match(normalized, @"^(?<major>\d+)\.(?<minor>\d+)(?:\.(?<patch>\d+))?");
            if (familyMatch.Success)
            {
                var major = int.Parse(familyMatch.Groups["major"].Value, CultureInfo.InvariantCulture);
                var minor = int.Parse(familyMatch.Groups["minor"].Value, CultureInfo.InvariantCulture);
                var patch = familyMatch.Groups["patch"].Success
                    ? int.Parse(familyMatch.Groups["patch"].Value, CultureInfo.InvariantCulture)
                    : 0;
                if (major == 1 || major >= 26)
                {
                    var numMatch = Regex.Match(normalized, @"(\d+)$");
                    var num = numMatch.Success ? int.Parse(numMatch.Groups[1].Value, CultureInfo.InvariantCulture) : 0;
                    var era = major == 1 ? McStructuredKey.EraLegacy1 : McStructuredKey.EraYearDrop;
                    key = new McStructuredKey(era, major, minor, patch, McStructuredKey.StageExperimental, num, 0);
                    return true;
                }
            }
        }

        // 标准 1.x(.y) 与 26.x(.y) 版本及其 snapshot/pre/rc
        var std = StandardVersionPattern.Match(normalized);
        if (!std.Success)
            return false;

        if (!int.TryParse(std.Groups["major"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var stdMajor)
            || !int.TryParse(std.Groups["minor"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var stdMinor))
            return false;

        if (stdMajor != 1 && stdMajor < 26)
            return false;

        var stdPatch = std.Groups["patch"].Success
            ? int.Parse(std.Groups["patch"].Value, CultureInfo.InvariantCulture)
            : 0;
        var stdEra = stdMajor == 1 ? McStructuredKey.EraLegacy1 : McStructuredKey.EraYearDrop;

        var stage = McStructuredKey.StageRelease;
        var stageNum = 0;
        var subNum = 0;

        if (std.Groups["preSpace"].Success || normalized.Contains("Pre-Release", StringComparison.OrdinalIgnoreCase))
        {
            stage = McStructuredKey.StagePre;
            stageNum = std.Groups["preSpace"].Success
                ? int.Parse(std.Groups["preSpace"].Value, CultureInfo.InvariantCulture)
                : 1;
        }
        else if (std.Groups["stage"].Success)
        {
            var stageText = std.Groups["stage"].Value.ToLowerInvariant();
            stage = stageText switch
            {
                _ when stageText.StartsWith("experimental", StringComparison.Ordinal) => McStructuredKey.StageExperimental,
                "snapshot" => McStructuredKey.StageSnapshot,
                _ when stageText.StartsWith("pre", StringComparison.Ordinal) => McStructuredKey.StagePre,
                "rc" => McStructuredKey.StageRc,
                _ => McStructuredKey.StageSnapshot
            };
            if (std.Groups["stageNum"].Success)
                stageNum = int.Parse(std.Groups["stageNum"].Value, CultureInfo.InvariantCulture);
            if (std.Groups["subNum"].Success)
                subNum = int.Parse(std.Groups["subNum"].Value, CultureInfo.InvariantCulture);
        }

        key = new McStructuredKey(stdEra, stdMajor, stdMinor, stdPatch, stage, stageNum, subNum);
        return true;
    }

    private static bool _TryParsePreRelease(string normalized, out McStructuredKey key)
    {
        key = default;

        var rd = RdPattern.Match(normalized);
        if (rd.Success)
        {
            var num = int.Parse(rd.Groups["num"].Value, CultureInfo.InvariantCulture);
            key = new McStructuredKey(McStructuredKey.EraPreRelease, 0, num, 0, McStructuredKey.StageRelease, 0, 0);
            return true;
        }

        var classic = ClassicPattern.Match(normalized);
        if (classic.Success)
        {
            var major = int.Parse(classic.Groups["major"].Value, CultureInfo.InvariantCulture);
            var minor = int.Parse(classic.Groups["minor"].Value, CultureInfo.InvariantCulture);
            var patch = classic.Groups["patch"].Success
                ? int.Parse(classic.Groups["patch"].Value, CultureInfo.InvariantCulture)
                : 0;
            var extra = classic.Groups["extra"].Success
                ? int.Parse(classic.Groups["extra"].Value, CultureInfo.InvariantCulture)
                : 0;
            key = new McStructuredKey(McStructuredKey.EraPreRelease, 1, major * 1000 + minor, patch, McStructuredKey.StageRelease, extra, 0);
            return true;
        }

        var indev = IndevPattern.Match(normalized);
        if (indev.Success)
        {
            var date = int.Parse(indev.Groups["date"].Value, CultureInfo.InvariantCulture);
            var sub = indev.Groups["sub"].Success
                ? int.Parse(indev.Groups["sub"].Value, CultureInfo.InvariantCulture)
                : 0;
            key = new McStructuredKey(McStructuredKey.EraPreRelease, 2, date, sub, McStructuredKey.StageRelease, 0, 0);
            return true;
        }

        var infdev = InfdevPattern.Match(normalized);
        if (infdev.Success)
        {
            var date = int.Parse(infdev.Groups["date"].Value, CultureInfo.InvariantCulture);
            var sub = infdev.Groups["sub"].Success
                ? int.Parse(infdev.Groups["sub"].Value, CultureInfo.InvariantCulture)
                : 0;
            key = new McStructuredKey(McStructuredKey.EraPreRelease, 3, date, sub, McStructuredKey.StageRelease, 0, 0);
            return true;
        }

        var ab = AlphaBetaPattern.Match(normalized);
        if (ab.Success)
        {
            var isBeta = char.ToLowerInvariant(ab.Groups["kind"].Value[0]) == 'b';
            var subEra = isBeta ? 5 : 4;
            var major = int.Parse(ab.Groups["major"].Value, CultureInfo.InvariantCulture);
            var minor = int.Parse(ab.Groups["minor"].Value, CultureInfo.InvariantCulture);
            var patch = ab.Groups["patch"].Success
                ? int.Parse(ab.Groups["patch"].Value, CultureInfo.InvariantCulture)
                : 0;
            var sub = ab.Groups["sub"].Success
                ? int.Parse(ab.Groups["sub"].Value, CultureInfo.InvariantCulture)
                : ab.Groups["rev"].Success
                    ? int.Parse(ab.Groups["rev"].Value, CultureInfo.InvariantCulture)
                    : 0;
            var stage = ab.Groups["pre"].Success
                ? McStructuredKey.StagePre
                : ab.Groups["tb"].Success
                    ? McStructuredKey.StageSnapshot
                    : McStructuredKey.StageRelease;
            var stageNum = ab.Groups["pre"].Success
                ? int.Parse(ab.Groups["pre"].Value, CultureInfo.InvariantCulture)
                : ab.Groups["tb"].Success
                    ? int.Parse(ab.Groups["tb"].Value, CultureInfo.InvariantCulture)
                    : 0;
            var preSub = ab.Groups["preSub"].Success
                ? int.Parse(ab.Groups["preSub"].Value, CultureInfo.InvariantCulture)
                : 0;

            key = new McStructuredKey(
                McStructuredKey.EraPreRelease,
                subEra,
                major * 100 + minor,
                patch * 100 + sub,
                stage,
                stageNum,
                preSub);
            return true;
        }

        return false;
    }
}
