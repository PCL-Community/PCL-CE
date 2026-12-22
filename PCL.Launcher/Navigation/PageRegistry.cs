using PCL.Core.Logging;

namespace PCL.Navigation;

/// <summary>页面宿主注册表：由 <see cref="PageCatalog" /> 的页面描述创建宿主， 不再反射扫描程序集，也不再依赖无参构造函数。</summary>
public static class PageRegistry
{
    private static readonly Dictionary<PageId, IPageHost> Hosts = new();
    private static readonly Lock Lock = new();
    private static PageHostFactory? _factory;
    private static bool _initialized;

    public static IReadOnlyList<IPageHost> All
    {
        get
        {
            lock (Lock)
            {
                EnsureInitializedCore();
                return
                [
                    .. Hosts
                        .OrderBy(pair => pair.Key.Value, StringComparer.Ordinal)
                        .Select(pair => pair.Value)
                ];
            }
        }
    }

    /// <summary>由组合根注入页面宿主工厂。必须在首次页面导航之前调用。</summary>
    public static void Initialize(PageHostFactory factory)
    {
        ArgumentNullException.ThrowIfNull(factory);
        lock (Lock)
        {
            _factory = factory;
            Hosts.Clear();
            _initialized = false;
        }
    }

    public static IPageHost? GetHost(PageId page)
    {
        lock (Lock)
        {
            if (Hosts.TryGetValue(page, out var host))
                return host;
            var descriptor = PageCatalog.GetPage(page);
            return descriptor is null ? null : CreateHostCore(descriptor);
        }
    }

    public static bool IsRegistered(PageId page)
    {
        return GetHost(page) is not null;
    }

    public static PageId PageOfTab(MainTab tab)
    {
        return PageCatalog.PageOfTab(tab);
    }

    public static MainTab? TabOfPage(PageId page)
    {
        return PageCatalog.TabOfPage(page);
    }

    private static void EnsureInitializedCore()
    {
        if (_initialized) return;
        _initialized = true;

        foreach (var descriptor in PageCatalog.Pages)
            if (!Hosts.ContainsKey(descriptor.Id))
                CreateHostCore(descriptor);

        if (Hosts.Count == 0)
            LogWrapper.Error("UI", "页面目录中没有可用的页面宿主");
    }

    private static IPageHost? CreateHostCore(PageDescriptor descriptor)
    {
        var factory = _factory
            ?? throw new InvalidOperationException("页面宿主工厂尚未初始化");
        try
        {
            var host = factory.Create(descriptor);
            if (!Hosts.TryAdd(host.Page, host))
                LogWrapper.Warn("UI", $"页面宿主重复注册：{host.Page}");
            return Hosts.GetValueOrDefault(descriptor.Id);
        }
        catch (Exception ex)
        {
            LogWrapper.Error(ex, "UI", $"创建页面宿主失败：{descriptor.Id}");
            return null;
        }
    }
}
