namespace PCL.Views.Pages.Download;

/// <summary>从 DI 收集所有 <see cref="ILoaderPageModule" /> 并按种类索引，确保每种加载器唯一注册。</summary>
internal sealed class LoaderPageRegistry : ILoaderPageRegistry
{
    private readonly Dictionary<DownloadLoaderKind, ILoaderPageModule> _modules = [];

    public LoaderPageRegistry(IEnumerable<ILoaderPageModule> modules)
    {
        foreach (var module in modules)
        {
            if (!_modules.TryAdd(module.Kind, module))
                throw new InvalidOperationException(
                    $"重复注册了加载器下载页模块：{module.Kind}");
        }
    }

    public ILoaderPageModule Get(DownloadLoaderKind kind)
    {
        return _modules.TryGetValue(kind, out var module)
            ? module
            : throw new KeyNotFoundException($"未注册加载器下载页模块：{kind}");
    }
}
