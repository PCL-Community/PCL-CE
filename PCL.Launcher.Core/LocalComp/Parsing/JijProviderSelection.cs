using McModInfo.Parser;

namespace PCL;

public enum JijSelectionStatus { Selected, Excluded, Unknown }

public sealed record JijSelectionCandidate(JijInstanceRoot Root, JarNode Jar, JijSelectionStatus Status, string Reason);

public sealed record JijSelectionReport(IReadOnlyList<JijSelectionCandidate> Candidates, bool Converged)
{
    public bool IsSelected(JijInstanceRoot root, JarNode jar) => Candidates.Any(item =>
        ReferenceEquals(item.Root, root) && ReferenceEquals(item.Jar, jar) && item.Status == JijSelectionStatus.Selected);
}

public static class JijProviderSelection
{
    public static JijSelectionReport Select(IEnumerable<JijInstanceRoot> roots, JijTarget? target = null, int iterationLimit = 32)
    {
        ArgumentNullException.ThrowIfNull(roots);
        target ??= new JijTarget();
        var nodes = roots.SelectMany(root => root.Jar.DescendantsAndSelf().Select(jar => (Root: root, Jar: jar))).ToArray();
        var states = nodes.Select(node => new JijSelectionCandidate(node.Root, node.Jar,
            !node.Root.Enabled || node.Jar.Mods.Count > 0 && node.Jar.Mods.All(mod =>
                JijDependencySemantics.EvaluateTarget(mod, target) == JijVersionMatch.Unsatisfied)
                ? JijSelectionStatus.Excluded : JijSelectionStatus.Selected, "initial target/root filter")).ToArray();
        var seen = new HashSet<string>();
        for (var iteration = 0; iteration < Math.Max(1, iterationLimit); iteration++)
        {
            var signature = string.Join(',', states.Select(item => (int)item.Status));
            if (!seen.Add(signature)) break;
            var previous = states;
            bool AncestorsSelected(JijSelectionCandidate item)
            {
                for (var parent = item.Jar.Parent; parent is not null; parent = parent.Parent)
                    if (!previous.Any(candidate => ReferenceEquals(candidate.Root, item.Root)
                        && ReferenceEquals(candidate.Jar, parent) && candidate.Status == JijSelectionStatus.Selected)) return false;
                return true;
            }
            states = nodes.Select((node, index) =>
            {
                var item = previous[index];
                if (!node.Root.Enabled) return item with { Status = JijSelectionStatus.Excluded, Reason = "disabled root" };
                if (!AncestorsSelected(item)) return item with
                {
                    Status = previous.Any(candidate => ReferenceEquals(candidate.Root, item.Root)
                        && IsAncestor(candidate.Jar, item.Jar) && candidate.Status == JijSelectionStatus.Excluded)
                        ? JijSelectionStatus.Excluded : JijSelectionStatus.Unknown,
                    Reason = "parent subtree not definitely selected"
                };
                var targets = node.Jar.Mods.Select(mod => JijDependencySemantics.EvaluateTarget(mod, target)).ToArray();
                var match = targets.Length == 0 || targets.All(value => value == JijVersionMatch.Satisfied)
                    ? JijVersionMatch.Satisfied : targets.All(value => value == JijVersionMatch.Unsatisfied)
                        ? JijVersionMatch.Unsatisfied : JijVersionMatch.Unknown;
                return item with { Status = match == JijVersionMatch.Satisfied ? JijSelectionStatus.Selected
                    : match == JijVersionMatch.Unknown ? JijSelectionStatus.Unknown : JijSelectionStatus.Excluded, Reason = "target compatibility" };
            }).ToArray();
            var active = states.Where(item => item.Status == JijSelectionStatus.Selected).ToArray();
            var dependencies = previous.Where(item => item.Status == JijSelectionStatus.Selected && AncestorsSelected(item))
                .SelectMany(item => item.Jar.Mods).SelectMany(mod => mod.Dependencies
                    .Where(dependency => dependency.Kind == DependencyKind.Required).Select(dependency => (Mod: mod, Dependency: dependency))).ToArray();
            var groups = active.SelectMany(item => Keys(item.Jar).Select(key => (Key: key, Item: item)))
                .GroupBy(pair => pair.Key, StringComparer.Ordinal).ToArray();
            var decisions = new Dictionary<JarNode, List<JijSelectionStatus>>(ReferenceEqualityComparer.Instance);
            foreach (var group in groups)
            {
                var candidates = group.Select(pair => pair.Item).ToArray();
                var maven = group.Key.StartsWith("maven:", StringComparison.Ordinal);
                var forced = candidates.Where(item => item.Jar.Parent is null).ToArray();
                var ranges = maven ? candidates.Select(item => item.Jar.Artifact!.VersionRange).ToArray()
                    : dependencies.Where(pair => string.Equals("fabric:" + pair.Dependency.ModId, group.Key, StringComparison.Ordinal))
                        .Select(pair => pair.Dependency.VersionRange).ToArray();
                string Version(JijSelectionCandidate item) => (maven ? item.Jar.Artifact!.Version
                    : item.Jar.Mods.First(mod => "fabric:" + mod.Id == group.Key).Version) ?? string.Empty;
                var loader = maven ? ModLoader.Forge : ModLoader.Fabric;
                var matches = candidates.ToDictionary(item => item, item => JijVersionSemantics.All(ranges
                    .Append("*").Select(range => JijVersionSemantics.Evaluate(Version(item), range, loader))));
                var eligible = (forced.Length > 0 ? forced : candidates).Where(item => matches[item] == JijVersionMatch.Satisfied).ToArray();
                JijSelectionCandidate? winner = null;
                var uncertain = forced.Length > 1 || candidates.Any(item => matches[item] == JijVersionMatch.Unknown);
                foreach (var item in eligible)
                {
                    if (winner is null) { winner = item; continue; }
                    var comparison = maven ? new MavenComparableVersion(Version(item)).CompareTo(new MavenComparableVersion(Version(winner)))
                        : JijVersionSemantics.Evaluate(Version(item), ">" + Version(winner), loader) == JijVersionMatch.Satisfied ? 1 : -1;
                    if (comparison > 0) winner = item;
                }
                foreach (var item in candidates)
                {
                    var index = Array.FindIndex(states, candidate => ReferenceEquals(candidate.Root, item.Root)
                        && ReferenceEquals(candidate.Jar, item.Jar));
                    if (index < 0) continue;
                    var status = forced.Contains(item) ? JijSelectionStatus.Selected
                        : forced.Length > 0 && eligible.Length > 0 ? JijSelectionStatus.Excluded
                        : uncertain || winner is null ? JijSelectionStatus.Unknown
                        : ReferenceEquals(item, winner) ? JijSelectionStatus.Selected : JijSelectionStatus.Excluded;
                    if (!decisions.TryGetValue(item.Jar, out var jarDecisions))
                        decisions[item.Jar] = jarDecisions = [];
                    jarDecisions.Add(status);
                    states[index] = item with { Status = status, Reason = $"{group.Key}: " + (uncertain ? "ambiguous forced copies or unknown constraint/version"
                        : winner is null ? "no copy satisfies all active constraints" : status == JijSelectionStatus.Selected ? "highest satisfying copy (top-level copies forced)" : "superseded copy") };
                }
            }
            for (var index = 0; index < states.Length; index++)
            {
                var item = states[index];
                if (decisions.TryGetValue(item.Jar, out var jarDecisions) && jarDecisions.Distinct().Count() > 1)
                {
                    item = item with { Status = JijSelectionStatus.Unknown, Reason = "conflicting joint selection groups" };
                    states[index] = item;
                }
                for (var parent = item.Jar.Parent; parent is not null; parent = parent.Parent)
                    if (states.Any(candidate => ReferenceEquals(candidate.Root, item.Root) && ReferenceEquals(candidate.Jar, parent)
                        && candidate.Status != JijSelectionStatus.Selected))
                    {
                        var parentStatus = states.First(candidate => ReferenceEquals(candidate.Root, item.Root)
                            && ReferenceEquals(candidate.Jar, parent)).Status;
                        states[index] = item with { Status = parentStatus, Reason = "parent subtree not selected" };
                        break;
                    }
            }
            if (states.Select(item => item.Status).SequenceEqual(previous.Select(item => item.Status)))
                return new JijSelectionReport(states, true);
        }
        return new JijSelectionReport(states.Select(item => item.Root.Enabled
            ? item with { Status = JijSelectionStatus.Unknown, Reason = "selection cycle or iteration limit; not a loader solution" } : item).ToArray(), false);
    }

    private static bool IsAncestor(JarNode ancestor, JarNode jar)
    {
        for (var parent = jar.Parent; parent is not null; parent = parent.Parent)
            if (ReferenceEquals(parent, ancestor)) return true;
        return false;
    }

    private static IEnumerable<string> Keys(JarNode jar)
    {
        if (jar.Source.HasFlag(JarInJarSource.JarJar) && jar.Artifact is { } artifact)
            yield return "maven:" + artifact.Group + ":" + artifact.Name;
        else
            foreach (var mod in jar.Mods.Where(mod => mod.Loader is ModLoader.Fabric or ModLoader.LegacyFabric))
                yield return "fabric:" + mod.Id;
    }
}
