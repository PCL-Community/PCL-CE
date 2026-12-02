namespace PCL;

public static partial class InstanceList
{
    public const int McInstanceCacheVersion = 31;

    private static object? _mcInstanceSelectedMcInstanceSelectedLast = 0;

    /// <summary>
    ///     当前文件夹的全部实例：收藏在前，错误与隐藏的在后。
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
