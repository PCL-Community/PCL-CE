namespace PCL.InstanceCategories;

public interface IInstanceCategoryStore
{
    IReadOnlyList<InstanceCategory> LoadCategories();

    void SaveCategories(IReadOnlyList<InstanceCategory> categories);

    /// <summary>原始归属，可能引用已删除的分类。</summary>
    string GetPlacement(string instancePath);

    void SetPlacement(string instancePath, string placement);

    bool IsFavorite(string instancePath);

    void SetFavorite(string instancePath, bool isFavorite);
}
