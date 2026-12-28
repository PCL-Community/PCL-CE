namespace PCL.Download.Loaders;

/// <summary>从已倒序排列的 Forge 列表中选出推荐版（Primary）与最新版（Secondary）。</summary>
public sealed class ForgeFeaturedSelector : ILoaderFeaturedSelector<GameDownload.DlForgeVersionEntry>
{
    public LoaderFeaturedSelection<GameDownload.DlForgeVersionEntry> Select(
        IReadOnlyList<GameDownload.DlForgeVersionEntry> sortedDescending)
    {
        if (sortedDescending.Count <= 1)
            return new LoaderFeaturedSelection<GameDownload.DlForgeVersionEntry>(null, null);

        var latest = sortedDescending[0];
        var recommended = sortedDescending.LastOrDefault(entry => entry.IsRecommended);
        return new LoaderFeaturedSelection<GameDownload.DlForgeVersionEntry>(recommended, latest);
    }
}
