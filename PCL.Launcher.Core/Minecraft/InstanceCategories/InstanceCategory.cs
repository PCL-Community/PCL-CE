namespace PCL.InstanceCategories;

public sealed record InstanceCategory(string Id, string Name)
{
    public static InstanceCategory Create(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return new InstanceCategory(Guid.NewGuid().ToString("N"), name.Trim());
    }
}

/// <summary>
/// 实例在列表中的归属：<see cref="Auto" />、<see cref="Hidden" />、可手动指定的
/// <see cref="BuiltInInstanceGroup.Key" />，或某个 <see cref="InstanceCategory.Id" />。
/// </summary>
public static class InstancePlacement
{
    /// <summary>未指定归属，由 <see cref="InstanceAutoClassifier" /> 按实例类型归入内置分组。</summary>
    public const string Auto = "";

    /// <summary>从实例列表中隐藏，仅在隐藏实例查看模式（F11）中显示。</summary>
    public const string Hidden = "hidden";
}

/// <summary>内置分组：未指定归属的实例按类型自动归入；除错误分组外，也可以手动把实例放入其中。</summary>
/// <param name="Key">分组标识，手动指定时作为实例归属保存。</param>
/// <param name="OptionTitleKey">作为归属选项时的本地化键；为 <see langword="null" /> 表示不可手动指定。</param>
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

    /// <summary>按默认显示顺序排列的全部内置分组。</summary>
    public static IReadOnlyList<BuiltInInstanceGroup> All { get; } = [Modable, Regular, LessUsed, AprilFools, Error];

    public bool IsAssignable => OptionTitleKey is not null;

    public static BuiltInInstanceGroup? Find(string key) => All.FirstOrDefault(group => group.Key == key);
}
