namespace PCL.Views.Pages.Download;

/// <summary>管理按 Minecraft 版本动态创建的 Forge 版本列表加载器及其事件订阅生命周期。</summary>
internal interface IForgeVersionLoaderController
{
    Loading.LoaderBase? CurrentLoader { get; }

    void Start(string? minecraftName, bool forceRestart);

    void Activate(Action onStateChanged);

    void Deactivate();
}
