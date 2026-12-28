using Avalonia.Threading;

namespace PCL.Views.Pages.Download;

/// <summary>封装按 Minecraft 版本动态启停的 Forge 版本列表加载器及其 UI 线程状态监听。</summary>
internal sealed class ForgeVersionLoaderController : IForgeVersionLoaderController
{
    private bool _active;
    private Loading.LoaderBase.OnStateChangedUiEventHandler? _handler;
    private Loading.LoaderBase? _loader;
    private Action? _onStateChanged;
    private string? _version;

    public Loading.LoaderBase? CurrentLoader => _loader;

    public void Start(string? minecraftName, bool forceRestart)
    {
        if (minecraftName is null || !MinecraftInstanceInfo.IsFormatFit(minecraftName))
        {
            Unsubscribe();
            _loader = null;
            _version = null;
            return;
        }

        if (!forceRestart
            && _loader is not null
            && _version == minecraftName
            && _loader.State is not LoadState.Failed)
            return;

        Unsubscribe();
        var loader = new Loading.LoaderTask<string, List<GameDownload.DlForgeVersionEntry>>(
            $"DlForgeVersion {minecraftName}",
            GameDownload.DlForgeVersionMain);
        _loader = loader;
        _version = minecraftName;
        if (_active)
            Subscribe(loader);
        loader.Start(minecraftName, true);
    }

    public void Activate(Action onStateChanged)
    {
        _onStateChanged = onStateChanged;
        if (_active)
            return;
        _active = true;
        if (_loader is not null)
            Subscribe(_loader);
    }

    public void Deactivate()
    {
        if (!_active)
            return;
        _active = false;
        Unsubscribe();
    }

    private void Subscribe(Loading.LoaderBase loader)
    {
        if (_handler is not null)
            return;
        _handler = (_, state, _) =>
        {
            if (state is LoadState.Loading or LoadState.Finished or LoadState.Failed
                && _onStateChanged is { } callback)
                Dispatcher.UIThread.Post(callback);
        };
        loader.OnStateChangedUi += _handler;
    }

    private void Unsubscribe()
    {
        if (_loader is not null && _handler is not null)
            _loader.OnStateChangedUi -= _handler;
        _handler = null;
    }
}
