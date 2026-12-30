using System;
using System.Collections.Generic;

namespace PCL.Core.Minecraft.ModParser.Resolution;

/// <summary>
/// Links every dependency declared in a jar tree to the mod in the same tree that
/// provides it. A provider must be loadable by the dependent's loader (for example, Quilt can
/// load Fabric mods, but Fabric cannot load Quilt-only mods) and is chosen by: the same loader
/// first, then the closest jar inside the dependent's own jar, then the first in tree order.
/// </summary>
internal static class DependencyLinker
{
    public static IReadOnlyList<DependencyLink> Link(JarNode root)
    {
        if (root.NestedJars.Count == 0 && root.Mods.Count <= 1)
        {
            if (root.Mods.Count == 0 || root.Mods[0].Dependencies.Count == 0) return [];

            var only = root.Mods[0];
            var external = new DependencyLink[only.Dependencies.Count];
            for (var i = 0; i < external.Length; i++)
                external[i] = new DependencyLink(root, only, only.Dependencies[i], null, null);

            return external;
        }

        var consumers = new List<(JarNode Jar, ModInfo Mod)>();
        var providers =
            new Dictionary<string, List<(JarNode Jar, ModInfo Mod)>?>(StringComparer.Ordinal);
        var dependencyCount = 0;
        foreach (var jar in root.DescendantsAndSelf())
        foreach (var mod in jar.Mods)
        {
            if (mod.Dependencies.Count == 0) continue;

            consumers.Add((jar, mod));
            dependencyCount += mod.Dependencies.Count;
            foreach (var t in mod.Dependencies)
                providers.TryAdd(t.ModId, null);
        }

        if (dependencyCount == 0) return [];

        foreach (var jar in root.DescendantsAndSelf())
        foreach (var mod in jar.Mods)
        {
            AddProvider(mod.Id, jar, mod);
            foreach (var t in mod.Provides)
                AddProvider(t, jar, mod);
        }

        var links = new DependencyLink[dependencyCount];
        var index = 0;
        foreach (var (jar, mod) in consumers)
        foreach (var dependency in mod.Dependencies)
        {
            var provider = providers[dependency.ModId] is { } candidates
                ? _Choose(jar, mod, candidates)
                : default;
            links[index++] = new DependencyLink(
                jar,
                mod,
                dependency,
                provider.Jar,
                provider.Mod);
        }

        return links;

        void AddProvider(string id, JarNode jar, ModInfo mod)
        {
            if (!providers.TryGetValue(id, out var list)) return;

            if (list is null)
                providers[id] = [(jar, mod)];
            else if (!ReferenceEquals(list[^1].Mod, mod) || !ReferenceEquals(list[^1].Jar, jar))
                list.Add((jar, mod));
        }
    }

    private static (JarNode? Jar, ModInfo? Mod) _Choose(
        JarNode jar,
        ModInfo mod,
        List<(JarNode Jar, ModInfo Mod)> candidates)
    {
        (JarNode? Jar, ModInfo? Mod) best = default;
        var bestRank = int.MaxValue;
        foreach (var candidate in candidates)
        {
            if (ReferenceEquals(candidate.Mod, mod)
                || !_CanProvideFor(candidate.Mod.Loader, mod.Loader)) continue;

            var distance = _DistanceBelow(candidate.Jar, jar);
            var rank = (candidate.Mod.Loader == mod.Loader ? 0 : 2) + (distance < 0 ? 1 : 0);
            rank = rank * 1024 + Math.Max(distance, 0);
            if (rank < bestRank) (best, bestRank) = (candidate, rank);
        }

        return best;
    }

    /// <summary>
    /// How many levels <paramref name="jar" /> lies below <paramref name="ancestor" />;
    /// -1 when outside it.
    /// </summary>
    private static int _DistanceBelow(JarNode jar, JarNode ancestor)
    {
        var distance = 0;
        for (var node = jar; node is not null; node = node.Parent, distance++)
            if (ReferenceEquals(node, ancestor))
                return distance;

        return -1;
    }

    private static bool _CanProvideFor(ModLoader provider, ModLoader consumer)
    {
        return consumer switch
        {
            ModLoader.Quilt => provider is ModLoader.Quilt
                or ModLoader.Fabric
                or ModLoader.LegacyFabric,
            ModLoader.NeoForge => provider is ModLoader.NeoForge or ModLoader.Forge,
            _ => provider == consumer
        };
    }
}