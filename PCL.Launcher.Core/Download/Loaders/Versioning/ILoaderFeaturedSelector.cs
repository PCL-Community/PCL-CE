namespace PCL.Download.Loaders;

/// <summary>从已倒序排列的版本列表中提取置顶条目的策略接口。</summary>
public interface ILoaderFeaturedSelector<TEntry>
{
    LoaderFeaturedSelection<TEntry> Select(IReadOnlyList<TEntry> sortedDescending);
}
