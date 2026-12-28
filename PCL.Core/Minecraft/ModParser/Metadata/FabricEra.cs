using System;
using System.Collections.Generic;
using System.Linq;

namespace PCL.Core.Minecraft.ModParser.Metadata;

/// <summary>
/// Decides whether a <c>fabric.mod.json</c> targets Legacy Fabric (Minecraft 1.13.2 and earlier), Fabric (1.14 and
/// later), or both. Both use the same metadata format, so the evidence is the mod's declarations: a
/// <c>legacy-fabric-*</c> id or dependency, otherwise the Minecraft versions its <c>minecraft</c> dependency admits.
/// </summary>
internal static class FabricEra
{
    // Every Legacy Fabric era release (1.3 to 1.13.2); a few probes per later line suffice for "admits a modern version".
    private static readonly MinecraftVersion[] LegacyReleases =
        [.. new[] { 2, 7, 2, 4, 10, 9, 4, 2, 2, 2, 2 }.SelectMany((lastPatch, i) => Releases(3 + i, lastPatch))];

    private static readonly MinecraftVersion[] ModernReleases =
        [.. Enumerable.Range(14, 8).SelectMany(minor => Releases(minor, 11)), new(26, 1, 0), new(26, 2, 0), new(100, 0, 0)];

    public static (bool Legacy, bool Modern) Classify(string id, IReadOnlyList<ModDependency> dependencies)
    {
        if (IsLegacyFabricId(id) || dependencies.Any(d => d.Kind is DependencyKind.Required or DependencyKind.Recommended && IsLegacyFabricId(d.ModId)))
        {
            return (true, false);
        }

        var minecraft = dependencies.FirstOrDefault(d => d.Kind == DependencyKind.Required && d.ModId == "minecraft")?.VersionRange;
        var alternatives = minecraft is null ? [] : ParseRange(minecraft);
        if (alternatives.Count == 0)
        {
            return (false, true); // No usable Minecraft constraint: assume current Fabric.
        }

        return (Array.Exists(LegacyReleases, Admits), Array.Exists(ModernReleases, Admits));

        bool Admits(MinecraftVersion version) => alternatives.Exists(terms => terms.TrueForAll(term => term.Matches(version)));
    }

    private static bool IsLegacyFabricId(string id) =>
        id.StartsWith("legacy-fabric", StringComparison.Ordinal) || id.StartsWith("legacyfabric", StringComparison.Ordinal);

    /// <summary>
    /// Parses alternatives (<c>||</c>) of space-separated terms, dropping terms that are not release versions.
    /// Returns no alternatives when the range is unconstrained (<c>*</c>), since that says nothing about the era.
    /// </summary>
    private static List<List<Term>> ParseRange(string range)
    {
        var alternatives = new List<List<Term>>();
        foreach (var alternative in range.Split("||", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (alternative == "*")
            {
                return [];
            }

            var terms = new List<Term>();
            foreach (var text in alternative.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                if (Term.TryParse(text, out var term))
                {
                    terms.Add(term);
                }
            }

            if (terms.Count > 0)
            {
                alternatives.Add(terms);
            }
        }

        return alternatives;
    }

    private static IEnumerable<MinecraftVersion> Releases(int minor, int lastPatch) =>
        Enumerable.Range(0, lastPatch + 1).Select(patch => new MinecraftVersion(1, minor, patch));

    private readonly record struct MinecraftVersion(int Major, int Minor, int Patch) : IComparable<MinecraftVersion>
    {
        public int CompareTo(MinecraftVersion other) =>
            Major != other.Major ? Major.CompareTo(other.Major)
            : Minor != other.Minor ? Minor.CompareTo(other.Minor)
            : Patch.CompareTo(other.Patch);

        public MinecraftVersion Truncate(int components) =>
            new(Major, components > 1 ? Minor : 0, components > 2 ? Patch : 0);
    }

    /// <summary>One Fabric version predicate term such as <c>&gt;=1.8</c>, <c>~1.13.2</c> or <c>1.12.x</c>.</summary>
    /// <param name="Operator">The comparison operator; empty for an exact match.</param>
    /// <param name="Version">The version, with wildcard components as 0.</param>
    /// <param name="Precision">The number of non-wildcard components (1 to 3).</param>
    private readonly record struct Term(string Operator, MinecraftVersion Version, int Precision)
    {
        private static readonly string[] Operators = [">=", "<=", ">", "<", "=", "~", "^"];

        public static bool TryParse(string text, out Term term)
        {
            term = default;
            var op = Array.Find(Operators, o => text.StartsWith(o, StringComparison.Ordinal)) ?? "";
            var version = text[op.Length..].Split('-', '+')[0]; // Ignore pre-release and build suffixes.
            var parts = version.Split('.');
            Span<int> numbers = stackalloc int[3];
            var precision = 0;
            for (var i = 0; i < parts.Length && i < 3; i++)
            {
                if (parts[i] is "x" or "X" or "*")
                {
                    break;
                }

                if (!int.TryParse(parts[i], out numbers[i]))
                {
                    return false; // Snapshots, betas and other non-release versions.
                }

                precision++;
            }

            if (precision == 0)
            {
                return false;
            }

            term = new Term(op, new MinecraftVersion(numbers[0], numbers[1], numbers[2]), precision);
            return true;
        }

        public bool Matches(MinecraftVersion version) => Operator switch
        {
            ">=" => version.CompareTo(Version) >= 0,
            "<=" => version.CompareTo(Version) <= 0,
            ">" => version.CompareTo(Version) > 0,
            "<" => version.CompareTo(Version) < 0,
            "~" => version.CompareTo(Version) >= 0 && version.CompareTo(new MinecraftVersion(Version.Major, Version.Minor + 1, 0)) < 0,
            "^" => version.CompareTo(Version) >= 0 && version.Major == Version.Major,
            _ => version.Truncate(Precision) == Version, // "1.8.9", "=1.8.9", "1.8.x"
        };
    }
}
