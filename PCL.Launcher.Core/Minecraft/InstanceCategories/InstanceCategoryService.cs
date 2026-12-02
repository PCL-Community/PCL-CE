namespace PCL.InstanceCategories;

public interface IInstanceCategoryService
{
    IReadOnlyList<InstanceCategory> Categories { get; }

    /// <summary>实例的有效归属；引用已删除分类或无效分组的实例视为 <see cref="InstancePlacement.Auto" />。</summary>
    string GetPlacement(McInstance instance);

    bool IsFavorite(McInstance instance);

    /// <summary>依次执行命令，全部完成后触发一次 <see cref="Changed" />。</summary>
    void Execute(params ReadOnlySpan<IInstanceCategoryCommand> commands);

    event Action? Changed;
}

public sealed class InstanceCategoryService(IInstanceCategoryStore store) : IInstanceCategoryService
{
    public IReadOnlyList<InstanceCategory> Categories => store.LoadCategories();

    public string GetPlacement(McInstance instance)
    {
        var placement = store.GetPlacement(instance.PathInstance);
        return placement == InstancePlacement.Hidden
            || BuiltInInstanceGroup.Find(placement)?.IsAssignable == true
            || Categories.Any(category => category.Id == placement)
                ? placement
                : InstancePlacement.Auto;
    }

    public bool IsFavorite(McInstance instance) => store.IsFavorite(instance.PathInstance);

    public void Execute(params ReadOnlySpan<IInstanceCategoryCommand> commands)
    {
        foreach (var command in commands)
            command.Execute(store);
        Changed?.Invoke();
    }

    public event Action? Changed;
}
