namespace PCL;

public sealed record JijRemovalImpact(JijInstanceRoot Root, JijDependencyEvaluation Dependency);

public sealed record JijRemovalImpactReport(
    IReadOnlyList<JijInstanceRoot> RemovedRoots,
    IReadOnlyList<JijRemovalImpact> Affected,
    IReadOnlyList<JijRemovalImpact> Unknown)
{
    public IReadOnlyList<JijInstanceRoot> AffectedRoots => Affected.Select(item => item.Root)
        .Distinct(ReferenceEqualityComparer.Instance).Cast<JijInstanceRoot>().ToArray();
}

public static class JijRemovalImpactAnalysis
{
    public static JijRemovalImpactReport Analyze(IEnumerable<JijInstanceRoot> roots,
        IEnumerable<JijInstanceRoot> removedRoots, JijTarget? target = null)
    {
        ArgumentNullException.ThrowIfNull(roots);
        ArgumentNullException.ThrowIfNull(removedRoots);
        var inputs = roots.ToArray();
        var removed = new HashSet<JijInstanceRoot>(removedRoots, ReferenceEqualityComparer.Instance);
        if (removed.Any(root => !inputs.Any(input => ReferenceEquals(input, root))))
            throw new ArgumentException("Removed roots must belong to the analyzed instance.", nameof(removedRoots));
        var requested = inputs.Where(removed.Contains).ToArray();
        var baseline = JijInstanceDiagnostics.Analyze(inputs, target);
        var resolved = baseline.RequiredDependencies.Where(item => item.Status is JijRequiredStatus.Bundled or JijRequiredStatus.Installed).ToArray();
        var affected = new List<JijRemovalImpact>();
        var unknown = new List<JijRemovalImpact>();
        while (true)
        {
            var remaining = inputs.Where(root => !removed.Contains(root)).ToArray();
            var after = JijInstanceDiagnostics.Analyze(remaining, target);
            var newlyAffected = new List<JijRemovalImpact>();
            unknown.Clear();
            foreach (var before in resolved.Where(item => !removed.Contains(item.Root)))
            {
                var current = after.RequiredDependencies.FirstOrDefault(item => ReferenceEquals(item.Root, before.Root)
                    && ReferenceEquals(item.Dependency.Mod, before.Dependency.Mod)
                    && ReferenceEquals(item.Dependency.Dependency, before.Dependency.Dependency));
                if (current?.Status is JijRequiredStatus.Bundled or JijRequiredStatus.Installed) continue;
                if (current is null)
                {
                    if (after.Selection!.Candidates.Any(item => ReferenceEquals(item.Root, before.Root)
                        && ReferenceEquals(item.Jar, before.Dependency.Jar) && item.Status == JijSelectionStatus.Unknown))
                        unknown.Add(new(before.Root, before.Dependency));
                    continue;
                }
                if (current.Status == JijRequiredStatus.Unknown)
                    unknown.Add(new(before.Root, current.Dependency));
                else
                    newlyAffected.Add(new(before.Root, current.Dependency));
            }
            foreach (var before in baseline.RequiredDependencies.Where(item => item.Status == JijRequiredStatus.Unknown
                && !removed.Contains(item.Root) && item.Candidates.Any(candidate => candidate.Root.Enabled && removed.Contains(candidate.Root))))
            {
                var current = after.RequiredDependencies.FirstOrDefault(item => ReferenceEquals(item.Root, before.Root)
                    && ReferenceEquals(item.Dependency.Mod, before.Dependency.Mod)
                    && ReferenceEquals(item.Dependency.Dependency, before.Dependency.Dependency));
                if (current?.Status is not (JijRequiredStatus.Bundled or JijRequiredStatus.Installed))
                    unknown.Add(new(before.Root, before.Dependency));
            }
            if (newlyAffected.Count == 0) break;
            affected.AddRange(newlyAffected);
            foreach (var item in newlyAffected) removed.Add(item.Root);
        }
        return new(requested, affected.ToArray(), unknown.ToArray());
    }
}
