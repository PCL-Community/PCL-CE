namespace PCL.Download.Loaders;

/// <summary>从已倒序排列的 NeoForge 列表中选出最新稳定版（Primary）与其之前的最新测试版（Secondary）。</summary>
public sealed class NeoForgeFeaturedSelector
    : ILoaderFeaturedSelector<GameDownload.DlNeoForgeListEntry>
{
    public LoaderFeaturedSelection<GameDownload.DlNeoForgeListEntry> Select(
        IReadOnlyList<GameDownload.DlNeoForgeListEntry> sortedDescending)
    {
        if (sortedDescending.Count <= 1)
            return new LoaderFeaturedSelection<GameDownload.DlNeoForgeListEntry>(null, null);

        GameDownload.DlNeoForgeListEntry? latestStable = null;
        GameDownload.DlNeoForgeListEntry? latestBeta = null;
        foreach (var entry in sortedDescending)
            if (entry.IsBeta)
            {
                latestBeta ??= entry;
            }
            else
            {
                latestStable = entry;
                break;
            }

        return new LoaderFeaturedSelection<GameDownload.DlNeoForgeListEntry>(
            latestStable,
            latestBeta);
    }
}
