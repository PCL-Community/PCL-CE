namespace PCL.Download.Loaders;

/// <summary>按 Minecraft 正式版主版本分组 LiteLoader 版本，无法识别的版本置底。</summary>
public sealed class LiteLoaderVersionGrouper(IMcReleaseVersionParser releaseParser)
    : ILoaderVersionGrouper<GameDownload.DlLiteLoaderListEntry>
{
    public const string UnknownGroupKey = "Unknown";

    private static readonly IComparer<string?> NullableVersionComparer =
        Comparer<string?>.Create(MinecraftVersionComparer.CompareVersion);

    private static readonly IComparer<string> VersionComparer =
        Comparer<string>.Create(MinecraftVersionComparer.CompareVersion);

    public IReadOnlyList<LoaderVersionGroup<GameDownload.DlLiteLoaderListEntry>> Group(
        IEnumerable<GameDownload.DlLiteLoaderListEntry>? entries)
    {
        var unknownEntries = new List<GameDownload.DlLiteLoaderListEntry>();
        var releaseGroups =
            new Dictionary<string, List<GameDownload.DlLiteLoaderListEntry>>(StringComparer.Ordinal);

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
                unknownEntries.Add(entry);
            }
        }

        var result = new List<LoaderVersionGroup<GameDownload.DlLiteLoaderListEntry>>();
        foreach (var (key, list) in releaseGroups.OrderByDescending(pair => pair.Key, VersionComparer))
            result.Add(
                new LoaderVersionGroup<GameDownload.DlLiteLoaderListEntry>(
                    key,
                    false,
                    [
                        .. list.OrderByDescending(entry => entry.Inherit, NullableVersionComparer)
                    ]));

        if (unknownEntries.Count > 0)
            result.Add(
                new LoaderVersionGroup<GameDownload.DlLiteLoaderListEntry>(
                    UnknownGroupKey,
                    true,
                    [
                        .. unknownEntries.OrderByDescending(
                            entry => entry.Inherit,
                            NullableVersionComparer)
                    ]));

        return result;
    }
}
