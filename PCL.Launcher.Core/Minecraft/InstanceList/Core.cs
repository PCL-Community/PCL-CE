namespace PCL;

public static partial class InstanceList
{
    public const int MinecraftInstanceCacheVersion = 31;

    private static object? _mcInstanceSelectedMinecraftInstanceSelectedLast = 0;

    /// <summary>
    ///     当前文件夹的全部实例：收藏在前，错误与隐藏的在后。
    /// </summary>
    public static IReadOnlyList<MinecraftInstance> Instances { get; private set; } = [];

    /// <summary>
    ///     当前的 Minecraft 版本。
    /// </summary>
    public static MinecraftInstance? McMinecraftInstanceSelected
    {
        get;
        set
        {
            if (ReferenceEquals(_mcInstanceSelectedMinecraftInstanceSelectedLast, value))
                return;

            field = value;
            LauncherState.SelectedInstance = value;
            LauncherState.NotifyInstanceSelectionChanged(value);
            _mcInstanceSelectedMinecraftInstanceSelectedLast = value;
        }
    }
}
