using System.Globalization;
using System.Numerics;
using System.Text.RegularExpressions;
using McModInfo.Parser;

namespace PCL;

public enum JijVersionMatch
{
    Unknown,
    Satisfied,
    Unsatisfied
}

public static class JijVersionSemantics
{
    private static readonly Regex VersionPattern = new(
        @"^(?<core>[0-9]+(?:\.[0-9]+)*)(?:-(?<pre>[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*))?(?:\+[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*)?$",
        RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    private static readonly Regex PredicatePattern = new(
        @"\G\s*(?<op>>=|<=|>|<|=|~|\^)?\s*(?<version>[^\s]+)",
        RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    private static readonly Regex MavenVersionPattern = new(
        @"^[0-9][0-9A-Za-z.+_-]*$", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    public static JijVersionMatch Evaluate(string? version, string? range, ModLoader loader)
    {
        if (loader is ModLoader.Forge or ModLoader.NeoForge)
        {
            if (!TryParseMaven(version, out var mavenVersion))
                return JijVersionMatch.Unknown;
            if (string.IsNullOrWhiteSpace(range))
                return JijVersionMatch.Satisfied;
            range = range.Trim();
            if (range is "*" or "x" or "X")
                return JijVersionMatch.Satisfied;
            if (range[0] is '[' or '(')
                return EvaluateMaven(mavenVersion, range);
            // A bare Maven version is a recommendation, not an exact hard restriction.
            return TryParseMaven(range, out _) ? JijVersionMatch.Satisfied : JijVersionMatch.Unknown;
        }
        if (!ParsedVersion.TryParse(version, out var parsed))
            return JijVersionMatch.Unknown;
        if (string.IsNullOrWhiteSpace(range))
            return JijVersionMatch.Satisfied;
        range = range.Trim();
        if (range is "*" or "x" or "X")
            return JijVersionMatch.Satisfied;
        if (range[0] is '[' or '(')
            return TryParseMaven(version, out var maven) ? EvaluateMaven(maven, range) : JijVersionMatch.Unknown;
        if (loader is not (ModLoader.Fabric or ModLoader.LegacyFabric or ModLoader.Quilt))
            return JijVersionMatch.Unknown;
        return Any(range.Split("||", StringSplitOptions.None)
            .Select(part => EvaluateFabric(parsed, part.Trim())));
    }

    internal static JijVersionMatch All(IEnumerable<JijVersionMatch> matches)
    {
        var unknown = false;
        foreach (var match in matches)
        {
            if (match == JijVersionMatch.Unsatisfied)
                return match;
            unknown |= match == JijVersionMatch.Unknown;
        }
        return unknown ? JijVersionMatch.Unknown : JijVersionMatch.Satisfied;
    }

    internal static JijVersionMatch Any(IEnumerable<JijVersionMatch> matches)
    {
        var unknown = false;
        foreach (var match in matches)
        {
            if (match == JijVersionMatch.Satisfied)
                return match;
            unknown |= match == JijVersionMatch.Unknown;
        }
        return unknown ? JijVersionMatch.Unknown : JijVersionMatch.Unsatisfied;
    }

    private static JijVersionMatch EvaluateFabric(ParsedVersion version, string range)
    {
        if (range.Length == 0)
            return JijVersionMatch.Unknown;
        var results = new List<JijVersionMatch>();
        var position = 0;
        while (position < range.Length)
        {
            var match = PredicatePattern.Match(range, position);
            if (!match.Success || match.Index != position)
                return JijVersionMatch.Unknown;
            results.Add(EvaluatePredicate(version, match.Groups["op"].Value, match.Groups["version"].Value));
            position += match.Length;
        }
        return results.Contains(JijVersionMatch.Unknown) ? JijVersionMatch.Unknown : All(results);
    }

    private static JijVersionMatch EvaluatePredicate(ParsedVersion version, string op, string text)
    {
        var components = text.Split('.');
        var wildcard = Array.FindIndex(components, part => part is "*" or "x" or "X");
        if (wildcard >= 0)
        {
            if (op is not ("" or "=") || components.Skip(wildcard).Any(part => part is not ("*" or "x" or "X")))
                return JijVersionMatch.Unknown;
            if (wildcard == 0)
                return JijVersionMatch.Satisfied;
            if (!ParsedVersion.TryParse(string.Join('.', components.Take(wildcard)), out var prefix))
                return JijVersionMatch.Unknown;
            return FromBool(Enumerable.Range(0, wildcard).All(index => version.Component(index) == prefix.Component(index)));
        }
        if (!ParsedVersion.TryParse(text, out var bound))
            return JijVersionMatch.Unknown;
        var comparison = version.CompareTo(bound);
        if (op is "~" or "^")
        {
            var index = op == "~" ? Math.Min(1, bound.Core.Length - 1) : 0;
            if (op == "^")
            {
                while (index < bound.Core.Length - 1 && bound.Core[index].IsZero)
                    index++;
            }
            var upperCore = bound.Core.Take(index + 1).ToArray();
            upperCore[index]++;
            var upper = new ParsedVersion(upperCore, []);
            return FromBool(comparison >= 0 && version.CompareTo(upper) < 0);
        }
        return op switch
        {
            "" or "=" => FromBool(comparison == 0),
            ">" => FromBool(comparison > 0),
            ">=" => FromBool(comparison >= 0),
            "<" => FromBool(comparison < 0),
            "<=" => FromBool(comparison <= 0),
            _ => JijVersionMatch.Unknown
        };
    }

    private static bool TryParseMaven(string? text, out MavenComparableVersion version)
    {
        version = null!;
        if (string.IsNullOrWhiteSpace(text))
            return false;
        text = text.Trim();
        if (text.Length > 256 || !MavenVersionPattern.IsMatch(text))
            return false;
        version = new MavenComparableVersion(text);
        return true;
    }

    private static JijVersionMatch EvaluateMaven(MavenComparableVersion version, string range)
    {
        var results = new List<JijVersionMatch>();
        var position = 0;
        while (position < range.Length)
        {
            var start = range[position];
            if (start is not ('[' or '('))
                return JijVersionMatch.Unknown;
            var end = range.IndexOfAny([']', ')'], position + 1);
            if (end < 0)
                return JijVersionMatch.Unknown;
            var content = range[(position + 1)..end];
            var bounds = content.Split(',');
            if (bounds.Length == 1)
            {
                if (start != '[' || range[end] != ']' || !TryParseMaven(content.Trim(), out var exact))
                    return JijVersionMatch.Unknown;
                results.Add(FromBool(version.CompareTo(exact) == 0));
            }
            else if (bounds.Length == 2)
            {
                var lowText = bounds[0].Trim();
                var highText = bounds[1].Trim();
                MavenComparableVersion? low = null;
                MavenComparableVersion? high = null;
                if ((lowText.Length > 0 && !TryParseMaven(lowText, out low))
                    || (highText.Length > 0 && !TryParseMaven(highText, out high))
                    || (low is null && start == '[') || (high is null && range[end] == ']')
                    || (low is not null && high is not null && low.CompareTo(high) > 0))
                    return JijVersionMatch.Unknown;
                results.Add(FromBool(
                    (low is null || version.CompareTo(low) >= (start == '[' ? 0 : 1))
                    && (high is null || version.CompareTo(high) <= (range[end] == ']' ? 0 : -1))));
            }
            else
            {
                return JijVersionMatch.Unknown;
            }
            position = end + 1;
            if (position == range.Length)
                break;
            if (range[position++] != ',')
                return JijVersionMatch.Unknown;
            while (position < range.Length && char.IsWhiteSpace(range[position]))
                position++;
            if (position == range.Length)
                return JijVersionMatch.Unknown;
        }
        return Any(results);
    }

    private static JijVersionMatch FromBool(bool value)
        => value ? JijVersionMatch.Satisfied : JijVersionMatch.Unsatisfied;

    private sealed record ParsedVersion(BigInteger[] Core, string[] Prerelease)
    {
        public BigInteger Component(int index) => index < Core.Length ? Core[index] : BigInteger.Zero;

        public static bool TryParse(string? text, out ParsedVersion version)
        {
            version = null!;
            if (string.IsNullOrWhiteSpace(text))
                return false;
            var match = VersionPattern.Match(text.Trim());
            if (!match.Success)
                return false;
            version = new ParsedVersion(
                match.Groups["core"].Value.Split('.').Select(part => BigInteger.Parse(part, CultureInfo.InvariantCulture)).ToArray(),
                match.Groups["pre"].Success ? match.Groups["pre"].Value.Split('.') : []);
            return true;
        }

        public int CompareTo(ParsedVersion other)
        {
            for (var index = 0; index < Math.Max(Core.Length, other.Core.Length); index++)
            {
                var comparison = Component(index).CompareTo(other.Component(index));
                if (comparison != 0)
                    return comparison;
            }
            if (Prerelease.Length == 0 || other.Prerelease.Length == 0)
                return (Prerelease.Length == 0 ? 1 : 0).CompareTo(other.Prerelease.Length == 0 ? 1 : 0);
            for (var index = 0; index < Math.Min(Prerelease.Length, other.Prerelease.Length); index++)
            {
                var left = Prerelease[index];
                var right = other.Prerelease[index];
                var leftNumeric = BigInteger.TryParse(left, NumberStyles.None, CultureInfo.InvariantCulture, out var leftNumber);
                var rightNumeric = BigInteger.TryParse(right, NumberStyles.None, CultureInfo.InvariantCulture, out var rightNumber);
                var comparison = leftNumeric && rightNumeric ? leftNumber.CompareTo(rightNumber)
                    : leftNumeric != rightNumeric ? (leftNumeric ? -1 : 1)
                    : string.CompareOrdinal(left, right);
                if (comparison != 0)
                    return comparison;
            }
            return Prerelease.Length.CompareTo(other.Prerelease.Length);
        }
    }
}
