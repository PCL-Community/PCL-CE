namespace PCL.Download.Loaders;

/// <summary>按完整对应 Minecraft 版本倒序分组的通用分组器。</summary>
public sealed class MinecraftVersionGrouper<TEntry>(Func<TEntry, string> inheritSelector)
    : ILoaderVersionGrouper<TEntry>
    where TEntry : class
{
    private static readonly IComparer<string> VersionComparer =
        Comparer<string>.Create(MinecraftVersionComparer.CompareVersion);

    public IReadOnlyList<LoaderVersionGroup<TEntry>> Group(IEnumerable<TEntry>? entries)
    {
        if (entries is null)
            return [];

        return
        [
            .. entries
                .GroupBy(inheritSelector)
                .OrderByDescending(group => group.Key, VersionComparer)
                .Select(group => new LoaderVersionGroup<TEntry>(group.Key, false, [.. group]))
                .Where(group => group.Entries.Count > 0)
        ];
    }
}
