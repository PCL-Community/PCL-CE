namespace PCL.InstanceCategories;

public interface IInstanceGrouper
{
    /// <summary>收藏夹、自定义分类（含空分类）、非空内置分组；showHidden 时只返回隐藏分组。</summary>
    IReadOnlyList<InstanceGroup> Group(IReadOnlyList<McInstance> instances, bool showHidden);
}

public sealed class InstanceGrouper(IInstanceCategoryService categories) : IInstanceGrouper
{
    public IReadOnlyList<InstanceGroup> Group(IReadOnlyList<McInstance> instances, bool showHidden)
    {
        if (showHidden)
        {
            List<McInstance> hidden =
                [.. instances.Where(i => categories.GetPlacement(i) == InstancePlacement.Hidden)];
            return hidden.Count == 0
                ? []
                :
                [
                    new InstanceGroup(
                        "hidden",
                        InstanceGroupKind.Hidden,
                        hidden,
                        TitleKey: "Select.Instance.Card.Hidden")
                ];
        }

        List<McInstance> favorites = [];
        List<McInstance> automatic = [];
        var others = new List<(McInstance Instance, string Placement)>(instances.Count);
        foreach (var instance in instances)
        {
            var placement = categories.GetPlacement(instance);
            if (placement == InstancePlacement.Hidden)
                continue;
            if (categories.IsFavorite(instance))
            {
                favorites.Add(instance);
                continue;
            }

            if (placement == InstancePlacement.Auto)
                automatic.Add(instance);
            others.Add((instance, placement));
        }

        var autoGroups = InstanceAutoClassifier.Classify(automatic);
        var membersByGroup = new Dictionary<string, List<McInstance>>(StringComparer.Ordinal);
        foreach (var (instance, placement) in others)
        {
            var key = placement == InstancePlacement.Auto ? autoGroups[instance].Key : placement;
            if (!membersByGroup.TryGetValue(key, out var members))
                membersByGroup.Add(key, members = []);
            members.Add(instance);
        }

        List<InstanceGroup> groups = [];
        if (favorites.Count > 0)
            groups.Add(
                new InstanceGroup(
                    "favorites",
                    InstanceGroupKind.Favorites,
                    favorites,
                    TitleKey: "Select.Instance.Card.Favorites"));
        groups.AddRange(
            categories.Categories.Select(category => new InstanceGroup(
                category.Id,
                InstanceGroupKind.Custom,
                membersByGroup.GetValueOrDefault(category.Id) ?? [],
                category)));
        foreach (var group in BuiltInInstanceGroup.All)
        {
            if (!membersByGroup.TryGetValue(group.Key, out var members))
                continue;
            groups.Add(
                new InstanceGroup(
                    group.Key,
                    InstanceGroupKind.BuiltIn,
                    members,
                    TitleKey: InstanceAutoClassifier.TitleKey(group, members))
                {
                    IsCollapsedByDefault = group.IsCollapsedByDefault
                });
        }

        return groups;
    }
}