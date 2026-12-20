using McModInfo.Parser;

namespace PCL;

public sealed record JijTarget(ModLoader? Loader = null, string? MinecraftVersion = null, string? LoaderVersion = null);

public sealed record JijProvider(JarNode Jar, ModInfo Mod);

public sealed record JijProviderEvaluation(JijProvider Provider, JijVersionMatch VersionMatch, JijVersionMatch TargetMatch)
{
    public bool IsEffective => VersionMatch == JijVersionMatch.Satisfied && TargetMatch == JijVersionMatch.Satisfied;
}

public sealed record JijDependencyEvaluation(
    JarNode Jar,
    ModInfo Mod,
    ModDependency Dependency,
    IReadOnlyList<JijProviderEvaluation> Candidates)
{
    public IReadOnlyList<JijProvider> EffectiveProviders => Candidates.Where(candidate => candidate.IsEffective)
        .Select(candidate => candidate.Provider).ToArray();

    public JijVersionMatch Match => JijVersionSemantics.Any(Candidates.Select(candidate =>
        JijVersionSemantics.All([candidate.VersionMatch, candidate.TargetMatch])));

    public bool IsResolved => Match == JijVersionMatch.Satisfied;
}

public sealed record JijDependencyReport(
    IReadOnlyList<JijProvider> EffectiveMods,
    IReadOnlyList<JijDependencyEvaluation> Dependencies)
{
    public IReadOnlyList<JijDependencyEvaluation> ExternalRequiredDependencies => Dependencies
        .Where(dependency => dependency.Dependency.Kind == DependencyKind.Required
            && !DependencyIds.IsPlatform(dependency.Dependency.ModId)
            && !dependency.IsResolved).ToArray();
}

public static class JijDependencySemantics
{
    public static JijDependencyReport Analyze(JarNode root, JijTarget? target = null)
    {
        ArgumentNullException.ThrowIfNull(root);
        target ??= new JijTarget();
        var providers = EnumerateProviders(root, target).ToArray();
        var effective = providers.Where(provider => EvaluateTarget(provider.Mod, target) == JijVersionMatch.Satisfied).ToArray();
        var dependencies = new List<JijDependencyEvaluation>();
        foreach (var dependent in effective)
        {
            foreach (var dependency in dependent.Mod.Dependencies)
            {
                var candidates = providers.Where(provider => !ReferenceEquals(provider.Mod, dependent.Mod)
                        && Provides(provider.Mod, dependency.ModId))
                    .Select(provider => new JijProviderEvaluation(
                        provider,
                        EvaluateVersion(provider.Mod, dependency, dependent.Mod.Loader),
                        SupportsLoader(provider.Mod.Loader, dependent.Mod.Loader)
                            ? EvaluateTarget(provider.Mod, target)
                            : JijVersionMatch.Unsatisfied)).ToArray();
                dependencies.Add(new JijDependencyEvaluation(dependent.Jar, dependent.Mod, dependency, candidates));
            }
        }
        return new JijDependencyReport(effective, dependencies.ToArray());
    }

    private static IEnumerable<JijProvider> EnumerateProviders(JarNode root, JijTarget target)
    {
        var pending = new Stack<JarNode>();
        pending.Push(root);
        while (pending.TryPop(out var jar))
        {
            foreach (var mod in jar.Mods)
                yield return new JijProvider(jar, mod);
            if (jar.Mods.Count > 0 && jar.Mods.All(mod => EvaluateTarget(mod, target) == JijVersionMatch.Unsatisfied))
                continue;
            foreach (var child in jar.NestedJars.Reverse())
                pending.Push(child);
        }
    }

    private static JijVersionMatch EvaluateVersion(ModInfo mod, ModDependency dependency, ModLoader loader)
    {
        if (string.Equals(mod.Id, dependency.ModId, StringComparison.OrdinalIgnoreCase))
            return JijVersionSemantics.Evaluate(mod.Version, dependency.VersionRange, loader);
        return string.IsNullOrWhiteSpace(dependency.VersionRange) || dependency.VersionRange.Trim() is "*" or "x" or "X"
            ? JijVersionMatch.Satisfied
            : JijVersionMatch.Unknown;
    }

    public static JijVersionMatch EvaluateTarget(ModInfo mod, JijTarget target)
    {
        ArgumentNullException.ThrowIfNull(mod);
        ArgumentNullException.ThrowIfNull(target);
        if (target.Loader is { } loader && !SupportsLoader(mod.Loader, loader))
            return JijVersionMatch.Unsatisfied;
        var constraints = new List<JijVersionMatch>();
        foreach (var dependency in mod.Dependencies.Where(dependency => dependency.Kind == DependencyKind.Required))
        {
            if (target.MinecraftVersion is not null && dependency.ModId.Equals("minecraft", StringComparison.OrdinalIgnoreCase))
                constraints.Add(JijVersionSemantics.Evaluate(target.MinecraftVersion, dependency.VersionRange, mod.Loader));
            if (target.Loader is { } targetLoader && target.LoaderVersion is not null && IsLoaderDependency(dependency.ModId, targetLoader))
                constraints.Add(JijVersionSemantics.Evaluate(target.LoaderVersion, dependency.VersionRange, mod.Loader));
        }
        return JijVersionSemantics.All(constraints);
    }

    public static bool SupportsLoader(ModLoader provider, ModLoader target) => provider == target || target switch
    {
        ModLoader.Quilt => provider is ModLoader.Fabric or ModLoader.LegacyFabric,
        ModLoader.Fabric => provider == ModLoader.LegacyFabric,
        ModLoader.LegacyFabric => provider == ModLoader.Fabric,
        _ => false
    };

    private static bool Provides(ModInfo mod, string id) => !string.IsNullOrWhiteSpace(id)
        && (string.Equals(mod.Id, id, StringComparison.OrdinalIgnoreCase)
            || mod.Provides.Any(alias => string.Equals(alias, id, StringComparison.OrdinalIgnoreCase)));

    private static bool IsLoaderDependency(string id, ModLoader loader) => loader switch
    {
        ModLoader.Fabric or ModLoader.LegacyFabric => id.Equals("fabricloader", StringComparison.OrdinalIgnoreCase),
        ModLoader.Quilt => id.Equals("quilt_loader", StringComparison.OrdinalIgnoreCase) || id.Equals("quilt", StringComparison.OrdinalIgnoreCase),
        ModLoader.Forge => id.Equals("forge", StringComparison.OrdinalIgnoreCase),
        ModLoader.NeoForge => id.Equals("neoforge", StringComparison.OrdinalIgnoreCase),
        _ => false
    };
}
