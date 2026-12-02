namespace PCL.InstanceCategories;

public sealed record InstanceCategory(string Id, string Name)
{
    public static InstanceCategory Create(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return new InstanceCategory(Guid.NewGuid().ToString("N"), name.Trim());
    }
}

/// <summary>实例归属：自动、隐藏、内置分组或自定义分类的标识。</summary>
public static class InstancePlacement
{
    public const string Auto = "";

    /// <summary>仅在 F11 模式中显示。</summary>
    public const string Hidden = "hidden";
}

/// <summary>内置分组，除错误分组外均可手动指定。</summary>
/// <param name="Key">同时用作实例归属。</param>
/// <param name="OptionTitleKey">为 null 时不可手动指定。</param>
public sealed record BuiltInInstanceGroup(
    string Key,
    string TitleKey,
    string? OptionTitleKey,
    bool IsCollapsedByDefault = false)
{
    public static BuiltInInstanceGroup Modable { get; } =
        new("auto:modable", "Select.Instance.Card.Modable", "Instance.Overall.Category.Modable");

    public static BuiltInInstanceGroup Regular { get; } =
        new("auto:regular", "Select.Instance.Card.Regular", "Instance.Overall.Category.Regular");

    public static BuiltInInstanceGroup LessUsed { get; } =
        new("auto:less-used", "Select.Instance.Card.LessUsed", "Instance.Overall.Category.LessUsed", true);

    public static BuiltInInstanceGroup AprilFools { get; } =
        new("auto:april-fools", "Select.Instance.Card.AprilFools", "Instance.Overall.Category.AprilFools", true);

    public static BuiltInInstanceGroup Error { get; } =
        new("auto:error", "Select.Instance.Card.Error", null, true);

    /// <summary>按显示顺序排列。</summary>
    public static IReadOnlyList<BuiltInInstanceGroup> All { get; } = [Modable, Regular, LessUsed, AprilFools, Error];

    public bool IsAssignable => OptionTitleKey is not null;

    public static BuiltInInstanceGroup? Find(string key) => All.FirstOrDefault(group => group.Key == key);
}
