namespace PCL.InstanceCategories;

/// <summary>对实例分类数据的一次修改（命令模式），由 <see cref="IInstanceCategoryService" /> 统一执行并通知订阅者。</summary>
public interface IInstanceCategoryCommand
{
    void Execute(IInstanceCategoryStore store);
}

/// <summary>新建分类。<see cref="Category" /> 在执行前即已确定，便于随后的命令引用它。</summary>
public sealed record CreateCategoryCommand(string Name) : IInstanceCategoryCommand
{
    public InstanceCategory Category { get; } = InstanceCategory.Create(Name);

    public void Execute(IInstanceCategoryStore store) =>
        store.SaveCategories([.. store.LoadCategories(), Category]);
}

public sealed record RenameCategoryCommand(string CategoryId, string Name) : IInstanceCategoryCommand
{
    public void Execute(IInstanceCategoryStore store)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(Name);
        store.SaveCategories(
        [
            .. store
                .LoadCategories()
                .Select(category => category.Id == CategoryId
                    ? category with { Name = Name.Trim() }
                    : category)
        ]);
    }
}

/// <summary>删除分类。原属该分类的实例引用随之失效，分组时自动归入内置分组，实例文件不受影响。</summary>
public sealed record DeleteCategoryCommand(string CategoryId) : IInstanceCategoryCommand
{
    public void Execute(IInstanceCategoryStore store) =>
        store.SaveCategories([.. store.LoadCategories().Where(category => category.Id != CategoryId)]);
}

public sealed record MoveInstanceCommand(string InstancePath, string Placement) : IInstanceCategoryCommand
{
    public void Execute(IInstanceCategoryStore store) => store.SetPlacement(InstancePath, Placement);
}

public sealed record SetFavoriteCommand(string InstancePath, bool IsFavorite) : IInstanceCategoryCommand
{
    public void Execute(IInstanceCategoryStore store) => store.SetFavorite(InstancePath, IsFavorite);
}
