namespace PCL.Download.Loaders;

/// <summary>加载器列表的置顶推荐/最新条目选择结果。</summary>
public sealed record LoaderFeaturedSelection<TEntry>(
    TEntry? Primary,
    TEntry? Secondary);
