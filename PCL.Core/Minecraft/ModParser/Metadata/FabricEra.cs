using System;
using System.Collections.Generic;
using System.Linq;

namespace PCL.Core.Minecraft.ModParser.Metadata;

/// <summary>
/// Decides whether a <c>fabric.mod.json</c> targets Legacy Fabric (Minecraft 1.13.2
/// and earlier), Fabric (1.14 and later), or both. Both use the same metadata format, so the
/// evidence is the mod's declarations: a <c>legacy-fabric-*</c> id or dependency, otherwise
/// the Minecraft versions its <c>minecraft</c> dependency admits.
/// </summary>
internal static class FabricEra
{
    // Every Legacy Fabric era release (1.3 to 1.13.2); a few probes per later line suffice for
    // "admits a modern version".
    private static readonly MinecraftVersion[] _LegacyReleases =
    [
        .. new[]
        {
            2,
            7,
            2,
            4,
            10,
            9,
            4,
            2,
            2,
            2,
            2
        }.SelectMany((lastPatch, i) => _Releases(3 + i, lastPatch))
    ];

    private static readonly MinecraftVersion[] _ModernReleases =
    [
        .. Enumerable.Range(14, 8).SelectMany(minor => _Releases(minor, 11)), new(26, 1, 0),
        new(26, 2, 0), new(100, 0, 0)
    ];

    public static (bool Legacy, bool Modern) Classify(
        string id,
        IReadOnlyList<ModDependency> dependencies)
    {
        if (_IsLegacyFabricId(id)) return (true, false);

        ModDependency? minecraft = null;
        foreach (var dependency in dependencies)
            switch (dependency.Kind)
            {
                case DependencyKind.Required or DependencyKind.Recommended
                    when _IsLegacyFabricId(dependency.ModId):
                    return (true, false);
                case DependencyKind.Required when dependency.ModId == "minecraft":
                    minecraft ??= dependency;
                    break;
            }

        if (minecraft?.VersionRange is not { } range) return (false, true);

        var alternatives = _ParseRange(range);
        return alternatives.Count == 0
            ? (false, true)
            : // No usable Minecraft constraint: assume current Fabric.
            (_AdmitsAny(_LegacyReleases, alternatives), _AdmitsAny(_ModernReleases, alternatives));
    }

    private static bool _AdmitsAny(MinecraftVersion[] releases, List<List<Term>> alternatives)
    {
        foreach (var terms in alternatives)
        foreach (var version in releases)
        {
            var i = 0;
            while (i < terms.Count && terms[i].Matches(version)) i++;

            if (i == terms.Count) return true;
        }

        return false;
    }

    private static bool _IsLegacyFabricId(string id)
    {
        return id.StartsWith("legacy-fabric", StringComparison.Ordinal)
            || id.StartsWith("legacyfabric", StringComparison.Ordinal);
    }

    /// <summary>
    /// Parses alternatives (<c>||</c>) of space-separated terms, dropping terms that are
    /// not release versions. Returns no alternatives when the range is unconstrained (<c>*</c>),
    /// since that says nothing about the era.
    /// </summary>
    private static List<List<Term>> _ParseRange(string range)
    {
        var alternatives = new List<List<Term>>();
        var span = range.AsSpan();
        foreach (var segment in span.Split("||"))
        {
            var alternative = span[segment].Trim();
            if (alternative.IsEmpty) continue;

            if (alternative is "*") return [];

            var terms = new List<Term>();
            foreach (var part in alternative.Split(' '))
            {
                var text = alternative[part];
                if (!text.IsEmpty && Term.TryParse(text, out var term)) terms.Add(term);
            }

            if (terms.Count > 0) alternatives.Add(terms);
        }

        return alternatives;
    }

    private static IEnumerable<MinecraftVersion> _Releases(int minor, int lastPatch)
    {
        return Enumerable
            .Range(0, lastPatch + 1)
            .Select(patch => new MinecraftVersion(1, minor, patch));
    }

    private readonly record struct MinecraftVersion(
        int Major,
        int Minor,
        int Patch) : IComparable<MinecraftVersion>
    {
        public int CompareTo(MinecraftVersion other)
        {
            return Major != other.Major ? Major.CompareTo(other.Major)
                : Minor != other.Minor ? Minor.CompareTo(other.Minor)
                : Patch.CompareTo(other.Patch);
        }

        public MinecraftVersion Truncate(int components)
        {
            return new MinecraftVersion(
                Major,
                components > 1 ? Minor : 0,
                components > 2 ? Patch : 0);
        }
    }

    /// <summary>
    /// One Fabric version predicate term such as <c>&gt;=1.8</c>, <c>~1.13.2</c> or
    /// <c>1.12.x</c>.
    /// </summary>
    /// <param name="Operator">The comparison operator; empty for an exact match.</param>
    /// <param name="Version">The version, with wildcard components as 0.</param>
    /// <param name="Precision">The number of non-wildcard components (1 to 3).</param>
    private readonly record struct Term(
        string Operator,
        MinecraftVersion Version,
        int Precision)
    {
        private static readonly string[] _Operators = [">=", "<=", ">", "<", "=", "~", "^"];

        public static bool TryParse(ReadOnlySpan<char> text, out Term term)
        {
            term = default;
            var op = "";
            foreach (var candidate in _Operators)
                if (text.StartsWith(candidate, StringComparison.Ordinal))
                {
                    op = candidate;
                    break;
                }

            var version = text[op.Length..];
            var suffix = version.IndexOfAny('-', '+');
            if (suffix >= 0) version = version[..suffix];

            Span<int> numbers = stackalloc int[3];
            numbers.Clear();
            var precision = 0;
            foreach (var segment in version.Split('.'))
            {
                var part = version[segment];
                if (part is "x" or "X" or "*") break;

                if (!int.TryParse(
                        part,
                        out numbers
                            [precision]))
                    return false; // Snapshots, betas and other non-release versions.

                if (++precision == numbers.Length) break;
            }

            if (precision == 0) return false;

            term = new Term(
                op,
                new MinecraftVersion(numbers[0], numbers[1], numbers[2]),
                precision);
            return true;
        }

        public bool Matches(MinecraftVersion version)
        {
            return Operator switch
            {
                ">=" => version.CompareTo(Version) >= 0,
                "<=" => version.CompareTo(Version) <= 0,
                ">" => version.CompareTo(Version) > 0,
                "<" => version.CompareTo(Version) < 0,
                "~" => version.CompareTo(Version) >= 0
                    && version.CompareTo(new MinecraftVersion(Version.Major, Version.Minor + 1, 0))
                    < 0,
                "^" => version.CompareTo(Version) >= 0 && version.Major == Version.Major,
                _ => version.Truncate(Precision) == Version // "1.8.9", "=1.8.9", "1.8.x"
            };
        }
    }
}