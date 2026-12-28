namespace PCL.Download.Loaders;

/// <summary>组合 BMCLAPI 与官方回退链接，生成 OptiFine 最终下载源列表。</summary>
public sealed class OptiFineDownloadUrlResolver(IOptiFineOfficialLinkFetcher officialLinkFetcher)
    : IOptiFineDownloadUrlResolver
{
    public static IOptiFineDownloadUrlResolver Default { get; } =
        new OptiFineDownloadUrlResolver(new OptiFineOfficialLinkFetcher());

    public string GetBmclapiUrl(GameDownload.DlOptiFineListEntry entry)
    {
        var inherit = entry.Inherit ?? string.Empty;
        var displayName = entry.DisplayName ?? string.Empty;
        var bmclapiInherit = inherit is "1.8" or "1.9" ? $"{inherit}.0" : inherit;
        var versionSuffix = displayName.Replace($"{inherit} ", "");
        return entry.IsPreview
            ? $"https://bmclapi2.bangbang93.com/optifine/{bmclapiInherit}/HD_U_{versionSuffix.Replace(" ", "/")}"
            : $"https://bmclapi2.bangbang93.com/optifine/{bmclapiInherit}/HD_U/{versionSuffix}";
    }

    public IReadOnlyList<string> Resolve(
        GameDownload.DlOptiFineListEntry entry,
        Action<double>? reportProgress = null)
    {
        var sources = new List<string>
        {
            GetBmclapiUrl(entry)
        };

        if (!string.IsNullOrEmpty(entry.NameFile))
            try
            {
                var path = officialLinkFetcher.FetchDownloadPath(entry.NameFile);
                if (!string.IsNullOrEmpty(path))
                {
                    sources.Add($"https://optifine.net/{path}");
                    reportProgress?.Invoke(0.8d);
                }
            }
            catch (Exception ex)
            {
                LauncherCommon.Log(ex, $"获取 OptiFine {entry.DisplayName} 官方下载地址失败");
            }

        return [.. sources.Distinct()];
    }
}
