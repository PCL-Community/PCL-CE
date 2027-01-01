namespace PCL.InstanceCategories;

public static class InstanceAutoClassifier
{
    private static readonly HashSet<McInstanceState> ModableStates =
    [
        McInstanceState.Forge,
        McInstanceState.NeoForge,
        McInstanceState.LiteLoader,
        McInstanceState.Fabric,
        McInstanceState.LegacyFabric,
        McInstanceState.Quilt,
        McInstanceState.Cleanroom,
        McInstanceState.LabyMod
    ];

    /// <summary>“常规”只在传入的实例之间判定。</summary>
    public static IReadOnlyDictionary<McInstance, BuiltInInstanceGroup> Classify(
        IReadOnlyList<McInstance> instances)
    {
        var regular = PickRegular(instances);
        return instances.ToDictionary(
            instance => instance,
            instance => instance.state switch
            {
                McInstanceState.Error => BuiltInInstanceGroup.Error,
                McInstanceState.Fool => BuiltInInstanceGroup.AprilFools,
                _ when ModableStates.Contains(instance.state) => BuiltInInstanceGroup.Modable,
                _ => regular.Contains(instance)
                    ? BuiltInInstanceGroup.Regular
                    : BuiltInInstanceGroup.LessUsed
            });
    }

    /// <summary>只含一种加载器时用该加载器名作标题。</summary>
    public static string TitleKey(BuiltInInstanceGroup group, IReadOnlyList<McInstance> members)
    {
        return group == BuiltInInstanceGroup.Modable ? ModableTitleKey(members) : group.TitleKey;
    }

    /// <summary>最新的快照，以及每个大版本中最新的 OptiFine 或原版实例。</summary>
    private static HashSet<McInstance> PickRegular(IReadOnlyList<McInstance> candidates)
    {
        var regular = new HashSet<McInstance>();

        var latest = candidates
            .Where(instance =>
                instance.state is McInstanceState.Original or McInstanceState.Snapshot)
            .MaxBy(instance => instance.releaseTime);
        if (latest?.state == McInstanceState.Snapshot)
            regular.Add(latest);

        foreach (var familyGroup in candidates
                     .Where(instance => instance.state is McInstanceState.Original or McInstanceState.OptiFine
                         && instance.Info.VersionFamily is not null)
                     .GroupBy(instance => instance.Info.VersionFamily!, StringComparer.OrdinalIgnoreCase))
        {
            var optiFine = familyGroup
                .Where(instance => instance.state == McInstanceState.OptiFine)
                .MaxBy(instance => instance.Info.OptiFineCode);
            regular.Add(optiFine ?? familyGroup
                .OrderByDescending(instance => instance.Info.VanillaName, McVersionComparer.Instance)
                .ThenByDescending(instance => instance.releaseTime)
                .First());
        }

        return regular;
    }

    private static string ModableTitleKey(IReadOnlyList<McInstance> instances)
    {
        string? titleKey = null;
        return instances
            .Select(instance => instance.Info)
            .Any(info => (info.HasForge && IsDifferent("Select.Instance.Card.Forge"))
                || (info.HasNeoForge && IsDifferent("Select.Instance.Card.NeoForge"))
                || (info.HasCleanroom && IsDifferent("Select.Instance.Card.Cleanroom"))
                || (info.HasLabyMod && IsDifferent("Select.Instance.Card.LabyMod"))
                || (info.HasLiteLoader && IsDifferent("Select.Instance.Card.LiteLoader"))
                || (info.HasQuilt && IsDifferent("Select.Instance.Card.Quilt"))
                || (info.HasFabric && IsDifferent("Select.Instance.Card.Fabric")))
            ? "Select.Instance.Card.Modable"
            : titleKey ?? "Select.Instance.Card.Fabric";

        bool IsDifferent(string key)
        {
            return (titleKey ??= key) != key;
        }
    }
}