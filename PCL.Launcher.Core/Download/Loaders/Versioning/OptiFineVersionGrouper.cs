namespace PCL.Download.Loaders;

/// <summary>按 Minecraft 正式版主版本/Drop 分组 OptiFine 版本，快照版本置顶。</summary>
public sealed class OptiFineVersionGrouper(IMcReleaseVersionParser releaseParser)
    : ILoaderVersionGrouper<GameDownload.DlOptiFineListEntry>
{
    public const string SnapshotGroupKey = "Snapshot";

    private static readonly IComparer<string?> NullableVersionComparer =
        Comparer<string?>.Create(MinecraftVersionComparer.CompareVersion);

    private static readonly IComparer<string> VersionComparer =
        Comparer<string>.Create(MinecraftVersionComparer.CompareVersion);

    public IReadOnlyList<LoaderVersionGroup<GameDownload.DlOptiFineListEntry>> Group(
        IEnumerable<GameDownload.DlOptiFineListEntry>? entries)
    {
        var snapshotEntries = new List<GameDownload.DlOptiFineListEntry>();
        var releaseGroups =
            new Dictionary<string, List<GameDownload.DlOptiFineListEntry>>(StringComparer.Ordinal);

        foreach (var entry in entries ?? [])
        {
            if (releaseParser.TryGetReleaseMainVersion(entry.Inherit, out var mainVersion))
            {
                if (!releaseGroups.TryGetValue(mainVersion, out var list))
                {
                    list = [];
                    releaseGroups[mainVersion] = list;
                }

                list.Add(entry);
            }
            else
            {
                snapshotEntries.Add(entry);
            }
        }

        var result = new List<LoaderVersionGroup<GameDownload.DlOptiFineListEntry>>();
        if (snapshotEntries.Count > 0)
            result.Add(
                new LoaderVersionGroup<GameDownload.DlOptiFineListEntry>(
                    SnapshotGroupKey,
                    true,
                    [
                        .. snapshotEntries.OrderByDescending(
                            entry => entry.DisplayName,
                            NullableVersionComparer)
                    ]));

        foreach (var (key, list) in releaseGroups.OrderByDescending(pair => pair.Key, VersionComparer))
            result.Add(
                new LoaderVersionGroup<GameDownload.DlOptiFineListEntry>(
                    key,
                    false,
                    [
                        .. list.OrderByDescending(
                            entry => entry.DisplayName,
                            NullableVersionComparer)
                    ]));

        return result;
    }
}
