namespace PCL.InstanceCategories;

public interface IInstanceGrouper
{
    /// <summary>收藏夹、自定义分类（含空分类）、非空内置分组；showHidden 时只返回隐藏分组。</summary>
    IReadOnlyList<InstanceGroup> Group(IReadOnlyList<MinecraftInstance> instances, bool showHidden);
}

public sealed class InstanceGrouper(IInstanceCategoryService categories) : IInstanceGrouper
{
    public IReadOnlyList<InstanceGroup> Group(IReadOnlyList<MinecraftInstance> instances, bool showHidden)
    {
        var entries = instances
            .Select(instance => new Entry(
                instance,
                categories.GetPlacement(instance),
                categories.IsFavorite(instance)))
            .ToList();

        if (showHidden)
        {
            List<MinecraftInstance> hidden = [.. Select(entries, entry => entry.Placement == InstancePlacement.Hidden)];
            return hidden.Count == 0
                ? []
                : [new InstanceGroup("hidden", InstanceGroupKind.Hidden, hidden, TitleKey: "Select.Instance.Card.Hidden")];
        }

        var visible = entries.Where(entry => entry.Placement != InstancePlacement.Hidden).ToList();
        List<MinecraftInstance> favorites = [.. Select(visible, entry => entry.IsFavorite)];
        var others = visible.Where(entry => !entry.IsFavorite).ToList();
        var autoGroups = InstanceAutoClassifier.Classify(
            [.. Select(others, entry => entry.Placement == InstancePlacement.Auto)]);

        List<InstanceGroup> groups = [];
        if (favorites.Count > 0)
            groups.Add(new InstanceGroup(
                "favorites",
                InstanceGroupKind.Favorites,
                favorites,
                TitleKey: "Select.Instance.Card.Favorites"));
        groups.AddRange(categories.Categories
            .Select(category => new InstanceGroup(
                category.Id,
                InstanceGroupKind.Custom,
                [.. Select(others, entry => entry.Placement == category.Id)],
                category)));
        groups.AddRange(BuiltInInstanceGroup.All.Select(group =>
        {
            List<MinecraftInstance> members =
            [
                .. Select(others, entry => entry.Placement == group.Key
                    || autoGroups.GetValueOrDefault(entry.Instance) == group)
            ];
            return new InstanceGroup(
                group.Key,
                InstanceGroupKind.BuiltIn,
                members,
                TitleKey: InstanceAutoClassifier.TitleKey(group, members))
            {
                IsCollapsedByDefault = group.IsCollapsedByDefault
            };
        }));
        return [.. groups.Where(group => group.Kind == InstanceGroupKind.Custom || group.Instances.Count > 0)];
    }

    private static IEnumerable<MinecraftInstance> Select(IEnumerable<Entry> entries, Func<Entry, bool> predicate) =>
        entries.Where(predicate).Select(entry => entry.Instance);

    private readonly record struct Entry(MinecraftInstance Instance, string Placement, bool IsFavorite);
}
