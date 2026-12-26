using System;
using System.Collections.Generic;
using System.Linq;

namespace PCL.Core.Minecraft.ModParser.Resolution;

/// <summary>
/// Links every dependency declared in a jar tree to the mod in the same tree that provides it. A provider must be
/// loadable by the dependent's loader (for example, Quilt can load Fabric mods, but Fabric cannot load Quilt-only mods)
/// and is chosen by: the same loader first, then the closest jar inside the dependent's own jar, then the first in tree
/// order.
/// </summary>
internal static class DependencyLinker
{
    public static IReadOnlyList<DependencyLink> Link(JarNode root)
    {
        var mods = root.DescendantsAndSelf().SelectMany(jar => jar.Mods.Select(mod => (Jar: jar, Mod: mod))).ToArray();
        var providers = new Dictionary<string, List<(JarNode Jar, ModInfo Mod)>>(StringComparer.Ordinal);
        foreach (var candidate in mods)
        {
            foreach (var id in candidate.Mod.Provides.Prepend(candidate.Mod.Id).Distinct())
            {
                if (!providers.TryGetValue(id, out var list))
                {
                    providers[id] = list = [];
                }

                list.Add(candidate);
            }
        }

        var links = new List<DependencyLink>();
        foreach (var (jar, mod) in mods)
        {
            foreach (var dependency in mod.Dependencies)
            {
                var provider = providers.TryGetValue(dependency.ModId, out var candidates) ? Choose(jar, mod, candidates) : default;
                links.Add(new DependencyLink(jar, mod, dependency, provider.Jar, provider.Mod));
            }
        }

        return links;
    }

    private static (JarNode? Jar, ModInfo? Mod) Choose(JarNode jar, ModInfo mod, List<(JarNode Jar, ModInfo Mod)> candidates)
    {
        (JarNode? Jar, ModInfo? Mod) best = default;
        var bestRank = int.MaxValue;
        foreach (var candidate in candidates)
        {
            if (ReferenceEquals(candidate.Mod, mod) || !CanProvideFor(candidate.Mod.Loader, mod.Loader))
            {
                continue;
            }

            var distance = DistanceBelow(candidate.Jar, jar);
            var rank = (candidate.Mod.Loader == mod.Loader ? 0 : 2) + (distance < 0 ? 1 : 0);
            rank = rank * 1024 + Math.Max(distance, 0);
            if (rank < bestRank)
            {
                (best, bestRank) = (candidate, rank);
            }
        }

        return best;
    }

    /// <summary>How many levels <paramref name="jar"/> lies below <paramref name="ancestor"/>; -1 when outside it.</summary>
    private static int DistanceBelow(JarNode jar, JarNode ancestor)
    {
        var distance = 0;
        for (var node = jar; node is not null; node = node.Parent, distance++)
        {
            if (ReferenceEquals(node, ancestor))
            {
                return distance;
            }
        }

        return -1;
    }

    private static bool CanProvideFor(ModLoader provider, ModLoader consumer) => consumer switch
    {
        ModLoader.Quilt => provider is ModLoader.Quilt or ModLoader.Fabric or ModLoader.LegacyFabric,
        ModLoader.NeoForge => provider is ModLoader.NeoForge or ModLoader.Forge,
        _ => provider == consumer,
    };
}
