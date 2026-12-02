namespace PCL.InstanceCategories;

/// <summary>实例分类的修改命令。</summary>
public interface IInstanceCategoryCommand
{
    void Execute(IInstanceCategoryStore store);
}

/// <summary><see cref="Category" /> 在执行前已生成，便于后续命令引用。</summary>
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

/// <summary>原属该分类的实例回到自动分类。</summary>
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
