namespace PCL.InstanceCategories;

public static class InstanceAutoClassifier
{
    private static readonly HashSet<MinecraftInstanceState> ModableStates =
    [
        MinecraftInstanceState.Forge,
        MinecraftInstanceState.NeoForge,
        MinecraftInstanceState.LiteLoader,
        MinecraftInstanceState.Fabric,
        MinecraftInstanceState.LegacyFabric,
        MinecraftInstanceState.Quilt,
        MinecraftInstanceState.Cleanroom,
        MinecraftInstanceState.LabyMod
    ];

    /// <summary>“常规”只在传入的实例之间判定。</summary>
    public static IReadOnlyDictionary<MinecraftInstance, BuiltInInstanceGroup> Classify(IReadOnlyList<MinecraftInstance> instances)
    {
        var regular = PickRegular(instances);
        return instances.ToDictionary(
            instance => instance,
            instance => instance.State switch
            {
                MinecraftInstanceState.Error => BuiltInInstanceGroup.Error,
                MinecraftInstanceState.Fool => BuiltInInstanceGroup.AprilFools,
                _ when ModableStates.Contains(instance.State) => BuiltInInstanceGroup.Modable,
                _ => regular.Contains(instance) ? BuiltInInstanceGroup.Regular : BuiltInInstanceGroup.LessUsed
            });
    }

    /// <summary>只含一种加载器时用该加载器名作标题。</summary>
    public static string TitleKey(BuiltInInstanceGroup group, IReadOnlyList<MinecraftInstance> members) =>
        group == BuiltInInstanceGroup.Modable ? ModableTitleKey(members) : group.TitleKey;

    /// <summary>最新的快照，以及每个大版本中最新的 OptiFine 或原版实例。</summary>
    private static HashSet<MinecraftInstance> PickRegular(IReadOnlyList<MinecraftInstance> candidates)
    {
        var regular = new HashSet<MinecraftInstance>();

        var latest = candidates
            .Where(instance => instance.State is MinecraftInstanceState.Original or MinecraftInstanceState.Snapshot)
            .MaxBy(instance => instance.ReleaseTime);
        if (latest?.State == MinecraftInstanceState.Snapshot)
            regular.Add(latest);

        foreach (var drop in candidates
                     .Where(instance => instance.State is MinecraftInstanceState.Original or MinecraftInstanceState.OptiFine
                         && instance.Info.Valid)
                     .GroupBy(instance => instance.Info.Drop))
        {
            var optiFine = drop
                .Where(instance => instance.State == MinecraftInstanceState.OptiFine)
                .MaxBy(instance => instance.Info.OptiFineCode);
            regular.Add(optiFine ?? drop.MaxBy(instance => instance.ReleaseTime)!);
        }

        return regular;
    }

    private static string ModableTitleKey(IReadOnlyList<MinecraftInstance> instances)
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
