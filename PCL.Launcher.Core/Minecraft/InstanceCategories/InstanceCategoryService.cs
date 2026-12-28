namespace PCL.InstanceCategories;

public interface IInstanceCategoryService
{
    IReadOnlyList<InstanceCategory> Categories { get; }

    /// <summary>归属无效时返回自动。</summary>
    string GetPlacement(McInstance instance);

    bool IsFavorite(McInstance instance);

    /// <summary>全部执行后只触发一次 <see cref="Changed" />。</summary>
    void Execute(params ReadOnlySpan<IInstanceCategoryCommand> commands);

    event Action? Changed;
}

public sealed class InstanceCategoryService(IInstanceCategoryStore store) : IInstanceCategoryService
{
    public IReadOnlyList<InstanceCategory> Categories => store.LoadCategories();

    public string GetPlacement(McInstance instance)
    {
        var placement = store.GetPlacement(instance.PathInstance);
        return placement is InstancePlacement.Auto or InstancePlacement.Hidden
            || BuiltInInstanceGroup.Find(placement)?.IsAssignable == true
            || store.ContainsCategory(placement)
                ? placement
                : InstancePlacement.Auto;
    }

    public bool IsFavorite(McInstance instance)
    {
        return store.IsFavorite(instance.PathInstance);
    }

    public void Execute(params ReadOnlySpan<IInstanceCategoryCommand> commands)
    {
        foreach (var command in commands)
            command.Execute(store);
        Changed?.Invoke();
    }

    public event Action? Changed;
}