namespace PCL;

public static partial class InstanceList
{
    public const int McInstanceCacheVersion = 31;

    private static object? _mcInstanceSelectedMcInstanceSelectedLast = 0;

    /// <summary>
    ///     当前 Minecraft 文件夹中的全部实例，按默认显示顺序排列（错误的实例位于末尾）。
    ///     分组与排序由 <see cref="InstanceCategories.IInstanceGrouper" /> 按需计算。
    /// </summary>
    public static IReadOnlyList<McInstance> Instances { get; private set; } = [];

    /// <summary>
    ///     当前的 Minecraft 版本。
    /// </summary>
    public static McInstance? McMcInstanceSelected
    {
        get;
        set
        {
            if (ReferenceEquals(_mcInstanceSelectedMcInstanceSelectedLast, value))
                return;

            field = value;
            LauncherState.SelectedInstance = value;
            LauncherState.NotifyInstanceSelectionChanged(value);
            _mcInstanceSelectedMcInstanceSelectedLast = value;
        }
    }
}
