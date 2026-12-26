namespace PCL.Download.Loaders;

/// <summary>提供 LiteLoader 安装器下载规格与 Jenkins 版本列表链接。</summary>
public sealed class LiteLoaderInstallerSpecProvider
    : ILoaderInstallerSpecProvider<GameDownload.DlLiteLoaderListEntry>
{
    public LoaderInstallerSpec GetInstallerSpec(GameDownload.DlLiteLoaderListEntry entry)
    {
        return new LoaderInstallerSpec(
            entry.FileName ?? "liteloader-installer.jar",
            null,
            GetDownloadUrls(entry));
    }

    public string? GetChangelogUrl(GameDownload.DlLiteLoaderListEntry entry)
    {
        return entry.IsLegacy ? null : $"https://jenkins.liteloader.com/view/{entry.Inherit}";
    }

    private static string[] GetDownloadUrls(GameDownload.DlLiteLoaderListEntry entry)
    {
        var inherit = entry.Inherit ?? string.Empty;
        if (!entry.IsLegacy)
            return
            [
                $"http://jenkins.liteloader.com/job/LiteLoaderInstaller%20{inherit}/lastSuccessfulBuild/artifact/{(inherit == "1.8" ? "ant/dist/" : "build/libs/")}{entry.FileName}"
            ];

        return inherit switch
        {
            "1.7.10" =>
                ["https://dl.liteloader.com/redist/1.7.10/liteloader-installer-1.7.10-04.jar"],
            "1.7.2" => ["https://dl.liteloader.com/redist/1.7.2/liteloader-installer-1.7.2-04.jar"],
            "1.6.4" => ["https://dl.liteloader.com/redist/1.6.4/liteloader-installer-1.6.4-01.jar"],
            "1.6.2" => ["https://dl.liteloader.com/redist/1.6.2/liteloader-installer-1.6.2-04.jar"],
            "1.5.2" => ["https://dl.liteloader.com/redist/1.5.2/liteloader-installer-1.5.2-01.jar"],
            _ => []
        };
    }
}
