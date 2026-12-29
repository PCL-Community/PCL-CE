using PCL.Core.App;
using PCL.Core.Utils;

namespace PCL.InstanceCategories;

/// <summary>分类定义存于全局状态，归属与收藏存于实例状态；负责迁移旧版强制分类。</summary>
public sealed class StatesInstanceCategoryStore : IInstanceCategoryStore
{
    private readonly Lock _lock = new();
    private IReadOnlyList<InstanceCategory>? _categories;
    private HashSet<string>? _categoryIds;

    public IReadOnlyList<InstanceCategory> LoadCategories()
    {
        lock (_lock)
        {
            return _categories ??= Deserialize(States.Game.InstanceCategories);
        }
    }

    public bool ContainsCategory(string id)
    {
        lock (_lock)
        {
            _categoryIds ??= LoadCategories()
                .Select(category => category.Id)
                .ToHashSet(StringComparer.Ordinal);
            return _categoryIds.Contains(id);
        }
    }

    public void SaveCategories(IReadOnlyList<InstanceCategory> categories)
    {
        lock (_lock)
        {
            _categories = [.. categories];
            _categoryIds = null;
            States.Game.InstanceCategories =
                JsonSerializer.Serialize(_categories, JsonCompat.SerializerOptions);
        }
    }

    public string GetPlacement(string instancePath)
    {
        return ReadPlacement(instancePath);
    }

    public void SetPlacement(string instancePath, string placement)
    {
        WritePlacement(instancePath, placement);
    }

    public bool IsFavorite(string instancePath)
    {
        return ReadFavorite(instancePath);
    }

    public void SetFavorite(string instancePath, bool isFavorite)
    {
        States.Instance.Starred[instancePath] = isFavorite;
    }

    /// <summary>供无法注入依赖的代码使用。</summary>
    public static string ReadPlacement(string instancePath)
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
        WritePlacement(instancePath, placement);
        return placement;
    }

    public static bool ReadFavorite(string instancePath)
    {
        return States.Instance.Starred[instancePath];
    }

    private static void WritePlacement(string instancePath, string placement)
    {
        States.Instance.Category[instancePath] = placement;
        States.Instance.LegacyDisplayTypeConfig.Reset(instancePath);
    }

    private static IReadOnlyList<InstanceCategory> Deserialize(string json)
    {
        try
        {
            return
            [
                .. (JsonSerializer.Deserialize<List<InstanceCategory>>(
                        json,
                        JsonCompat.SerializerOptions)
                    ?? [])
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