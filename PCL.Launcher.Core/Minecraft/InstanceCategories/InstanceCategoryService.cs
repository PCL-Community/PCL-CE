namespace PCL.InstanceCategories;

public interface IInstanceCategoryService
{
    IReadOnlyList<InstanceCategory> Categories { get; }

    /// <summary>归属无效时返回自动。</summary>
    string GetPlacement(MinecraftInstance instance);

    bool IsFavorite(MinecraftInstance instance);

    /// <summary>全部执行后只触发一次 <see cref="Changed" />。</summary>
    void Execute(params ReadOnlySpan<IInstanceCategoryCommand> commands);

    event Action? Changed;
}

public sealed class InstanceCategoryService(IInstanceCategoryStore store) : IInstanceCategoryService
{
    public IReadOnlyList<InstanceCategory> Categories => store.LoadCategories();

    public string GetPlacement(MinecraftInstance instance)
    {
        var placement = store.GetPlacement(instance.Directory);
        return placement == InstancePlacement.Hidden
            || BuiltInInstanceGroup.Find(placement)?.IsAssignable == true
            || Categories.Any(category => category.Id == placement)
                ? placement
                : InstancePlacement.Auto;
    }

    public bool IsFavorite(MinecraftInstance instance) => store.IsFavorite(instance.Directory);

    public void Execute(params ReadOnlySpan<IInstanceCategoryCommand> commands)
    {
        foreach (var command in commands)
            command.Execute(store);
        Changed?.Invoke();
    }

    public event Action? Changed;
}
