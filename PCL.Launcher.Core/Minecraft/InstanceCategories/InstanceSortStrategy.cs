using System.Globalization;

namespace PCL.InstanceCategories;

/// <summary>分组（卡片）的一种排列方式（策略模式）；只调整卡片顺序，不改变卡片内实例的顺序。</summary>
public interface IInstanceSortStrategy
{
    /// <summary>持久化使用的稳定标识。</summary>
    string Id { get; }

    string TitleKey { get; }

    /// <summary>排列分组；降序为升序结果的倒序，收藏夹始终置顶。</summary>
    IReadOnlyList<InstanceGroup> Sort(IReadOnlyList<InstanceGroup> groups, bool descending);
}

/// <summary>以比较器描述的分组排列方式；比较器为空时沿用分组器给出的默认顺序。</summary>
public sealed class InstanceSortStrategy(
    string id,
    string titleKey,
    IComparer<InstanceGroup>? order = null) : IInstanceSortStrategy
{
    public const string DefaultId = "Default";

    /// <summary>按当前语言的自然顺序比较标题：忽略大小写，数字按数值比较（“2” 排在 “10” 之前）。</summary>
    private static readonly IComparer<InstanceGroup> ByTitle = Comparer<InstanceGroup>.Create((left, right) =>
        CultureInfo.CurrentCulture.CompareInfo.Compare(
            left.Title,
            right.Title,
            CompareOptions.IgnoreCase | CompareOptions.NumericOrdering));

    public static IReadOnlyList<IInstanceSortStrategy> BuiltIn { get; } =
    [
        new InstanceSortStrategy(DefaultId, "Select.Instance.Sort.Default"),
        new InstanceSortStrategy("CategoryName", "Select.Instance.Sort.CategoryName", ByTitle),
        new InstanceSortStrategy(
            "InstanceCount",
            "Select.Instance.Sort.InstanceCount",
            Comparer<InstanceGroup>.Create((left, right) =>
                left.Instances.Count.CompareTo(right.Instances.Count) is var result and not 0
                    ? result
                    : ByTitle.Compare(left, right)))
    ];

    public string Id => id;

    public string TitleKey => titleKey;

    public IReadOnlyList<InstanceGroup> Sort(IReadOnlyList<InstanceGroup> groups, bool descending)
    {
        IEnumerable<InstanceGroup> sorted = order is null ? groups : groups.Order(order);
        if (descending)
            sorted = sorted.Reverse();
        return [.. sorted.OrderBy(group => group.Kind != InstanceGroupKind.Favorites)];
    }
}
