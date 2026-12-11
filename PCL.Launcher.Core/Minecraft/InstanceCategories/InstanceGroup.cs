using PCL.Core.App.Localization;

namespace PCL.InstanceCategories;

public enum InstanceGroupKind
{
    Favorites,
    Custom,
    BuiltIn,
    Hidden
}

/// <summary>一张实例卡片。</summary>
/// <param name="Key">用于记住折叠状态。</param>
/// <param name="Category">仅自定义分类有值。</param>
/// <param name="TitleKey">仅系统分组有值。</param>
public sealed record InstanceGroup(
    string Key,
    InstanceGroupKind Kind,
    IReadOnlyList<MinecraftInstance> Instances,
    InstanceCategory? Category = null,
    string? TitleKey = null)
{
    public bool IsCollapsedByDefault { get; init; }

    public string Title => Category?.Name ?? Lang.Text(TitleKey ?? string.Empty);
}
