using PCL.Core.App.Localization;

namespace PCL.InstanceCategories;

public enum InstanceGroupKind
{
    /// <summary>收藏夹，始终置顶。</summary>
    Favorites,

    Custom,

    /// <summary>内置分组：未指定归属的实例自动归入，或被手动放入的实例。</summary>
    BuiltIn,

    Hidden
}

/// <summary>实例列表中的一个分组（即一张卡片）。</summary>
/// <param name="Key">分组的稳定标识，用于记住折叠状态等界面状态。</param>
/// <param name="Category">对应的自定义分类；系统分组为 <see langword="null" />。</param>
/// <param name="TitleKey">系统分组标题的本地化键；自定义分类为 <see langword="null" />。</param>
public sealed record InstanceGroup(
    string Key,
    InstanceGroupKind Kind,
    IReadOnlyList<McInstance> Instances,
    InstanceCategory? Category = null,
    string? TitleKey = null)
{
    public bool IsCollapsedByDefault { get; init; }

    public string Title => Category?.Name ?? Lang.Text(TitleKey ?? string.Empty);
}
