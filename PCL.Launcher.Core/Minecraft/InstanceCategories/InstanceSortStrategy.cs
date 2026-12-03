using System.Globalization;
using PCL.Core.App.Localization;

namespace PCL.InstanceCategories;

/// <summary>卡片的排序方式，不改变卡片内实例的顺序。</summary>
public interface IInstanceSortStrategy
{
    /// <summary>用于持久化，勿修改。</summary>
    string Id { get; }

    string TitleKey { get; }

    /// <summary>降序即升序结果倒序；收藏夹始终置顶。</summary>
    IReadOnlyList<InstanceGroup> Sort(IReadOnlyList<InstanceGroup> groups, bool descending);
}

/// <summary>order 为空时保持默认顺序。</summary>
public sealed class InstanceSortStrategy(
    string id,
    string titleKey,
    IComparer<InstanceGroup>? order = null) : IInstanceSortStrategy
{
    public const string DefaultId = "Default";

    /// <summary>按当前展示区域性自然排序：忽略大小写，“2” 在 “10” 前。</summary>
    private static readonly IComparer<InstanceGroup> ByTitle = Comparer<InstanceGroup>.Create((left, right) =>
        LocalizationService.CurrentFormatCulture.CompareInfo.Compare(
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
