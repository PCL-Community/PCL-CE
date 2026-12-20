using McModInfo.Parser;

namespace PCL;

public enum JijRequiredStatus
{
    Bundled,
    Installed,
    Disabled,
    VersionMismatch,
    Missing,
    Unknown
}

// Shallow parses cannot be detected from JarNode alone; callers must mark them incomplete.
public sealed record JijInstanceRoot(JarNode Jar, bool Enabled = true, bool IsComplete = true);

public sealed record JijInstanceCandidate(JijInstanceRoot Root, JijProviderEvaluation Evaluation)
{
    public JijProvider Provider => Evaluation.Provider;
}

public sealed record JijRequiredDiagnostic(
    JijInstanceRoot Root,
    JijDependencyEvaluation Dependency,
    JijRequiredStatus Status,
    IReadOnlyList<JijInstanceCandidate> Candidates);

public sealed record JijConflictDiagnostic(
    JijInstanceRoot Root,
    JijDependencyEvaluation Dependency,
    IReadOnlyList<JijInstanceCandidate> Candidates);

public sealed record JijDuplicateIdCandidate(string ModId, IReadOnlyList<JijInstanceCandidate> Candidates);

public sealed record JijInstanceProblem(JijInstanceRoot Root, JarNode Jar, JarProblem Problem);

public sealed record JijInstanceReport(
    JijTarget Target,
    IReadOnlyList<JijRequiredDiagnostic> RequiredDependencies,
    IReadOnlyList<JijConflictDiagnostic> Conflicts,
    IReadOnlyList<JijDuplicateIdCandidate> DuplicateIds,
    IReadOnlyList<JijInstanceProblem> Problems)
{
    public JijSelectionReport? Selection { get; init; }

    public IReadOnlyList<string> FormatLines()
    {
        var lines = new List<string>
        {
            $"Target: loader={Target.Loader}; minecraft={Target.MinecraftVersion}; loaderVersion={Target.LoaderVersion}"
        };
        foreach (var item in RequiredDependencies)
        {
            lines.Add($"Required [{item.Status}]: {Describe(item.Dependency)}");
            lines.AddRange(item.Candidates.Select(DescribeCandidate));
        }
        foreach (var item in Conflicts)
        {
            lines.Add($"{item.Dependency.Dependency.Kind}: {Describe(item.Dependency)}");
            lines.AddRange(item.Candidates.Select(DescribeCandidate));
        }
        foreach (var item in DuplicateIds)
        {
            lines.Add($"Duplicate ID candidates (not a confirmed conflict): {item.ModId}");
            lines.AddRange(item.Candidates.Select(DescribeCandidate));
        }
        foreach (var item in Problems)
            lines.Add($"JarProblem [{item.Problem.Kind}] [{(item.Root.Enabled ? "enabled" : "disabled")}]: {item.Jar.FullPath}; entry={item.Problem.EntryPath}; {item.Problem.Message}");
        if (Selection is { } selection)
            lines.AddRange(selection.Candidates.Select(item => $"Selection [{item.Status}]: {item.Jar.FullPath}; {item.Reason}"));
        return lines.ToArray();
    }

    private static string Describe(JijDependencyEvaluation item)
        => $"{item.Mod.Id}@{item.Mod.Version} ({item.Jar.FullPath}) -> {item.Dependency.ModId}; constraint={item.Dependency.VersionRange}";

    private static string DescribeCandidate(JijInstanceCandidate candidate)
        => $"  Candidate [{(candidate.Root.Enabled ? "enabled" : "disabled")}]: {candidate.Provider.Mod.Id}@{candidate.Provider.Mod.Version} ({candidate.Provider.Jar.FullPath}); version={candidate.Evaluation.VersionMatch}; target={candidate.Evaluation.TargetMatch}";
}

public static class JijInstanceDiagnostics
{
    public static JijInstanceReport Analyze(IEnumerable<JijInstanceRoot> roots, JijTarget? target = null)
    {
        ArgumentNullException.ThrowIfNull(roots);
        target ??= new JijTarget();
        var inputs = roots.ToArray();
        var selection = JijProviderSelection.Select(inputs, target);
        var problems = inputs.SelectMany(root => root.Jar.DescendantsAndSelf()
            .SelectMany(jar => jar.Problems.Select(problem => new JijInstanceProblem(root, jar, problem)))).ToArray();
        var incomplete = inputs.Any(root => root.Enabled && (!root.IsComplete
            || root.Jar.DescendantsAndSelf().Any(jar => jar.Depth >= 8)
            || problems.Any(problem => ReferenceEquals(problem.Root, root))));
        incomplete |= selection.Candidates.Any(item => item.Status == JijSelectionStatus.Unknown);
        var providers = inputs.SelectMany(root => EnumerateProviders(root.Jar, target)
            .Where(provider => !root.Enabled || selection.Candidates.Any(item => ReferenceEquals(item.Root, root)
                && ReferenceEquals(item.Jar, provider.Jar) && item.Status != JijSelectionStatus.Excluded))
            .Select(provider => (Root: root, Provider: provider))).ToArray();
        var required = new List<JijRequiredDiagnostic>();
        var conflicts = new Dictionary<(int, int), JijConflictDiagnostic>();
        foreach (var root in inputs.Where(root => root.Enabled))
        {
            foreach (var dependency in JijDependencySemantics.Analyze(root.Jar, target).Dependencies)
            {
                if (!selection.IsSelected(root, dependency.Jar)) continue;
                if (DependencyIds.IsPlatform(dependency.Dependency.ModId)
                    || dependency.Dependency.Kind is not (DependencyKind.Required or DependencyKind.Incompatible or DependencyKind.Discouraged))
                    continue;
                var candidates = providers.Where(provider => !ReferenceEquals(provider.Provider.Mod, dependency.Mod)
                        && Provides(provider.Provider.Mod, dependency.Dependency.ModId))
                    .Select(provider =>
                    {
                        var evaluation = Evaluate(provider.Provider, dependency, target);
                        if (provider.Root.Enabled && !selection.IsSelected(provider.Root, provider.Provider.Jar)
                            && evaluation.TargetMatch == JijVersionMatch.Satisfied)
                            evaluation = evaluation with { TargetMatch = JijVersionMatch.Unknown };
                        return new JijInstanceCandidate(provider.Root, evaluation);
                    }).ToArray();
                if (dependency.Dependency.Kind == DependencyKind.Required)
                    required.Add(new JijRequiredDiagnostic(root, dependency, Classify(root, candidates, incomplete), candidates));
                else
                {
                    var matches = candidates.Where(candidate => candidate.Root.Enabled && candidate.Evaluation.IsEffective).ToArray();
                    var sourceIndex = Array.FindIndex(providers, provider => ReferenceEquals(provider.Root, root)
                        && ReferenceEquals(provider.Provider.Mod, dependency.Mod));
                    foreach (var match in matches)
                    {
                        var candidateIndex = Array.FindIndex(providers, provider => ReferenceEquals(provider.Root, match.Root)
                            && ReferenceEquals(provider.Provider.Mod, match.Provider.Mod));
                        var pair = (Math.Min(sourceIndex, candidateIndex), Math.Max(sourceIndex, candidateIndex));
                        if (!conflicts.TryGetValue(pair, out var existing)
                            || existing.Dependency.Dependency.Kind == DependencyKind.Discouraged
                            && dependency.Dependency.Kind == DependencyKind.Incompatible)
                            conflicts[pair] = new JijConflictDiagnostic(root, dependency, [match]);
                    }
                }
            }
        }
        var duplicates = providers.Where(provider => provider.Root.Enabled
                && JijDependencySemantics.EvaluateTarget(provider.Provider.Mod, target) == JijVersionMatch.Satisfied)
            .Where(provider => !string.IsNullOrWhiteSpace(provider.Provider.Mod.Id))
            .GroupBy(provider => provider.Provider.Mod.Id, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1)
            .Select(group => new JijDuplicateIdCandidate(group.Key, group.Select(provider => new JijInstanceCandidate(
                provider.Root, new JijProviderEvaluation(provider.Provider,
                    JijVersionSemantics.Evaluate(provider.Provider.Mod.Version, "*", provider.Provider.Mod.Loader),
                    JijVersionMatch.Satisfied))).ToArray()))
            .ToArray();
        return new JijInstanceReport(target, required.ToArray(), conflicts.Values.ToArray(), duplicates, problems) { Selection = selection };
    }

    private static JijRequiredStatus Classify(JijInstanceRoot root, JijInstanceCandidate[] candidates, bool incomplete)
    {
        var enabled = candidates.Where(candidate => candidate.Root.Enabled).ToArray();
        if (enabled.Any(candidate => ReferenceEquals(candidate.Root, root) && candidate.Evaluation.IsEffective))
            return JijRequiredStatus.Bundled;
        if (enabled.Any(candidate => candidate.Evaluation.IsEffective))
            return JijRequiredStatus.Installed;
        if (incomplete || candidates.Any(candidate => candidate.Evaluation.TargetMatch != JijVersionMatch.Unsatisfied
                && (candidate.Evaluation.TargetMatch == JijVersionMatch.Unknown || candidate.Evaluation.VersionMatch == JijVersionMatch.Unknown)))
            return JijRequiredStatus.Unknown;
        if (candidates.Any(candidate => !candidate.Root.Enabled && candidate.Evaluation.IsEffective))
            return JijRequiredStatus.Disabled;
        if (enabled.Any(candidate => candidate.Evaluation.TargetMatch == JijVersionMatch.Satisfied
                && candidate.Evaluation.VersionMatch == JijVersionMatch.Unsatisfied))
            return JijRequiredStatus.VersionMismatch;
        return candidates.Length == 0 ? JijRequiredStatus.Missing : JijRequiredStatus.Unknown;
    }

    private static JijProviderEvaluation Evaluate(JijProvider provider, JijDependencyEvaluation dependency, JijTarget target)
    {
        var mod = provider.Mod;
        var range = dependency.Dependency.VersionRange;
        var version = string.Equals(mod.Id, dependency.Dependency.ModId, StringComparison.OrdinalIgnoreCase)
            ? JijVersionSemantics.Evaluate(mod.Version, range, dependency.Mod.Loader)
            : string.IsNullOrWhiteSpace(range) || range.Trim() is "*" or "x" or "X"
                ? JijVersionMatch.Satisfied : JijVersionMatch.Unknown;
        return new JijProviderEvaluation(provider, version,
            JijDependencySemantics.SupportsLoader(mod.Loader, dependency.Mod.Loader)
                ? JijDependencySemantics.EvaluateTarget(mod, target) : JijVersionMatch.Unsatisfied);
    }

    private static bool Provides(ModInfo mod, string id) => !string.IsNullOrWhiteSpace(id)
        && (string.Equals(mod.Id, id, StringComparison.OrdinalIgnoreCase)
            || mod.Provides.Any(alias => string.Equals(alias, id, StringComparison.OrdinalIgnoreCase)));

    private static IEnumerable<JijProvider> EnumerateProviders(JarNode jar, JijTarget target)
    {
        foreach (var mod in jar.Mods)
            yield return new JijProvider(jar, mod);
        if (jar.Mods.Count > 0 && jar.Mods.All(mod => JijDependencySemantics.EvaluateTarget(mod, target) == JijVersionMatch.Unsatisfied))
            yield break;
        foreach (var child in jar.NestedJars)
            foreach (var provider in EnumerateProviders(child, target))
                yield return provider;
    }
}
