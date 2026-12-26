namespace PCL.Download.Loaders;

/// <summary>将加载器条目分组并排序的策略接口。</summary>
public interface ILoaderVersionGrouper<TEntry>
{
    IReadOnlyList<LoaderVersionGroup<TEntry>> Group(IEnumerable<TEntry>? entries);
}
