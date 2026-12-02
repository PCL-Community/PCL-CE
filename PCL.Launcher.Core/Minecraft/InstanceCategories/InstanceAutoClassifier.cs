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

    /// <summary>为每个实例确定所属的内置分组；“常规”的判定只在传入的实例之间进行。</summary>
    public static IReadOnlyDictionary<McInstance, BuiltInInstanceGroup> Classify(IReadOnlyList<McInstance> instances)
    {
        var regular = PickRegular(instances);
        return instances.ToDictionary(
            instance => instance,
            instance => instance.state switch
            {
                McInstanceState.Error => BuiltInInstanceGroup.Error,
                McInstanceState.Fool => BuiltInInstanceGroup.AprilFools,
                _ when ModableStates.Contains(instance.state) => BuiltInInstanceGroup.Modable,
                _ => regular.Contains(instance) ? BuiltInInstanceGroup.Regular : BuiltInInstanceGroup.LessUsed
            });
    }

    /// <summary>卡片标题的本地化键；可安装模组分组只含一种加载器时显示该加载器的名称。</summary>
    public static string TitleKey(BuiltInInstanceGroup group, IReadOnlyList<McInstance> members) =>
        group == BuiltInInstanceGroup.Modable ? ModableTitleKey(members) : group.TitleKey;

    /// <summary>常规实例：比所有正式版都新的快照，以及每个大版本中最新的 OptiFine 实例（没有时取最新的原版实例）。</summary>
    private static HashSet<McInstance> PickRegular(IReadOnlyList<McInstance> candidates)
    {
        var regular = new HashSet<McInstance>();

        var latest = candidates
            .Where(instance => instance.state is McInstanceState.Original or McInstanceState.Snapshot)
            .MaxBy(instance => instance.releaseTime);
        if (latest?.state == McInstanceState.Snapshot)
            regular.Add(latest);

        foreach (var drop in candidates
                     .Where(instance => instance.state is McInstanceState.Original or McInstanceState.OptiFine
                         && instance.Info.Valid)
                     .GroupBy(instance => instance.Info.Drop))
        {
            var optiFine = drop
                .Where(instance => instance.state == McInstanceState.OptiFine)
                .MaxBy(instance => instance.Info.OptiFineCode);
            regular.Add(optiFine ?? drop.MaxBy(instance => instance.releaseTime)!);
        }

        return regular;
    }

    private static string ModableTitleKey(IReadOnlyList<McInstance> instances)
    {
        var loaders = instances
            .SelectMany(instance => new (bool Has, string Key)[]
            {
                (instance.Info.HasForge, "Select.Instance.Card.Forge"),
                (instance.Info.HasNeoForge, "Select.Instance.Card.NeoForge"),
                (instance.Info.HasCleanroom, "Select.Instance.Card.Cleanroom"),
                (instance.Info.HasLabyMod, "Select.Instance.Card.LabyMod"),
                (instance.Info.HasLiteLoader, "Select.Instance.Card.LiteLoader"),
                (instance.Info.HasQuilt, "Select.Instance.Card.Quilt"),
                (instance.Info.HasFabric, "Select.Instance.Card.Fabric")
            })
            .Where(loader => loader.Has)
            .Select(loader => loader.Key)
            .Distinct()
            .ToList();

        return loaders.Count switch
        {
            1 => loaders[0],
            > 1 => "Select.Instance.Card.Modable",
            _ => "Select.Instance.Card.Fabric"
        };
    }
}
