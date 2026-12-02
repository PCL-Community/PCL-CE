using PCL.Core.App;
using PCL.Core.Utils;

namespace PCL.InstanceCategories;

/// <summary>
/// 基于 <see cref="States" /> 的分类存储：分类定义保存在全局状态中，实例归属与收藏保存在各实例的独立状态中，
/// 因此实例文件夹改名后归属仍然有效。也负责把旧版的“强制分类”迁移为对应的归属。
/// </summary>
public sealed class StatesInstanceCategoryStore : IInstanceCategoryStore
{
    private readonly Lock _lock = new();
    private IReadOnlyList<InstanceCategory>? _categories;

    public IReadOnlyList<InstanceCategory> LoadCategories()
    {
        lock (_lock)
            return _categories ??= Deserialize(States.Game.InstanceCategories);
    }

    public void SaveCategories(IReadOnlyList<InstanceCategory> categories)
    {
        lock (_lock)
        {
            _categories = [.. categories];
            States.Game.InstanceCategories =
                JsonSerializer.Serialize(_categories, JsonCompat.SerializerOptions);
        }
    }

    public string GetPlacement(string instancePath)
    {
        var placement = States.Instance.Category[instancePath];
        if (!string.IsNullOrEmpty(placement)
            || States.Instance.LegacyDisplayTypeConfig.IsDefault(instancePath))
            return placement ?? InstancePlacement.Auto;

        placement = States.Instance.LegacyDisplayType[instancePath] switch
        {
            1 => InstancePlacement.Hidden,
            2 => BuiltInInstanceGroup.Modable.Key,
            3 => BuiltInInstanceGroup.Regular.Key,
            4 => BuiltInInstanceGroup.LessUsed.Key,
            5 => BuiltInInstanceGroup.AprilFools.Key,
            _ => InstancePlacement.Auto
        };
        SetPlacement(instancePath, placement);
        return placement;
    }

    public void SetPlacement(string instancePath, string placement)
    {
        States.Instance.Category[instancePath] = placement;
        States.Instance.LegacyDisplayTypeConfig.Reset(instancePath);
    }

    public bool IsFavorite(string instancePath) => States.Instance.Starred[instancePath];

    public void SetFavorite(string instancePath, bool isFavorite) =>
        States.Instance.Starred[instancePath] = isFavorite;

    private static IReadOnlyList<InstanceCategory> Deserialize(string json)
    {
        try
        {
            return
            [
                .. (JsonSerializer.Deserialize<List<InstanceCategory>>(json, JsonCompat.SerializerOptions) ?? [])
                    .Where(category => !string.IsNullOrWhiteSpace(category.Id)
                        && !string.IsNullOrWhiteSpace(category.Name))
                    .DistinctBy(category => category.Id)
            ];
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(ex, "[Minecraft] 读取实例分类失败，已重置为空");
            return [];
        }
    }
}
