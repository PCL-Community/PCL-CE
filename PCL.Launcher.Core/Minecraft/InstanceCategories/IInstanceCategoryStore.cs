namespace PCL.InstanceCategories;

/// <summary>实例分类的持久化端口：分类定义、实例归属与收藏标记。</summary>
public interface IInstanceCategoryStore
{
    IReadOnlyList<InstanceCategory> LoadCategories();

    void SaveCategories(IReadOnlyList<InstanceCategory> categories);

    /// <summary>返回实例的原始归属（见 <see cref="InstancePlacement" />），可能引用已删除的分类。</summary>
    string GetPlacement(string instancePath);

    void SetPlacement(string instancePath, string placement);

    bool IsFavorite(string instancePath);

    void SetFavorite(string instancePath, bool isFavorite);
}
